using Waddamburo.Catalog;

namespace Waddamburo.Providers.OsuLazer;

/// <summary>
/// Publishes the native osu!taiko beatmaps of an osu!lazer install. A set's charts are grouped per
/// audio file (a set may hold unrelated songs) and dealt into Taiko courses by <see cref="OsuCourseLayout"/>;
/// the player's lazer collections become categories after "All Songs". An osu!stable install (osu!.db) is read the
/// same way through <see cref="OsuStableReader"/>.
/// </summary>
public sealed class OsuLazerCatalogProvider : ISongCatalogProvider, ICatalogAssetResolver, IPlayableChartProvider, IChartUploadPolicyProvider
{
    private readonly string _root;

    /// <summary>The data folder (lazer) or install (stable) it reads.</summary>
    public string Root => _root;
    private readonly bool _stable;
    // osu!stable: where each file id lives (lazer's store is laid out by id instead).
    private IReadOnlyDictionary<string, string> _stableFiles = new Dictionary<string, string>();
    private Dictionary<string, IReadOnlyDictionary<string, string>> _setFiles = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>Reads lazer's data folder (with client.realm and files/), see <see cref="FindDataFolder"/>.</summary>
    public OsuLazerCatalogProvider(string dataFolder, CatalogProviderId? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataFolder);
        _root = Path.GetFullPath(dataFolder);
        _stable = OsuStableReader.IsInstall(_root);
        Id = id ?? new CatalogProviderId(_stable ? "osu-stable" : "osu-lazer");
    }

    public string? StableSongsFolder { get; init; }

    public CatalogProviderId Id { get; }

    public SongSourceKind Source => _stable ? SongSourceKind.OsuStable : SongSourceKind.OsuLazer;

    /// <summary>
    /// The lazer data folder <paramref name="configured"/> points at (the folder, its client.realm, or
    /// a folder whose storage.ini moved the data elsewhere), or the default install's when null; null
    /// when there is none. osu!stable: <see cref="FindStableFolder"/>.
    /// </summary>
    public static string? FindDataFolder(string? configured)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string[] candidates = configured is not null ? [configured] :
        [
            Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".local", "share") : xdg, "osu"),
            Path.Combine(home, ".var", "app", "sh.ppy.osu", "data", "osu"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu"),
        ];
        foreach (var candidate in candidates)
        {
            var root = Path.GetFileName(candidate) == "client.realm" ? Path.GetDirectoryName(candidate)! : candidate;
            // storage.ini's FullPath moves the data; follow a few hops.
            for (var hop = 0; hop < 4; hop++)
            {
                var ini = Path.Combine(root, "storage.ini");
                var target = File.Exists(ini) ? File.ReadLines(ini)
                    .Select(static line => line.TrimStart('﻿').Split('=', 2))
                    .Where(static pair => pair.Length == 2 && pair[0].Trim() == "FullPath")
                    .Select(static pair => pair[1].Trim()).LastOrDefault() : null;
                if (string.IsNullOrEmpty(target) || target == root)
                    break;
                root = target;
            }
            if (File.Exists(Path.Combine(root, "client.realm")) && Directory.Exists(Path.Combine(root, "files")))
                return root;
        }
        return null;
    }

    /// <summary>
    /// The osu!stable install <paramref name="configured"/> points at (the folder or its osu!.db), or the default
    /// install's when null (Windows' %LOCALAPPDATA%\osu!, osu-winello's Wine folder); null when there is none.
    /// </summary>
    public static string? FindStableFolder(string? configured)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string[] candidates = configured is not null ? [configured] :
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!"),
            // ponytail: osu-winello's default; other Wine setups pick the folder in the settings.
            Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".local", "share") : xdg, "osu-wine", "osu!"),
        ];
        return candidates.Select(static candidate => Path.GetFileName(candidate) == "osu!.db" ? Path.GetDirectoryName(candidate)! : candidate)
            .FirstOrDefault(OsuStableReader.IsInstall);
    }

    public ValueTask<SongCatalogContribution> ScanAsync(
        IProgress<CatalogScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new CatalogScanProgress(Id, _stable ? "osu!.db" : "realm", 0, null));
        OsuLazerSnapshot snapshot;
        if (_stable)
            (snapshot, _stableFiles) = OsuStableReader.Read(_root, StableSongsFolder);
        else
            snapshot = OsuLazerRealmReader.Read(Path.Combine(_root, "client.realm"));
        cancellationToken.ThrowIfCancellationRequested();
        // Each chart's set files by name, for the video its .osu names (read when the chart is played).
        _setFiles = snapshot.BeatmapSets.SelectMany(static set =>
            {
                var files = set.Files.GroupBy(static file => file.Filename.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(static group => group.Key, static group => group.First().Hash, StringComparer.OrdinalIgnoreCase);
                return set.Beatmaps.Select(beatmap => (beatmap.FileHash, files));
            })
            .GroupBy(static entry => entry.FileHash, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => (IReadOnlyDictionary<string, string>)group.First().files, StringComparer.OrdinalIgnoreCase);
        var contribution = CreateContribution(snapshot, Id, Source);
        progress?.Report(new CatalogScanProgress(Id, "complete", contribution.Songs.Length, contribution.Songs.Length));
        return ValueTask.FromResult(contribution);
    }

    public static SongCatalogContribution CreateContribution(
        OsuLazerSnapshot snapshot,
        CatalogProviderId? id = null,
        SongSourceKind source = SongSourceKind.OsuLazer)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var provider = id ?? new CatalogProviderId("osu-lazer");
        var songs = new List<SongDescriptor>();
        var songByMd5 = new Dictionary<string, SongKey>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<CatalogDiagnostic>();
        foreach (var set in snapshot.BeatmapSets.Where(static set => !set.DeletePending))
        {
            var files = set.Files.GroupBy(static file => file.Filename.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(static group => group.Key, static group => group.First().Hash, StringComparer.OrdinalIgnoreCase);
            var byAudio = set.Beatmaps
                .Where(static beatmap => !beatmap.Hidden && beatmap.Ruleset == "taiko" && isHash(beatmap.FileHash))
                .GroupBy(static beatmap => beatmap.AudioFilename.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
            foreach (var group in byAudio)
            {
                if (!files.TryGetValue(group.Key, out var audioHash) || !isHash(audioHash))
                {
                    diagnostics.Add(new CatalogDiagnostic(CatalogDiagnosticSeverity.Warning, "OSU_AUDIO_NOT_FOUND",
                        $"Beatmap set {set.Id} does not resolve its audio file '{group.Key}'.", provider));
                    continue;
                }
                // One song per set and audio, its taiko difficulties in star order, every one an Oni chart (osu! charts
                // are judged as Oni; a song select with one chart a course deals them out itself).
                var entry = group.OrderBy(static beatmap => beatmap.StarRating)
                    .ThenBy(static beatmap => beatmap.DifficultyName, StringComparer.OrdinalIgnoreCase).ToArray();
                {
                    var first = entry[0];
                    var songKey = new SongKey(source, $"{set.Id:N}:{audioHash[..8]}");
                    var charts = entry.Select(beatmap => new SongChartDescriptor(
                        new ChartKey(songKey, beatmap.FileHash),
                        beatmap.DifficultyName.Length == 0 ? "Taiko" : beatmap.DifficultyName,
                        new CatalogAssetKey(provider, $"chart:{beatmap.FileHash}:{OsuCourseLayout.Level(beatmap.StarRating)}"),
                        TaikoCourse.Oni,
                        OsuCourseLayout.Level(beatmap.StarRating))
                    {
                        OnlineId = beatmap.OnlineId > 0 ? beatmap.OnlineId : null,
                    }).DistinctBy(static chart => chart.Key).ToArray();
                    var artist = orEnglish(first.ArtistUnicode, first.Artist);
                    var subtitle = artist;
                    var bgAsset = entry
                        .Select(static beatmap => beatmap.BackgroundFilename.Replace('\\', '/'))
                        .Where(static name => name.Length > 0)
                        .Select(name => files.TryGetValue(name, out var hash) && isHash(hash) ? new CatalogAssetKey(provider, $"file:{hash}") : null)
                        .FirstOrDefault(static asset => asset is not null);
                    songs.Add(new SongDescriptor(
                        songKey,
                        new SongTitle(orEnglish(first.TitleUnicode, first.Title, "?"),
                            japanese: nullIfBlank(first.TitleUnicode), english: nullIfBlank(first.Title)),
                        artist,
                        charts,
                        new CatalogAssetKey(provider, $"file:{audioHash}"),
                        first.PreviewTime > 0 ? TimeSpan.FromMilliseconds(first.PreviewTime) : null,
                        subtitle)
                    {
                        BackgroundAsset = bgAsset,
                        Creator = nullIfBlank(first.Creator),
                        OnlineSetId = set.OnlineId > 0 ? set.OnlineId : null,
                        DateAdded = set.DateAdded,
                        Bpm = first.Bpm > 0 ? first.Bpm : null,
                        Length = entry.Max(static beatmap => beatmap.Length) is { } length && length > TimeSpan.Zero ? length : null,
                    });
                    foreach (var beatmap in entry.Where(static beatmap => beatmap.Md5Hash.Length != 0))
                        songByMd5.TryAdd(beatmap.Md5Hash, songKey);
                }
            }
        }

        var orderedSongs = songs
            .OrderBy(static song => song.Title.English ?? song.Title.Primary, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static song => song.Key.StableId, StringComparer.Ordinal)
            .ToArray();
        var categories = new List<SongCategoryDescriptor>
        {
            new(new CategoryKey(source, "all"), "All Songs", 0, orderedSongs.Select(static song => song.Key)),
        };
        var order = orderedSongs.Select(static (song, index) => (song.Key, index)).ToDictionary(static pair => pair.Key, static pair => pair.index);
        foreach (var collection in snapshot.Collections.OrderBy(static collection => collection.Name, StringComparer.OrdinalIgnoreCase))
        {
            var members = collection.BeatmapMd5Hashes
                .Select(md5 => songByMd5.TryGetValue(md5, out var key) ? key : null)
                .OfType<SongKey>().Distinct().OrderBy(key => order[key]).ToArray();
            if (members.Length != 0 && !string.IsNullOrWhiteSpace(collection.Name))
                categories.Add(new SongCategoryDescriptor(new CategoryKey(source, $"collection:{collection.Id:N}"),
                    collection.Name, categories.Count, members));
        }
        return new SongCatalogContribution(provider, source, orderedSongs, categories, diagnostics);
    }

    public ValueTask<Stream> OpenReadAsync(CatalogAssetKey asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Provider != Id)
            throw new ArgumentException("The asset belongs to a different catalog provider.", nameof(asset));
        cancellationToken.ThrowIfCancellationRequested();
        var parts = asset.StableId.Split(':');
        return ValueTask.FromResult<Stream>(File.OpenRead(storePath(parts.Length > 1 ? parts[1] : "")));
    }

    public bool UploadBlocked(CatalogAssetKey chartAsset)
    {
        if (chartAsset.Provider != Id) throw new ArgumentException("The chart belongs to another provider.", nameof(chartAsset));
        var parts = chartAsset.StableId.Split(':');
        if (parts is not ["chart", var hash, _]) throw new ArgumentException("Not an osu! chart asset.", nameof(chartAsset));
        // lazer's content-addressed file store has no per-song folder for an authoring marker.
        return _stable && ChartUploadPolicy.HasMarker(storePath(hash), _root);
    }

    public async ValueTask<PlayableChart> LoadChartAsync(ChartKey chart, CatalogAssetKey asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Provider != Id)
            throw new ArgumentException("The chart asset belongs to a different catalog provider.", nameof(asset));
        var parts = asset.StableId.Split(':');
        if (parts is not ["chart", var hash, var levelText] || !int.TryParse(levelText, out var level))
            throw new ArgumentException("Not an osu!lazer chart asset.", nameof(asset));
        var text = await File.ReadAllTextAsync(storePath(hash), cancellationToken).ConfigureAwait(false);
        var playable = OsuTaikoChartReader.Read(text, chart, level);
        if (OsuTaikoChartReader.Video(text) is var (file, offset) && _setFiles.TryGetValue(hash, out var files)
            && files.TryGetValue(file, out var videoHash) && isHash(videoHash) && storePath(videoHash) is var path && File.Exists(path))
            playable = playable with { Video = new ChartVideo(path, offset) };
        return playable;
    }

    // lazer's file store: files/<h>/<hh>/<sha-256>; stable's files by the ids its scan gave them.
    private string storePath(string hash) => !isHash(hash) ? throw new ArgumentException("Not an osu! file hash.", nameof(hash))
        : !_stable ? Path.Combine(_root, "files", hash[..1], hash[..2], hash)
        : _stableFiles.TryGetValue(hash, out var path) ? path : throw new FileNotFoundException("Not in the osu!stable library.", hash);

    private static bool isHash(string hash) => hash.Length == 64 && hash.All(char.IsAsciiHexDigit);

    private static string? nullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string orEnglish(string unicode, string english, string fallback = "") =>
        nullIfBlank(unicode) ?? nullIfBlank(english) ?? fallback;
}
