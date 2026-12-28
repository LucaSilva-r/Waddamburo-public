using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Tests;

// The gameplay lane's translators (games/green/skin/enso).
public sealed partial class TranslatorTests
{
    private static LumenHostValue n(double value) => LumenHostValue.FromNumber(value);

    private static LumenHostValue t(string value) => LumenHostValue.FromString(value);

    private static LumenHostValue b(bool value) => LumenHostValue.FromBoolean(value);

    private static string lane(LumenPlayer player) => told(player).Replace(",undefined", "", StringComparison.Ordinal).Trim();

    private LumenPlayer board(Action<LumenPlayer>? more = null) => show("enso/board", player =>
    {
        player.Publish("player.side", n(1));
        player.Publish("play.lanes", n(1));
        player.Publish("play.course", t("ura"));
        player.Publish("player.speed", n(2.5));
        player.Publish("player.doron", b(true));
        player.Publish("player.abekobe", b(false));
        player.Publish("player.random", n(2));
        player.Publish("player.shinuchi", b(false));
        player.Publish("play.score", n(0));
        player.Publish("play.combo", n(0));
        more?.Invoke(player);
    });

    [Fact]
    public void TheBoardIsSetUpForItsDrumCourseAndOptions()
    {
        Assert.Equal("SetEntryType(2) SetPlaySide(1) SetCourse(extreme) SetSpeed(3) SetDoron(true) SetAbekobe(false) SetRandomLevel(2) "
            + "SetSeriousMode(false) SetScore(0) SetComboCount(0)", lane(board()));
        Assert.StartsWith("SetEntryType(3) SetWaiwai(true) SetPlaySide(1) SetCourse(dani) SetDani(undefined) SetSpeed(3)", lane(board(static player =>
        {
            player.Publish("play.lanes", n(2));
            player.Publish("play.gaugeShared", b(true));
            player.Publish("dan.rank", n(3));
        })), StringComparison.Ordinal);
    }

    [Fact]
    public void TheScoreCounterTakesAHitsPointsLaterAndALowerScoreAtOnce()
    {
        var player = board();
        var before = lane(player).Length;
        string since() => lane(player)[before..].Trim();
        player.Publish("play.score", n(480));
        for (var tick = 0; tick < 28; tick++) player.Advance();
        Assert.Equal("", since());
        player.Advance();
        Assert.Equal("SetScore(480)", since());
        player.Publish("play.score", n(960));
        player.Publish("play.score", n(0));
        for (var tick = 0; tick < 60; tick++) player.Advance();
        Assert.Equal("SetScore(480) SetScore(0)", since());
    }

    [Fact]
    public void TheBoardHearsTheComboAtEveryJudgedNoteAndTheDrum()
    {
        var player = board();
        var before = lane(player).Length;
        player.Emit("note.judged", t("bad"), b(false), t("don"), b(false)); // told at the set-up already
        player.Emit("note.judged", t("bad"), b(false), t("don"), b(false)); // a miss on a combo of 0
        player.Publish("play.combo", n(1));
        player.Emit("note.judged", t("good"), b(false), t("don"), b(true));
        player.Emit("drum.hit", t("left"), t("ka"), n(1));
        player.Emit("drum.hit", t("right"), t("don"), n(1));
        Assert.Equal("SetComboCount(0) SetComboCount(1) SetTaikoHit(left_katsu) SetTaikoHit(right_don)", lane(player)[before..].Trim());
    }

    [Fact]
    public void TheGaugeIsToldItsSegments()
    {
        var player = show("enso/gauge", static player => player.Publish("play.gauge", n(0)));
        foreach (var gauge in new[] { .001, .02, .0399, .58, 1 }) player.Publish("play.gauge", n(gauge));
        Assert.Equal("SetCurrentGauge(0) SetCurrentGauge(1) SetCurrentGauge(29) SetCurrentGauge(50)", lane(player));
    }

