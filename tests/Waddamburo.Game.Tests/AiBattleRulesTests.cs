using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.Game.Tests;

public sealed class AiBattleRulesTests
{
    // Bar lines every 2 s; notes every second up to lastNote.
    private static PlayableChart chart(int lastNote) => new(
        new ChartKey(new SongKey(SongSourceKind.Stock, "a"), "m"), TimeSpan.Zero, TimeSpan.FromSeconds(lastNote + 10),
        [.. Enumerable.Range(1, lastNote).Select(second => new PlayableHitObject(TimeSpan.FromSeconds(second), PlayableNoteKind.Don))],
        [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)],
        [new ChartScrollPoint(TimeSpan.Zero, 1)],
        [new ChartEffectPoint(TimeSpan.Zero, false)],
        [.. Enumerable.Range(0, lastNote / 2 + 5).Select(bar => new ChartBarLine(TimeSpan.FromSeconds(bar * 2), true))]);

    [Fact]
    public void ALongSongHasFiveSectionsOnBarLines()
    {
        var ends = AiBattleRules.SectionEnds(chart(101));
        Assert.Equal([20, 40, 60, 80], ends[..4].Select(end => end.TotalSeconds));
        Assert.Equal(TimeSpan.FromSeconds(101.5), ends[4]);
    }

    [Fact]
    public void AShortSongHasThree() => Assert.Equal(3, AiBattleRules.SectionEnds(chart(99)).Length);

    [Fact]
    public void AnOldBattleKeepsTheSectionsItWasPlayedWith()
    {
        Assert.Equal(5, AiBattleRules.SectionEnds(chart(80), version: 1).Length);
        Assert.Equal(3, AiBattleRules.SectionEnds(chart(45), version: 1).Length);
        // Won as W L L W W with five sections: judged again with three, the same hits would lose it.
        var inputs = chart(80).HitObjects.Where(static note => note.StartTime.TotalSeconds is < 16 or >= 48)
            .Select(static note => new TaikoReplayInput(TaikoInputAction.LeftDon, note.StartTime)).ToArray();
        AiBattleOutcome judged(int version)
        {
            var battle = new AiBattleSimulation(chart(80), TaikoCourse.Oni, 1, version: version);
            battle.Advance(inputs, battle.End + TimeSpan.FromTicks(1));
            return battle.Outcome;
        }
        Assert.Equal([true, false, false, true, true], judged(1).Sections.Select(static section => section.Won));
        Assert.True(judged(1).Won);
        Assert.False(judged(2).Won);
    }

    [Fact]
    public void TerritoryWeighsGreatsAndGoods()
    {
        Assert.Equal(3 * 59 + 2 * 6, AiBattleRules.Territory(TaikoCourse.Hard, 59, 6)); // wiki: 189
        Assert.Equal(254, AiBattleRules.Territory(TaikoCourse.Oni, 81, 11)); // wiki
    }
}
