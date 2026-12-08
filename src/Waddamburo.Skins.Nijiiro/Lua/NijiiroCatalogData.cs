namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>
/// A playable song entry supplied to Nijiiro's Lua Song Select scripts.
/// </summary>
public sealed record NijiiroSongEntry(
    int UniqueId,
    string Id,
    int GenreNo,
    int[] Stars,
    bool[] Branches,
    bool IsPapaMama,
    string SongBankName);

/// <summary>
/// Decrypted catalog metadata (localized <c>wordlist</c> and <c>musicinfo</c> songs) supplied by the host.
/// </summary>
public sealed record NijiiroCatalogData(
    IReadOnlyDictionary<string, string> Wordlist,
    IReadOnlyList<NijiiroSongEntry> Songs)
{
    public static NijiiroCatalogData Empty { get; } =
        new(new Dictionary<string, string>(StringComparer.Ordinal), []);
}

/// <summary>
/// The song and course confirmed by Nijiiro's Song Select Lua scene before transitioning to Enso.
/// </summary>
public sealed record NijiiroSongSelection(string SongId, int CourseIndex);

/// <summary>
/// Summary of a completed Enso play handed to Nijiiro's <c>result/Result.tlb</c> Lua screen.
/// </summary>
public sealed record NijiiroEnsoResult(
    string SongId,
    int CourseIndex,
    int Score,
    int Great,
    int Good,
    int Miss,
    int MaxCombo,
    int RollHits,
    int GaugeSegments,
    bool Cleared);
