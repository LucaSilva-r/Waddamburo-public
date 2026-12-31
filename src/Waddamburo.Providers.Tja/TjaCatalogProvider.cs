using System.Text.Json.Serialization;
using System.Globalization;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Tja;

/// <summary>Discovers read-only custom TJA songs below one configured library root.</summary>
public sealed partial class TjaCatalogProvider : ISongCatalogProvider, ICatalogAssetResolver, IPlayableChartProvider, IChartModFileProvider, IChartUploadPolicyProvider
{
    private readonly string _root;
    public CatalogMetadataCache? MetadataCache { get; init; }
    private sealed record CachedTja(TjaMetadata Metadata, string Hash);
    private readonly TjaProviderOptions _options;

    public TjaCatalogProvider(
        string root,
        CatalogProviderId? id = null,
        TjaProviderOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Id = id ?? new CatalogProviderId("custom-tja");
        _options = options ?? new TjaProviderOptions();
        _options.Validate();
    }

    public CatalogProviderId Id { get; }

    public SongSourceKind Source => SongSourceKind.Tja;

    /// <summary>The library folder this provider reads below.</summary>
    public string Root => _root;

    public async ValueTask<SongCatalogContribution> ScanAsync(
        IProgress<CatalogScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        // v2: LEVEL 9.6 / 9+ read as whole stars (v1 cached them as none).
        using var cached = MetadataCache?.Open(_root, "tja-v2", cancellationToken: cancellationToken);
        return await inspectPaths(enumerateCharts(cancellationToken, cached?.Paths), progress, cancellationToken, cached).ConfigureAwait(false);
    }

