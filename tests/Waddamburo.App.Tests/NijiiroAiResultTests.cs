using Waddamburo.Game.Gameplay;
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
