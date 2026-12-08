using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.Game.Tests;

public sealed class AiBattleProgressTests
{
    // Discord: battle_result's full combo never showed (StartAction's is_fullcombo was always false).
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void TheResultSaysWhetherThePlayWasAFullCombo(int misses, bool fullCombo)
    {
        var chart = new PlayableChart(new ChartKey(new SongKey(SongSourceKind.Stock, "a"), "m"), TimeSpan.Zero, TimeSpan.FromSeconds(10),
            [new PlayableHitObject(TimeSpan.FromSeconds(1), PlayableNoteKind.Don)],
            [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)], [new ChartScrollPoint(TimeSpan.Zero, 1)],
            [new ChartEffectPoint(TimeSpan.Zero, false)], [new ChartBarLine(TimeSpan.Zero, true)]);
        var battle = new AiBattleProgress(chart, TaikoCourse.Oni);
        bool? shown = null;
        battle.ResultShown += (_, full) => shown = full;
        TaikoPlayResult[] lanes = [new(TaikoCourse.Oni, 0, 1 - misses, 0, misses, 1 - misses, 0, 0, true),
            new(TaikoCourse.Oni, 0, 1, 0, 0, 1, 0, 0, true)];
        for (var time = TimeSpan.Zero; shown is null && time < TimeSpan.FromSeconds(60); time += TimeSpan.FromMilliseconds(100))
            battle.Advance(time, lanes);
        Assert.Equal(fullCombo, shown);
    }
}
