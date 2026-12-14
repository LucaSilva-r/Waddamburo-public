using Waddamburo.Game.Dan;
using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro.Lua;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Tests;

public sealed class NijiiroDanTests
{
    [Fact]
    public void GreenBoardsKeepRankOrderAndPutEarlierRanksWithExtras()
    {
        static DanCourseStatus board(string name)
        {
            var song = new DanCourseSong("demo", 1, "Example", 10, []);
            var missing = new DanSongStatus(song, DanSongState.Missing, null);
            return new(new(1, name, name, [], [song, song, song]), [missing, missing, missing]);
        }

        var boards = NijiiroLuaScreen.DanBoards([board("六級"), board("達人"), board("五級"), board("Bonus")]);
        Assert.Equal(["五級", "達人", "六級", "Bonus"], boards.Select(b => b.Course.Name));
        Assert.All(boards, b => Assert.False(b.Playable));
    }

    [Fact]
    public void DanScriptReadsOneBasedSongsAndExamTypes()
    {
        var lua = new LuaState();
        var cabinet = new LuaTable();
        lua.Globals["Cabinet"] = cabinet;
        var records = new LuaTable();
        var song = new DanCourseSong("demo", 2, "Example", 10, []);
        var track = new DanSongStatus(song, DanSongState.Missing, null);
        DanCourse course = new(7, "Example", "hash", [new("soul_gauge", [90], [95]), new("bads", [3, 2, 1], [1, 1, 1])],
            [song, song, song]);
        NijiiroLuaScreen.InstallDan(lua.Globals, records, [new(course, [track, track, track])],
            new(new Dictionary<string, string>(), [new(123, "demo", 0, [1, 2, 3], [], false, "")]),
            new Dictionary<string, int> { ["hash"] = 2 });
        var board = lua.Call(cabinet["DaniInfo"], 1)[0].Table!;
        Assert.Equal(2, records["normal_rank"].Table![1].Number);
        Assert.Equal(123, board["songs"].Table![3].Table!["uid"].Number);
        Assert.Equal(2, board["songs"].Table![1].Table!["course"].Number);
        var exam = board["borders"].Table![2].Table!;
        Assert.Equal(lua.Globals["NormaType"].Table!["kBadNum"], exam["cond_type"]);
        Assert.False(exam["is_gothrough"].IsTruthy);
    }

    [Fact]
    public void DojoKeepsTheAuthoredLayerOrderAndExamOrigin()
    {
        var scene = NijiiroGameplayScene.Create(new("dojo"), new Dictionary<int, (string, float, float)>
        {
            [33] = ("sky", 0, 0), [34] = ("backdrop", 0, 0), [36] = ("panel", 600, 450),
            [35] = ("rank", 0, 0), [10] = ("lane", 0, 240), [37] = ("gauge", 0, 0),
            [38] = ("card", 0, 240),
        });
        Assert.Equal(["donbg", "bg_nomal", "dani_enso", "dan_rank", "lane", "gage_don_1p_dani", "between"],
            scene.Layers.Take(7).Select(layer => layer.MovieId));
        Assert.Equal(400f, scene.Layers[2].Transform.X);
        Assert.Equal(300f, scene.Layers[2].Transform.Y);
        Assert.All(scene.Layers.Take(7), layer => Assert.NotNull(GameplaySceneComposition.Depth(layer.MovieId)));
    }

    [Fact]
    public void GaugeUsesItsOwnBorderAndLeavesTheFirstRowForHits()
    {
        const string movie = """
            {
              "format":1, "root":"root",
              "sprites":{
                "gauge":{"frames":2,"labels":{"border_46":1},"layers":[]},
                "row":{"frames":2,"labels":{"all":0,"none":1},"layers":[]},
                "panel":{"frames":1,"layers":[
                  {"character":"row","name":"gage1","keys":[{"frame":0}]},
                  {"character":"row","name":"gage2","keys":[{"frame":0}]}
                ]},
                "root":{"frames":1,"layers":[
                  {"character":"panel","name":"main","keys":[{"frame":0}]},
                  {"character":"gauge","name":"gauge_mc","keys":[{"frame":0}]}
                ]}
              }
            }
            """;
        var definition = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(definition.Value, 1920, 1080);
        player.Advance(LumenInputSnapshot.Empty);
        var panel = new NijiiroDanPanel(player, null, player, null, null);
        panel.State("dan.exam.count", LumenHostValue.FromNumber(2));
        panel.Item("dan.exam.type", 0, LumenHostValue.FromString("soul_gauge"));
        panel.Item("dan.exam.target", 0, LumenHostValue.FromNumber(92));
        panel.Item("dan.exam.type", 1, LumenHostValue.FromString("hits"));
        panel.Item("dan.exam.target", 1, LumenHostValue.FromNumber(100));
        panel.Update();
        player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal((1, false), player.InstanceFrame("gauge_mc"));
        Assert.Equal((0, false), player.InstanceFrame("main/gage1"));
        Assert.Equal((1, false), player.InstanceFrame("main/gage2"));
    }
}
