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
    string SongBankName)
{
    /// <summary>The AI battle sections (3 or 5) of each course, easy to ura.</summary>
    public IReadOnlyList<int> AiSections { get; init; } = [5, 5, 5, 5, 5];
}

/// <summary>
/// Decrypted catalog metadata (localized <c>wordlist</c> and <c>musicinfo</c> songs) supplied by the host.
/// </summary>
public sealed record NijiiroCatalogData(
    IReadOnlyDictionary<string, string> Wordlist,
    IReadOnlyList<NijiiroSongEntry> Songs)
{
    /// <summary>AI battle's rewards, by win count.</summary>
    public IReadOnlyList<NijiiroReward> AiRewards { get; init; } = [];

    /// <summary>The parts of a guest's outfits, and the styles (cool, cute, joke, any) each belongs to.</summary>
    public IReadOnlyList<(string Part, int Id, bool[] Styles)> GuestCostumes { get; init; } = [];

    /// <summary>
    /// A guest's four outfits to choose from, as an account's presets ([kigurumi, head, body, puchi, face]): a random part
    /// of each kind the style has. None without the table.
    /// </summary>
    // ponytail: one draw per credit, every part equally likely; how the game weighs them is not in its data.
    public int[][] GuestPresets(Random random)
    {
        int pick(string part, int style) => GuestCostumes.Where(costume => costume.Part == part && costume.Styles[style])
            .Select(static costume => costume.Id).ToArray() is { Length: > 0 } ids ? ids[random.Next(ids.Length)] : 0;
        return GuestCostumes.Count == 0 ? [] : [.. Enumerable.Range(0, 4)
            .Select(style => new[] { 0, pick("head", style), pick("body", style), 0, pick("face", style) })];
    }

    /// <summary>Song select's folders in order; empty when the installation has no folder table.</summary>
    public IReadOnlyList<NijiiroFolder> Folders { get; init; } = [];

    /// <summary>The unique ids of the songs marked new.</summary>
    public IReadOnlySet<int> NewSongs { get; init; } = new HashSet<int>();

    /// <summary>
    /// With the songs only <paramref name="other"/> (another installation) has, at the end of their genres' folders.
    /// </summary>
    public NijiiroCatalogData WithMissingSongsOf(NijiiroCatalogData other)
    {
        var ids = Songs.Select(static song => song.Id).ToHashSet(StringComparer.Ordinal);
        var numbers = Songs.Select(static song => song.UniqueId).ToHashSet();
        var added = other.Songs.Where(song => !ids.Contains(song.Id) && numbers.Add(song.UniqueId)).ToArray();
        if (added.Length == 0)
            return this;
        var words = new Dictionary<string, string>(other.Wordlist, StringComparer.Ordinal);
        foreach (var (key, text) in Wordlist)
            words[key] = text;
        return this with
        {
            Wordlist = words,
            Songs = [.. Songs, .. added],
            // A genre's folder number is 100 + the genre's.
            Folders = [.. Folders.Select(folder => folder with
            {
                Songs = [.. folder.Songs, .. added.Where(song => 100 + song.GenreNo == folder.UniqueId).Select(static song => song.UniqueId)],
            })],
        };
    }

    public static NijiiroCatalogData Empty { get; } =
        new(new Dictionary<string, string>(StringComparer.Ordinal), []);
}

/// <summary>
/// A song select folder: its id and number, its focus voice, its songs' unique ids in order and those whose closed
/// panel swaps its subtitle.
/// </summary>
public sealed record NijiiroFolder(string Id, int UniqueId, string Voice, IReadOnlyList<int> Songs, IReadOnlyList<int> Swapped);

/// <summary>TaikOnline's running event: its key, its folder's name and text, and its songs' ids.</summary>
public sealed record NijiiroEvent(string Key, string Name, string Intro, IReadOnlyList<string> Songs);

/// <summary>
/// What an AI battle win count gives. Type: 0 title, 1 head, 2 body, 3 face, 4 puchi chara, 5 whole costume, 6 song;
/// NameKey: its name in the word list; Plate: a title's.
/// </summary>
public sealed record NijiiroReward(int Wins, int Type, int UniqueId, string NameKey, int Plate = 0);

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
    bool LastSong = false, NijiiroEnsoResult? Second = null, NijiiroAiResult? Ai = null)
{
    /// <summary>The score its rank (粋, 雅, 極) comes from, when <see cref="Score"/> shows the chart's own scoring.</summary>
    public int RankedScore { get; init; } = Score;
}

