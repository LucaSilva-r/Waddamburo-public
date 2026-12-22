using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroSceneSyncTests
{
    [Fact]
    public void EachOpenPopulatesTheCurrentGenreBeforeTheSceneReadsIt()
    {
        var lua = new LuaState();
        var main = new LuaTable();
        lua.Globals["SongSelectAllMain"] = main;
        main["OpenGenreFolder"] = new LuaHostFunction("open", c =>
        {
            Assert.Same(main, c.Table(0));
            c.Return(lua.Globals["selectedSongNum"]);
            c.Return(c[1]);
        });
        NijiiroLuaScreen.BindFolderOpen(lua.Globals, genre =>
            lua.Globals["selectedSongNum"] = genre == "first" ? 2 : 0);

        lua.Globals["genreIdStr"] = "first";
        var results = lua.Call(main["OpenGenreFolder"], main, 7);
        Assert.Equal(2, results[0].Number);
        Assert.Equal(7, results[1].Number);
        lua.Globals["genreIdStr"] = "empty";
        Assert.Equal(0, lua.Call(main["OpenGenreFolder"], main, 8)[0].Number);
    }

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