    /// <summary>Inspects one selected file without scanning its surrounding library.</summary>
    public ValueTask<SongCatalogContribution> InspectFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var contained = resolveContainedPath(normalizeRelative(Path.GetRelativePath(_root, Path.GetFullPath(path))));
        rejectReparsePoints(contained);
        if (!string.Equals(Path.GetExtension(contained), ".tja", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select a TJA file.");
        return inspectPaths([contained], null, cancellationToken);
    }

    private async ValueTask<SongCatalogContribution> inspectPaths(string[] paths, IProgress<CatalogScanProgress>? progress, CancellationToken cancellationToken, CatalogMetadataScope? cached = null)
    {
        if (!Directory.Exists(_root))
            throw new DirectoryNotFoundException("The configured custom TJA library does not exist.");

        progress?.Report(new CatalogScanProgress(Id, "discover", 0, null));
        var embedded = new List<SongDescriptor>();
        var inspected = new List<InspectedTjaFile>(paths.Length);
        var diagnostics = new List<CatalogDiagnostic>();

        for (var index = 0; index < paths.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = paths[index];
            var relativePath = normalizeRelative(Path.GetRelativePath(_root, path));
            progress?.Report(new CatalogScanProgress(Id, "parse", index, paths.Length));
            try
            {
                var size = cached?.Size(path) ?? new FileInfo(path).Length;
                if (size > _options.MaximumChartBytes)
                {
                    diagnostics.Add(warning(
                        "TJA_FILE_TOO_LARGE",
                        $"'{relativePath}' exceeds the configured chart-size limit."));
                    continue;
                }

                CachedTja parsed;
                if (cached is not null)
                    parsed = cached.Read(path, "tja", () =>
                    {
                        var bytes = File.ReadAllBytes(path);
                        return new CachedTja(TjaMetadataReader.Read(bytes), Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
                    }, CacheJsonContext.Default.CachedTja);
                else
                {
                    var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    parsed = new CachedTja(TjaMetadataReader.Read(bytes), Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
                }
                var metadata = parsed.Metadata with { Headers = new Dictionary<string, string>(parsed.Metadata.Headers, StringComparer.OrdinalIgnoreCase) };
                validateBpm(metadata);
                if (metadata.Get("COURSE")?.ToUpperInvariant() is "DAN" or "6")
                {
                    var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    var dan = TjaDan.Read(bytes, metadata);
                    embedded.AddRange(danSongs(dan, path, relativePath, parsed.Hash, diagnostics, cached).ToArray());
                    if (!metadata.Charts.Any(static chart => chart.Course is not null))
                        continue;
                }
                if (!metadata.Charts.Any(static chart => chart.Course is not null))
                {
                    foreach (var chart in metadata.Charts.Where(static chart => chart.Course is null))
                    {
                        diagnostics.Add(warning(
                            "TJA_COURSE_UNSUPPORTED",
                            $"'{relativePath}' contains unsupported course '{chart.DifficultyName}'."));
                    }
                    diagnostics.Add(warning(
                        "TJA_NO_SUPPORTED_CHARTS",
                        $"'{relativePath}' contains no supported Taiko course."));
                    continue;
                }

                inspected.Add(new InspectedTjaFile(
                    relativePath,
                    parsed.Hash,
                    metadata,
                    resolveAudio(metadata.Get("WAVE"), path, relativePath, diagnostics, cached),
                    categoryFor(relativePath, metadata.Get("GENRE"))));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or DecoderFallbackException
                or ArgumentException
                or InvalidDataException)
            {
                diagnostics.Add(warning(
                    "TJA_FILE_INVALID",
                    $"'{relativePath}' could not be inspected: {exception.Message}"));
            }
        }

        var songs = new List<SongDescriptor>(inspected.Count);
        var categories = new Dictionary<string, List<SongKey>>(StringComparer.Ordinal);
        foreach (var group in inspected
            .GroupBy(static file => file.Audio.GroupKey, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            var files = group.OrderBy(static file => file.RelativePath, StringComparer.Ordinal).ToArray();
            var representative = files[0];
            var songKey = new SongKey(Source, stableSongId(group.Key));
            var charts = files
                .SelectMany(file => createCharts(file, songKey, diagnostics))
                .GroupBy(static chart => chart.Key)
                .Select(chartGroup =>
                {
                    if (chartGroup.Skip(1).Any())
                    {
                        diagnostics.Add(warning(
                            "TJA_DUPLICATE_CHART",
                            $"Song '{representative.RelativePath}' contains a duplicate chart identity."));
                    }
                    return chartGroup.First();
                })
                .ToArray();

            var japaneseTitle = firstMetadata(files, "TITLEJA");
            var baseTitle = firstMetadata(files, "TITLE");
            // TITLE is the English title when TITLEJA holds the Japanese one (ESE); likewise SUBTITLE.
            var englishTitle = firstMetadata(files, "TITLEEN") ?? (japaneseTitle is not null ? baseTitle : null);
            var japaneseSubtitle = firstMetadata(files, "SUBTITLEJA");
            var primaryTitle = japaneseTitle ?? baseTitle ?? englishTitle
                ?? Path.GetFileNameWithoutExtension(representative.RelativePath);
            var tempo = this.tempo(charts.Where(static chart => chart.Course is not null).MaxBy(static chart => chart.Course), cached);
            var song = new SongDescriptor(
                songKey,
                new SongTitle(primaryTitle, japaneseTitle, englishTitle),
                firstMetadata(files, "ARTIST"),
                charts,
                representative.Audio.Asset,
                parsePreview(firstMetadata(files, "DEMOSTART"), representative.RelativePath, diagnostics),
                normalizeSubtitle(japaneseSubtitle ?? firstMetadata(files, "SUBTITLE")))
            {
                BackgroundAsset = resolveBackground(files, cached),
                EnglishSubtitle = normalizeSubtitle(firstMetadata(files, "SUBTITLEEN") ?? (japaneseSubtitle is null ? null : firstMetadata(files, "SUBTITLE"))),
                ScenePresets = [.. (firstMetadata(files, "SCENEPRESET") ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
                Bpm = tempo?.Bpm,
                Length = tempo?.Length,
            };
            songs.Add(song);

            if (!categories.TryGetValue(representative.Category, out var members))
                categories.Add(representative.Category, members = []);
            members.Add(songKey);
        }

        var orderedSongs = songs.Concat(embedded)
            .OrderBy(static song => song.Title.Primary, StringComparer.Ordinal)
            .ThenBy(static song => song.Key.StableId, StringComparer.Ordinal)
            .ToArray();
        var songOrder = orderedSongs
            .Select((song, index) => (song.Key, index))
            .ToDictionary(static item => item.Key, static item => item.index);
        var orderedCategories = categories
            .OrderBy(static category => category.Key, StringComparer.Ordinal)
            .Select((category, index) => withBox(new SongCategoryDescriptor(
                new CategoryKey(Source, stableCategoryId(category.Key)),
                category.Key,
                index,
                category.Value.OrderBy(key => songOrder[key])), cached))
            .ToArray();

        progress?.Report(new CatalogScanProgress(Id, "complete", paths.Length, paths.Length));
        return new SongCatalogContribution(Id, Source, orderedSongs, orderedCategories, diagnostics);
    }

    public ValueTask<Stream> OpenReadAsync(
        CatalogAssetKey asset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Provider != Id)
            throw new ArgumentException("The asset belongs to a different catalog provider.", nameof(asset));
        cancellationToken.ThrowIfCancellationRequested();
        var relativePath = TjaChartAssetKeyCodec.IsChart(asset)
            ? TjaChartAssetKeyCodec.Decode(asset).RelativePath
            : TjaAssetKeyCodec.Decode(asset);
        var path = resolveContainedPath(relativePath);
        rejectReparsePoints(path);
        Stream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return ValueTask.FromResult(stream);
    }

    /// <summary>The song's charts by their files' content (<see cref="MergedCatalogProvider.Content"/>): the same wherever the files lie.</summary>
    public static string Content(SongDescriptor song) =>
        song.Charts.IsEmpty ? song.Key.StableId : string.Join('|', song.Charts.Select(static chart => chart.Key.StableId).Order(StringComparer.Ordinal));

    /// <summary>A TJA chart's file, relative to its library's folder (null: not a TJA chart).</summary>
    public static string? RelativeChartPath(CatalogAssetKey asset) =>
        asset is not null && TjaChartAssetKeyCodec.IsChart(asset) ? TjaChartAssetKeyCodec.Decode(asset).RelativePath : null;

    /// <summary>A single-player TJA held in memory (the benchmark's own chart): <paramref name="course"/>'s first chart.</summary>
    public static PlayableChart ReadChart(ReadOnlySpan<byte> bytes, ChartKey key, TaikoCourse course) =>
        TjaPlayableChartReader.Read(bytes, key, new TjaChartLocator("", "", course, "", 1), int.MaxValue, int.MaxValue);

    /// <summary>
    /// A TJA file held in memory: its titles as the catalog shows them, and its single-player charts (the first of each
    /// course) in the order written. Dan, tower and two-player charts are left out.
    /// </summary>
    public static TjaFile ReadFile(byte[] bytes)
    {
        var metadata = TjaMetadataReader.Read(bytes);
        var japanese = metadata.Get("TITLEJA");
        var title = metadata.Get("TITLE");
        var english = metadata.Get("TITLEEN") ?? (japanese is not null ? title : null);
        var japaneseSubtitle = metadata.Get("SUBTITLEJA");
        var key = new ChartKey(new SongKey(SongSourceKind.Tja, "file"), "file");
        return new TjaFile(new SongTitle(japanese ?? title ?? english ?? throw new InvalidDataException("The TJA has no title."), japanese, english),
            normalizeSubtitle(japaneseSubtitle ?? metadata.Get("SUBTITLE")),
            normalizeSubtitle(metadata.Get("SUBTITLEEN") ?? (japaneseSubtitle is null ? null : metadata.Get("SUBTITLE"))),
            [.. metadata.Charts.Where(static chart => chart is { Course: not null, Player: "", Occurrence: 1 })
                .Select(chart => (chart.Course!.Value, (Func<PlayableChart>)(() => ReadChart(bytes, key, chart.Course.Value))))]);
    }

    public string? ModchartPath(CatalogAssetKey chartAsset)
    {
        ArgumentNullException.ThrowIfNull(chartAsset);
        if (chartAsset.Provider != Id) throw new ArgumentException("This provider does not own the chart asset.", nameof(chartAsset));
        var locator = TjaChartAssetKeyCodec.Decode(chartAsset);
        var chartPath = resolveContainedPath(locator.RelativePath);
        rejectReparsePoints(chartPath);
        var path = Path.ChangeExtension(chartPath, ChartModFile.Extension);
        if (File.Exists(path)) rejectReparsePoints(path);
        return path;
    }

    public string? ChartPath(CatalogAssetKey chartAsset)
    {
        if (chartAsset.Provider != Id) throw new ArgumentException("This provider does not own the chart.", nameof(chartAsset));
        var path = resolveContainedPath(TjaChartAssetKeyCodec.Decode(chartAsset).RelativePath);
        rejectReparsePoints(path);
        return path;
    }

    public bool UploadBlocked(CatalogAssetKey chartAsset) => TjaChartAssetKeyCodec.Decode(chartAsset).DanIndex != 0
        || ChartUploadPolicy.HasMarker(ChartPath(chartAsset)!, _root);

    public async ValueTask<PlayableChart> LoadChartAsync(
        ChartKey chart,
        CatalogAssetKey asset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(asset);
        if (chart.Song.Source != Source)
            throw new ArgumentException("The chart does not belong to the custom TJA source.", nameof(chart));
        if (asset.Provider != Id)
            throw new ArgumentException("The chart asset belongs to a different catalog provider.", nameof(asset));
        var locator = TjaChartAssetKeyCodec.Decode(asset);
        var path = resolveContainedPath(locator.RelativePath);
        rejectReparsePoints(path);
        var file = new FileInfo(path);
        if (!file.Exists)
            throw new FileNotFoundException("The selected TJA chart no longer exists.");
        if (file.Length > _options.MaximumChartBytes)
            throw new InvalidDataException("The selected TJA chart exceeds the configured chart-size limit.");
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var currentHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(currentHash, locator.SourceHash, StringComparison.Ordinal))
            throw new InvalidDataException("The selected TJA chart changed after the catalog snapshot was published; rescan the library.");
        if (locator.DanIndex > 0)
        {
            var dan = TjaDan.Read(bytes, TjaMetadataReader.Read(bytes));
            if (locator.DanIndex > dan.Songs.Count)
                throw new InvalidDataException("Unknown Dan chart.");
            return TjaPlayableChartReader.Read(dan.Songs[locator.DanIndex - 1].Bytes, chart, locator,
                _options.MaximumMeasures, _options.MaximumNotes);
        }
        var modchart = await modchartAsync(path, locator.Course, cancellationToken).ConfigureAwait(false);
        var playable = TjaPlayableChartReader.Read(
            bytes,
            chart,
            locator,
            _options.MaximumMeasures,
            _options.MaximumNotes);
        if (video(TjaMetadataReader.Read(bytes), locator.RelativePath) is { } movie)
            playable = playable with { Video = movie };
        if (playable.Lyrics.IsEmpty && (otherCourseLyrics(bytes, chart, locator.Course)
            ?? await lyricsAsync(bytes, path, playable.AuthoredOffset, cancellationToken).ConfigureAwait(false)) is { IsEmpty: false } lyrics)
            playable = playable with { Lyrics = lyrics };
        return modchart is null ? playable : ChartModFile.Apply(playable, modchart);
    }

    // BGMOVIE (TJAPlayer3, OpenTaiko): a video beside the chart, starting MOVIEOFFSET seconds after the audio.
    private ChartVideo? video(TjaMetadata metadata, string chartPath)
    {
        if (metadata.Get("BGMOVIE") is not { } name)
            return null;
        try
        {
            var path = resolveContainedPath(Path.Combine(Path.GetDirectoryName(chartPath) ?? "", name.Trim()));
            // Charts made on Windows name their files in any case.
            if (!File.Exists(path) && Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
                path = Directory.EnumerateFiles(folder).FirstOrDefault(file =>
                    string.Equals(Path.GetFileName(file), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) ?? path;
            if (!File.Exists(path))
                return null;
            var offset = double.TryParse(metadata.Get("MOVIEOFFSET"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) ? seconds : 0;
            // Waddamburo's own: BGMOVIEBLEND:add (hologram videos) and BGMOVIEKEY:RRGGBB[,tolerance] (a green screen).
            var key = metadata.Get("BGMOVIEKEY")?.Split(',', StringSplitOptions.TrimEntries);
            // BGMOVIEBLEND:luma[,curve]: brightness is opacity (8 by default).
            var blend = metadata.Get("BGMOVIEBLEND")?.Split(',', StringSplitOptions.TrimEntries) ?? [];
            return new ChartVideo(path, TimeSpan.FromSeconds(offset))
            {
                Additive = blend is [var add, ..] && string.Equals(add, "add", StringComparison.OrdinalIgnoreCase),
                LumaCurve = blend is [var luma, ..] && string.Equals(luma, "luma", StringComparison.OrdinalIgnoreCase)
                    ? blend is [_, var curve, ..] && float.TryParse(curve, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var steep) && steep >= 1 ? Math.Min(steep, 64) : 8
                    : null,
                KeyColor = key is [var colour, ..] && int.TryParse(colour.TrimStart('#'), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var rgb) ? rgb & 0xFFFFFF : null,
                KeyTolerance = key is [_, var tolerance, ..] && int.TryParse(tolerance, out var distance) ? Math.Clamp(distance, 0, 441) : 60,
                // BGMOVIERECT:x,y,width,height in the 1280x720 stage's pixels.
                Area = metadata.Get("BGMOVIERECT")?.Split(',', StringSplitOptions.TrimEntries)
                    .Select(value => float.TryParse(value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : float.NaN).ToArray()
                    is [var x, var y, var width, var height] && float.IsFinite(x + y) && width > 0 && height > 0
                    ? (x, y, width, height) : null,
            };
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The song's lyrics are often written in one course only (ANTI-HERO: Ura): another course's #LYRIC lines, the same
    // in chart time (every course starts at the file's OFFSET).
    private static System.Collections.Immutable.ImmutableArray<ChartLyric>? otherCourseLyrics(byte[] bytes, ChartKey key, TaikoCourse course)
    {
        if (bytes.AsSpan().IndexOf("#LYRIC"u8) < 0)
            return null;
        foreach (var other in Enum.GetValues<TaikoCourse>().Where(other => other != course))
        {
            try
            {
                if (ReadChart(bytes, key, other).Lyrics is { IsEmpty: false } lyrics)
                    return lyrics;
            }
            catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or ArgumentException
                or OverflowException or KeyNotFoundException)
            {
                // that course isn't in the file, or doesn't read: the next one
            }
        }
        return null;
    }

    // The LYRICS: (or LYRICFILE:) header's .lrc file beside the chart, in chart time (its times are the audio's). A
    // missing or broken one: no lyrics.
    private async Task<System.Collections.Immutable.ImmutableArray<ChartLyric>?> lyricsAsync(byte[] chartBytes, string chartPath,
        TimeSpan offset, CancellationToken cancellationToken)
    {
        var header = TjaMetadataReader.Decode(chartBytes).Split('\n')
            .Select(static line => line.Trim())
            .FirstOrDefault(static line => line.StartsWith("LYRICS:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("LYRICFILE:", StringComparison.OrdinalIgnoreCase));
        // ponytail: the first .lrc named; several files (a comma list) or .vtt when someone has one.
        var name = header?[(header.IndexOf(':') + 1)..].Split(',')[0].Trim();
        if (string.IsNullOrEmpty(name) || !name.EndsWith(".lrc", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var path = resolveContainedPath(Path.GetRelativePath(_root, Path.Combine(Path.GetDirectoryName(chartPath)!, name)));
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1 << 20)
                return null;
            rejectReparsePoints(path);
            return LrcLyrics.Read(TjaMetadataReader.Decode(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)), offset);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Lyrics {name} not used: {exception.Message}");
            return null;
        }
    }

    // The chart's own Song.wddmod beside Song.tja (ChartModFile), read fresh each load so edits show on the next play.
    // A broken one is reported and the chart plays without it. ponytail: printed, no diagnostics list for the UI yet.
    private async Task<IReadOnlyDictionary<string, ImmutableArray<ChartModKeyframe>>?> modchartAsync(string chartPath, TaikoCourse course, CancellationToken cancellationToken)
    {
        var path = Path.ChangeExtension(chartPath, ChartModFile.Extension);
        var file = new FileInfo(path);
        if (!file.Exists)
            return null;
        try
        {
            rejectReparsePoints(path);
            if (file.Length > ChartModFile.MaxBytes)
                throw new InvalidDataException("The modchart file is too large.");
            return ChartModFile.ReadTracks(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), course);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Modchart {path} not used: {exception.Message}");
            return null;
        }
    }

    private string[] enumerateCharts(CancellationToken cancellationToken, IEnumerable<string>? inventory = null)
    {
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false,
        };
        var paths = new List<string>();
        foreach (var path in inventory ?? Directory.EnumerateFiles(_root, "*", enumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetExtension(path), ".tja", StringComparison.OrdinalIgnoreCase))
                continue;
            // Hidden folders (e.g. another program's ".cache") are not part of the library.
            if (Path.GetRelativePath(_root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(static segment => segment.StartsWith('.')))
                continue;
            paths.Add(path);
            if (paths.Count > _options.MaximumFileCount)
                throw new InvalidDataException("The custom TJA library exceeds the configured file-count limit.");
        }

        return [.. paths.OrderBy(path => normalizeRelative(Path.GetRelativePath(_root, path)), StringComparer.Ordinal)];
    }

    private List<SongChartDescriptor> createCharts(
        InspectedTjaFile file,
        SongKey song,
        List<CatalogDiagnostic> diagnostics)
    {
        var charts = new List<SongChartDescriptor>();
        foreach (var chart in file.Metadata.Charts)
        {
            if (chart.Course is not { } course)
            {
                diagnostics.Add(warning(
                    "TJA_COURSE_UNSUPPORTED",
                    $"'{file.RelativePath}' contains unsupported course '{chart.DifficultyName}'."));
                continue;
            }

            var player = string.IsNullOrWhiteSpace(chart.Player) ? "solo" : chart.Player.ToLowerInvariant();
            var stableId = $"{file.SourceHash}:{course.ToString().ToLowerInvariant()}:{player}:{chart.Occurrence.ToString(CultureInfo.InvariantCulture)}";
            charts.Add(new SongChartDescriptor(
                new ChartKey(song, stableId),
                chart.DifficultyName,
                TjaChartAssetKeyCodec.Encode(
                    Id,
                    file.RelativePath,
                    file.SourceHash,
                    course,
                    chart.Player,
                    chart.Occurrence),
                course,
                chart.Level) { HasBranches = chart.HasBranches });
        }

        return charts;
    }

    private ResolvedTjaAudio resolveAudio(
        string? wave,
        string chartPath,
        string relativeChartPath,
        List<CatalogDiagnostic> diagnostics, CatalogMetadataScope? cached)
    {
        if (string.IsNullOrWhiteSpace(wave))
        {
            diagnostics.Add(warning("TJA_AUDIO_UNSPECIFIED", $"'{relativeChartPath}' has no WAVE value."));
            return new ResolvedTjaAudio($"chart:{relativeChartPath}", null);
        }

        wave = unquote(wave);
        try
        {
            if (isPortableRooted(wave))
                throw new InvalidDataException("Absolute audio paths are not allowed.");
            var localWave = wave.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var combined = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(chartPath)!, localWave));
            var relativeAudio = normalizeRelative(Path.GetRelativePath(_root, combined));
            _ = resolveContainedPath(relativeAudio);
            if (!(cached?.Exists(combined) ?? File.Exists(combined)))
            {
                diagnostics.Add(warning(
                    "TJA_AUDIO_MISSING",
                    $"'{relativeChartPath}' refers to an audio file that does not exist."));
                return new ResolvedTjaAudio($"chart:{relativeChartPath}", null);
            }
            if (cached is null) rejectReparsePoints(combined);
            return new ResolvedTjaAudio($"audio:{relativeAudio}", TjaAssetKeyCodec.Encode(Id, relativeAudio));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            diagnostics.Add(warning(
                "TJA_AUDIO_INVALID",
                $"'{relativeChartPath}' has an invalid WAVE value: {exception.Message}"));
            return new ResolvedTjaAudio($"chart:{relativeChartPath}", null);
        }
    }

    private CatalogAssetKey? resolveBackground(IReadOnlyList<InspectedTjaFile> files, CatalogMetadataScope? cached)
    {
        foreach (var header in new[] { "BGIMAGE", "PREIMAGE" })
            foreach (var file in files)
            {
                var raw = file.Metadata.Get(header);
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                var name = unquote(raw);
                try
                {
                    if (isPortableRooted(name))
                        continue;
                    var chartPath = resolveContainedPath(file.RelativePath);
                    var local = name.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                    var combined = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(chartPath)!, local));
                    var relative = normalizeRelative(Path.GetRelativePath(_root, combined));
                    _ = resolveContainedPath(relative);
                    if (!(cached?.Exists(combined) ?? File.Exists(combined)))
                        continue;
                    if (cached is null) rejectReparsePoints(combined);
                    return TjaAssetKeyCodec.Encode(Id, relative);
                }
                catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
                {
                }
            }
        return null;
    }

    private TimeSpan? parsePreview(
        string? value,
        string relativePath,
        List<CatalogDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
            return TimeSpan.Zero;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && double.IsFinite(seconds)
            && seconds <= uint.MaxValue / 1000d)
            return TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, seconds) * 1000, MidpointRounding.ToEven));

        diagnostics.Add(warning("TJA_PREVIEW_INVALID", $"'{relativePath}' has an invalid DEMOSTART value."));
        return null;
    }