/// <summary>
/// An AI battle's results: its sections and their scores, the player's section bests before it, and with a player whose
/// wins are kept the wins after it and the next reward's win count (0: every reward had).
/// </summary>
public sealed record NijiiroAiResult(IReadOnlyList<Waddamburo.Game.Gameplay.AiBattleSection> Sections, IReadOnlyList<int> Scores,
    IReadOnlyList<Waddamburo.Game.Gameplay.AiSectionBest>? Best, bool Won, int? Wins, int NextRewardWins, bool PlayedToEnd = true)
{
    /// <summary>The rewards these results hand out, and the one after them.</summary>
    public IReadOnlyList<NijiiroReward> Rewards { get; init; } = [];

    public NijiiroReward? NextReward { get; init; }

    /// <summary>How many rewards one battle hands out: a player who won many elsewhere gets the rest with the next wins.</summary>
    public const int MostRewards = 3;

    /// <summary>These results with the rewards for its wins past <paramref name="seen"/> (a win only: a loss shows none).</summary>
    public NijiiroAiResult WithRewards(IReadOnlyList<NijiiroReward> rewards, int seen) => Wins is not { } wins ? this : this with
    {
        Rewards = Won ? [.. rewards.Where(reward => reward.Wins > seen && reward.Wins <= wins).Take(MostRewards)] : [],
        NextReward = rewards.FirstOrDefault(reward => reward.Wins > wins),
    };

    /// <summary>
    /// A battle's sections as its results show them: a song left before its end loses every section, with nothing counted.
    /// </summary>
    public static NijiiroAiResult Of(Waddamburo.Game.Gameplay.AiBattleOutcome outcome, int score, bool skipped,
        IReadOnlyList<Waddamburo.Game.Gameplay.AiSectionBest>? best = null, int? wins = null)
    {
        if (skipped)
            return new(new Waddamburo.Game.Gameplay.AiBattleSection[outcome.Planned], new int[outcome.Planned], best, false, wins, Next(wins), false);
        return new(outcome.Sections, outcome.SectionScores(score), best, outcome.Won, wins, Next(wins));
    }

    /// <summary>The win counts Nijiiro rewards.</summary>
    private static readonly int[] RewardWins = [1, 2, 10, 25, 50, 75, 100, 125, 150, 175, 200, 250, 300, 350, 400, 500, 600, 765, 876,
        1000, 2000, 3000, 4000, 5000, 10000];

    public static int Next(int? wins) => wins is { } had ? RewardWins.FirstOrDefault(step => step > had) : 0;
}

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
    /// <summary>A reward's title or costume ([kigurumi, head, body, face, puchi]) put on, or the old title (id 0) put back.</summary>
    void Wear(int side, int titleId, string title, int plate) { }
    void Wear(int side, int[] costume) { }
    NijiiroSongSelection? LastSelection => null;

    bool ToneAllowed(int side, int tone) => true;

    /// <summary>Whether the side can play this catalog song.</summary>
    bool SongAvailable(int side, string songId) => true;

    IReadOnlyList<string> Favourites => [];
    IReadOnlyList<string> RecentSongs => [];

    /// <summary>The event running now, for its song select folder.</summary>
    NijiiroEvent? Event => null;

    /// <summary>Songs a credit plays.</summary>
    int Stages { get; }

    /// <summary>The song being picked now (1-based).</summary>
    int Stage { get; }

    Waddamburo.Game.Flow.CoinBank? Coins => null;
    bool TwoPlayers => false;
    bool DanAvailable => false;
    bool AiBattleAvailable => false;
    /// <summary>Home: the guest plays AI battle too (a cabinet keeps it for cards).</summary>
    bool GuestAiBattle => false;

    /// <summary>The cabinet's card reader; null at home, where the player setup chooses the accounts.</summary>
    NijiiroCardTouch? Card => null;
    /// <summary>The card just read is one already on a drum.</summary>
    bool CardPlaying => false;
    /// <summary>A drum takes the card just read.</summary>
    void ClaimCard(int side) { }
    /// <summary>The first player's AI battle wins, and how many more the next reward takes (0: none left).</summary>
    (int Wins, int ToNextReward) AiBattleWins => (0, 1);
    bool TimerFrozen => false;
    bool English => false;

    /// <summary>Every song's ura board flips in as song 993's does (the scripts' own exception).</summary>
    bool GlitchUra => false;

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

    /// <summary>In AI battle, the crowns (0 none .. 3 rainbow) of a song's course's sections; empty: not played.</summary>
    IReadOnlyList<int> SectionCrowns(int side, string songId, int course) => [];
}
