using System.Text.Json.Serialization;
using System.Collections.Immutable;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock;

/// <summary>
/// A user's Nijiiro installation, read in place: <c>datatable/musicinfo</c> and <c>wordlist</c> (JSON
/// <c>items</c>), charts <c>fumen/&lt;id&gt;/&lt;id&gt;_&lt;e|n|h|m|x&gt;[_1|_2].bin</c> in the arcade fumen
/// layout (either byte order), music <c>sound/song_&lt;id&gt;.nus3bank</c>. Files are plain, gzip, or
/// AES-256-CBC (16-byte IV first, PKCS#7, then maybe gzip) with the player's keys (<see cref="NijiiroKeys"/>, from
/// config.cfg): one for the data tables, one for the charts. The engine carries no key and reads none from the install.
/// </summary>
public sealed partial class NijiiroCatalogProvider : ISongCatalogProvider, ICatalogAssetResolver, IPlayableChartProvider
{
    private const int MaximumFileBytes = 16 * 1024 * 1024;
    private const int MaximumMeasures = 16_384;
    private const int MaximumNotes = 1_000_000;
    private const string Courses = "enhmx";
    private static readonly string[] NoteScoreFields = ["shinutiEasy", "shinutiNormal", "shinutiHard", "shinutiMania", "shinutiUra"];
    private static readonly string[] StarFields = ["starEasy", "starNormal", "starHard", "starMania", "starUra"];
    private static readonly string[] BranchFields = ["branchEasy", "branchNormal", "branchHard", "branchMania", "branchUra"];
    private static readonly string[] PartSets = ["", "1"];
    // genreNo 0-7, named as the Song Select categories are (their art and colours).
    private static readonly string[] Genres = ["J-POP", "Anime", "Kids", "Vocaloid", "Game Music", "Namco Original", "Variety", "Classical"];

    private readonly string _root;
    public CatalogMetadataCache? MetadataCache { get; init; }
    public bool ConvertedAudio { get; init; }
    public IReadOnlyList<NijiiroKeys> AlternateKeys { get; init; } = [];
    public NijiiroKeys Keys => _keys;
    private readonly NijiiroKeys _keys;
    private Dictionary<string, int[]> _stars = [];
    // What a note of each course is worth, alone and for two players (their charts can differ); 0 = not said.
    private Dictionary<string, (int[] Solo, int[] Duet)> _noteScores = [];

