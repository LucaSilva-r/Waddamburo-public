using Waddamburo.App.Frontends;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroAiResultTests
{
    private static readonly AiBattleOutcome Battle = new([
        new(true, new(10, 0, 0, 2), default), new(false, new(5, 3, 0, 0), default), new(true, new(5, 3, 1, 0), default)])
    {
        ScoresAt = [1000, 2500, 3000],
    };

    // Green's traced battles: 1-2 AI-Don needs one more, 2-2 both do, 2-1 has no line of its own, the last has none.
    [Theory]
    [InlineData("1", "section_win")]
    [InlineData("10", "section_lose")]
    [InlineData("100", "section_ai_reach")]
    [InlineData("011", "section_win")]
    [InlineData("0110", "section_match")]
    [InlineData("1000", "section_lose")]
    [InlineData("01100", null)]
    public void DonchanSpeaksAtASectionsEnd(string sections, string? voice) =>
        Assert.Equal(voice, NijiiroAiBattleMovies.SectionVoice([.. sections.Select(static won => won == '1')], 5));

    [Fact]
    public void SectionScoresAddUpToTheSongs()
    {
        var result = NijiiroAiResult.Of(Battle, 3200, skipped: false, wins: 2);
        Assert.Equal([1000, 1500, 700], result.Scores);
        Assert.True(result.Won);
        Assert.Equal(10, result.NextRewardWins);
    }

    private static readonly NijiiroReward[] Rewards = [new(1, 0, 781, "syougou_781", 4), new(2, 6, 954, "song_x"),
        new(10, 0, 782, "syougou_782", 4), new(25, 4, 127, "costume_puchi_127"), new(50, 5, 153, "costume_kigurumi_153")];

    [Fact]
    public void AWinHandsOutTheRewardsNotSeenYetAFewAtATime()
    {
        int[] given(int wins, int seen, bool won = true) =>
            [.. (NijiiroAiResult.Of(Battle, 3200, false, wins: wins) with { Won = won }).WithRewards(Rewards, seen).Rewards.Select(static reward => reward.Wins)];
        Assert.Equal([10], given(10, 2));
        Assert.Empty(given(11, 10));
        Assert.Empty(given(10, 2, won: false));
        Assert.Equal([1, 2, 10], given(60, 0)); // wins from before, on another frontend
        Assert.Equal([25, 50], given(61, 10));

        var ai = NijiiroAiResult.Of(Battle, 3200, false, wins: 25).WithRewards(Rewards, 2);
        var globals = new LuaTable();
        NijiiroLuaScreen.InstallAiResultGlobals(globals, null, [new NijiiroEnsoResult("a", 3, 3200, 20, 6, 1, 15, 2, 45, true) { Ai = ai }]);
        Assert.Equal(2, globals["g_aiGetRewardNum"].Number);
        Assert.Equal(4, globals["g_aiRewardValue"].Table![1].Number); // the title's plate
        Assert.Equal(127, globals["g_aiRewardValue"].Table![2].Number);
        Assert.Equal("costume_kigurumi_153", globals["g_aiRewardNoticeNameKey"].Table![1].String);
    }

    [Fact]
    public void ASongsRewardsGoIntoTheListsTheResultsAlreadyHold()
    {
        var play = new NijiiroEnsoResult("a", 3, 3200, 20, 6, 1, 15, 2, 45, true);
        var globals = new LuaTable();
        NijiiroLuaScreen.InstallResultGlobals(globals, null, play);
        Assert.True(globals["g_rewardTokenId1p"].Table![0].IsNil); // nothing asked: the results do not stop for rewards
        NijiiroLuaScreen.InstallResultGlobals(globals, null, play with { Second = play with { RewardsExpected = true } });
        Assert.True(globals["g_rewardTokenId1p"].Table![0].IsNil);
        Assert.Equal(-1, globals["g_rewardTokenId2p"].Table![0].Number);

        var (names, count) = (globals["g_rewardNameKey2p"].Table!, globals["g_getRewardNum"].Table!);
        NijiiroLuaScreen.SetRewards(globals, 1, [new(0, 0, 836, "syougou_836", 3), new(0, 5, 154, "costume_kigurumi_154")]);
        Assert.Equal("costume_kigurumi_154", names[2].String);
        Assert.Equal((0, 2), (count[1].Number, count[2].Number));
        Assert.Equal(3, globals["g_rewardValue2p"].Table![1].Number); // the title's plate
        Assert.Equal(154, globals["g_rewardValue2p"].Table![2].Number);
        Assert.Equal(-1, globals["g_rewardTokenId2p"].Table![2].Number);
    }

    [Fact]
    public void AnotherLibrarysSongBringsItsTitle()
    {
        var play = new NijiiroEnsoResult("a", 3, 3200, 20, 6, 1, 15, 2, 45, true) { Ai = NijiiroAiResult.Of(Battle, 3200, false) };
        var globals = new LuaTable();
        NijiiroLuaScreen.InstallAiResultGlobals(globals, null, [play, play with { SongId = "b", Title = "My: Song" }, play with { SongId = "c", Title = "My: Song" }]);
        var words = globals["g_totalSongName_"].Table!;
        Assert.Equal("song_a", words[1].String);
        Assert.Null(NijiiroEnsoResult.TitleOf("song_a"));
        Assert.Equal("My: Song", NijiiroEnsoResult.TitleOf(words[2].String!));
        Assert.NotEqual(words[2].String, words[3].String); // two songs of one title stay two
        NijiiroLuaScreen.InstallResultGlobals(globals, null, play with { Title = "My: Song" });
        Assert.Equal("My: Song", NijiiroEnsoResult.TitleOf(globals["g_songTitle"].String!));
    }

    [Fact]
    public void ARewardIsWornUntilTheProfilesOwnChanges()
    {
        var path = Path.GetTempFileName();
        File.Delete(path);
        try
        {
            var own = new ScoreProfile(7, "Don") { Title = "mine", TitlePlate = 2, Look = NijiiroLuaScreen.DefaultLook with { Costume = [0, 3, 4, 0, 5] } };
            var rewards = new NijiiroRewards(path);
            rewards.SetSeen(7, 25);
            var worn = rewards.Wear(rewards.Wear(own, 781, "Ver.1.0", 4), [153, 0, 0, 0, 0], 1);
            Assert.Equal(("Ver.1.0", 4, 153), (worn.Title, worn.TitlePlate, worn.Look!.Costume[0]));

            rewards = new NijiiroRewards(path); // another start of the game
            Assert.Equal(25, rewards.Seen(own));
            Assert.Equal(40, rewards.Seen(own with { NijiiroRewardsSeen = 40 })); // handed out on another machine
            var dressed = rewards.Apply(own);
            Assert.Equal(("Ver.1.0", 4, 153), (dressed.Title, dressed.TitlePlate, dressed.Look!.Costume[0]));
            Assert.Same(dressed, rewards.Apply(dressed));
            Assert.Same(own.Look, rewards.Apply(own with { Baid = 8 }).Look);

            // A title tried on and declined leaves the one worn before it.
            Assert.Equal("Ver.1.0", rewards.Wear(rewards.Wear(dressed, 782, "Ver.1.1", 4), 0, "Ver.1.0", 4).Title);
            Assert.Equal("Ver.1.0", rewards.Apply(own).Title);

            // The server refuses the costume (its win is not verified yet): that waits, for a day at most.
            var now = DateTimeOffset.UnixEpoch;
            var sent = rewards.Unsent(own)!;
            Assert.Equal((25, 781, 1), (sent.Seen, sent.Title!.Id, sent.Costume!.Preset));
            rewards.Sent(7, sent, ["costume"], now);
            sent = rewards.Unsent(own)!;
            Assert.Null(sent.Title);
            Assert.Equal(153, rewards.Apply(own).Look!.Costume[0]);
            rewards.Sent(7, sent, ["costume"], now.AddDays(2));
            Assert.Null(rewards.Unsent(own));
            Assert.NotNull(rewards.Unsent(own with { NijiiroRewardsSeen = 10 })); // the count is still to go
            rewards.Wear(rewards.Wear(own, 781, "Ver.1.0", 4), [153, 0, 0, 0, 0], null);

            // A new title on the profile is newer than the reward; the costume stays.
            var changed = rewards.Apply(own with { Title = "new" });
            Assert.Equal(("new", 153), (changed.Title, changed.Look!.Costume[0]));
            Assert.Equal("mine", rewards.Apply(own).Title);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ASkippedSongLosesEverySection()
    {
        var result = NijiiroAiResult.Of(new([new(true, new(9, 0, 0, 0), default)]) { Planned = 5, ScoresAt = [900] }, 900, skipped: true);
        Assert.Equal(5, result.Sections.Count);
        Assert.All(result.Sections, static section => Assert.Equal(default, section));
        Assert.False(result.Won);
        Assert.False(result.PlayedToEnd);
        Assert.Null(result.Wins);
    }

    [Fact]
    public void TheScriptsReadTheSectionsAndTheCreditsSongs()
    {
        var play = new NijiiroEnsoResult("a", 3, 3200, 20, 6, 1, 15, 2, 45, true, LastSong: true) { Ai = NijiiroAiResult.Of(Battle, 3200, false, wins: 9) };
        var globals = new LuaTable();
        NijiiroLuaScreen.InstallAiResultGlobals(globals, null, [play, play]);
        Assert.Equal(1, globals["g_result_"].Number);
        Assert.Equal([3, 2, 1], Enumerable.Range(1, 3).Select(index => (int)globals["g_sectionCrown_"].Table![index].Number));
        Assert.Equal(2, globals["g_maxSongCount_"].Number);
        Assert.Equal(700, globals["g_totalSectionTotalScore_"].Table![2].Table![3].Number);
    }
}
