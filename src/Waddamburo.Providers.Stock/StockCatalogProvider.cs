using System.Text.Json.Serialization;
using System.Buffers.Binary;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock;

/// <summary>
/// The game's own songs under a user-supplied <c>data</c> folder: metadata from a
/// <c>musicinfo.xml</c>, solo charts from <c>fumen/&lt;id&gt;/solo/&lt;id&gt;_&lt;e|n|h|m|x&gt;.bin</c>,
/// music from <c>sound/bgm/nub/SONG_&lt;ID&gt;.nub</c> and its preview cue from the matching
/// <c>sound/bgm/nsh/SONG_&lt;ID&gt;.nsh</c>. A song is listed when at least one solo chart exists.
/// </summary>
public sealed partial class StockCatalogProvider : ISongCatalogProvider, ICatalogAssetResolver, IPlayableChartProvider
{
    private const long MaximumMetadataBytes = 64 * 1024 * 1024;
    private const long MaximumChartBytes = 16 * 1024 * 1024;
    private const int MaximumMeasures = 100_000;
    private const int MaximumNotes = 1_000_000;
    private const string Courses = "enhmx";
    private const long PlaceholderMusicBytes = 300_000;

    private readonly string _root;

    /// <summary>The data folder it reads (full path, no trailing separator).</summary>
    public string Root => _root;
    public CatalogMetadataCache? MetadataCache { get; init; }
    private CatalogMetadataScope? _scan;
    private bool exists(string path) => _scan?.Exists(path) ?? File.Exists(path);
    // Star ratings of the last scan, for the charts it published.
    private IReadOnlyDictionary<string, int[]> _stars = new Dictionary<string, int[]>();

