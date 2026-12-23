using Waddamburo.Catalog;
using Waddamburo.Game.Scores;

namespace Waddamburo.Game.Tests;

public sealed class TaikoPerformanceTests
{
    /// <summary>The port gave osu!lazer 2026.1204.0's own numbers on 3,182 real charts (18,789 plays); these pin it there.</summary>
    [Fact]
    public void NumbersStayWhereTheyMatchedOsu()
    {
        var notes = pattern(speed: 1);
        var rated = TaikoPerformance.Rate(notes, 24.5);
        Assert.Equal(4.8442, rated.Stars, 4);
        Assert.Equal(347.88, TaikoPerformance.Points(rated, 24.5, notes.Count, 0, 0), 2);
        Assert.Equal(209.81, TaikoPerformance.Points(rated, 24.5, notes.Count - 60, 50, 10), 2);
    }

    [Fact]
    public void HarderNotesAndBetterHitsAreWorthMore()
    {
        var (slow, fast) = (TaikoPerformance.Rate(pattern(1), 25), TaikoPerformance.Rate(pattern(1.5), 25));
        Assert.True(fast.Stars > slow.Stars);
        double points(int good, int miss) => TaikoPerformance.Points(fast, 25, 600 - good - miss, good, miss);
        Assert.True(points(0, 0) > points(20, 0));
        Assert.True(points(20, 0) > points(0, 20));
        Assert.True(TaikoPerformance.Points(slow, 25, 600, 0, 0) < points(0, 0));
    }

    [Fact]
    public void BrokenChartsAreWorthNothingRatherThanNotANumber()
    {
        Assert.Equal(0, TaikoPerformance.Points(TaikoPerformance.Rate([], 25), 25, 0, 0, 0));
        Assert.Equal(0, TaikoPerformance.Points(TaikoPerformance.Rate([new(0, false, 120), new(1e12, true, 120), new(2e12, true, 120)], 25), 25, 3, 0, 0));
        var chord = TaikoPerformance.Rate([.. Enumerable.Repeat(new TaikoPerformance.RatedNote(1000, false, 120), 50)], 25);
        Assert.True(double.IsFinite(TaikoPerformance.Points(chord, 25, 50, 0, 0)));
    }

    [Fact]
    public void ABranchedChartsMostIsItsBestRoute()
    {
        static PlayableChart chart(params PlayableHitObject[] notes) => new(new ChartKey(new SongKey(SongSourceKind.Tja, "s"), "c"),
            TimeSpan.Zero, TimeSpan.FromSeconds(120), notes, [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)], [new ChartScrollPoint(TimeSpan.Zero, 1)], [new ChartEffectPoint(TimeSpan.Zero, false)], []);
        static PlayableHitObject[] route(int count, ChartBranch? branch) => [.. Enumerable.Range(0, count).Select(index =>
            new PlayableHitObject(TimeSpan.FromMilliseconds(1000 + index * (40000.0 / count)), index % 3 == 0 ? PlayableNoteKind.Ka : PlayableNoteKind.Don) { Branch = branch })];
        var window = TimeSpan.FromMilliseconds(25);
        PlayableHitObject[] notes = [.. route(100, ChartBranch.Normal), .. route(400, ChartBranch.Expert), .. route(300, ChartBranch.Master)];
        var branched = chart([.. notes.OrderBy(static note => note.StartTime)])
            with { Branching = new ChartBranching([], default) };
        Assert.Equal(TaikoPerformance.Max(chart(route(400, null)), window), TaikoPerformance.Max(branched, window), 6);
    }

    /// <summary>600 notes in changing rhythms and colours.</summary>
    private static List<TaikoPerformance.RatedNote> pattern(double speed)
    {
        var (time, seed) = (1000.0, 7);
        var notes = new List<TaikoPerformance.RatedNote>();
        for (var i = 0; i < 600; i++)
        {
            seed = (seed * 1103 + 12345) % 65536;
            notes.Add(new(time, seed % 5 < 2, 180 * speed));
            time += (i % 16 < 12 ? 100 : i % 16 < 14 ? 200 : 67) / speed;
        }
        return notes;
    }
}
