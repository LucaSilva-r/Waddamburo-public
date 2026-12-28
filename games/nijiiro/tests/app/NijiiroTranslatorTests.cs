using System.Text.Json.Nodes;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Tests;

/// <summary>Our translators in front of Nijiiro's movies (games/nijiiro/skin: enso, common, loading), on stand-ins with the originals' clips and labels.</summary>
public sealed class NijiiroTranslatorTests
{
    /// <summary>A stand-in's clip: its labels, ten frames each, and the clips on it all along.</summary>
    private sealed record Clip(string[] Labels, params (string Name, Clip Clip)[] Children);

    private static Clip clip(string labels, params (string Name, Clip Clip)[] children) =>
        new(labels.Split(' ', StringSplitOptions.RemoveEmptyEntries), children);

    private static string folder(params string[] parts)
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "games", "nijiiro", "skin"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine([root, "games", "nijiiro", "skin", .. parts]);
    }

    private static LmbMovieDefinition movieOf(Clip root)
    {
        var sprites = new JsonObject();
        string add(Clip of)
        {
            var layers = new JsonArray();
            foreach (var (name, child) in of.Children)
                layers.Add(new JsonObject { ["character"] = add(child), ["name"] = name, ["keys"] = new JsonArray(new JsonObject { ["frame"] = 0 }) });
            var labels = new JsonObject();
            for (var i = 0; i < of.Labels.Length; i++) labels[of.Labels[i]] = i * 10;
            var id = $"clip{sprites.Count}";
            sprites[id] = new JsonObject { ["frames"] = Math.Max(of.Labels.Length * 10, 1), ["labels"] = labels, ["layers"] = layers };
            return id;
        }
        var top = add(root);
        var json = new JsonObject { ["format"] = 1, ["root"] = top, ["sprites"] = sprites }.ToJsonString();
        return LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(json, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0)).Value;
    }

    // As NijiiroSkin puts them in front.
    private static LmbMovieDefinition translated(LmbMovieDefinition movie, string part)
    {
        foreach (var script in new[] { Directory.Exists(folder("enso", part)) ? folder("enso", part, "translate.as") : folder(part, "translate.as"), folder("shared", "translate.as") })
            movie = MovieRescript.Translate(movie, File.ReadAllText(script), script);
        return movie;
    }

    private static LumenPlayer show(string part, Clip root, Action<LumenPlayer>? tell = null)
    {
        var player = new LumenPlayer(translated(movieOf(root), part), 1920, 1080);
        tell?.Invoke(player);
        player.Emit("screen.ready");
        player.Advance(LumenInputSnapshot.Empty);
        return player;
    }

    private static LumenHostValue n(double value) => LumenHostValue.FromNumber(value);

    private static LumenHostValue t(string value) => LumenHostValue.FromString(value);

    private static LumenHostValue b(bool value) => LumenHostValue.FromBoolean(value);

    private static LumenInstanceInfo? find(LumenPlayer player, string path)
    {
        var names = new List<string>();
        foreach (var each in player.InspectDisplayList().Where(static each => each.Level > 0))
        {
            names.RemoveRange(each.Level - 1, names.Count - (each.Level - 1));
            names.Add(each.Name);
            if (string.Join('/', names) == path) return each;
        }
        return null;
    }

    private static string? label(LumenPlayer player, string path) => find(player, path)?.Label;

    public static TheoryData<string> Parts() => [.. Directory.GetFiles(folder(), "translate.as", SearchOption.AllDirectories)
        .Select(static file => Path.GetRelativePath(folder(), Path.GetDirectoryName(file)!)).Where(static part => part != "shared")];

    [Theory]
    [MemberData(nameof(Parts))]
    public void EveryTranslatorCompiles(string part) => Assert.NotNull(translated(movieOf(clip("")), part));

    [Theory]
    [InlineData(1, false, false, 0, 0, "none none none none none")]
    [InlineData(1.3, true, true, 1, 0, "speedx1.3 doron abekobe kimagure none")]
    [InlineData(4, false, false, 2, -3, "speedx4 detarame note_pos none none")]
    public void TheOptionIconsFillTheirPlacesFromTheFirst(double speed, bool doron, bool abekobe, int random, int position, string expected)
    {
        var icon = clip("none speedx1.3 speedx4 doron abekobe kimagure detarame note_pos");
        var player = show("common/option", clip("enso_game menu", ("option", clip("", ("option0", icon), ("option1", icon), ("option2", icon),
            ("option3", icon), ("option4", icon)))), player =>
        {
            player.Publish("player.speed", n(speed));
            player.Publish("player.doron", b(doron));
            player.Publish("player.abekobe", b(abekobe));
            player.Publish("player.random", n(random));
            player.Publish("player.notePosition", n(position));
        });
        Assert.Equal(expected, string.Join(' ', Enumerable.Range(0, 5).Select(place => label(player, $"option/option{place}"))));
    }

    [Theory]
    [InlineData("dancer_a", 0, 3), InlineData("dancer_a", .4, 4), InlineData("dancer_a", .8, 5), InlineData("dancer_a", 1, 5)]
    [InlineData("themed", 0, 1), InlineData("themed", .4, 3), InlineData("themed", .8, 5)]
    public void DancersComeWithTheGauge(string troupe, double gauge, int dancers)
    {
        var versions = clip("", [.. Enumerable.Range(1, 5).Select(static version => ($"Dancer{version}", clip("in dance out")))]);
        var root = translated(movieOf(clip("", [.. Enumerable.Range(0, 5).Select(place => ($"pos{place}", versions))])), "dancer");
        var player = new LumenPlayer(root, 1920, 1080, beforeFirstFrame: player => player.Archive = $"enso/dancer/{troupe}.nulm");
        player.Publish("play.gaugeClearLine", n(.8));
        player.Publish("play.gauge", n(gauge));
        player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal(dancers, Enumerable.Range(0, 5).Count(place => find(player, $"pos{place}")!.Visible));
    }

    private static LumenPlayer told(string part, Clip root, Action<LumenPlayer> tell)
    {
        var player = new LumenPlayer(translated(movieOf(root), part), 1920, 1080);
        player.Advance(LumenInputSnapshot.Empty);
        tell(player);
        player.Emit("screen.told");
        player.Advance(LumenInputSnapshot.Empty);
        return player;
    }

    private static bool shown(LumenPlayer player) => player.InspectDisplayList()[0].Visible;

    [Theory] // every screen (null: at home); the reader's icon, the QR camera's, the songs of a play, the message bar
    [InlineData("title", true, true, true, true, true)]
    [InlineData("entry", true, true, true, true, false)]
    [InlineData("select", true, false, true, false, false)]
    [InlineData("play", true, false, false, false, false)]
    [InlineData("title", null, false, false, false, true)]
    [InlineData("entry", null, false, false, false, false)]
    public void TheCabinetsIndicatorsStandOnTheirScreens(string screen, bool? reader, bool card, bool qr, bool songs, bool bar)
    {
        void tell(LumenPlayer player)
        {
            player.Publish("screen.name", t(screen));
            player.Publish("network.state", t("online"));
            if (reader is { } ready)
            {
                player.Publish("card.ready", b(ready));
                player.Publish("song.stages", n(3));
            }
            player.Publish("app.message", t("Hello"));
        }
        var states = clip("ok ng main out");
        Assert.Equal((card, qr, songs, bar), (shown(told("common/banapass__check", states, tell)), shown(told("common/qr__check", states, tell)),
            shown(told("common/numberofstage", states, tell)), shown(told("common/news_telop", clip("", ("news_instance", states)), tell))));
    }

    [Theory]
    [InlineData("none", false, null), InlineData("online", true, "ok"), InlineData("checking", true, "warning"), InlineData("timeout", true, "ng")]
    public void TheNetworkIconSaysTheLinksState(string state, bool visible, string? expected)
    {
        var player = told("common/neticon", clip("", ("allnet_icon_instance", clip("idle ok warning ng"))), player => player.Publish("network.state", t(state)));
        Assert.Equal(visible, shown(player));
        if (expected is not null) Assert.Equal(expected, label(player, "allnet_icon_instance"));
    }

    [Theory]
    [InlineData("Hello", 1921)] // the other copy follows once the first is at the left edge
    [InlineData("a message as wide as the screen: 128 letters of fifteen units each, so it only makes room for its second copy once its own end is in the middle", 2881)]
    public void TheMessagesCopiesTakeTurns(string message, int follows)
    {
        var copies = clip("", ("news_text_mc_instance_0", clip("")), ("news_text_mc_instance_1", clip("")));
        var player = new LumenPlayer(translated(movieOf(clip("", ("news_instance", clip("main", ("news_text_move_mc_instance", copies))))), "common/news_telop"), 1920, 1080);
        player.Advance(LumenInputSnapshot.Empty);
        player.Publish("screen.name", t("title"));
        player.Publish("app.message", t(message));
        float at(int copy) => find(player, $"news_instance/news_text_move_mc_instance/news_text_mc_instance_{copy}")!.Transform.X;
        for (var tick = 1; tick < follows; tick++)
            player.Emit("screen.told");
        Assert.Equal((1 - follows, 0), (at(0), at(1)));
        player.Emit("screen.told");
        Assert.Equal(-1, at(1));
    }

    [Theory]
    [InlineData(8, "3kyuu"), InlineData(11, "1dan"), InlineData(24, "14dan"), InlineData(29, "gaiden")]
    public void ALoadingScreenShowsTheCoursesCrestAndPlaysOut(int rank, string crest)
    {
        var player = new LumenPlayer(translated(movieOf(clip("start in stop out end", ("dani_rank", clip("none 3kyuu 1dan 14dan gaiden")), ("save_caution", clip("")))), "loading"), 1920, 1080);
        player.Advance(LumenInputSnapshot.Empty);
        player.Publish("dan.rank", n(rank));
        player.Publish("transition.phase", t("cover"));
        Assert.Equal((10, crest, false), (player.CurrentFrame, label(player, "dani_rank"), find(player, "save_caution")!.Visible));
        player.Publish("transition.phase", t("reveal"));
        Assert.Equal((30, crest), (player.CurrentFrame, label(player, "dani_rank")));
    }

    private static readonly Clip Digit = clip("none num0 num1 num3 num5");
    private static readonly Clip Number = clip("empty up_50 up_80 down_100", ("score_front_mc", clip("", ("digit7", Digit))));

    private static void require(LumenPlayer player, int place, string type, int target, int value, bool perSong = false)
    {
        player.PublishItem("dan.exam.type", place, t(type));
        player.PublishItem("dan.exam.perSong", place, b(perSong));
        player.PublishItem("dan.exam.target", place, n(target));
        player.PublishItem("dan.exam.gold", place, n(0));
        player.PublishItem("dan.exam.value", place, n(value));
        player.PublishItem("dan.exam.possible", place, b(true));
    }

    [Fact]
    public void TheDansGaugeHasItsOwnLineAndLeavesTheFirstRowForTheNextRequirement()
    {
        var gauge = show("tamashii_gauge", clip("init dani_enso", ("gauge_mc", clip("border_0 border_46", ("gauge_lamp_mc", clip("gage_0 gage_25"))))),
            static player => player.Publish("dan.gauge", n(92)));
        gauge.Publish("play.gauge", n(.5));
        gauge.Advance(LumenInputSnapshot.Empty);
        Assert.Equal(("border_46", "gage_25"), (label(gauge, "gauge_mc"), label(gauge, "gauge_mc/gauge_lamp_mc")));

        var row = clip("all 01 none", ("score_all_mc", clip("", ("score_gauge_num_mc", Number))));
        var panel = show("dani_enso_detail", clip("", ("main", clip("", ("gage1", row), ("gage2", row), ("gage3", row)))), static player =>
        {
            player.Publish("dan.exam.count", n(2));
            require(player, 0, "soul_gauge", 92, 0);
            require(player, 1, "hits", 100, 3);
        });
        Assert.Equal(("all", "none", "none"), (label(panel, "main/gage1"), label(panel, "main/gage2"), label(panel, "main/gage3")));
        Assert.Equal("num3", label(panel, "main/gage1/score_all_mc/score_gauge_num_mc/score_front_mc/digit7"));
    }

    [Fact]
    public void AFinishedDanSongMovesToItsSmallBarBeforeTheNextOneIsCounted()
    {
        // Ten frames a label: the second song's bar is in from "2nd_start"'s place on (frame 75).
        var songs = clip("init 1st 1st_end a b c d 2nd_start e f", ("score_gauge_num_mc", Number),
            ("score_gauge_s1_mc", clip("", ("score_gauge_num_mc", Number))));
        var player = show("dani_enso_detail", clip("", ("main", clip("", ("gage1", clip("all 01 none", ("score_01_mc", songs)))))), static player =>
        {
            player.Publish("dan.song", n(1));
            player.Publish("dan.exam.count", n(1));
            require(player, 0, "oks", 4, 1, perSong: true);
        });
        string? digit(string bar) => label(player, $"main/gage1/score_01_mc/{bar}score_gauge_num_mc/score_front_mc/digit7");
        Assert.Equal("num3", digit("")); // "Less than 4" with one made: 3 left

        player.Publish("dan.song", n(2));
        require(player, 0, "oks", 5, 0, perSong: true);
        for (var tick = 0; tick < 5; tick++) player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal("num3", digit("score_gauge_s1_mc/"));
        Assert.NotEqual("num5", digit(""));
        for (var tick = 0; tick < 60; tick++) player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal("num5", digit(""));
    }

    // Green's traced battles: 1-2 AI-Don needs one more, 2-2 both do, 2-1 has no line of its own, the last has none.
    [Fact]
    public void DonchanSpeaksAtAnAiBattleSectionsEnd()
    {
        var asked = new List<string>();
        WdRequests.App = new WdRequests("app").Handle("sound.play", arguments =>
        {
            asked.Add(arguments[0].AsString());
            return null;
        });
        string[] lines(string sections)
        {
            var player = show("ai_enso_panel", clip("", ("mc_main", clip("enso"))), static player => player.Publish("ai.sections", n(5)));
            player.Emit("ai.started");
            player.Advance(LumenInputSnapshot.Empty);
            asked.Clear();
            for (var i = 0; i < sections.Length; i++)
            {
                var last = i == 4;
                player.PublishItem("ai.won", i, b(sections[i] == '1'));
                player.Publish("ai.section", last ? LumenHostValue.Undefined : n(i + 2));
                player.Emit("ai.sectionEnded", b(sections[i] == '1'), b(last));
                player.Advance(LumenInputSnapshot.Empty);
            }
            return [.. asked.Where(static name => name.StartsWith("ai.voice.", StringComparison.Ordinal)).Select(static name => name["ai.voice.".Length..])];
        }
        Assert.Equal(["section_win", "section_lose", "section_ai_reach"], lines("100"));
        Assert.Equal(["section_lose", "section_win", "section_win", "section_match"], lines("01100"));
    }

    [Fact]
    public void TheSkipPanelCountsAndLeavesWhenGivenUp()
    {
        var player = show("skip", clip("", ("skip_end", clip("wait in out", ("skip_end_panel", clip("init count_1 count_2 count_10"))))));
        (bool, string?, string?) now()
        {
            player.Advance(LumenInputSnapshot.Empty);
            return (player.InspectDisplayList()[0].Visible, label(player, "skip_end"), label(player, "skip_end/skip_end_panel"));
        }
        Assert.Equal((false, "wait", "init"), now());
        player.Publish("play.skipHits", n(1));
        Assert.Equal((true, "in", "count_1"), now());
        player.Publish("play.skipHits", n(2));
        Assert.Equal((true, "in", "count_2"), now());
        player.Publish("play.skipHits", n(0));
        Assert.Equal((true, "out", "count_2"), now());
    }

    [Theory]
    [InlineData(null, false), InlineData(700000, false), InlineData(650000, true)]
    public void TheScoreGlowsOnceItIsAboveTheBestAndItsRankSlidesIn(int? best, bool glows)
    {
        var rank = clip("wait in", ("scorerank_panel", clip("rank_1 rank_2 rank_3")));
        var player = show("score", clip("init solo", ("score", clip("", ("high_score_bg", clip("")), ("kirakira", clip("")), ("digit1", clip("none number_0 number_7")))),
            ("scorerank_1p", rank)), player =>
        {
            if (best is { } score) player.Publish("play.best", n(score));
        });
        player.Publish("play.score", n(650007));
        player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal((glows, "number_7"), (find(player, "score/high_score_bg")!.Visible, label(player, "score/digit1")));
        Assert.Equal(("in", "rank_2"), (label(player, "scorerank_1p"), label(player, "scorerank_1p/scorerank_panel")));
    }

    [Fact]
    public void TheHelpingHandsWindowShowsOnlyWithIt()
    {
        var player = show("papamama", clip("start loop"));
        Assert.False(player.InspectDisplayList()[0].Visible);
        player.Publish("player.support", b(true));
        for (var tick = 0; tick < 25; tick++) player.Advance(LumenInputSnapshot.Empty);
        // Round from its loop, not from its opening.
        Assert.Equal((true, "loop"), (player.InspectDisplayList()[0].Visible, player.InspectDisplayList()[0].Label));
    }
}
