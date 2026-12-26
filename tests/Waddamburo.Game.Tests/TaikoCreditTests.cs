using Waddamburo.Game.Flow;

namespace Waddamburo.Game.Tests;

public sealed class TaikoCreditTests
{
    [Fact]
    public void AiDonsMoodStaysForTheCreditAndIsDrawnAgainWithTheNext()
    {
        var credit = new CreditState();
        var seen = new HashSet<int>();
        for (var i = 0; i < 200; i++)
        {
            credit.SongsPlayed = 0;
            var mood = credit.AiMood;
            credit.SongsPlayed++;
            Assert.Equal(mood, credit.AiMood);
            seen.Add(mood);
        }
        Assert.Equal([1, 2, 3, 4, 5], seen.Order());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void EveryConfiguredStageIsPlayableBeforeTheCreditEnds(int songs)
    {
        var settings = Waddamburo.Game.Flow.ArcadeSettings.Parse($"songs_per_session = {songs}");
        for (var stage = 1; stage <= songs; stage++)
        {
            Assert.Equal(stage == songs ? TaikoCreditNext.End : TaikoCreditNext.NextSong,
                TaikoCredit.Next(stage, [true], settings.SongsPerSession));
            Assert.Equal(stage == songs ? TaikoCreditNext.End : TaikoCreditNext.NextSong,
                TaikoCredit.Next(stage, [true, true], settings.SongsPerSession));
        }
    }

    [Theory]
    [InlineData(1, "F", 2, TaikoCreditNext.Revival, 2)]  // one player failed the first song
    [InlineData(1, "C", 2, TaikoCreditNext.NextSong, 0)] // traced 0 after a cleared song
    [InlineData(2, "F", 2, TaikoCreditNext.End, 0)]      // last song, cleared or not (traced)
    [InlineData(2, "C", 3, TaikoCreditNext.NextSong, 0)] // a three-song session continues
    [InlineData(1, "F", 1, TaikoCreditNext.Revival, 2)]  // revival even in a one-song session
    [InlineData(1, "FC", 2, TaikoCreditNext.NextSong, 1)] // two players, one failed (traced session9-2p)
    [InlineData(1, "CC", 2, TaikoCreditNext.NextSong, 0)]
    [InlineData(1, "FF", 2, TaikoCreditNext.End, 0)]      // two players: no revival
    [InlineData(2, "CC", 2, TaikoCreditNext.End, 0)]      // traced 0 at the credit's end
    [InlineData(2, "FC", 3, TaikoCreditNext.NextSong, 0)] // "another chance" is for the first song only
    public void PicksWhatFollowsTheResults(int stage, string players, int songs, TaikoCreditNext next, int message)
    {
        bool[] cleared = [.. players.Select(static player => player == 'C')];
        Assert.Equal(next, TaikoCredit.Next(stage, cleared, songs));
        Assert.Equal(message, TaikoCredit.EndMessage(stage, cleared, songs));
    }
}
