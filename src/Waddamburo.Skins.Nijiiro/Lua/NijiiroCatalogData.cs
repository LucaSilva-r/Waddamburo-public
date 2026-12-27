namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>A song of the installation.</summary>
public sealed record NijiiroSongEntry(int UniqueId, string Id, int GenreNo, int[] Stars)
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

    /// <summary>Each title's plate, by its id.</summary>
    public IReadOnlyDictionary<int, int> TitlePlates { get; init; } = new Dictionary<int, int>();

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

    /// <summary>The genre folders' ids by musicinfo genre number.</summary>
    private static readonly string[] Genres = ["pops", "anime", "kids", "vocaloid", "game", "namco", "variety", "classic"];

    /// <summary>The installation's folders, or the genres and the sort without its folder table.</summary>
    public IReadOnlyList<NijiiroFolder> SongFolders() => Folders.Count > 0 ? Folders
        : [.. Genres.Select((id, genre) => new NijiiroFolder(id, 100 + genre,
                [.. Songs.Where(song => song.GenreNo == genre).Select(static song => song.UniqueId)])),
            new("sort_select", 1006, []), new("favorite", 1000, []), new("recent", 1001, [])];

    /// <summary>
    /// The event's folder first: the event's own themed folder where the game has one, else おすすめ楽曲特集, whose songs
    /// only the arcade's server knew. It holds the event's songs alone (the ones that earn tickets).
    /// </summary>
    public IReadOnlyList<NijiiroFolder> SongFolders(NijiiroEvent running)
    {
        var folders = SongFolders();
        var byId = Songs.DistinctBy(static song => song.Id).ToDictionary(static song => song.Id, static song => song.UniqueId);
        int[] songs = [.. running.Songs.Distinct().Where(byId.ContainsKey).Select(id => byId[id])];
        return songs.Length == 0 || folders.FirstOrDefault(folder => folder.Id == running.Folder) is not { } own ? folders
            : [own with { Songs = songs }, .. folders.Where(folder => folder.Id != own.Id)];
    }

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

/// <summary>A song select folder: its id and number, and its songs' unique ids in order.</summary>
public sealed record NijiiroFolder(string Id, int UniqueId, IReadOnlyList<int> Songs)
{
    /// <summary>The songs that show their subtitle here while their board is closed.</summary>
    public IReadOnlyList<int> Swapped { get; init; } = [];
}

/// <summary>TaikOnline's running event: its key, its folder's name and text, and its songs' ids.</summary>
public sealed record NijiiroEvent(string Key, string Name, string Intro, IReadOnlyList<string> Songs)
{
    /// <summary>The game's folder it shows as.</summary>
    public string Folder => Key switch { "touhou" => "event1", "imas" => "event2", _ => "event3" };
}

/// <summary>
/// What an AI battle win count gives. Type: 0 title, 1 head, 2 body, 3 face, 4 puchi chara, 5 whole costume, 6 song;
/// NameKey: its name in the word list; Plate: a title's.
/// </summary>
public sealed record NijiiroReward(int Wins, int Type, int UniqueId, string NameKey, int Plate = 0);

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

    /// <summary>The title of a song from another library; null: the game's own word for <see cref="SongId"/>.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// The rewards of this play are still being asked for: the results stop for them, and go on at once when none came
    /// (<see cref="NijiiroLuaScreen.SetRewards(int, IReadOnlyList{NijiiroReward})"/>).
    /// </summary>
    public bool RewardsExpected { get; init; }

    private const string TitlePrefix = "title:";

    // What the scripts pass on as the song's word. The id stays in: the summary tells its plays apart by it.
    internal string SongWord => Title is null ? $"song_{SongId}" : $"{TitlePrefix}{SongId}\n{Title}";

    internal static string? TitleOf(string word) =>
        word.StartsWith(TitlePrefix, StringComparison.Ordinal) ? word[(word.IndexOf('\n') + 1)..] : null;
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

    Waddamburo.Game.Scores.DonLook? Look(int side) => null;

    int TitlePlate(int side) => 0;
    /// <summary>A reward's title or costume ([kigurumi, head, body, face, puchi]) put on, or the old title (id 0) put back.</summary>
    void Wear(int side, int titleId, string title, int plate) { }
    void Wear(int side, int[] costume) { }
    bool ToneAllowed(int side, int tone) => true;

    /// <summary>Songs a credit plays.</summary>
    int Stages { get; }

    /// <summary>The song being picked now (1-based).</summary>
    int Stage { get; }

    bool TwoPlayers => false;
    /// <summary>The cabinet's card reader; null at home.</summary>
    NijiiroCardTouch? Card => null;
    bool TimerFrozen => false;
    bool English => false;

    /// <summary>The side plays on an account (scores and crowns): the scripts treat it as a card player.</summary>
    bool HasAccount(int side);

    /// <summary>The side's display name, or null for none (a guest).</summary>
    string? Name(int side);

    /// <summary>The side's title (shougou), or null for none.</summary>
    string? Title(int side);
}
