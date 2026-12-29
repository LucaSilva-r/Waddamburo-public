using Waddamburo.Skins.Nijiiro.Interpreter;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroSceneSyncTests
{
    [Fact]
    public void ResultsWaitForTheFinalState()
    {
        var globals = new LuaTable();
        Assert.False(NijiiroLuaScreen.IsWaitingForNextScene(globals));
        var state = new LuaTable { ["state_"] = "UpdateScore" };
        globals["Main"] = new LuaTable { ["m_State"] = state };
        Assert.False(NijiiroLuaScreen.IsWaitingForNextScene(globals));
        state["state_"] = "WaitNextScene";
        Assert.True(NijiiroLuaScreen.IsWaitingForNextScene(globals));
    }

    [Fact]
    public void TheAttractShowsItsNoticesOnceThenTakesTurns()
    {
        var shown = Enumerable.Range(0, 7).Aggregate(new List<int> { 0 }, static (list, _) => [.. list, Frontends.NijiiroSceneFlow.NextAttract(list[^1])]);
        Assert.Equal([0, 1, 2, 3, 4, 3, 4, 3], shown);
    }

    [Fact]
    public void AHelpingHandTurnsBadHitsIntoGoodOnes()
    {
        var easy = Waddamburo.Game.Gameplay.TaikoJudgementWindows.ForCourse(Waddamburo.Catalog.TaikoCourse.Easy);
        var bad = easy.Miss;
        Assert.Equal(Waddamburo.Game.Gameplay.TaikoHitResult.Miss, easy.ResultFor(bad));
        Assert.Equal(Waddamburo.Game.Gameplay.TaikoHitResult.Good, easy.Forgiving().ResultFor(bad));
        Assert.Null(easy.Forgiving().ResultFor(bad + TimeSpan.FromMilliseconds(1)));
    }
}
