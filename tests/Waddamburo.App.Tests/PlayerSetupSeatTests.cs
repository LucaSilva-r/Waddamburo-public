using Waddamburo.App.Home;
using Waddamburo.Game.Scores;
using Waddamburo.Platform.Sdl;
using Waddamburo.Services.Scores;

namespace Waddamburo.App.Tests;

/// <summary>Who's playing? where a free drum sits down first and everybody seated is waited for (Nijiiro's entry).</summary>
public sealed class PlayerSetupSeatTests
{
    private static PlayerSetupFlow Setup(List<bool[]> started)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var flow = new PlayerSetupFlow(AccountBook.Load(folder), null, false, static _ => null, folder) { SeatFirst = true, IdleOnGuest = true };
        flow.Confirmed += (_, playing) => started.Add(playing);
        return flow;
    }

    [Fact]
    public void AFreeDrumsFirstHitOnlySitsDownAndTheStartWaitsForIt()
    {
        var started = new List<bool[]>();
        using var flow = Setup(started);
        flow.Open(0, touched: false);
        flow.InputEnabled = true;
        flow.Press(1, "don");
        Assert.False(flow.Columns()[1].Waiting);
        Assert.False(flow.Columns()[1].Ready);
        flow.Press(0, "don");
        Assert.True(flow.Columns()[0].Ready);
        Assert.Empty(started);
        flow.Press(1, "don");
        Assert.Equal([true, true], Assert.Single(started));
    }

    [Fact]
    public void TheStartersFirstHitChoosesAndADrumLeftAloneHoldsNobodyForever()
    {
        var started = new List<bool[]>();
        using var flow = Setup(started);
        flow.Open(0, touched: false);
        flow.InputEnabled = true;
        flow.Press(1, "left");
        flow.Press(0, "don");
        for (var tick = 1; tick < PlayerSetupFlow.IdleTicks; tick++)
            flow.Tick(SdlKeyboardSnapshot.Empty);
        Assert.Empty(started);
        flow.Tick(SdlKeyboardSnapshot.Empty);
        Assert.Single(started);
    }

    [Fact]
    public void WhoeverIsInAlreadyStaysLockedInWhenAnotherDrumJoins()
    {
        var started = new List<bool[]>();
        using var flow = Setup(started);
        flow.Reopen([null, null], [0, 1], ready: 0);
        flow.InputEnabled = true;
        Assert.True(flow.Columns()[0].Ready);
        Assert.False(flow.Columns()[1].Ready);
        flow.Press(1, "don");
        Assert.Equal([true, true], Assert.Single(started));
    }
}