    // The hardest chart's tempo and length, for the bpm/length search and BPM grouping.
    private SongTempo? tempo(SongChartDescriptor? chart, CatalogMetadataScope? cached)
    {
        if (chart is null)
            return null;
        var locator = TjaChartAssetKeyCodec.Decode(chart.ChartAsset);
        var path = resolveContainedPath(locator.RelativePath);
        SongTempo? read()
        {
            try
            {
                return SongTempo.Of(TjaPlayableChartReader.Read(File.ReadAllBytes(path), chart.Key, locator,
                    _options.MaximumMeasures, _options.MaximumNotes));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                or OverflowException or FormatException or NotSupportedException or DecoderFallbackException)
            {
                return null;
            }
        }
        return cached is null ? read() : cached.Read(path, "tempo", read, CacheJsonContext.Default.SongTempo);
    }

    private string resolveContainedPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new ArgumentException("The asset path must be relative to its provider root.", nameof(relativePath));
        var localRelative = relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(_root, localRelative));
        var relative = Path.GetRelativePath(_root, path);
        if (relative == ".."
            || relative.StartsWith($"..{Path.DirectorySeparatorChar}", pathComparison()))
            throw new ArgumentException("The asset path escapes its provider root.", nameof(relativePath));
        return path;
    }

    private void rejectReparsePoints(string path)
    {
        var relative = Path.GetRelativePath(_root, path);
        var current = _root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Assets reached through symbolic links are not allowed.");
        }
    }

    private CatalogDiagnostic warning(string code, string message) =>
        new(CatalogDiagnosticSeverity.Warning, code, message, Id);

    private static void validateBpm(TjaMetadata metadata)
    {
        if (!double.TryParse(metadata.Get("BPM"), NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm)
            || !double.IsFinite(bpm)
            || bpm == 0)
            throw new InvalidDataException("TJA requires a non-zero BPM value."); // negative: a reversed scroll
    }

    private string stableCategoryId(string category)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes($"{Id.Value}\0{category}");
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private string stableSongId(string groupKey)
    {
        var bytes = Encoding.UTF8.GetBytes($"{Id.Value}\0{groupKey}");
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static string? firstMetadata(IEnumerable<InspectedTjaFile> files, string name) =>
        files.Select(file => file.Metadata.Get(name)).FirstOrDefault(static value => value is not null);

    // A top folder's box.def (TJAPlayer3/OpenTaiko): its title (#TITLE), genre, colours and description.
    private SongCategoryDescriptor withBox(SongCategoryDescriptor category, CatalogMetadataScope? cached)
    {
        var path = Path.Combine(_root, category.Name, "box.def");
        if (!(cached?.Exists(path) ?? File.Exists(path)))
            return category;
        string text;
        try
        {
            text = cached is null ? TjaMetadataReader.Decode(File.ReadAllBytes(path))
                : cached.Read(path, "box", () => TjaMetadataReader.Decode(File.ReadAllBytes(path)), CacheJsonContext.Default.String);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return category;
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            var colon = line.IndexOf(':');
            if (line.StartsWith('#') && colon > 1)
                values.TryAdd(line[1..colon].Trim(), line[(colon + 1)..].Trim());
        }
        static uint? colour(string? value) => value is { Length: 7 } && value[0] == '#'
            && uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) ? rgb : null;
        var title = values.GetValueOrDefault("TITLE");
        var folder = Path.GetDirectoryName(path)!;
        string? image(string key) => values.GetValueOrDefault(key) is { Length: > 0 } name
            && Path.GetFullPath(Path.Combine(folder, name.Replace('\\', '/'))) is var full && File.Exists(full) ? full : null;
        return new SongCategoryDescriptor(category.Key, string.IsNullOrWhiteSpace(title) ? category.Name : title,
            category.SortOrder, category.Songs)
        {
            Genre = values.GetValueOrDefault("GENRE") is { Length: > 0 } genre ? genre : null,
            Colour = colour(values.GetValueOrDefault("BACKCOLOR")) ?? colour(values.GetValueOrDefault("BOXCOLOR")),
            OutlineColour = colour(values.GetValueOrDefault("FORECOLOR")),
            Description = [.. Enumerable.Range(1, 3)
                .Select(index => values.GetValueOrDefault($"BOXEXPLANATION{index}"))
                .OfType<string>().Where(static line => line.Length > 0)],
            SpineImage = image("SPINEIMAGE"),
            HeaderImage = image("HEADERIMAGE"),
            BoxImage = image("BOXIMAGE"),
        };
    }

    private static string categoryFor(string relativePath, string? genre)
    {
        var separator = relativePath.IndexOf('/');
        return separator > 0 ? relativePath[..separator] : genre ?? "Uncategorized";
    }

    private static string? normalizeSubtitle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        value = value.Trim();
        return value.StartsWith("--", StringComparison.Ordinal) || value.StartsWith("++", StringComparison.Ordinal)
            ? value[2..].Trim()
            : value;
    }

    private static string unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
    }

    private static string normalizeRelative(string path) =>
        path.Replace('\\', '/').Replace(Path.DirectorySeparatorChar, '/');

    private static bool isPortableRooted(string path) =>
        Path.IsPathRooted(path)
        || path.StartsWith('\\')
        || path.StartsWith('/')
        || (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':');

    private static StringComparison pathComparison() =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed record InspectedTjaFile(
        string RelativePath,
        string SourceHash,
        TjaMetadata Metadata,
        ResolvedTjaAudio Audio,
        string Category);

    private sealed record ResolvedTjaAudio(string GroupKey, CatalogAssetKey? Asset);
    [JsonSerializable(typeof(CachedTja))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(SongTempo))]
    private sealed partial class CacheJsonContext : JsonSerializerContext;
}

/// <summary>A TJA file's titles and single-player charts (<see cref="TjaCatalogProvider.ReadFile"/>); a chart is read when asked for.</summary>
public sealed record TjaFile(SongTitle Title, string? Subtitle, string? EnglishSubtitle,
    IReadOnlyList<(TaikoCourse Course, Func<PlayableChart> Load)> Charts);
