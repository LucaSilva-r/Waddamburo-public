using System.Collections.Frozen;

namespace Waddamburo.App.Cli;

/// <summary>
/// Custom songs taken out of a zip, 7z or rar into the TJA folder (Settings › Games &amp; Songs › Add Songs): the charts and
/// what they play and show. The library's folders are category/song, so an archive's own layout is kept where it has both,
/// else it goes into a category: a pack's own name, or <see cref="Loose"/> for a single song. A file already there is never
/// written over.
/// </summary>
internal static class SongArchive
{
    /// <summary>The category single songs go into.</summary>
    public const string Loose = "Added Songs";

    private static readonly FrozenSet<string> Taken = new[]
    {
        ".tja", ".ogg", ".oga", ".opus", ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma",
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp",
        ".mp4", ".m4v", ".avi", ".wmv", ".mpg", ".mpeg", ".webm", ".mkv", ".mov", ".flv",
        ".lrc", ".vtt", ".srt", ".ass", ".def", ".wddmod",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static int s_added;

    /// <summary>Archives songs came from since the program started: the library lists them at the next start.</summary>
    public static int Added => Volatile.Read(ref s_added);

    /// <summary>Where each file of an archive goes in the library, by its name in the archive; empty without a chart.</summary>
    public static Dictionary<string, string> Places(IEnumerable<string> names, string archive)
    {
        var files = names.Select(static name => (Name: name, Path: name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)))
            // Dot folders are no part of the library (and ".." leads out of it); __MACOSX repeats every name.
            .Where(static file => file.Path.Length > 0 && !file.Path.Any(static part => part.StartsWith('.') || part == "__MACOSX"))
            .Where(static file => Taken.Contains(Path.GetExtension(file.Path[^1])) || file.Path[^1] == Catalog.ChartUploadPolicy.MarkerFileName)
            .ToList();
        var songs = files.Where(static file => isChart(file.Name)).Select(static file => file.Path[..^1])
            .DistinctBy(static folder => string.Join('/', folder)).ToList();
        if (songs.Count == 0)
            return [];
        // What every song folder is in.
        var shared = songs[0].Length;
        foreach (var song in songs)
        {
            shared = Math.Min(shared, song.Length);
            while (!song.AsSpan(0, shared).SequenceEqual(songs[0].AsSpan(0, shared)))
                shared--;
        }
        var name = shared > 0 ? songs[0][shared - 1] : Path.GetFileNameWithoutExtension(archive);
        string[] into = songs.Count == 1 ? [Loose, name]
            : songs.Min(static song => song.Length) - shared >= 2 ? [] // category/song already
            : [name];
        return files.Where(file => file.Path.Length > shared && file.Path.AsSpan(0, shared).SequenceEqual(songs[0].AsSpan(0, shared)))
            .DistinctBy(static file => file.Name)
            .ToDictionary(static file => file.Name, file => string.Join('/', into.Concat(file.Path[shared..]).Select(portable)));
    }

    /// <summary>Adds an archive's songs to <paramref name="library"/>: how many charts it had (0: none, nothing written).</summary>
    public static int Add(Sync.ImportSource source, string library, Action<DumpImport> started, CancellationToken token)
    {
        Dictionary<string, string> places;
        using (var listing = source.Open())
            places = Places(DumpImport.List(listing).Select(static file => file.Name), source.Name);
        var charts = places.Keys.Count(isChart);
        if (charts == 0)
            return 0;
        var import = new DumpImport(library, places.GetValueOrDefault) { Kept = static (_, _) => true };
        started(import);
        try
        {
            using var stream = source.Open();
            import.Import(stream, token);
        }
        finally
        {
            if (import.Files > 0) // also a cancelled one's
                Interlocked.Increment(ref s_added);
        }
        return charts;
    }

    private static bool isChart(string name) => name.EndsWith(".tja", StringComparison.OrdinalIgnoreCase);

    // ponytail: replaced on every system (phones' and the Switch's storage refuse them); a chart naming such a file loses
    // it, as it would on Windows.
    private static string portable(string part)
    {
        part = string.Concat(part.Select(static letter => letter < ' ' || "<>:\"|?*".Contains(letter) ? '_' : letter)).TrimEnd('.', ' ');
        return part.Length == 0 || part.StartsWith('.') ? "_" + part : part;
    }
}
