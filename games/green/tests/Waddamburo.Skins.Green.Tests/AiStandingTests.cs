using Waddamburo.Game.Gameplay;

namespace Waddamburo.Skins.Green.Tests;

public sealed class AiStandingTests
{
    [Fact]
    public void ARankUpShowsOnlyForARankedBattleThatTookTheRankUp()
    {
        // session-ai-battle-10: rank 1 with 7 points, a win worth 2 takes it to rank 2, 15 short of rank 3.
        var numbers = new AiResultNumbers(1, 2, 6, 2, false, false, 8, 1, 3) { PointsToNextRankAfter = 15 };
        Assert.True(AiStanding.RanksUp(numbers));
        Assert.False(AiStanding.RanksUp(numbers with { RankAfter = 1 }));
        Assert.False(AiStanding.RanksUp(numbers with { ShowProgress = false }));
    }

    [Theory]
    // session-ai-battle-9: the first win; -4: the tenth; -10: the second (no reward, rank-up instead).
    [InlineData(0, true, true)]
    [InlineData(9, true, true)]
    [InlineData(1, true, false)]
    [InlineData(0, false, false)]
    public void RewardComesAtTheRewardWins(int winsBefore, bool won, bool shown) =>
        Assert.Equal(shown, AiStanding.Rewards(new AiResultNumbers(1, 1, 0, 0, false, false, 8, winsBefore, 0), won));

    [Theory]
    // ghostinfo.xml: subid 1 at 1 win (title AIバトル初勝利!), 2 at 3 (song), 4 at 10, 5 at 20.
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(10, 4)]
    [InlineData(20, 5)]
    [InlineData(0, 0)]
    public void RewardNamesAreGhostinfoSubids(int wins, int subid) => Assert.Equal(subid, AiStanding.RewardNumber(wins));

    [Fact]
    public void SectionBestsRankLikeTheMovieAndRoundTrip()
    {
        AiSectionCounts best = new(10, 40, 1, 16);
        Assert.True(new AiSectionCounts(11, 0, 9, 0).Beats(best)); // more 良 first
        Assert.True(new AiSectionCounts(10, 41, 9, 0).Beats(best)); // then more 可
        Assert.True(new AiSectionCounts(10, 40, 0, 0).Beats(best)); // then fewer 不可
        Assert.True(new AiSectionCounts(10, 40, 1, 17).Beats(best)); // then more 連打
        Assert.False(best.Beats(best));
        Assert.False(new AiSectionCounts(9, 99, 0, 99).Beats(best));
        AiSectionCounts[] sections = [best, new(4, 65, 1, 0) { Score = 12_300 }];
        Assert.Equal(sections, AiSectionCounts.Parse(AiSectionCounts.Format(sections)));
        Assert.Null(AiSectionCounts.Parse("1,2,3"));
    }
}