    /// <param name="folder">The installation, its <c>Data/x64</c>, or its <c>fumen</c> folder.</param>
    /// <param name="id">The provider id (default "nijiiro").</param>
    /// <param name="keys">The keys the installation's encrypted files open with (the player's, from config.cfg).</param>
    public NijiiroCatalogProvider(string folder, CatalogProviderId? id = null, NijiiroKeys? keys = null)
    {
        _keys = keys ?? NijiiroKeys.None;
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetFileName(root) == "fumen")
            root = Path.GetDirectoryName(root)!;
        if (Directory.Exists(Path.Combine(root, "Data", "x64")))
            root = Path.Combine(root, "Data", "x64");
        else if (Directory.Exists(Path.Combine(root, "x64")))
            root = Path.Combine(root, "x64");
        _root = root;
        Id = id ?? new CatalogProviderId("nijiiro");
    }

    public CatalogProviderId Id { get; }

    /// <summary>The data folder read (the installation's <c>Data/x64</c>).</summary>
    public string Root => _root;

    public SongSourceKind Source => SongSourceKind.Nijiiro;

    /// <summary>
    /// After <see cref="Problem"/>: the files are encrypted and the keys given (config.cfg's nijiiro_datatable_key /
    /// nijiiro_fumen_key) are missing or don't open them.
    /// </summary>
    public bool KeysMissing { get; private set; }

    /// <summary>True when the folder resolves to a Nijiiro data folder (an import without the songs has no fumen).</summary>
    public bool Exists => Directory.Exists(Path.Combine(_root, "sound"))
        && (Directory.Exists(Path.Combine(_root, "fumen")) || Directory.Exists(Path.Combine(_root, "datatable")));

    /// <summary>Whether a chart opens with the keys given (the first one there is; false: none does, or there is none).</summary>
    public bool OpensCharts()
    {
        var folder = Path.Combine(_root, "fumen");
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories).FirstOrDefault() is { } chart
            && readTempo(chart, new ChartKey(new SongKey(Source, "check"), "oni")) is not null;
    }

    /// <summary>
    /// Whether its charts are encrypted and no key given opens them: the songs would list, and none would start. (A few are
    /// tried, as one could be damaged; false without any.)
    /// </summary>
    public bool ChartsLocked()
    {
        var folder = Path.Combine(_root, "fumen");
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories).Take(3).ToArray() is { Length: > 0 } charts
            && charts.All(locked);

        bool locked(string path)
        {
            KeysMissing = false;
            return readTempo(path, new ChartKey(new SongKey(Source, "check"), "oni")) is null && KeysMissing;
        }
    }

    /// <summary>
    /// Why the installation cannot be played (null: it can): no data there, or its song table does
    /// not decrypt (config.cfg's keys are missing or wrong, so no chart or song would either).
    /// </summary>
    public string? Problem
    {
        get
        {
            if (!Exists)
                return "No Nijiiro data there.";
            try
            {
                _ = musicinfo();
                return null;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException
                or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
            {
                return exception.Message;
            }
        }
    }

    /// <summary>
    /// The highest song number in the installation's song table (0 when it can't be read): a later release adds songs
    /// with higher numbers, so between two installations the higher one is the newer.
    /// </summary>
    public int NewestSong
    {
        get
        {
            try
            {
                return musicinfo().Select(static entry => entry.TryGetProperty("uniqueId", out var number)
                    && number.TryGetInt32(out var value) ? value : 0).DefaultIfEmpty().Max();
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException
                or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }

    public ValueTask<SongCatalogContribution> ScanAsync(IProgress<CatalogScanProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new CatalogScanProgress(Id, "discover", 0, null));
        var music = musicinfo();
        _musicinfo = null; // a later scan reads the file again
        // The first start asks for the date of every chart and sound file, a minute on the Switch's SD card: the first half
        // of the progress. ponytail: 14 files a song (V39.06), the bar waits at half when a release has more.
        var half = 0;
        void walked(int files)
        {
            half = music.Count;
            progress?.Report(new CatalogScanProgress(Id, "discover", Math.Min(files / 14, half), half * 2));
        }
        // The key hash keeps installs opened with different keys apart; the keys themselves are not stored.
        using var cached = MetadataCache?.Open(_root, (ConvertedAudio ? "nijiiro-opus-v1-" : "nijiiro-v1-") +
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                [.. allKeys().SelectMany(static keys => (keys.Datatable ?? []).Concat(keys.Fumen ?? []))])), sourceTree: true, within: ["fumen", "sound"], walked, cancellationToken);
        var diagnostics = new List<CatalogDiagnostic>();
        var titles = new Dictionary<string, (string Japanese, string English)>(StringComparer.Ordinal);
        foreach (var entry in table("wordlist"))
        {
            var japanese = text(entry, "japaneseText");
            var english = text(entry, "englishUsText");
            // Megamix repeats keys, later ones blank or holding a subtitle: the first usable one wins.
            if ((japanese ?? english) is { } any && text(entry, "key") is { } key)
                titles.TryAdd(key, (japanese ?? any, english ?? any));
        }

        var themes = ensoThemes(diagnostics);
        var fresh = ReadNewSongs();
        var songs = new List<SongDescriptor>();
        var categories = new SortedDictionary<int, List<SongKey>>();
        var stars = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var noteScores = new Dictionary<string, (int[], int[])>(StringComparer.Ordinal);
        var playable = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < music.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new CatalogScanProgress(Id, "inspect", half + index, half + music.Count));
            var entry = music[index];
            if (text(entry, "id") is not { } id || !SongId().IsMatch(id) || !seen.Add(id))
                continue;
            var audio = audioPath(id);
            // The inventory is the last start's: a song it lacks may have been copied in since.
            var inventoried = cached?.Exists(audio) == true;
            if (!inventoried && !File.Exists(audio))
            {
                diagnostics.Add(warning("NIJIIRO_AUDIO_MISSING", $"Song '{id}' has no music file."));
                continue;
            }
            var key = new SongKey(Source, id);
            var levels = new int[Courses.Length];
            int[] noteScore(string suffix) => [.. NoteScoreFields.Select(field =>
                entry.TryGetProperty(field + suffix, out var each) && each.TryGetInt32(out var points) && points is > 0 and <= 1_000_000 ? points : 0)];
            noteScores[id] = (noteScore(""), noteScore("Duet"));
            var charts = new List<SongChartDescriptor>();
            for (var course = 0; course < Courses.Length; course++)
            {
                var letter = Courses[course];
                var path = chartPath(id, letter, "");
                if (!(inventoried && cached!.Exists(path)) && (inventoried || !File.Exists(path)))
                    continue;
                levels[course] = entry.TryGetProperty(StarFields[course], out var star) && star.TryGetInt32(out var value)
                    && value is > 0 and <= 10 ? value : 0;
                // A missing player file falls back to the solo chart (as the game does).
                charts.Add(new SongChartDescriptor(
                    new ChartKey(key, ((TaikoCourse)course).ToString().ToLowerInvariant()),
                    ((TaikoCourse)course).ToString(),
                    new CatalogAssetKey(Id, $"chart:{id}:{letter}"),
                    (TaikoCourse)course,
                    levels[course] > 0 ? levels[course] : null,
                    [new CatalogAssetKey(Id, $"chart:{id}:{letter}:1"), new CatalogAssetKey(Id, $"chart:{id}:{letter}:2")])
                {
                    HasBranches = entry.TryGetProperty(BranchFields[course], out var branch) && branch.ValueKind == JsonValueKind.True,
                });
            }
            if (charts.Count == 0)
                continue;
            stars[id] = levels;
            playable[id] = [.. Enumerable.Range(0, Courses.Length).Select(course => charts.Any(chart => chart.Course == (TaikoCourse)course))];
            var title = titles.GetValueOrDefault("song_" + id);
            var subtitle = titles.GetValueOrDefault("song_sub_" + id);
            var tempoPath = chartPath(id, Courses[(int)charts[^1].Course!.Value], "");
            var tempo = cached is null ? readTempo(tempoPath, charts[^1].Key)
                : cached.Read(tempoPath, "tempo", () => readTempo(tempoPath, charts[^1].Key), NijiiroCacheJsonContext.Default.SongTempo);
            songs.Add(new SongDescriptor(
                key,
                new SongTitle(title.Japanese ?? id, title.Japanese, title.English),
                null,
                charts,
                new CatalogAssetKey(Id, $"audio:{id}"),
                ConvertedAudio ? convertedPreview(audio) : cached is null ? BankPreviewStart(audio)
                    : cached.Read(audio, "preview-cue", () => BankPreviewStart(audio), NijiiroCacheJsonContext.Default.NullableTimeSpan),
                subtitle.Japanese)
            {
                EnglishSubtitle = subtitle.English,
                ScenePresets = themes.GetValueOrDefault(id, []),
                Bpm = tempo?.Bpm,
                Length = tempo?.Length,
                IsNew = fresh.Contains(entry.TryGetProperty("uniqueId", out var unique) && unique.TryGetInt32(out var uid) ? uid : -1),
                HelpingHand = entry.TryGetProperty("papamama", out var hand) && hand.ValueKind == JsonValueKind.True,
            });
            var genre = entry.TryGetProperty("genreNo", out var number) && number.TryGetInt32(out var genreNo)
                && genreNo >= 0 && genreNo < Genres.Length ? genreNo : Genres.Length;
            if (!categories.TryGetValue(genre, out var list))
                categories[genre] = list = [];
            list.Add(key);
        }
        _stars = stars;
        _noteScores = noteScores;
        s_playable[_root] = playable;
        progress?.Report(new CatalogScanProgress(Id, "complete", music.Count, music.Count));
        return ValueTask.FromResult(new SongCatalogContribution(
            Id,
            Source,
            songs,
            categories.Select((pair, order) => new SongCategoryDescriptor(
                new CategoryKey(Source, pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                pair.Key < Genres.Length ? Genres[pair.Key] : "Other",
                order,
                pair.Value)),
            diagnostics));
    }

    /// <summary>
    /// Reads the installation's <c>datatable/wordlist</c> into a key-to-text dictionary.
    /// </summary>
    public Dictionary<string, string> ReadWordlist(bool preferEnglish = false)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in table("wordlist"))
        {
            if (text(entry, "key") is not { } key)
                continue;
            var japanese = text(entry, "japaneseText");
            var english = text(entry, "englishUsText");
            // The line under a song's name is the original title, for other languages only: blank in Japanese, not the English one.
            var chosen = preferEnglish ? (english ?? japanese)
                : japanese ?? (key.StartsWith("song_detail_", StringComparison.Ordinal) ? "" : english);
            if (chosen is not null)
                result.TryAdd(key, chosen);
        }
        return result;
    }

    // The songs the last scan of each installation found with their courses: asking for the files again, one by one, took half
    // a minute on the Switch's SD card.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, bool[]>> s_playable = new(StringComparer.Ordinal);

    private static readonly string[] s_sectionFields = ["easy", "normal", "hard", "oni", "ura"];

    /// <summary>
    /// Reads playable song entries from <c>datatable/musicinfo</c>, filtering to songs that have
    /// both audio and at least one chart present on disk.
    /// </summary>
    public IReadOnlyList<NijiiroMusicEntry> ReadMusicEntries()
    {
        var entries = new List<NijiiroMusicEntry>();
        var scanned = s_playable.GetValueOrDefault(_root);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Releases before AI battle have no such table.
        var sections = File.Exists(Path.Combine(_root, "datatable", "music_ai_section.bin"))
            ? table("music_ai_section").Where(static entry => text(entry, "id") is not null).DistinctBy(static entry => text(entry, "id"))
                .ToDictionary(static entry => text(entry, "id")!, static entry => (int[])[.. s_sectionFields.Select(field =>
                    entry.TryGetProperty(field, out var count) && count.TryGetInt32(out var n) ? n : 5)])
            : [];
        foreach (var entry in musicinfo())
        {
            if (text(entry, "id") is not { } id || !SongId().IsMatch(id) || !seen.Add(id))
                continue;
            var found = scanned?.GetValueOrDefault(id);
            if (scanned is not null ? found is null : !File.Exists(audioPath(id)))
                continue;
            var stars = new int[Courses.Length];
            var branches = new bool[Courses.Length];
            var hasChart = false;
            for (var c = 0; c < Courses.Length; c++)
            {
                if (found is not null ? !found[c] : !File.Exists(chartPath(id, Courses[c], "")))
                    continue;
                hasChart = true;
                stars[c] = entry.TryGetProperty(StarFields[c], out var s) && s.TryGetInt32(out var sv) && sv is > 0 and <= 10 ? sv : 0;
                branches[c] = entry.TryGetProperty(BranchFields[c], out var b) && b.ValueKind == JsonValueKind.True;
            }
            if (!hasChart)
                continue;
            var uniqueId = entry.TryGetProperty("uniqueId", out var uid) && uid.TryGetInt32(out var uv) ? uv : entries.Count + 1;
            var genreNo = entry.TryGetProperty("genreNo", out var g) && g.TryGetInt32(out var gv) && gv >= 0 && gv < Genres.Length ? gv : 0;
            var papaMama = entry.TryGetProperty("papamama", out var pm) && pm.ValueKind == JsonValueKind.True;
            entries.Add(new NijiiroMusicEntry(uniqueId, id, genreNo, stars, branches, papaMama, $"song_{id}")
                { AiSections = sections.GetValueOrDefault(id) ?? [5, 5, 5, 5, 5] });
        }
        return entries;
    }

    // The themed folders whose songs the installation tells by itself, by a tag of theirs in music_attribute. The
    // others' lists came from the arcade's server.
    private static readonly Dictionary<string, string> s_folderTags = new(StringComparer.Ordinal)
    {
        ["event1"] = "reimu", // 東方Project特集
        ["event2"] = "imas",
        ["event5"] = "jiburi",
        ["event6"] = "jiba", // 妖怪ウォッチ特集
    };

    /// <summary>
    /// Song select's folders in the cabinet's order (<c>datatable/genre_folderinfo</c>), with their songs' unique ids
    /// in order: a genre's from <c>music_order</c> (a song may be in several), a themed folder's by its songs' tags, none
    /// for the others. Swapped: the songs whose closed panel swaps its subtitle there. No folders without both tables.
    /// </summary>
    public IReadOnlyList<(string Id, int UniqueId, string Voice, int[] Songs, int[] Swapped)> ReadFolders()
    {
        if (!File.Exists(Path.Combine(_root, "datatable", "genre_folderinfo.bin")) || !File.Exists(Path.Combine(_root, "datatable", "music_order.bin")))
            return [];
        static int number(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : -1;
        var order = table("music_order").Select(static entry =>
            (Genre: number(entry, "genreNo"), Song: number(entry, "uniqueId"), Swapped: number(entry, "closeDispType") == 1)).ToArray();
        var tags = File.Exists(Path.Combine(_root, "datatable", "music_attribute.bin"))
            ? table("music_attribute").SelectMany(static entry => Enumerable.Range(1, 10)
                .Select(slot => (Tag: text(entry, $"tag{slot}"), Song: number(entry, "uniqueId")))).ToLookup(static pair => pair.Tag, static pair => pair.Song)
            : null;
        return [.. table("genre_folderinfo").Where(static entry => text(entry, "id") is not null).OrderBy(static entry => number(entry, "order"))
            .Select(entry =>
            {
                var (id, uniqueId) = (text(entry, "id")!, number(entry, "uniqueId"));
                // A genre's folder number is 100 + the genre's.
                var songs = s_folderTags.TryGetValue(id, out var tag)
                    ? tags?[tag].ToHashSet() is { } tagged ? order.Where(row => tagged.Contains(row.Song)).DistinctBy(static row => row.Song) : []
                    : order.Where(row => row.Genre == uniqueId - 100);
                var list = songs.ToArray();
                return (id, uniqueId, text(entry, "vo_toneId") ?? "senkyoku_loop", list.Select(static row => row.Song).ToArray(),
                    list.Where(static row => row.Swapped).Select(static row => row.Song).ToArray());
            })];
    }

    /// <summary>The unique ids of the songs marked new (<c>datatable/music_attribute</c>).</summary>
    public IReadOnlySet<int> ReadNewSongs() => File.Exists(Path.Combine(_root, "datatable", "music_attribute.bin"))
        ? table("music_attribute").Where(static entry => entry.TryGetProperty("new", out var value) && value.ValueKind == JsonValueKind.True
                && entry.TryGetProperty("uniqueId", out var id) && id.TryGetInt32(out _))
            .Select(static entry => entry.GetProperty("uniqueId").GetInt32()).ToHashSet()
        : new HashSet<int>();

    /// <summary>
    /// AI battle's rewards (<c>datatable/reward</c>, release type 42), by the win count that gives them: the kind the
    /// scripts use (0 title, 1 head, 2 body, 3 face, 4 puchi chara, 5 whole costume, 6 song), its id, its name's
    /// word list key and a title's plate (<c>datatable/shougou</c>). Releases before AI battle have none.
    /// </summary>
    public IReadOnlyList<(int Wins, int Type, int UniqueId, string NameKey, int Plate)> ReadAiRewards()
    {
        if (!File.Exists(Path.Combine(_root, "datatable", "reward.bin")))
            return [];
        static int number(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : -1;
        var rows = table("reward").Where(static entry => number(entry, "releaseType") == 42 && number(entry, "value") > 0).ToArray();
        if (rows.Length == 0)
            return [];
        var plates = ReadTitlePlates();
        var songs = musicinfo().DistinctBy(static entry => number(entry, "uniqueId"))
            .ToDictionary(static entry => number(entry, "uniqueId"), static entry => text(entry, "id"));
        return [.. rows.Select(entry =>
            {
                var (type, id) = (number(entry, "rewardType"), number(entry, "rewardUniqueId"));
                var key = type == 6 && songs.GetValueOrDefault(id) is { } song ? $"song_{song}" : RewardNameKey(type, id);
                return (Wins: number(entry, "value"), Type: type, UniqueId: id, NameKey: key, Plate: type == 0 ? plates.GetValueOrDefault(id) : 0);
            })
            .Where(static reward => reward.NameKey.Length > 0).OrderBy(static reward => reward.Wins)];
    }

    /// <summary>The word list key of a reward's name (<see cref="ReadAiRewards"/>'s kinds, songs aside); empty: no such kind.</summary>
    public static string RewardNameKey(int type, int id) => type switch
    {
        0 => $"syougou_{id}",
        1 => $"costume_head_{id}",
        2 => $"costume_body_{id}",
        3 => $"costume_face_{id}",
        4 => $"costume_puchi_{id}",
        5 => $"costume_kigurumi_{id}",
        _ => "",
    };

    /// <summary>Each title's plate, by its id (<c>datatable/shougou</c>).</summary>
    public IReadOnlyDictionary<int, int> ReadTitlePlates()
    {
        static int number(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : 0;
        return File.Exists(Path.Combine(_root, "datatable", "shougou.bin"))
            ? table("shougou").DistinctBy(static entry => number(entry, "uniqueId"))
                .ToDictionary(static entry => number(entry, "uniqueId"), static entry => Math.Max(number(entry, "rarity"), 0))
            : new Dictionary<int, int>();
    }

    /// <summary>
    /// Reads <c>datatable/enso_post</c> (Nijiiro's Enso screen layout table) for the requested target
    /// (<c>0</c> = 1P solo, <c>1</c> = 2P duet), mapping each part ID to its authored (x, y) offset and Lumen path.
    /// </summary>
    public Dictionary<int, NijiiroEnsoPartLayout> ReadEnsoPositions(int target = 0, int playerNo = 0)
    {
        var result = new Dictionary<int, NijiiroEnsoPartLayout>();
        foreach (var entry in _ensoPost ??= table("enso_post"))
        {
            if (!entry.TryGetProperty("target", out var t) || !t.TryGetInt32(out var tv) || tv != target)
                continue;
            // A duet repeats part IDs for each drum. Older rows without a player belong to the first.
            if ((entry.TryGetProperty("playerNo", out var player) ? player.GetInt32() : 0) != playerNo)
                continue;
            if (!entry.TryGetProperty("part", out var p) || !p.TryGetInt32(out var part))
                continue;
            var x = entry.TryGetProperty("x", out var xv) && xv.TryGetSingle(out var xf) ? xf : 0f;
            var y = entry.TryGetProperty("y", out var yv) && yv.TryGetSingle(out var yf) ? yf : 0f;
            var lumenPath = text(entry, "lumenPath") ?? "";
            result.TryAdd(part, new NijiiroEnsoPartLayout(part, lumenPath, x, y));
        }
        return result;
    }

    /// <summary>
    /// A song's own enso parts (datatable music_attribute): song id -> its sets (the plain fields, then the "1" ones),
    /// each field name (donBg1p, dancer, fever, ...) -> lumen path. Songs without their own parts are left out.
    /// </summary>
    public Dictionary<string, IReadOnlyDictionary<string, string>[]> ReadSongEnsoParts(IEnumerable<string> fields)
    {
        var names = fields.ToArray();
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>[]>(StringComparer.Ordinal);
        foreach (var entry in table("music_attribute"))
        {
            if (text(entry, "id") is not { } id)
                continue;
            var sets = PartSets
                .Select(suffix => (IReadOnlyDictionary<string, string>)names
                    .Select(name => (name, path: text(entry, name + suffix)))
                    .Where(static pair => !string.IsNullOrEmpty(pair.path))
                    .ToDictionary(static pair => pair.name, static pair => pair.path!))
                .Where(static set => set.Count > 0)
                .ToArray();
            if (sets.Length > 0)
                result[id] = sets;
        }
        return result;
    }

    /// <summary>datatable enso_rand_part: pool -> the lumen paths a song without its own parts picks from.</summary>
    public Dictionary<int, string[]> ReadRandomEnsoParts() =>
        table("enso_rand_part")
            .Where(static entry => entry.TryGetProperty("part", out var part) && part.TryGetInt32(out _))
            .GroupBy(static entry => entry.GetProperty("part").GetInt32())
            .ToDictionary(static group => group.Key, group => group.Select(entry => text(entry, "lumen") ?? "").Where(static path => path.Length > 0).ToArray());

    public ValueTask<Stream> OpenReadAsync(CatalogAssetKey asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        cancellationToken.ThrowIfCancellationRequested();
        var path = asset.Provider == Id && asset.StableId.Split(':') is ["audio", var id] && SongId().IsMatch(id)
            ? audioPath(id) : resolveChart(asset).Path;
        return ValueTask.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan));
    }

    public async ValueTask<PlayableChart> LoadChartAsync(ChartKey chart, CatalogAssetKey asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var (path, id, letter) = resolveChart(asset);
        if (new FileInfo(path).Length > MaximumFileBytes)
            throw new InvalidDataException("The selected fumen exceeds the chart-size limit.");
        var bytes = unpack(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), table: false);
        var course = Courses.IndexOf(letter, StringComparison.Ordinal);
        var (solo, duet) = _noteScores.GetValueOrDefault(id);
        var score = (asset.StableId.Split(':').Length > 3 ? duet : solo)?[course] ?? 0;
        return FumenChartReader.Read(bytes, chart, MaximumMeasures, MaximumNotes) with
        {
            Level = _stars.TryGetValue(id, out var levels) && levels[course] > 0 ? levels[course] : null,
            NijiiroNoteScore = score > 0 ? score : null,
        };
    }

    private (string Path, string Id, char Course) resolveChart(CatalogAssetKey asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Provider != Id || asset.StableId.Split(':') is not ["chart", var id, [var letter], .. var player]
            || !SongId().IsMatch(id) || !Courses.Contains(letter, StringComparison.Ordinal)
            || player is not ([] or ["1" or "2"]))
            throw new ArgumentException("The asset is not a Nijiiro chart of this provider.", nameof(asset));
        var path = chartPath(id, letter, player is [var side] ? "_" + side : "");
        return (File.Exists(path) ? path : chartPath(id, letter, ""), id, letter);
    }

    // The hardest chart's tempo and length, for the bpm/length search and BPM grouping.
    private SongTempo? readTempo(string path, ChartKey key)
    {
        try
        {
            return new FileInfo(path).Length > MaximumFileBytes ? null
                : SongTempo.Of(FumenChartReader.Read(unpack(File.ReadAllBytes(path), table: false), key, MaximumMeasures, MaximumNotes));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException
            or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private string chartPath(string id, char course, string player) =>
        Path.Combine(_root, "fumen", id, $"{id}_{course}{player}.bin");

    private string audioPath(string id) => Path.Combine(_root, "sound", $"song_{id}" + (ConvertedAudio ? ".ogg" : ".nus3bank"));

    // datatable/<name>.json, or the packed .bin; its "items" array.
    // The songs' own gameplay themes: music_attribute's ensoPartsID1 names a music_ensoparts entry, whose
    // parts sit under lumen/<NNN_theme>/ (001_miku, 011_imas_cg, ...). As presets, the theme then its
    // series (imas_cg, imas), Green's archive names where they differ; empty without the tables.
    private Dictionary<string, ImmutableArray<string>> ensoThemes(List<CatalogDiagnostic> diagnostics)
    {
        var themes = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        try
        {
            var parts = new Dictionary<int, string>();
            foreach (var entry in table("music_ensoparts"))
                if (entry.TryGetProperty("uniqueId", out var number) && number.TryGetInt32(out var partsId)
                    && text(entry, "dancer")?.Split('/') is [_, var folder, ..] && folder.IndexOf('_') is var cut and > 0)
                    parts[partsId] = folder[(cut + 1)..];
            foreach (var entry in table("music_attribute"))
                if (text(entry, "id") is { } id && entry.TryGetProperty("ensoPartsID1", out var number)
                    && number.TryGetInt32(out var partsId) && parts.TryGetValue(partsId, out var theme))
                    themes[id] = [GreenThemes.GetValueOrDefault(theme, theme), theme.Split('_')[0]];
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException
            or KeyNotFoundException or UnauthorizedAccessException)
        {
            diagnostics.Add(warning("NIJIIRO_THEMES_UNREADABLE", $"The songs' gameplay themes could not be read: {exception.Message}"));
        }
        return themes;
    }

    // Nijiiro theme folders Green names otherwise (the rest match ignoring case and punctuation).
    private static readonly Dictionary<string, string> GreenThemes = new(StringComparer.Ordinal)
    {
        ["yokai_mb"] = "yokai_matsuri",
        ["yokai_ht"] = "yokai_hatsukoi",
        ["yokai_yt"] = "yokai_yougota",
    };

    /// <summary>
    /// datatable/don_cos: the costume parts a guest's outfits are made of (head, body, face) and which of the four styles
    /// (cool, cute, joke, any) each belongs to.
    /// </summary>
    public IReadOnlyList<(string Part, int Id, bool[] Styles)> ReadGuestCostumes() =>
        !File.Exists(Path.Combine(_root, "datatable", "don_cos.bin")) ? []
        : [.. table("don_cos").Where(static entry => text(entry, "cosType") is not null && entry.TryGetProperty("dataId", out var id) && id.TryGetInt32(out _))
            .Select(static entry => (text(entry, "cosType")!, entry.GetProperty("dataId").GetInt32(), (bool[])[.. s_costumeStyles
                .Select(style => entry.TryGetProperty(style, out var value) && value.ValueKind == JsonValueKind.True)]))];

    private static readonly string[] s_costumeStyles = ["cool", "cute", "joke", "choice"];

    // The usable check, the newest-song ordering and then the scan all want it: read once.
    private List<JsonElement>? _musicinfo;
    /// <summary>datatable/don3d_anim: the motion names the scripts use (select_out_p1) -> animation files (don_select1P_out).</summary>
    public Dictionary<string, string> ReadDonMotions() => table("don3d_anim")
        .Select(entry => (Key: text(entry, "key"), Name: text(entry, "name")))
        .Where(static entry => entry.Key is not null && entry.Name is not null)
        .DistinctBy(static entry => entry.Key)
        .ToDictionary(static entry => entry.Key!, static entry => entry.Name!);

    private List<JsonElement>? _ensoPost;
    private List<JsonElement> musicinfo() => _musicinfo ??= table("musicinfo");

    private List<JsonElement> table(string name)
    {
        var path = Path.Combine(_root, "datatable", name + ".json");
        if (!File.Exists(path))
            path = Path.ChangeExtension(path, ".bin");
        using var document = JsonDocument.Parse(unpack(File.ReadAllBytes(path), table: true));
        return [.. document.RootElement.GetProperty("items").EnumerateArray().Select(static item => item.Clone())];
    }

    private byte[] unpack(byte[] data, bool table)
    {
        if (isGzip(data))
            return inflate(data);
        if (plausible(data, table))
            return data;
        if (data.Length < 32 || data.Length % 16 != 0)
            throw new InvalidDataException("The Nijiiro file is neither plain, gzip nor AES-encrypted.");
        foreach (var keys in allKeys())
        {
            if ((table ? keys.Datatable : keys.Fumen) is not { } key)
                continue;
            using var aes = Aes.Create();
            aes.Key = key;
            try
            {
                var plain = aes.DecryptCbc(data.AsSpan(16), data.AsSpan(0, 16), PaddingMode.PKCS7);
                if (isGzip(plain))
                    return inflate(plain);
                if (plausible(plain, table))
                    return plain;
            }
            catch (CryptographicException)
            {
                // the wrong key: the padding does not check out
            }
        }
        KeysMissing = true;
        throw new InvalidDataException(table
            ? "Nijiiro's data tables are encrypted: put their key in config.cfg's nijiiro_datatable_key (64 hex digits)."
            : "Nijiiro's charts are encrypted: put their key in config.cfg's nijiiro_fumen_key (64 hex digits).");
    }

    private IEnumerable<NijiiroKeys> allKeys() => AlternateKeys.Prepend(_keys);

    private static bool isGzip(byte[] data) => data.Length > 2 && data[0] == 0x1f && data[1] == 0x8b;

    private static byte[] inflate(byte[] data)
    {
        using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer)) > 0)
        {
            output.Write(buffer, 0, read);
            if (output.Length > MaximumFileBytes)
                throw new InvalidDataException("A decompressed Nijiiro file exceeds 16 MiB.");
        }
        return output.ToArray();
    }

    // A table is JSON (an object); a fumen has its 12345678 marker at 508 or a sane measure count at 512.
    private static bool plausible(byte[] data, bool table)
    {
        if (table)
        {
            var text = data.AsSpan(data.AsSpan().StartsWith("\xef\xbb\xbf"u8) ? 3 : 0);
            var first = text.IndexOfAnyExcept(" \r\n\t"u8);
            return first >= 0 && text[first] == (byte)'{';
        }
        if (data.Length < 520)
            return false;
        var span = data.AsSpan();
        if (BinaryPrimitives.ReadUInt32LittleEndian(span[508..]) == 12345678 || BinaryPrimitives.ReadUInt32BigEndian(span[508..]) == 12345678)
            return true;
        return BinaryPrimitives.ReadUInt32LittleEndian(span[512..]) is > 0 and <= MaximumMeasures
            || BinaryPrimitives.ReadUInt32BigEndian(span[512..]) is > 0 and <= MaximumMeasures;
    }

    private static TimeSpan? convertedPreview(string audio)
    {
        try
        {
            var cue = audio + ".preview";
            return File.Exists(cue) && int.TryParse(File.ReadAllText(cue), System.Globalization.CultureInfo.InvariantCulture, out var milliseconds)
                && milliseconds is >= 0 and < 3_600_000 ? TimeSpan.FromMilliseconds(milliseconds) : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>Where a song's bank has its preview start; null: it says nowhere (the song's beginning), or can't be read.</summary>
    public static TimeSpan? BankPreviewStart(string bank)
    {
        try
        {
            var start = new byte[0x1000]; // a song's bank has its sound from 0x6A8..0x7A8 on
            using var stream = File.OpenRead(bank);
            return PreviewCue(start.AsSpan(0, stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)));
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The preview start in a bank's first bytes: in its TONE chunk, the number before the sound's own description (-1,
    /// sample rate, channels, length), whose place differs from bank to bank.</summary>
    internal static TimeSpan? PreviewCue(ReadOnlySpan<byte> bank)
    {
        if (bank.Length < 0x18 || !bank.StartsWith("NUS3"u8))
            return null;
        var at = 0x14L + number(bank, 0x10);
        for (var entry = 0x18; entry + 8 <= bank.Length && entry < 0x18 + 8L * number(bank, 0x14); entry += 8)
        {
            var end = at + 8 + number(bank, entry + 4);
            if (bank[entry..].StartsWith("TONE"u8))
            {
                for (var place = at + 12; place + 16 <= Math.Min(end, bank.Length); place += 4)
                    if (number(bank, (int)place) == uint.MaxValue && number(bank, (int)place + 4) is >= 8_000 and <= 192_000
                        && (number(bank, (int)place + 8) is 1 or 2) && number(bank, (int)place + 12) > 0)
                        return number(bank, (int)place - 4) is > 0 and < 3_600_000 and var cue ? TimeSpan.FromMilliseconds(cue) : null;
                return null;
            }
            at = end;
        }
        return null;

        static uint number(ReadOnlySpan<byte> bank, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bank[at..]);
    }

    private static string? text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private CatalogDiagnostic warning(string code, string message) =>
        new(CatalogDiagnosticSeverity.Warning, code, message, Id);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex SongId();
    [JsonSerializable(typeof(TimeSpan?))]
    [JsonSerializable(typeof(SongTempo))]
    private sealed partial class NijiiroCacheJsonContext : JsonSerializerContext;
}

/// <summary>
/// An Enso screen part's authored position from Nijiiro's <c>datatable/enso_post</c>.
/// </summary>
public sealed record NijiiroEnsoPartLayout(int Part, string LumenPath, float X, float Y);

/// <summary>
/// A playable song entry read from Nijiiro's <c>datatable/musicinfo</c>.
/// </summary>
public sealed record NijiiroMusicEntry(
    int UniqueId,
    string Id,
    int GenreNo,
    int[] Stars,
    bool[] Branches,
    bool IsPapaMama,
    string SongBankName)
{
    /// <summary>The AI battle sections (3 or 5) of each course, easy to ura.</summary>
    public IReadOnlyList<int> AiSections { get; init; } = [5, 5, 5, 5, 5];
}

/// <summary>
/// The AES keys Nijiiro's encrypted files open with: one for the data tables, one for the charts (fumen). The player
/// puts them in config.cfg (nijiiro_datatable_key, nijiiro_fumen_key); the engine carries none.
/// </summary>
public sealed record NijiiroKeys(byte[]? Datatable, byte[]? Fumen)
{
    public static NijiiroKeys None { get; } = new(null, null);

    /// <summary>From config.cfg's hex texts; an empty or malformed one is no key.</summary>
    public static NijiiroKeys Parse(string? datatable, string? fumen) => new(hex(datatable), hex(fumen));

    private static byte[]? hex(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length != 64)
            return null;
        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
