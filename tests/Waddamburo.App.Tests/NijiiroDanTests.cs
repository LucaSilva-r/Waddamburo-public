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
    public void DanResultUsesSongDeltasAndSeparateGaugeAndExamRows()
    {
        var globals = new LuaTable { ["Cabinet"] = new LuaTable() };
        var song = new DanCourseSong("demo", 3, "Example", 100, []);
        DanCourse course = new(7, "五級", "", [new("soul_gauge", [90], [95]), new("bads", [20], [15]),
            new("goods", [70, 80, 90], [80, 90, 100])], [song, song, song]);
        DanProgress first = new(40, 72, 20, 8, 40, 15, 123000);
        DanProgress total = new(60, 120, 35, 21, 45, 50, 222000);
        NijiiroLuaScreen.InstallDanResult(globals, new(course, [new(0, 3, 5, default) { MaxCombo = 40 }, new(0, 3, 6, default) { MaxCombo = 25 }], 2, total, 0) { SongEnds = [first] });

        Assert.Equal("90% or higher", NijiiroLuaScreen.DanTarget(course, "requirement_soul_gauge", null));
        Assert.Equal("Less than 20", NijiiroLuaScreen.DanTarget(course, "requirement_less_than_1_1", null));
        Assert.Equal("80以上", NijiiroLuaScreen.DanTarget(course, "requirement_or_higher_2_2",
            new Dictionary<string, string> { ["requirement_or_higher_pre"] = "%s以上" }));
        Assert.Equal("demo", globals["g_songTitle_"].Table![1].String);
        Assert.Equal(25, globals["g_maxComboNum_"].Table![2].Number);
        Assert.Equal(99000, globals["g_totalScore_"].Table![2].Number);
        Assert.Equal(0, globals["g_totalScore_"].Table![3].Number);
        Assert.True(globals["g_unreach_"].Table![3].IsTruthy);
        Assert.Equal(45, globals["g_gaugeBorder_"].Number);
        Assert.Equal(4, globals["g_odaiClearType_"].Table![1].Number);
        Assert.Equal(21, globals["g_odaiNum_"].Table![1].Table![1].Number);
        Assert.Equal(48, globals["g_odaiNum_"].Table![2].Table![2].Number);
        Assert.Equal(0, globals["g_odaiClearType_"].Table![3].Number);
    }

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
        Assert.Equal(3, board["songs"].Table![1].Table!["course"].Number); // hard, counted from 1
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
        panel.State("dan.gauge", LumenHostValue.FromNumber(92));
        panel.Item("dan.exam.type", 1, LumenHostValue.FromString("hits"));
        panel.Item("dan.exam.target", 1, LumenHostValue.FromNumber(100));
        panel.Update();
        player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal((1, false), player.InstanceFrame("gauge_mc"));
        Assert.Equal((0, false), player.InstanceFrame("main/gage1"));
        Assert.Equal((1, false), player.InstanceFrame("main/gage2"));
    }

    [Fact]
    public void AFinishedSongMovesToItsSmallBarBeforeTheNextOneIsCounted()
    {
        const string movie = """
            {
              "format":1, "root":"root",
              "sprites":{
                "digit":{"frames":400,"labels":{"none":0,"num3":100,"num5":200},"layers":[]},
                "front":{"frames":1,"layers":[{"character":"digit","name":"digit7","keys":[{"frame":0}]}]},
                "num":{"frames":1,"layers":[{"character":"front","name":"score_front_mc","keys":[{"frame":0}]}]},
                "small":{"frames":1,"layers":[{"character":"num","name":"score_gauge_num_mc","keys":[{"frame":0}]}]},
                "songs":{"frames":100,"labels":{"1st":5,"1st_end":10,"2nd_start":75},"layers":[
                  {"character":"num","name":"score_gauge_num_mc","keys":[{"frame":0}]},
                  {"character":"small","name":"score_gauge_s1_mc","keys":[{"frame":0}]}
                ]},
                "row":{"frames":2,"labels":{"01":0,"none":1},"layers":[{"character":"songs","name":"score_01_mc","keys":[{"frame":0}]}]},
                "panel":{"frames":1,"layers":[{"character":"row","name":"gage1","keys":[{"frame":0}]}]},
                "root":{"frames":1,"layers":[{"character":"panel","name":"main","keys":[{"frame":0}]}]}
              }
            }
            """;
        var definition = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(definition.Value, 1920, 1080);
        player.Advance(LumenInputSnapshot.Empty);
        var panel = new NijiiroDanPanel(player, null, player, null, null);
        int digit(string bar) => player.InstanceFrame($"main/gage1/score_01_mc/{bar}score_gauge_num_mc/score_front_mc/digit7")!.Value.Frame / 100;
        void tick(int ticks)
        {
            for (; ticks > 0; ticks--)
            {
                panel.Update();
                player.Advance(LumenInputSnapshot.Empty);
            }
        }
        panel.State("dan.exam.count", LumenHostValue.FromNumber(1));
        panel.State("dan.song", LumenHostValue.FromNumber(1));
        panel.Item("dan.exam.type", 0, LumenHostValue.FromString("oks"));
        panel.Item("dan.exam.perSong", 0, LumenHostValue.FromBoolean(true));
        panel.Item("dan.exam.target", 0, LumenHostValue.FromNumber(4));
        panel.Item("dan.exam.value", 0, LumenHostValue.FromNumber(1));
        tick(1);
        Assert.Equal(1, digit("")); // "Less than 4" with one made: 3 left

        panel.State("dan.song", LumenHostValue.FromNumber(2));
        panel.Item("dan.exam.target", 0, LumenHostValue.FromNumber(5));
        panel.Item("dan.exam.value", 0, LumenHostValue.FromNumber(0));
        tick(5);
        Assert.Equal((1, 1), (digit("score_gauge_s1_mc/"), digit("")));
        tick(80);
        Assert.Equal((1, 2), (digit("score_gauge_s1_mc/"), digit("")));
    }
}
