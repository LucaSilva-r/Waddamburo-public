using System.Numerics;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Lua;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroDuetTests
{
    [Fact]
    public void DuetSeparatesLanesAndSharesSongAndKusudama()
    {
        var parts = new Dictionary<int, (string, float, float)>
        {
            [20] = ("course", 0, 276), [21] = ("option", 0, 276),
            [24] = ("counter", 0, 0), [25] = ("level", 0, 0), [27] = ("balloon", 0, 0),
            [10] = ("lane", 0, 276), [16] = ("song", 0, 0), [28] = ("shared", 0, 0),
        };
        var second = new Dictionary<int, (string, float, float)>
        {
            [10] = ("lower", 15, 603), [20] = ("course", 0, 615), [21] = ("option", 0, 618),
            [24] = ("counter", 0, 930), [25] = ("level", 0, 390), [27] = ("balloon", 0, 405),
        };
        var layers = NijiiroGameplayScene.Create(new("test"), parts, second).Layers;
        var lower = layers.Where(layer => layer.HostId == GameplaySceneComposition.PlayerTwoHostId)
            .ToDictionary(layer => layer.MovieId);
        Assert.Equal("lower.nulm", lower["lane"].ArchiveId);
        Assert.Equal(10f, lower["lane"].Transform.X, 3);
        Assert.Equal(402f, lower["lane"].Transform.Y, 3);
        Assert.Equal(410f, lower["course"].Transform.Y, 3);
        Assert.Equal(412f, lower["option"].Transform.Y, 3);
        Assert.Equal(270f, lower["action_fusen_1p"].Transform.Y, 3);
        Assert.Equal(620f, lower["renda_num"].Transform.Y, 3);
        Assert.Equal(260f, lower["branch_effect"].Transform.Y, 3); // each lane has its own Level Up and Down
        Assert.Single(layers, layer => layer.MovieId == "song_info");
        Assert.Single(layers, layer => layer.MovieId == "action_kusudama");
    }

    [Fact]
    public void TheStageGoesUnderDonsStrip()
    {
        var parts = new Dictionary<int, (string, float, float)>
            { [1] = ("strip", 0, 0), [3] = ("stage", 0, 540), [4] = ("clear", 0, 540), [5] = ("dancers", 0, 540), [10] = ("lane", 0, 0) };
        Assert.Equal(["stage.nulm", "clear.nulm", "strip.nulm", "dancers.nulm", "lane.nulm"],
            NijiiroGameplayScene.Create(new("test"), parts).Layers.Take(5).Select(layer => layer.ArchiveId));
    }

    [Fact]
    public void AReversedDonIsSeenFromTheOtherSideUnmirrored()
    {
        static Matrix4x4 from(float x) => Matrix4x4.CreateLookAt(new(x, 0.2f, 1), new(0, 0.175f, 0), Vector3.UnitY);
        var (expected, actual) = (from(0.5332f), SdlDonRenderer.FromOtherSide(from(-0.5332f)));
        foreach (var point in new Vector3[] { new(1, 2, 3), new(-4, 5, 0) })
            Assert.True(Vector3.Distance(Vector3.Transform(point, expected), Vector3.Transform(point, actual)) < 1e-4f);
        Assert.True(actual.GetDeterminant() > 0);
    }

    [Fact]
    public void TheSongsTitleStaysOverTheKusudama() =>
        Assert.Equal(["ball.nulm", "song.nulm", "skip.nulm"], NijiiroGameplayScene.Create(new("test"),
            new Dictionary<int, (string, float, float)> { [28] = ("ball", 0, 0), [16] = ("song", 0, 0), [30] = ("skip", 0, 0) })
            .Layers.Take(3).Select(layer => layer.ArchiveId));

    [Fact]
    public void ASongsMissingDancerFloorIsLeftOut()
    {
        var parts = new Dictionary<int, (string, float, float)> { [2] = ("floor", 0, 0), [3] = ("stage", 0, 0) };
        IReadOnlyDictionary<string, string>[] song = [new Dictionary<string, string> { ["dancerDai"] = "none", ["danceNormalBg"] = "none" }];
        var first = NijiiroGameplayScene.ForSong(parts, null, song, new Dictionary<int, string[]>(), new Random(1), _ => false).First;
        Assert.False(first.ContainsKey(2));
        Assert.Equal("stage", first[3].Path);
    }

    [Theory]
    [InlineData(true, 0, 3), InlineData(true, 40, 4), InlineData(true, 80, 5), InlineData(true, 100, 5)]
    [InlineData(false, 0, 1), InlineData(false, 40, 3), InlineData(false, 80, 5)]
    public void DancersComeWithTheGauge(bool asThree, int gauge, int dancers) =>
        Assert.Equal(dancers, NijiiroLaneMovies.Dancers(asThree, gauge, clear: 80));

    [Fact]
    public void ResultsKeepEachPlayersChartScoreAndCrown()
    {
        var globals = new LuaTable();
        var left = new NijiiroEnsoResult("test", 3, 900000, 500, 0, 0, 500, 20, 50, true, 800000);
        var right = new NijiiroEnsoResult("test", 1, 200000, 100, 20, 30, 40, 10, 10, false, 300000);
        NijiiroLuaScreen.InstallResultGlobals(globals, null, left with { Second = right });
        Assert.Equal(2, globals["g_entryType"].Number);
        void check(string key, int first, int second)
        {
            var values = globals[key].Table!;
            Assert.Equal(first, values[1].Number);
            Assert.Equal(second, values[2].Number);
        }
        check("g_difficulty", 3, 1);
        check("g_totalScore", 900000, 200000);
        check("g_hiscore", 800000, 300000);
        check("g_crown", 3, 0);
        NijiiroLuaScreen.InstallResultGlobals(globals, null, left);
        Assert.Equal(0, globals["g_entryType"].Number);
        check("g_totalScore", 900000, 0);
    }
}
