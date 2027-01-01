using Waddamburo.Catalog;

namespace Waddamburo.Game.Gameplay;

/// <summary>
/// One player's finished play, as the results screen shows it. <see cref="Rolls"/>: drumroll hits (balloon
/// and kusudama hits are not counted, from scoring version 3).
/// </summary>
public sealed record TaikoPlayResult(
    TaikoCourse Course,
    long Score,
    int Great,
    int Good,
    int Miss,
    int MaxCombo,
    int Rolls,
    int GaugeSegments,
    bool Cleared)
{
    public bool FullCombo => Cleared && Miss == 0;

    /// <summary>The most drumroll hits the chart allows (<see cref="TaikoJudgementSession.MaxRollHits"/>), beside
    /// <see cref="Rolls"/>; set by the rescorer for the score server (0 elsewhere).</summary>
    public int RollMax { get; init; }

    /// <summary>
    /// Balloon and kusudama hits, beside <see cref="Rolls"/> (drumroll hits only, as scores keep them): the result
    /// screen's 連打数 counts both, as the dan panel does.
    /// </summary>
    public int BalloonHits { get; init; }

    /// <summary>The score by Green's rules (<see cref="TaikoScore.Arcade"/>), for the arcade_score setting.</summary>
    public long GreenScore { get; init; }

    /// <summary>The score by Nijiiro's rules (<see cref="TaikoScore.Nijiiro"/>), for the same.</summary>
    public long NijiiroScore { get; init; }

    public long ScoreBy(ScoreRules rules) => rules switch { ScoreRules.Green => GreenScore, ScoreRules.Nijiiro => NijiiroScore, _ => Score };

    /// <summary>What the play is worth in pp (<see cref="Scores.TaikoPerformance"/>); set by the rescorer for the score server (0 elsewhere).</summary>
    public double Performance { get; init; }

    /// <summary>The play options it was played with.</summary>
    public TaikoPlayOptions Options { get; init; }

    /// <summary>
    /// result.lm SetResultLevel: RESULT_FAILURE 0 / ALMOST 1 / SUCCESS 2 / FULL 3 (traced: a full gauge
    /// with 3 misses sent 3). ALMOST (おしかった, Don's percious motions): a failed gauge at half the clear line
    /// or more (a Green recording from a player: a fail at about half shows it).
    /// ponytail: osu! charts fill as Oni but are judged against their slot's line here.
    /// </summary>
    public int ResultLevel => Cleared ? GaugeSegments >= TaikoSoulGauge.Segments ? 3 : 2
        : GaugeSegments * 2 * TaikoSoulGauge.Max >= TaikoSoulGauge.ClearFor(Course) * TaikoSoulGauge.Segments ? 1 : 0;

    /// <summary>result.lm SetCourse: 0 easy .. 3 oni, 4 ura (traced: oni 3, normal 1).</summary>
    public int CourseIndex => Course switch
    {
        TaikoCourse.Easy => 0,
        TaikoCourse.Normal => 1,
        TaikoCourse.Hard => 2,
        TaikoCourse.Oni => 3,
        _ => 4,
    };
}
