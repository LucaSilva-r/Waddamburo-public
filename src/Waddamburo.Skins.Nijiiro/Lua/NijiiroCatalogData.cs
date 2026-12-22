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
public sealed record NijiiroSongSelection(string SongId, int CourseIndex, int? SecondCourse = null);

/// <summary>A player's 演奏オプション as the scripts keep them: speed (index into 1.0 .. 4.0), ドロン, あべこべ, random (0 off, 1 きまぐれ, 2 でたらめ).</summary>
public readonly record struct NijiiroOptions(int Speed, bool Doron, bool Reverse, int Random, int Tone = 0,
    int NoteDrawAdjust = 0, int EnsoSkip = 0, int VoiceSkip = 0);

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
    bool Cleared,
    long? PreviousBest = null,
    bool LastSong = false, NijiiroEnsoResult? Second = null);

/// <summary>
/// The players the host has seated (side 0 = 1P, 1 = 2P): what Nijiiro's name plates and record lookups show.
/// </summary>
public interface INijiiroPlayerData
{
    /// <summary>The side's play options; <see cref="SetOptions"/> keeps what it chose on the course boards.</summary>
    NijiiroOptions Options(int side);

    void SetOptions(int side, NijiiroOptions options);

    /// <summary>The course (0 easy .. 3 oni) whose crowns Song Select shows for the side.</summary>
    int CrownCourse(int side);

    Waddamburo.Game.Scores.DonLook? Look(int side) => null;

    void DecideCostume(int side, int preset) { }
    int TitlePlate(int side) => 0;
    NijiiroSongSelection? LastSelection => null;

    bool ToneAllowed(int side, int tone) => true;

    /// <summary>Whether the side can play this catalog song.</summary>
    bool SongAvailable(int side, string songId) => true;

    IReadOnlyList<string> Favourites => [];
    IReadOnlyList<string> RecentSongs => [];

    /// <summary>Songs a credit plays.</summary>
    int Stages { get; }

    /// <summary>The song being picked now (1-based).</summary>
    int Stage { get; }

    Waddamburo.Game.Flow.CoinBank? Coins => null;
    bool TwoPlayers => false;
    bool DanAvailable => false;
    bool TimerFrozen => false;
    bool English => false;

    /// <summary>The side was playing before a second player joined from Song Select: the entry opens on its mode select.</summary>
    bool JoinedBefore(int side) => false;

    /// <summary>The side plays on an account (scores and crowns): the scripts treat it as a card player.</summary>
    bool HasAccount(int side);

    /// <summary>The side's display name, or null for none (a guest).</summary>
    string? Name(int side);

    /// <summary>The side's title (shougou), or null for none.</summary>
    string? Title(int side);

    /// <summary>The side's bests on every song's course (the player board's crown and rank totals).</summary>
    IEnumerable<(long Score, int Crown)> Bests(int side, int course);

    /// <summary>The side's best on a song's course (0 = easy .. 4 = ura): score and crown (0 none .. 3 perfect).</summary>
    (long Score, int Crown)? Best(int side, string songId, int course);
}
