using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Services.Scores;

namespace Waddamburo.Features.AiBattle;

/// <summary>
/// AI battle: the installation's ranks and AI-don levels, each player's standing, what a battle earns (rank points,
/// first-win and high-level bonuses) and the last battle's results. The lanes and the AI-don simulation are the
/// engine's (<see cref="AiBattleProgress"/>, <see cref="AiBattleSimulation"/>).
/// </summary>
/// <remarks><paramref name="home"/>: At home a drum without a player plays as this PC's guest.</remarks>
public sealed class AiBattleModule(CreditState credit, Func<bool> home, Func<ScoreStore?> scores)
{
    /// <summary>The rank ladder (the installation's ghostinfo.xml; Green's when it has none).</summary>
    public AiBattleRanks Ranks { get; set; } = AiBattleRanks.Green;

    /// <summary>AI-don's levels (ghosttuning.xml; empty when the data has none).</summary>
    public IReadOnlyList<GhostLevel> Levels { get; set; } = [];

    /// <summary>False for a Green from before the update that added AI battle: no frontend offers it.</summary>
    public bool Installed { get; set; } = true;

    /// <summary>A drum's player (at home a guest is this PC's); null: nobody.</summary>
    public ScoreProfile? Player(int side) => TaikoGuest.Profiles[side] ?? (home() ? ScoreProfile.LocalGuest : null);

    /// <summary>A drum's player's standing (rank points, wins, last timing); none without a player or store.</summary>
    public AiProgress Standing(int side) => Player(side) is { } profile && scores() is { } store ? store.AiProgress(profile.Baid) : AiProgress.None;

    /// <summary>The playing drum's standing.</summary>
    public AiProgress Standing() => Standing(credit.PlayerSide);

    /// <summary>
    /// The playing drum's player has never had an AI battle saved: Green opens AI battle with its story and tutorial then
    /// (release info 1: clear in getghostdata until the first battle's play result sets it, traced session-ai-battle-9
    /// and -10). Nobody to keep it for (an arcade guest): never.
    /// </summary>
    public bool IntroDue() => Player(credit.PlayerSide) is { } profile && scores() is { } store && !store.HasAiPlay(profile.Baid);

    /// <summary>The battle the next results show; null: not a battle.</summary>
    public AiBattleOutcome? Outcome { get; set; }

    /// <summary>The results' standing (rank, points, wins before and after the battle).</summary>
    public AiResultNumbers? Numbers { get; private set; }

    /// <summary>The player's per-section bests before the battle the results show; null: a first play.</summary>
    public IReadOnlyList<AiSectionBest>? SectionBest { get; private set; }

    /// <summary>A song ended: the last battle's numbers go (the next results set their own).</summary>
    public void Forget() => (Numbers, SectionBest) = (null, null);

    /// <summary>
    /// A finished battle on the player's lane, saved with the play: the rank points it earns on the standing before it
    /// (a server setup's, else the store's). Sets the results' numbers.
    /// </summary>
    /// <remarks>
    /// <paramref name="uploads"/>: A signed-in player's battle: it uploads and plays Green's ranks (the server replays it).<br/>
    /// <paramref name="usual"/>: The course's own chart, not a simplified support level.<br/>
    /// </remarks>
    public AiBattlePlay Record(AiBattleOutcome outcome, ScoreProfile profile, ScoreStore store, string sha, bool cleared, long score,
        TaikoCourse course, int stars, bool uploads, bool usual, AiBattleSession? session, int supportLevel, bool challenge = false)
    {
        var ranks = uploads ? AiBattleRanks.Green : Ranks;
        var before = session is { } setup ? new AiProgress(setup.Points, setup.Wins, setup.Timing) : store.AiProgress(profile.Baid);
        // Offline, a signed-in player's battle counts provisionally; the server verifies it on upload.
        var ranked = session?.Ranked ?? uploads;
        var award = ranks.Award(before.Points, course, stars, outcome.Won, cleared, usual: usual && ranked, firstWin: !store.HasAiWin(profile.Baid, sha), challenge: challenge);
        SectionBest = store.AiSectionBest(profile.Baid, sha) is { } best && best.Length == outcome.Planned ? best : null;
        var rank = ranks.RankOf(before.Points);
        Numbers = new(rank, ranks.RankOf(before.Points + award.Points), ranks.PointsIntoRank(before.Points),
            award.Points, award.FirstWin, award.HighLevel, ranks.StepSize(rank), before.Wins, AiBattleRanks.NextRewardWins(before.Wins))
        {
            PointsToNextRankAfter = ranks.PointsToNextRank(before.Points + award.Points),
        };
        var scored = outcome.SectionScores(score);
        return new AiBattlePlay(outcome.Won, string.Concat(outcome.Sections.Select(static section => section.Won ? 'W' : 'L')),
            supportLevel, award.Points)
        {
            SessionId = session?.Id, Ranked = ranked, Challenge = challenge,
            SectionCounts = AiSectionCounts.Format(outcome.Sections.Select((section, index) =>
                section.Player with { Score = scored.ElementAtOrDefault(index) })),
        };
    }
}
