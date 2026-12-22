namespace Waddamburo.Game.Gameplay;

/// <summary>A side's 良, 可, 不可 and 連打 in one AI battle section.</summary>
public readonly record struct AiSectionCounts(int Great, int Good, int Miss, int Rolls)
{
    /// <summary>The points scored in the section; 0: not kept (battles from before it was).</summary>
    public int Score { get; init; }

    /// <summary>
    /// Beats <paramref name="other"/> as result_section's IsHiScoreFlag ranks a section: more 良, then more 可, then fewer
    /// 不可, then more 連打.
    /// </summary>
    public bool Beats(AiSectionCounts other) =>
        Great != other.Great ? Great > other.Great
        : Good != other.Good ? Good > other.Good
        : Miss != other.Miss ? Miss < other.Miss
        : Rolls > other.Rolls;

    /// <summary>Sections as kept with a play: "良,可,不可,連打" (and the score, when known) per section, separated by ';'.</summary>
    public static string Format(IEnumerable<AiSectionCounts> sections) =>
        string.Join(';', sections.Select(static counts => $"{counts.Great},{counts.Good},{counts.Miss},{counts.Rolls}"
            + (counts.Score > 0 ? $",{counts.Score}" : "")));

    /// <summary>The sections <see cref="Format"/> wrote; null if the text is not that.</summary>
    public static AiSectionCounts[]? Parse(string text)
    {
        var sections = text.Split(';');
        var counts = new AiSectionCounts[sections.Length];
        for (var section = 0; section < sections.Length; section++)
        {
            var parts = sections[section].Split(',');
            var score = 0;
            if (parts.Length is not (4 or 5) || !int.TryParse(parts[0], out var great) || !int.TryParse(parts[1], out var good)
                || !int.TryParse(parts[2], out var miss) || !int.TryParse(parts[3], out var rolls)
                || (parts.Length == 5 && !int.TryParse(parts[4], out score)))
                return null;
            counts[section] = new(great, good, miss, rolls) { Score = score };
        }
        return counts;
    }
}

/// <summary>One AI battle section: whether the player took it, and both sides' counts.</summary>
public readonly record struct AiBattleSection(bool Won, AiSectionCounts Player, AiSectionCounts Ai)
{
    /// <summary>
    /// The section's crown in Nijiiro (user-confirmed): 0 none, 1 silver (taken), 2 gold (no 不可), 3 rainbow (all 良).
    /// </summary>
    public int Crown => Player is { Great: 0, Good: 0 } ? 0 : Player.Miss > 0 ? (Won ? 1 : 0) : Player.Good > 0 ? 2 : 3;
}

/// <summary>A player's best on one section over their battles, each part on its own.</summary>
public readonly record struct AiSectionBest(AiSectionCounts Counts, int Crown, int Score);

/// <summary>
/// The section results' standing (traced session-ai-battle-3): rank before and after, the points earned within the rank
/// before the battle and by it (with its first-win and high-level bonuses), the rank's step, the wins before it and the
/// next reward's win count (0: every reward had).
/// </summary>
public sealed record AiResultNumbers(int RankBefore, int RankAfter, int PointsIntoRank, int Gained, bool FirstWinBonus,
    bool HighLevelBonus, int RankStep, int WinsBefore, int NextRewardWins)
{
    public static AiResultNumbers NewPlayer { get; } = new(0, 0, 0, 0, false, false, 1, 0, 1);

    /// <summary>False: an unranked battle (no server setup, autoplay): no rank points shown as gained.</summary>
    public bool ShowProgress { get; init; } = true;

    /// <summary>Points still needed for the rank after the battle's next (rankup's SetNextRankNumber; 0 at the top).</summary>
    public int PointsToNextRankAfter { get; init; }
}

/// <summary>An AI battle song's sections, for its results.</summary>
public sealed record AiBattleOutcome(IReadOnlyList<AiBattleSection> Sections)
{
    /// <summary>The song's sections; more than <see cref="Sections"/> when it was left before its end.</summary>
    public int Planned { get; init; } = Sections.Count;

    /// <summary>The player's score at each section's end.</summary>
    public IReadOnlyList<long> ScoresAt { get; init; } = [];

    /// <summary>The points scored in each section; what comes after the last section's end is that section's.</summary>
    public int[] SectionScores(long score) => [.. ScoresAt.Select((end, index) =>
        (int)((index == ScoresAt.Count - 1 ? score : end) - (index == 0 ? 0 : ScoresAt[index - 1])))];

    public int SectionsWon => Sections.Count(static section => section.Won);

    /// <summary>The battle is the player's: most sections taken.</summary>
    public bool Won => SectionsWon * 2 > Sections.Count;
}
