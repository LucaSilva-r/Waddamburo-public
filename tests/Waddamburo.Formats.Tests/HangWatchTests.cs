using Waddamburo.Formats.Diagnostics;

namespace Waddamburo.Formats.Tests;

public sealed class HangWatchTests
{
    [Fact]
    public void TellsOnceWhereTheMainThreadStoppedAndOnceThatItGoesOn()
    {
        HangWatch.Beat(1000);
        HangWatch.At("a tick", 1001);
        HangWatch.At("disc.svg", 1200);
        var worker = new Thread(static () => HangWatch.At("a worker's file", 1300));
        worker.Start();
        worker.Join();
        Assert.Null(HangWatch.Check(1000 + HangWatch.HungAfterMs - 1));

        var told = HangWatch.Check(6200)!;
        Assert.Contains("5200 ms. It started, the last one unfinished: a tick (5199 ms ago), disc.svg (5000 ms ago).", told, StringComparison.Ordinal);
        Assert.Null(HangWatch.Check(60_000));

        HangWatch.Beat(60_001);
        Assert.Equal("Hang: the game goes on.", HangWatch.Check(60_002));
        Assert.Null(HangWatch.Check(60_003));
    }

    [Fact]
    public void KeepsTheLastSteps()
    {
        HangWatch.Beat(0);
        for (var step = 0; step < 20; step++)
            HangWatch.At($"s{step}", step);
        var told = HangWatch.Check(10_000)!;
        Assert.DoesNotContain("s11 ", told, StringComparison.Ordinal);
        Assert.Contains("s12 (9988 ms ago), s13", told, StringComparison.Ordinal);
        Assert.Contains("s19 (9981 ms ago).", told, StringComparison.Ordinal);
        HangWatch.Beat(10_001);
        HangWatch.Check(10_002);
    }
}