    public StockCatalogProvider(string dataRoot, CatalogProviderId? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot));
        Id = id ?? new CatalogProviderId("stock");
    }

    public CatalogProviderId Id { get; }

    public SongSourceKind Source => SongSourceKind.Stock;

    /// <summary>
    /// The game data folder a player pointed at: the folder itself, its <c>data</c>, or a game folder's
    /// <c>USRDIR/data</c> (an RPCS3 install); null when none holds songs.
    /// </summary>
    public static string? FindDataRoot(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return new[] { folder, Path.Combine(folder, "data"), Path.Combine(folder, "USRDIR", "data") }
            .Select(static path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .FirstOrDefault(IsStockData);
    }

    /// <summary>True when the folder holds metadata and charts this provider can read.</summary>
    public static bool IsStockData(string dataRoot) =>
        Directory.Exists(Path.Combine(dataRoot, "fumen")) && metadataCandidates(dataRoot).Any();

    public ValueTask<SongCatalogContribution> ScanAsync(
        IProgress<CatalogScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var cached = MetadataCache?.Open(_root, "stock-v1", sourceTree: true,
            within: ["fumen", "sound/bgm", "config", "musicinfo.xml"], cancellationToken: cancellationToken);
        _scan = cached;
        try
        {
            progress?.Report(new CatalogScanProgress(Id, "discover", 0, null));
            var diagnostics = new List<CatalogDiagnostic>();
            // Installs carry one musicinfo.xml per game revision; the one describing the most installed
            // charts is the installed revision's.
            var candidates = metadataCandidates(_root)
                .Select(path => (Path: path, Entries: cached?.Read(path, "metadata", () => readMetadata(path, diagnostics), CacheJsonContext.Default.ListMetadataEntry, diagnostics) ?? readMetadata(path, diagnostics)))
                .ToList();
            if (candidates.Count == 0)
                throw new FileNotFoundException("The stock data folder has no musicinfo.xml.");
            // The revision listing the most installed charts is the base (its titles, genres and order); the others
            // add the installed songs it no longer lists (rotated out, mostly licensed anime and J-POP: 171 in
            // Green), each from the fullest revision that has it.
            var revisions = candidates
                .OrderByDescending(candidate => candidate.Entries.Count(entry => installedCourses(entry.Id).Any()))
                .ThenBy(static candidate => candidate.Path, StringComparer.Ordinal)
                .ToList();
            var entries = revisions[0].Entries.ToList();
            var listed = entries.Select(static entry => entry.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var revision in revisions.Skip(1))
                foreach (var entry in revision.Entries)
                    if (installedCourses(entry.Id).Any() && listed.Add(entry.Id))
                        entries.Add(entry);
            // The attract demo list (demoplay): later revisions dropped the flag, so any revision's counts.
            var demo = candidates.SelectMany(static candidate => candidate.Entries)
                .Where(static entry => entry.DemoPlay).Select(static entry => entry.Id).ToHashSet(StringComparer.Ordinal);

            var tuningPath = Path.Combine(_root, "fumen", "tuning.bin");
            var stars = cached?.Read(tuningPath, "stars2", () => readStars(tuningPath, diagnostics), CacheJsonContext.Default.DictionaryStringInt32Array, diagnostics)
                ?? readStars(tuningPath, diagnostics);
            _stars = stars;
            var songs = new List<SongDescriptor>();
            var categories = new List<(string Genre, List<SongKey> Songs)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new CatalogScanProgress(Id, "inspect", index, entries.Count));
                var entry = entries[index];
                if (!seen.Add(entry.Id))
                {
                    diagnostics.Add(warning("STOCK_DUPLICATE_SONG", $"Music id '{entry.Id}' is listed more than once."));
                    continue;
                }
                var key = new SongKey(Source, entry.Id);
                var charts = installedCourses(entry.Id)
                    .Select(course => new SongChartDescriptor(
                        new ChartKey(key, course.ToString().ToLowerInvariant()),
                        course.ToString(),
                        new CatalogAssetKey(Id, $"chart:{entry.Id}:{Courses[(int)course]}"),
                        course,
                        level(stars, entry.Id, course),
                        hasDuet(entry.Id, Courses[(int)course])
                            ? [new CatalogAssetKey(Id, $"duet:{entry.Id}:{Courses[(int)course]}:1"),
                               new CatalogAssetKey(Id, $"duet:{entry.Id}:{Courses[(int)course]}:2")]
                            : null)
                    {
                        HasBranches = cached?.Read(chartPath(entry.Id, Courses[(int)course]), "branches",
                            () => FumenChartReader.HasBranchesFlag(chartPath(entry.Id, Courses[(int)course])), CacheJsonContext.Default.Boolean)
                            ?? FumenChartReader.HasBranchesFlag(chartPath(entry.Id, Courses[(int)course])),
                    })
                    .ToArray();
                if (charts.Length == 0)
                    continue;
                var bank = "SONG_" + entry.Id.ToUpperInvariant();
                var nub = Path.Combine(_root, "sound", "bgm", "nub", bank + ".nub");
                // A withdrawn song's music is replaced by a short placeholder (a metronome; Green: 164352 bytes, the
                // smallest real song is ~600 KB) while its charts stay: that counts as no music, so an older
                // install's copy wins the merge.
                // ponytail: size threshold, a content check if a placeholder ever gets as big as a real song.
                var hasAudio = exists(nub) && (_scan?.Size(nub) ?? new FileInfo(nub).Length) > PlaceholderMusicBytes;
                if (!hasAudio)
                    diagnostics.Add(warning("STOCK_AUDIO_MISSING", $"Music id '{entry.Id}' has no installed music."));
                var extra = StockMetadata.Value.GetValueOrDefault(entry.Id);
                var tempo = cachedTempo(entry.Id, charts[^1]);
                songs.Add(new SongDescriptor(
                    key,
                    new SongTitle(entry.Title ?? entry.Id, entry.Title, extra.EnglishTitle),
                    null,
                    charts,
                    hasAudio ? new CatalogAssetKey(Id, $"audio:{entry.Id}") : null,
                    hasAudio ? cachedPreview(Path.Combine(_root, "sound", "bgm", "nsh", bank + ".nsh")) : null,
                    extra.Subtitle)
                {
                    EnglishSubtitle = extra.EnglishSubtitle,
                    DemoPlay = demo.Contains(entry.Id),
                    Bpm = tempo?.Bpm,
                    Length = tempo?.Length,
                    // Waiwai songs are the ones with a section layout (all of Green's 182 match the traced list).
                    WaiwaiComposition = exists(compositionPath(entry.Id))
                        ? new CatalogAssetKey(Id, $"composition:{entry.Id}") : null,
                });
                var genre = entry.Genre ?? "";
                var category = categories.FindIndex(category => category.Genre == genre);
                if (category < 0)
                    categories.Add((genre, [key]));
                else
                    categories[category].Songs.Add(key);
            }

            progress?.Report(new CatalogScanProgress(Id, "complete", entries.Count, entries.Count));
            return ValueTask.FromResult(new SongCatalogContribution(
                Id,
                Source,
                songs,
                categories.Select((category, index) => new SongCategoryDescriptor(
                    new CategoryKey(Source, category.Genre.Length == 0 ? "-" : category.Genre),
                    categoryName(category.Genre),
                    index,
                    category.Songs)),
                diagnostics));
        }
        finally { _scan = null; }
    }

    public ValueTask<Stream> OpenReadAsync(CatalogAssetKey asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Provider != Id)
            throw new ArgumentException("The asset belongs to a different catalog provider.", nameof(asset));
        cancellationToken.ThrowIfCancellationRequested();
        var path = assetPath(asset);
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return ValueTask.FromResult(stream);
    }

    public async ValueTask<PlayableChart> LoadChartAsync(
        ChartKey chart,
        CatalogAssetKey asset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(asset);
        if (chart.Song.Source != Source)
            throw new ArgumentException("The chart does not belong to the stock source.", nameof(chart));
        if (asset.Provider != Id || !(asset.StableId.StartsWith("chart:", StringComparison.Ordinal)
                || asset.StableId.StartsWith("duet:", StringComparison.Ordinal)))
            throw new ArgumentException("The asset is not a stock chart of this provider.", nameof(asset));
        var path = assetPath(asset);
        if (new FileInfo(path).Length > MaximumChartBytes)
            throw new InvalidDataException("The selected fumen exceeds the chart-size limit.");
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var course = (TaikoCourse)Courses.IndexOf(asset.StableId.Split(':')[2][0], StringComparison.Ordinal);
        return FumenChartReader.Read(bytes, chart, MaximumMeasures, MaximumNotes) with
        {
            Level = level(_stars, asset.StableId.Split(':')[1], course),
        };
    }

    // "chart:<id>:<course letter>", "duet:<id>:<course letter>:<1|2>" or "audio:<id>"; ids are validated
    // so a key cannot leave the root.
    private string assetPath(CatalogAssetKey asset)
    {
        var fields = asset.StableId.Split(':');
        if (fields.Length >= 2 && MusicId().IsMatch(fields[1]))
        {
            var id = fields[1];
            if (fields is ["chart", _, [var course]] && Courses.Contains(course, StringComparison.Ordinal))
                return chartPath(id, course);
            if (fields is ["duet", _, [var duetCourse], "1" or "2"] && Courses.Contains(duetCourse, StringComparison.Ordinal))
                return duetPath(id, duetCourse, fields[3]);
            if (fields.Length == 2 && fields[0] == "audio")
                return Path.Combine(_root, "sound", "bgm", "nub", $"SONG_{id.ToUpperInvariant()}.nub");
            if (fields.Length == 2 && fields[0] == "composition")
                return compositionPath(id);
        }
        throw new ArgumentException("The stock asset key is malformed.", nameof(asset));
    }

    private string chartPath(string id, char course) => Path.Combine(_root, "fumen", id, "solo", $"{id}_{course}.bin");

    private string compositionPath(string id) => Path.Combine(_root, "fumen", id, "composition.xml");

    // Two-player charts: fumen/<id>/duet/<id>_<course>_<1|2>.bin, one per drum.
    private string duetPath(string id, char course, string player) =>
        Path.Combine(_root, "fumen", id, "duet", $"{id}_{course}_{player}.bin");

    private bool hasDuet(string id, char course) =>
        exists(duetPath(id, course, "1")) && exists(duetPath(id, course, "2"));

    private IEnumerable<TaikoCourse> installedCourses(string id) =>
        Enumerable.Range(0, Courses.Length)
            .Where(course => exists(chartPath(id, Courses[course])))
            .Select(static course => (TaikoCourse)course);

    private static IEnumerable<string> metadataCandidates(string root)
    {
        var top = Path.Combine(root, "musicinfo.xml");
        var config = Path.Combine(root, "config");
        var revisions = Directory.Exists(config)
            ? Directory.EnumerateDirectories(config).Select(directory => Path.Combine(directory, "musicinfo.xml"))
            : [];
        return revisions.Append(top).Where(File.Exists);
    }

    /// <summary>
    /// Subtitles and English titles the stock data lacks (the game bakes them into title images):
    /// matched once from the ESE TJA library by musicid, identical on every Green install.
    /// </summary>
    public static IReadOnlyDictionary<string, (string? Subtitle, string? EnglishTitle, string? EnglishSubtitle)> ReadStockMetadata() => StockMetadata.Value;

    internal static readonly Lazy<Dictionary<string, (string? Subtitle, string? EnglishTitle, string? EnglishSubtitle)>> StockMetadata = new(() =>
    {
        using var stream = typeof(StockCatalogProvider).Assembly.GetManifestResourceStream("Waddamburo.Providers.Stock.StockMetadata.tsv")
            ?? throw new InvalidOperationException("The stock metadata table is not embedded.");
        using var reader = new StreamReader(stream);
        var table = new Dictionary<string, (string?, string?, string?)>(StringComparer.Ordinal);
        static string? value(string[] fields, int index) =>
            index < fields.Length && !string.IsNullOrWhiteSpace(fields[index]) ? fields[index] : null;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var fields = line.Split('\t');
            table[fields[0]] = (value(fields, 1), value(fields, 2), value(fields, 3));
        }
        return table;
    });

    private sealed record MetadataEntry(string Id, string? Title, string? Genre, bool DemoPlay);

    // Boost XML serialisation: <MusicInfo><Data><musicid/><musicname/><genrename/>…</Data>…
    private List<MetadataEntry> readMetadata(string path, List<CatalogDiagnostic> diagnostics)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumMetadataBytes,
            };
            using var reader = XmlReader.Create(path, settings);
            var entries = new List<MetadataEntry>();
            foreach (var data in XDocument.Load(reader).Descendants("Data"))
            {
                var id = ((string?)data.Element("musicid"))?.Trim();
                if (id is null || !MusicId().IsMatch(id))
                {
                    if (id is not null)
                        diagnostics.Add(warning("STOCK_ID_INVALID", $"Music id '{id}' is not a supported identifier."));
                    continue;
                }
                entries.Add(new MetadataEntry(id, blank((string?)data.Element("musicname")), blank((string?)data.Element("genrename")),
                    ((string?)data.Element("demoplay"))?.Trim() == "1"));
            }
            return entries;
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(warning("STOCK_METADATA_INVALID", $"A musicinfo.xml could not be read: {exception.Message}"));
            return [];
        }
    }

    /// <summary>
    /// Preview cue of a song bank: the <c>.nsh</c> (magic 0x00020100, big-endian) holds a table
    /// offset at 0x18 whose first word points to the "at3" stream entry; the entry's 20-byte user
    /// data (length at +0x90) ends with the preview start in milliseconds (+0xB0).
    /// </summary>
    internal static TimeSpan? PreviewStart(ReadOnlySpan<byte> nsh)
    {
        uint word(ReadOnlySpan<byte> data, long at) => BinaryPrimitives.ReadUInt32BigEndian(data[(int)at..]);
        if (nsh.Length < 0x24 || word(nsh, 0) != 0x00020100)
            return null;
        long table = word(nsh, 0x18);
        if (table > nsh.Length - 4)
            return null;
        long entry = word(nsh, table);
        if (entry > nsh.Length - 0xB4 || word(nsh, entry) != 0x61743300 || word(nsh, entry + 0x90) != 20)
            return null;
        return TimeSpan.FromMilliseconds(word(nsh, entry + 0xB0));
    }

    private TimeSpan? cachedPreview(string path) => _scan is { } cache
        ? cache.Read(path, "preview", () => previewStart(path), CacheJsonContext.Default.NullableTimeSpan) : previewStart(path);

    // The hardest chart's tempo and length, for the bpm/length search and BPM grouping.
    private SongTempo? cachedTempo(string id, SongChartDescriptor chart)
    {
        var path = chartPath(id, Courses[(int)chart.Course!.Value]);
        SongTempo? read()
        {
            try
            {
                return new FileInfo(path).Length > MaximumChartBytes ? null
                    : SongTempo.Of(FumenChartReader.Read(File.ReadAllBytes(path), chart.Key, MaximumMeasures, MaximumNotes));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException)
            {
                return null;
            }
        }
        return _scan is { } cache ? cache.Read(path, "tempo", read, CacheJsonContext.Default.SongTempo) : read();
    }

    private static TimeSpan? previewStart(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length <= 1024 * 1024
                ? PreviewStart(File.ReadAllBytes(path))
                : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static int? level(IReadOnlyDictionary<string, int[]> stars, string id, TaikoCourse course) =>
        stars.TryGetValue(id, out var courses) && courses[(int)course] > 0 ? courses[(int)course] : null;

    /// <summary>
    /// Authored star ratings from <c>fumen/tuning.bin</c> (big-endian): a record count, then
    /// the records, then a string pool addressed by offsets. A record starts with the
    /// offsets of its music id, bank name and title, followed by 18 course entries of 0x80 bytes (0x7C in the 2011 release)
    /// (name offset, stars) named after the record: <c>&lt;id&gt;1p_&lt;e|n|h|m|x&gt;</c>. Ura is a
    /// separate <c>ex_&lt;id&gt;</c> record whose Oni entry (<c>ex_&lt;id&gt;1p_m</c>) rates <c>&lt;id&gt;_x.bin</c>.
    /// </summary>
    internal static Dictionary<string, int[]> ReadStars(ReadOnlySpan<byte> data)
    {
        // Read at the wrong size the names don't match their records, so no course has stars.
        var stars = readStars(data, 0x80);
        return stars.Values.Any(static courses => courses.Any(static level => level > 0)) ? stars : readStars(data, 0x7C);
    }

    private static Dictionary<string, int[]> readStars(ReadOnlySpan<byte> data, int courseSize)
    {
        const int CourseOffset = 12, CourseEntries = 18;
        var recordSize = CourseOffset + CourseEntries * courseSize;
        var result = new Dictionary<string, int[]>(StringComparer.Ordinal);
        if (data.Length < 4)
            return result;
        var count = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (count > (uint)((data.Length - 4) / recordSize))
            return result;
        var pool = data[(4 + (int)count * recordSize)..];
        static string? text(ReadOnlySpan<byte> pool, uint offset)
        {
            if (offset >= (uint)pool.Length)
                return null;
            var end = pool[(int)offset..].IndexOf((byte)0);
            return end < 0 ? null : System.Text.Encoding.UTF8.GetString(pool.Slice((int)offset, end));
        }
        for (var index = 0; index < count; index++)
        {
            var record = data.Slice(4 + index * recordSize, recordSize);
            if (text(pool, BinaryPrimitives.ReadUInt32BigEndian(record)) is not { Length: > 0 } name)
                continue;
            var ura = name.StartsWith("ex_", StringComparison.Ordinal);
            var id = ura ? name[3..] : name;
            if (id.Length == 0)
                continue;
            if (!result.TryGetValue(id, out var courses))
                result[id] = courses = new int[Courses.Length];
            // Courses beyond the first nine are duet entries.
            for (var entry = 0; entry < CourseEntries / 2; entry++)
            {
                var course = record.Slice(CourseOffset + entry * courseSize, 8);
                var stars = BinaryPrimitives.ReadUInt32BigEndian(course[4..]);
                if (stars is 0 or > 10 || text(pool, BinaryPrimitives.ReadUInt32BigEndian(course)) is not { } courseName
                    || !courseName.StartsWith(name + "1p_", StringComparison.Ordinal) || courseName.Length != name.Length + 4)
                    continue;
                var letter = Courses.IndexOf(courseName[^1], StringComparison.Ordinal);
                if (letter < 0)
                    continue;
                if (!ura)
                    courses[letter] = (int)stars;
                else if (letter == (int)TaikoCourse.Oni)
                    courses[(int)TaikoCourse.Ura] = (int)stars;
            }
        }
        return result;
    }

    private Dictionary<string, int[]> readStars(string path, List<CatalogDiagnostic> diagnostics)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= MaximumMetadataBytes)
                return ReadStars(File.ReadAllBytes(path));
            diagnostics.Add(warning("STOCK_STARS_MISSING", "fumen/tuning.bin is missing; courses have no star rating."));
        }
        catch (IOException exception)
        {
            diagnostics.Add(warning("STOCK_STARS_INVALID", $"fumen/tuning.bin could not be read: {exception.Message}"));
        }
        return [];
    }

    // The metadata's genre names, as the Song Select categories name them.
    private static string categoryName(string genre) => genre switch
    {
        "J-POP" => "J-POP",
        "アニメ" => "Anime",
        "ボーカロイド" => "Vocaloid",
        "童謡" => "Kids",
        "バラエティ" => "Variety",
        "クラシック" => "Classical",
        "ゲームミュージック" => "Game Music",
        "ナムコオリジナル" => "Namco Original",
        "メドレー" => "Medley",
        "" => "Uncategorized",
        _ => genre,
    };

    private static string? blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private CatalogDiagnostic warning(string code, string message) =>
        new(CatalogDiagnosticSeverity.Warning, code, message, Id);

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex MusicId();
    [JsonSerializable(typeof(List<MetadataEntry>))]
    [JsonSerializable(typeof(Dictionary<string, int[]>))]
    [JsonSerializable(typeof(bool))]
    [JsonSerializable(typeof(TimeSpan?))]
    [JsonSerializable(typeof(SongTempo))]
    private sealed partial class CacheJsonContext : JsonSerializerContext;
}
