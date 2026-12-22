using Waddamburo.Game.Gameplay;

namespace Waddamburo.Skins.Green.Tests;

public sealed class AiStandingBindingTests
{
    private static string calls(AiStandingBinding binding) => string.Join(" ", binding.Setup.Select(static call =>
        $"{call.Name}({string.Join(",", call.Arguments.Select(static value => value.Kind == Waddamburo.Lumen.Runtime.LumenHostValueKind.Boolean ? value.AsBoolean().ToString() : value.AsNumber().ToString(System.Globalization.CultureInfo.InvariantCulture)))})"));

    [Fact]
    public void RankUpSendsTheTracedNumbers()
    {
        // session-ai-battle-10: rank 1 with 7 points, a win worth 2 takes it to rank 2, 15 short of rank 3.
        var numbers = new AiResultNumbers(1, 2, 6, 2, false, false, 8, 1, 3) { PointsToNextRankAfter = 15 };
        Assert.True(AiStandingBinding.RanksUp(numbers));
        Assert.Equal("SetPlayerJoin(True,False) SetRankNumber(1,2,False) SetNextRankNumber(15)",
            calls(AiStandingBinding.RankUp(numbers, null)));
        Assert.False(AiStandingBinding.RanksUp(numbers with { RankAfter = 1 }));
        Assert.False(AiStandingBinding.RanksUp(numbers with { ShowProgress = false }));
    }

    [Theory]
    // session-ai-battle-9: the first win; -4: the tenth; -10: the second (no reward, rank-up instead).
    [InlineData(0, true, true, "SetWinNumber(1,False) SetNextRewardNumber(2)")]
    [InlineData(9, true, true, "SetWinNumber(10,False) SetNextRewardNumber(10)")]
    [InlineData(1, true, false, null)]
    [InlineData(0, false, false, null)]
    public void RewardComesAtTheRewardWins(int winsBefore, bool won, bool shown, string? setup)
    {
        var numbers = new AiResultNumbers(1, 1, 0, 0, false, false, 8, winsBefore, 0);
        Assert.Equal(shown, AiStandingBinding.Rewards(numbers, won));
        if (setup is not null)
            Assert.Equal($"SetPlayerJoin(True,False) {setup}", calls(AiStandingBinding.Reward(winsBefore + 1, null)));
    }

    [Fact]
    public void RewardNamesAreGhostinfoSubids()
    {
        // ghostinfo.xml: subid 1 at 1 win (title AIバトル初勝利!), 2 at 3 (song), 4 at 10, 5 at 20.
        Assert.Equal("dummy_get_reward_name=ai-reward:get:1 dummy_next_reward_name=ai-reward:next:2",
            fills(AiStandingBinding.Reward(1, null)));
        Assert.Equal("dummy_get_reward_name=ai-reward:get:4 dummy_next_reward_name=ai-reward:next:5",
            fills(AiStandingBinding.Reward(10, null)));
        Assert.Equal("dummy_reward_name=ai-reward:next:1", fills(AiStandingBinding.Remind(AiBattlePanels.NewPlayer, null)));
    }

    private static string fills(AiStandingBinding binding) => string.Join(" ", binding.Fills.Select(static fill => $"{fill.Slot}={fill.Art.Value}"));
}