    [Fact]
    public void TheRollCounterShowsEachCountAndEndsOnlyAfterAHit()
    {
        var player = show("enso/roll_count", static _ => { });
        foreach (var hits in new[] { n(0), LumenHostValue.Undefined, n(1), n(2), LumenHostValue.Undefined }) player.Publish("play.roll", hits);
        Assert.Equal("SetRendaCount(1) SetRendaCount(2) RendaEnd(undefined)", lane(player));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void TheBalloonOpensCountsDownAndEnds(bool popped, int result)
    {
        var player = show("enso/balloon", static _ => { });
        player.Emit("balloon.started", n(2), b(false));
        player.Publish("play.balloon", n(1));
        player.Publish("play.balloon", n(0)); // the burst is told by the end
        player.Emit("balloon.ended", b(popped));
        player.Publish("play.balloon", LumenHostValue.Undefined);
        Assert.Equal($"Reset(undefined) SetGekiRendaCount(0) SetGekiRendaCount(1) GekiRendaEnd({result})", lane(player));
    }

    [Fact]
    public void TheKusudamaIsToldItsPlayersQuotaAndOnlyChangedCounts()
    {
        var player = show("enso/kusudama", static player =>
        {
            player.Publish("play.lanes", n(2), 1);
            player.Publish("play.kusudamaPlayers", n(2), 1);
            player.Publish("play.voltageNorma", n(7000), 1);
        });
        foreach (var drum in new[] { 1, 2 }) player.EmitFor(drum, "kusudama.started", n(3), b(true));
        foreach (var drum in new[] { 1, 2 }) player.Publish("play.kusudama", n(3), drum); // AddNorma showed it already
        player.Publish("play.kusudama", n(2), 1);
        player.EmitFor(1, "kusudama.ended", b(true));
        player.EmitFor(2, "kusudama.ended", b(false));
        Assert.Equal("SetPlayerNum(2) SetWaiWai(true) SetPlayerNum(2) SetWaiWai(true) AddNorma(3) SetGogoTime(true) AddNorma(3) SetGogoTime(true) "
            + "SetCount(2) EndResult(0) EndResult(2)", lane(player));
    }

    [Fact]
    public void TheTargetFollowsTheRouteAndStartsOverWhenTheLaneIsBuiltAgain()
    {
        var player = show("enso/hit_target", static player => player.Publish("play.branch", t("normal")));
        player.Publish("play.goGo", b(true));
        player.Publish("play.branch", t("master"));
        player.Publish("play.branch", LumenHostValue.Undefined);
        player.Publish("play.branch", t("normal"));
        player.Emit("screen.ready");
        player.Publish("play.branch", t("expert"));
        Assert.Equal("SetBranchAvailable(true) SetGogo(true) SetBranch(2) SetBranchAvailable(true) SetBranch(1)", lane(player));
        Assert.Equal("SetBranchAvailable(false)", lane(show("enso/hit_target", static _ => { })));
    }

    [Fact]
    public void ThePopupAndTheComboSignShowTheirNumbers()
    {
        var points = show("enso/score_add", static _ => { });
        points.Emit("score.added", n(960));
        Assert.Equal("Create(undefined) SetCount(960)", lane(points));
        var combo = show("enso/combo_bonus", static _ => { });
        combo.Emit("combo.milestone", n(200));
        Assert.Equal("SetComboBonus(200)", lane(combo));
    }

    [Fact]
    public void TheDanPanelTellsWhatEachSongAsksThenOnlyHowThePlayStands()
    {
        var player = show("enso/dan_panel", static player =>
        {
            player.Publish("dan.rank", n(29)); // a challenge
            player.Publish("dan.exam.count", n(2));
            foreach (var (index, type, target) in new[] { (0, "bads", 10), (1, "score", 5000) })
            {
                player.PublishItem("dan.exam.type", index, t(type));
                player.PublishItem("dan.exam.target", index, n(target));
            }
        });
        Assert.Equal("SetChallengeLevel(101) SetConditionNum(2) SetConditionType(0,3,10) SetConditionType(1,6,5000)", lane(player));
        var before = lane(player).Length;
        player.Publish("dan.notesLeft", n(99));
        for (var index = 0; index < 2; index++)
        {
            player.PublishItem("dan.exam.value", index, n(index));
            player.PublishItem("dan.exam.possible", index, b(index == 0));
        }
        player.Advance();
        player.Advance();
        Assert.Equal("SetLeftNotes(99) SetConditionValue(0,0) SetConditionValid(0,1) SetConditionValue(1,1) SetConditionValid(1,0)", lane(player)[before..].Trim());
    }

    [Fact]
    public void TheBackdropFollowsEveryNoteAndTheGauge()
    {
        static LumenPlayer note(LumenPlayer player, string result, double gauge)
        {
            // Hard: the clear line at 0.7, so a dancer more every 0.175 (trace-confirmed).
            player.Publish("play.gaugeClearLine", n(.7));
            player.Publish("play.gauge", n(gauge));
            player.Publish("play.gaugeCleared", b(gauge >= .7));
            player.Publish("play.gaugeFull", b(gauge >= 1));
            player.Emit("note.judged", t(result), b(false), t("don"), b(true));
            return player;
        }
        string told(string part)
        {
            var player = show("enso/" + part, static _ => { });
            foreach (var (result, gauge) in new[] { ("good", .1749), ("good", .175), ("bad", .35), ("ok", .7), ("good", 1), ("bad", .69) })
                note(player, result, gauge);
            return lane(player).Replace("(undefined)", "", StringComparison.Ordinal);
        }
        Assert.Equal("Create Create CreateTamashii Create Create CreateTamashii", told("runners"));
        Assert.Equal("SetHit(true) SetFever(false) SetHit(true) SetHit(false) SetHit(true) SetFever(true) SetHit(true) SetHit(false) SetFever(false)",
            told("don_backdrop"));
        Assert.Equal("SetDancerNum(1) SetDancerNum(2) SetDancerNum(3) SetDancerNum(5) SetDancerNum(6) SetDancerNum(4)", told("dancers"));
        Assert.Equal("SetFever(false) SetFever(true) SetFever(false)", told("fever_backdrop"));
        Assert.Equal("SetFever(false) SetFever(true) SetFever(false)", told("fever"));

        var roll = show("enso/roll_dancers", static _ => { });
        roll.Emit("roll.hit", t("don"), b(false));
        Assert.Equal("SetPlayerNum(1) Create(undefined)", lane(roll));
    }

    [Fact]
    public void WaiwaisMoviesFollowTheVoltageAndItsSections()
    {
        string told(string part, Action<LumenPlayer> play)
        {
            var player = show("enso/" + part, static player => player.Publish("play.voltageNorma", n(7000)));
            play(player);
            return lane(player).Replace("(undefined)", "", StringComparison.Ordinal);
        }
        static void rise(LumenPlayer player)
        {
            foreach (var voltage in new[] { 0, 199, 200, 10000 }) player.Publish("play.voltage", n(voltage));
            player.Emit("waiwai.normaReached");
        }
        static void sections(LumenPlayer player)
        {
            foreach (var soloist in new[] { n(0), n(0), n(1), n(2), LumenHostValue.Undefined, n(1), n(0) }) player.Emit("waiwai.sectionChanged", soloist);
        }
        Assert.Equal("SetCurrentGauge(0) SetCurrentGauge(0) SetCurrentGauge(1) SetCurrentGauge(50)", told("waiwai_gauge", rise));
        Assert.Equal("SetWaiwaiVoltageLevelupNorma(3000,7000) SetWaiwaiVoltage(0) SetWaiwaiVoltage(199) SetWaiwaiVoltage(200) SetWaiwaiVoltage(10000)",
            told("waiwai_backdrop", rise));
        Assert.Equal("Voltage_ReachNorm", told("waiwai_clear", rise));
        Assert.Equal("SetCutinSynchro(true) SetCutinSynchro(false) SetCutinSynchro(true) SetCutinSynchro(false) SetCutinSolo(0,true) SetCutinSolo(0,false) "
            + "SetCutinSolo(1,true) SetCutinSolo(1,false) SetCutinSolo(0,true) SetCutinSolo(0,false) SetCutinSynchro(true)", told("waiwai_cut_in", sections));
        Assert.Equal("SetDefaultPlay(true) SetLight(0,true) SetLight(1,true) SetLight(1,false) SetLight(0,true) SetLight(0,false)", told("waiwai_solo", sections));
    }

    [Fact]
    public void AnAiBattlesMoviesFollowItsSections()
    {
        hearTheApp();
        string told(string part)
        {
            _asked.Clear();
            var player = show("enso/" + part, static player =>
            {
                player.Publish("ai.sections", n(5));
                player.Publish("ai.emotion", n(2));
            });
            player.Emit("ai.started");
            player.Publish("ai.progress", n(0));
            foreach (var (name, value) in new[] { ("ai.good", 7), ("ai.ok", 1), ("ai.bad", 2), ("ai.rolls", 30) }) player.Publish(name, n(value), 2);
            player.Publish("ai.needle", n(-3));
            player.Emit("ai.counted", n(2));
            player.Emit("ai.sectionCue", b(true));
            player.Emit("ai.sectionCue", b(false));
            player.Emit("ai.sectionEnded", b(true), b(false));
            player.Publish("ai.emotion", n(4));
            player.Emit("ai.sectionEnded", b(false), b(true));
            player.Emit("ai.result", b(true), b(false));
            return lane(player).Replace("(undefined)", "", StringComparison.Ordinal);
        }
        Assert.Equal("AIEnsoBGInitialize(5) StartReadyAction UpdateTargetGaugeNum(-3) OnSectionMiddle OnSectionClosing StartSectionWin "
            + "StartSectionLose", told("ai_backdrop"));
        Assert.Equal("AIEnsoBGInitialize(5) StartReadyAction UpdateTargetGaugeNum(-3) StartSectionWin ChangeAIEmotion(4) StartSectionLose", told("ai_fight"));
        Assert.Equal("SetSectionType(1) SetProgress(0) ChangeNextSection", told("ai_timer"));
        Assert.Equal("SetPlayerSide(1) UpdateValue(7,1,2,30) Reset", told("ai_score_board"));
        Assert.Equal("StartAction(true,false)", told("ai_result"));
        Assert.Empty(_asked);
        Assert.Equal("AIEnsoWinIconInitialize(5) AIEnsoWinIconMove(true) AIEnsoWinIconMove(false)", told("ai_win_icons"));
        Assert.Equal(["sound.play VO_AIBTL_ENSO#0", "sound.play VO_AIBTL_ENSO#3", "sound.play VO_AIBTL_ENSO#8"], _asked);
        _asked.Clear();
        Assert.True(show("enso/ai_backdrop", static _ => { }).TryInvokeCallback("AskLumen", [t("PlayGhostSound"), n(0), n(12)], out _));
        Assert.Equal(["sound.play SE_AIBTL_ENSO#12"], _asked);
    }

    [Fact]
    public void TheSongsInfoIsAnsweredAndTheDanCardAsksForItsSounds()
    {
        var info = show("enso/song_info", static player =>
        {
            player.Publish("song.genre", t("classic"));
            player.Publish("song.stage", n(6));
        });
        double ask(string method)
        {
            Assert.True(info.TryInvokeCallback("AskSongInfo", [t(method)], out var answer));
            return answer.AsNumber();
        }
        Assert.Equal((5, 4), (ask("GetGenrNumber"), ask("GetPlayCount")));
        info.Publish("song.stage", n(3));
        info.Publish("song.finalStage", b(true));
        Assert.Equal(7, ask("GetPlayCount")); // the red numbers
        info.Publish("song.stage", LumenHostValue.Undefined); // home: no number shows
        info.Publish("song.finalStage", b(false));
        Assert.Equal(1, ask("GetPlayCount"));

        hearTheApp();
        foreach (var (part, moment) in new[] { ("dan_card", "Start"), ("dan_card", "Close"), ("dan_card", "Open"), ("dan_panel", "Fail") })
            Assert.True(show("enso/" + part, static _ => { }).TryInvokeCallback("AskCall", [t("CallSE"), t("x"), t(moment)], out _));
        Assert.Equal(["sound.play SE_GAME#17", "sound.play SE_GAME#19", "sound.play SE_GAME#20", "sound.play SE_GAME#16"], _asked);
    }

    [Fact]
    public void AnIntermissionCoversAndRevealsEachTimeItIsShown()
    {
        var rainbow = show("intermission", static _ => { }, "in", "in_extra", "out", "out_extra");
        foreach (var title in new[] { true, false, false })
        {
            rainbow.Publish("transition.phase", LumenHostValue.Undefined); // a kept movie is shown again
            rainbow.Publish("transition.title", b(title));
            foreach (var (phase, label) in new[] { ("cover", "in"), ("reveal", "out") })
            {
                rainbow.Publish("transition.phase", t(phase));
                Assert.Equal(rainbow.Labels[label + (title ? "_extra" : "")], rainbow.CurrentFrame);
                Assert.True(rainbow.IsPlaying);
            }
        }

        var shutter = show("intermission", static _ => { });
        Assert.True(shutter.TryInvokeCallback("Export", [t("Close")]));
        shutter.Publish("transition.side", n(2));
        shutter.Publish("transition.phase", t("cover"));
        shutter.Publish("transition.phase", t("reveal"));
        Assert.Equal("Close(2)", lane(shutter).Replace("(undefined)", "", StringComparison.Ordinal)); // the next screen opens it
    }
}
