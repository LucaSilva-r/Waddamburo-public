using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Flow;
using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Tests;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Tests;

/// <summary>Our translators in front of a game's movie (a stand-in with the original's callbacks): what they tell and ask.</summary>
public sealed partial class TranslatorTests
{
    // Its root loops, as the original's does. Writes down every callback it is told; "Ask" makes it ask for what the original asks.
    private const string Movie = """
        if (this.told == undefined) this.told = "";
        function export(name) {
            flash.external.ExternalInterface.addCallback(name, this, function(a, b, c, d) {
                _root.told += name + "(" + a + "," + b + "," + c + "," + d + ") ";
            });
        }
        var names = ["SetRunMode", "SetSongPlayCount", "SetPlayerStatus", "SetEndMessage", "SetCourse", "SetScore", "SetBestScore",
            "SetRyo", "SetKa", "SetFuka", "SetCombo", "SetRenda", "SetGauge", "SetResultLevel", "SetFullCombo", "SetOptionSpeed",
            "SetOptionDoron", "SetOptionAbekobe", "SetOptionRandomLevel", "SetOptionShinuchi", "SetRanking", "SetRankIn",
            "SetPlayerForPlayerName", "SetTitleForPlayerName", "SetTitlePanelForPlayerName", "SetDaniForPlayerName",
            "SetNameSizeForPlayerName", "ApplyForPlayerName", "SetFullComboType", "SetSupportFlag", "SetDaniCurrent", "SetGenre", "SetStar",
            "SetBeats", "SetDaniLevel", "SetAchieveType", "SetAchieveSuccess", "SetAchieve", "SetAchieveCount", "SetGaugeType",
            "SetMsgType", "SetRareOnpNum", "SetHitRareOnp", "SetNorma", "SetPlayerBasicData",
            "SetPlayerJoin", "SetWinOrLoseSection", "SetWinTokenNumber", "SetRankNumber", "SetNextRankNumber", "SetNextRewardNumber",
            "SetRyoNoteNumber", "SetWinNumber", "SetWinTotalFlag", "SetNextWinPointNumber", "SetExitSignal", "Start",
            "SetScene", "SetVisibieMsg", "SetVisibleCoinType", "SetVisibleSplitPanel", "SetCoinType", "SetCoinNum", "SetMsgNum",
            "SetDuetPercent", "SetRevive", "SetMsgDisp", "SetPlayerEntry", "SetMedleyCourse", "SetLevelUp", "SetDaniPlate", "SetHandsColor",
            "SetBonusNumberFlag", "SetKaNoteNumber", "SetFukaNoteNumber", "SetRendaNoteNumber",
            "SetPlayer", "SetKinotake", "SetTitleName", "SetTitlePanelID", "SetDani", "SetCover", "SetNameSize", "Apply", "SetVisible",
            "Fadein", "Fadeout", "SetMusicNum", "SetTime", "SetShadow", "SetFinalStage", "Tween_FadeIn", "Stop", "Pause", "Resume", "SetType",
            "TweenVisible", "Settings", "Telop", "PushGoods", "SetAcquiredGoods", "SetGenreGoods", "SetStarGoods", "SetPlayerEnter", "SetPlayerBonus",
            "SetPlayerMedal", "PushReward", "UpdateMedal", "ResponseServer", "FinishCostumeLoad",
            "AssignDani", "SetDaniStatus", "SetChallengeID", "AssignMusic", "AssignCondition",
            "SetEntryType", "SetWaiwai", "SetPlaySide", "SetSpeed", "SetDoron", "SetAbekobe", "SetRandomLevel", "SetSeriousMode", "SetComboCount",
            "SetTaikoHit", "SetCurrentGauge", "SetRendaCount", "RendaEnd", "Reset", "SetGekiRendaCount", "GekiRendaEnd", "SetPlayerNum", "SetWaiWai",
            "AddNorma", "SetGogoTime", "SetCount", "EndResult", "SetBranchAvailable", "SetBranch", "SetGogo", "Create", "SetComboBonus",
            "SetChallengeLevel", "SetConditionNum", "SetConditionType", "SetLeftNotes", "SetConditionValue", "SetConditionValid",
            "CreateTamashii", "SetHit", "SetFever", "SetDancerNum", "SetWaiwaiVoltage", "SetWaiwaiVoltageLevelupNorma", "SetCutinSolo", "SetCutinSynchro",
            "SetLight", "SetDefaultPlay", "Voltage_ReachNorm", "AIEnsoBGInitialize", "StartReadyAction", "UpdateTargetGaugeNum", "OnSectionMiddle",
            "OnSectionClosing", "StartSectionWin", "StartSectionLose", "ChangeAIEmotion", "SetSectionType", "SetProgress", "ChangeNextSection",
            "SetPlayerSide", "UpdateValue", "AIEnsoWinIconInitialize", "AIEnsoWinIconMove", "StartAction"];
        _global.BoardContainer = function() {};
        _global.BoardContainer.prototype.ResetBoards = function() { _root.told += "ResetBoards" + this.name + " "; };
        _global.CppConnection = {};
        flash.external.ExternalInterface.addCallback("AskKeys", this, function() {
            _global.CppConnection.key = { AssignPlayer: function(p) { _root.told += "keys+" + p + " "; }, ReleasePlayer: function(p) { _root.told += "keys-" + p + " "; } };
        });
        flash.external.ExternalInterface.addCallback("AskBoards", this, function() { var b = new BoardContainer(); b.name = 7; b.ResetBoards(); });
        for (var i = 0; i < names.length; i++) export(names[i]);
        flash.external.ExternalInterface.addCallback("Told", this, function() { return _root.told; });
        flash.external.ExternalInterface.addCallback("AskMotion", this, function(p, a, b) { flash.external.ExternalInterface.call("DonMot", p, a, b); });
        flash.external.ExternalInterface.addCallback("AskTrigger", this, function(p, t) { flash.external.ExternalInterface.call("DonTrig", p, t); });
        flash.external.ExternalInterface.addCallback("AskCommand", this, function(n, v) { return flash.external.ExternalInterface.call("Command", n, v); });
        flash.external.ExternalInterface.addCallback("AskEffect", this, function(g, c) { LumenMethod.SE_REQUEST(g, c); });
        flash.external.ExternalInterface.addCallback("AskVoice", this, function(g, c) { LumenMethod.VOICE_REQUEST(g, c); });
        flash.external.ExternalInterface.addCallback("AskSongInfo", this, function(name) { return LumenSongInfo[name](); });
        flash.external.ExternalInterface.addCallback("AskCall", this, function(name, a, b) { flash.external.ExternalInterface.call(name, a, b); });
        flash.external.ExternalInterface.addCallback("Export", this, function(name) { export(name); });
        flash.external.ExternalInterface.addCallback("AskClose", this, function() { LumenMethod.NotifyCloseNormalResult(); });
        flash.external.ExternalInterface.addCallback("AskCamera", this, function() { flash.external.ExternalInterface.call("SetDonCameraSuccess"); });
        flash.external.ExternalInterface.addCallback("AskLumen", this, function(name, a, b, c) { _root.answer = Lumen[name](a, b, c); return _root.answer; });
        """;

    private static readonly TaikoPlayResult Clear = new(TaikoCourse.Oni, 500_000, 90, 7, 3, 80, 12, 45, true)
    {
        BalloonHits = 5,
        Options = new TaikoPlayOptions { Doron = true },
    };
    private static readonly TaikoPlayResult Almost = new(TaikoCourse.Normal, 250_000, 60, 20, 40, 30, 0, 20, false);

    private readonly List<string> _asked = [];

    // The app's own requests (sound.play, screen.music) in _asked too: one handler for the whole process, and this class's
    // tests run one at a time.
    private void hearTheApp()
    {
        var app = Lumen.Provider.WdRequests.App = new Lumen.Provider.WdRequests("app");
        foreach (var name in new[] { "sound.play", "screen.music" })
            app.Handle(name, arguments =>
            {
                _asked.Add(name + " " + (arguments[0].Kind == LumenHostValueKind.Text ? arguments[0].AsString() : "-"));
                return null;
            });
    }

    private LumenPlayer show(IReadOnlyList<TaikoPlayResult> plays, CreditState credit, TaikoCreditNext next = TaikoCreditNext.NextSong) =>
        show("result", player =>
        {
            player.Publish("app.arcade", LumenHostValue.FromBoolean(true));
            ResultNames.Publish(player, plays, credit, next);
        });

    // As GreenSkin puts the translators in front, and GreenScreenHosts starts them.
    // labels: a frame of its own for each, after the movie's.
    private LumenPlayer show(string screen, Action<LumenPlayer> tell, params string[] labels)
    {
        var movie = MovieRescript.Apply(TestMovies.ResultDonMotionMovie(0, 0, 0), Movie, "movie");
        foreach (var label in labels)
        {
            var (text, sprite) = (movie.Strings.Length, movie.Sprites[0]);
            var frame = (uint)sprite.Timeline.Count(static each => each.Kind == LmbCommandKind.ShowFrame);
            movie = movie with
            {
                Strings = movie.Strings.Add(new LmbString(text, label, -1)),
                Sprites = [sprite with { DeclaredFrameCount = frame + 1, Timeline = [LmbTimelineCommand.FrameLabel((uint)text, frame, 0, default),
                    .. sprite.Timeline, LmbTimelineCommand.ShowFrame(frame, 0, default)] }],
            };
        }
        foreach (var part in new[] { screen, "shared" })
            movie = MovieRescript.Translate(movie, File.ReadAllText(Path.Combine(root(), "games", "green", "skin", part, "translate.as")), part);
        var player = new LumenPlayer(movie, 1280, 720)
        {
            RequestHandler = (name, arguments) =>
            {
                _asked.Add(name + " " + string.Join(",", arguments.Select(static each => each.Kind switch
                {
                    LumenHostValueKind.Text => each.AsString(),
                    LumenHostValueKind.Number => each.AsNumber().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => "-",
                })));
                return null;
            },
        };
        tell(player);
        player.Emit("screen.ready");
        for (var tick = 0; tick < 5; tick++)
            player.Advance();
        return player;
    }

    private static string root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "games", "green", "skin")))
            folder = folder.Parent;
        return folder.FullName;
    }

    private static string told(LumenPlayer player)
    {
        Assert.Empty(player.MissingCallbacks);
        Assert.True(player.TryInvokeCallback("Told", [], out var told));
        return told.AsString();
    }

    private static void ask(LumenPlayer player, string what, params double[] arguments) =>
        Assert.True(player.TryInvokeCallback(what, [.. arguments.Select(LumenHostValue.FromNumber)]));

    [Fact]
    public void OnePlayersNumbersReachTheMoviesCallbacks()
    {
        var credit = new CreditState { SongInfo = new(0, 2) };
        credit.Bests[0] = 123_456;
        credit.Placements[0] = new([new(1, "A", 990_000), new(2, "B", 500_000)], 1);
        var player = show([Clear], credit);

        Assert.True(player.Translated);
        var calls = told(player);
        foreach (var call in new[] { "SetSongPlayCount(2,", "SetPlayerStatus(true,false,", "SetEndMessage(0,", "SetCourse(0,3,", "SetScore(0,500000,",
            "SetBestScore(0,123456,", "SetRenda(0,17,", "SetGauge(0,45,", "SetResultLevel(0,2,", "SetOptionSpeed(0,1,", "SetOptionDoron(0,true,",
            "SetRanking(0,0,990000,A)", "SetRanking(0,2,0,)", "SetRankIn(0,1," })
            Assert.Contains(call, calls, StringComparison.Ordinal);
        Assert.Contains("name.show board1p/name_board,1", _asked);
    }

    [Fact]
    public void TwoPlayersEachGetTheirsAndASecondChance()
    {
        var player = show([Clear, Almost], new CreditState { SongInfo = new(0, 1) });

        var calls = told(player);
        foreach (var call in new[] { "SetPlayerStatus(true,true,", "SetEndMessage(1,", "SetCourse(1,1,", "SetResultLevel(1,1,", "SetBestScore(1,-10," })
            Assert.Contains(call, calls, StringComparison.Ordinal);
        Assert.DoesNotContain("SetRankIn", calls, StringComparison.Ordinal);
        Assert.Contains("name.show board2p/name_board,2", _asked);
    }

    [Fact]
    public void ARevivalIsAnnounced() =>
        Assert.Contains("SetEndMessage(2,", told(show([Almost], new CreditState { SongInfo = new(0, 1) }, TaikoCreditNext.Revival)), StringComparison.Ordinal);

    private static bool over(LumenPlayer player) => player.ReadScriptValue("_global.isAllEnd") is true;

    [Fact]
    public void ACoursesResultsShowMissedRequirementsFirst()
    {
        var course = new DanCourse(7, "六段", "", [new("soul_gauge", [94], [100]), new("bads", [20], [10]), new("hits", [500], [600])],
            [new DanCourseSong("a", 3, null, 400, []), new DanCourseSong("b", 4, null, 500, [])]);
        var result = new DanCourseResult(course, [new(2, 3, 7, new(300, 60, 8, 40)), new(0, 4, 9, default)], 1, new(51, 300, 60, 8, 200, 40, 646_920), 0);

        var calls = told(show("dani_result", player =>
        {
            ResultNames.PublishDan(player, result, 1, []);
            player.Publish("player.title", LumenHostValue.FromString("T"), 1);
            player.Publish("player.titlePlate", LumenHostValue.FromNumber(2), 1);
            player.Publish("player.dan", LumenHostValue.FromNumber(16), 1);
            player.Publish("player.danGold", LumenHostValue.FromBoolean(true), 1);
        }));
        foreach (var call in new[] { "SetDaniCurrent(7,", "SetSongPlayCount(1,", "SetGenre(0,2,", "SetCourse(1,4,", "SetStar(1,9,", "SetRenda(0,40,", "SetRyo(1,0,",
            "SetScore(646920,", "SetBeats(400,", "SetGauge(25,", "SetAchieveType(0,0,", "SetAchieve(0,51,", "SetAchieveSuccess(0,94,", "SetAchieveCount(3,", "SetResultLevel(0,",
            "SetTitleForPlayerName(T,0,", "SetTitlePanelForPlayerName(2,0,", "SetDaniForPlayerName(16,true,0," })
            Assert.Contains(call, calls, StringComparison.Ordinal);
        Assert.Contains("name.show main/name_board,1", _asked);
    }

    [Theory]
    [InlineData(50, 3, 40, 30)]
    [InlineData(36, 2, 25, 15)]
    [InlineData(19, 0, 0, 10)]
    public void WaiwaisCommentFollowsTheGauge(int gauge, int rating, int first, int count)
    {
        var player = show("waiwai_result", player =>
        {
            player.Publish("result.waiwaiGauge", LumenHostValue.FromNumber(gauge));
            player.Publish("result.duet", LumenHostValue.FromNumber(90));
            player.PublishItem("result.rareHit", 0, LumenHostValue.FromBoolean(true));
            player.PublishItem("result.rareHit", 1, LumenHostValue.FromBoolean(false));
        });

        var calls = told(player);
        var sentence = int.Parse(_asked.Single(static each => each.StartsWith("result.comment", StringComparison.Ordinal))[15..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(sentence, first, first + count - 1);
        Assert.Contains($"SetMsgType({rating},{sentence - first},", calls, StringComparison.Ordinal);
        Assert.Contains("SetRareOnpNum(2,", calls, StringComparison.Ordinal);
        Assert.Contains("SetHitRareOnp(1,false,", calls, StringComparison.Ordinal);
        Assert.False(over(player));
        Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString("AllFinish")], out _));
        Assert.True(over(player));
    }

    [Fact]
    public void TheRevivalAsksForDonsPosesAndTellsItsSuccess()
    {
        var player = show("retry_game", static _ => { });

        Assert.Contains("SetNorma(40,", told(player), StringComparison.Ordinal);
        Assert.Equal(["don.motion don_fukkatu_face01,don_fukkatu_face01,1", "don.motion don_fukkatu_face01,don_fukkatu_face01,2"], _asked.Take(2)); // the stand-in itself asks for more
        ask(player, "AskMotion", 0, 5, 56);
        Assert.Equal("don.motion don_swing01,don_fukkatu_face01,1", _asked[^1]);
        ask(player, "AskCamera");
        Assert.Equal("revival.won ", _asked[^1]);
    }

    [Fact]
    public void TheGameOverWaitsForTheRewardsOverIt()
    {
        var player = show("gameover", static player =>
        {
            player.Publish("gameover.waiting", LumenHostValue.FromBoolean(true));
            player.Publish("player.joined", LumenHostValue.FromBoolean(false), 1);
            player.Publish("player.joined", LumenHostValue.FromBoolean(true), 2);
            player.Publish("player.guest", LumenHostValue.FromBoolean(true), 1);
            player.Publish("player.guest", LumenHostValue.FromBoolean(false), 2);
        });

        double ready()
        {
            Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString("IsReady_Gameover")], out var answer));
            return answer.AsNumber();
        }
        Assert.DoesNotContain("SetPlayerBasicData", told(player), StringComparison.Ordinal); // only once asked
        Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString("GetPlayerInfo_Gameover")], out _));
        Assert.Contains("SetPlayerBasicData(0,false,false,", told(player), StringComparison.Ordinal);
        Assert.Contains("SetPlayerBasicData(1,true,true,", told(player), StringComparison.Ordinal);
        Assert.Equal(0, ready());
        player.Publish("gameover.waiting", LumenHostValue.FromBoolean(false));
        Assert.Equal(1, ready());
        Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString("LumenTerminate_Gameover")], out _));
        Assert.True(over(player));
    }

    private static readonly AiBattleOutcome Battle = new([new(true, new(20, 3, 1, 5), default), new(false, new(18, 4, 2, 5), default), new(true, default, default)]);

    [Fact]
    public void AiBattlesSectionsWaitForTheNormalResultsAndEnd()
    {
        // Traced: a 3-point win at 6 points into rank 2; the first section's best before.
        var player = show("result_section", static player =>
        {
            // The normal results can close before the movie is ready.
            player.Emit("result.closed");
            ResultNames.PublishAi(player, Battle, new(2, 3, 6, 3, true, false, 15, 13, 20), [new(19, 0, 0, 0)]);
        });

        var calls = told(player);
        foreach (var call in new[] { "SetWinOrLoseSection(1,true,", "SetWinOrLoseSection(2,false,", "SetWinTokenNumber(6,3,true,", "SetRankNumber(2,3,false,",
            "SetNextRankNumber(15,", "SetNextRewardNumber(20,false,", "SetRyoNoteNumber(1,19,20,", "SetRyoNoteNumber(2,0,18,", "SetWinNumber(13,1," })
            Assert.Contains(call, calls, StringComparison.Ordinal);
        Assert.Single(calls.Split("Start(")[1..]);
        for (var tick = 0; tick < 700; tick++)
            player.Advance();
        Assert.False(over(player)); // 13 s
        for (var tick = 0; tick < 100; tick++)
            player.Advance();
        Assert.True(over(player));
        Assert.Contains("SetWinTotalFlag(true,", told(show("result_bg", static player => ResultNames.PublishAi(player, Battle, AiResultNumbers.NewPlayer, null))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("remind", 2, 7, 4, 6, "SetRankNumber(2,false,", "SetNextWinPointNumber(7,", "SetNextRewardNumber(6,false,")]
    [InlineData("remind", 10, 0, 100, 0, "SetRankNumber(10,true,", "SetNextWinPointNumber(0,", "SetNextRewardNumber(0,true,")]
    [InlineData("rankup", 2, 15, 2, 1, "SetRankNumber(1,2,false,", "SetNextRankNumber(15,")] // session-ai-battle-10
    [InlineData("reward", 1, 1, 1, 2, "SetWinNumber(1,false,", "SetNextRewardNumber(2,")] // -9
    [InlineData("reward", 1, 1, 10, 10, "SetWinNumber(10,false,", "SetNextRewardNumber(10,")] // -4
    public void AiBattlesStandingScreensGetTheirNumbers(string screen, int rank, int toRank, int wins, int toReward, params string[] expected)
    {
        var player = show(screen, player =>
        {
            foreach (var (name, value) in new[] { ("ai.rank", rank), ("ai.toRank", toRank), ("ai.wins", wins), ("ai.toReward", toReward), ("result.aiRank", rank - 1), ("result.aiRankAfter", rank) })
                player.Publish(name, LumenHostValue.FromNumber(value));
        });

        Assert.All(expected, call => Assert.Contains(call, told(player), StringComparison.Ordinal));
        Assert.DoesNotContain("SetExitSignal", told(player), StringComparison.Ordinal);
        player.Emit("screen.timeUp");
        Assert.Equal(screen == "remind", told(player).Contains("SetExitSignal", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCreditLineAsksTheDrumThatIsFree()
    {
        var player = show("msg_coins", static _ => { });
        var length = 0;
        // What the app tells before a tick, then the calls it brought.
        string tick(string screen, int joined, bool busy = false, bool joinable = true, bool seats = false, int? credits = null)
        {
            player.Publish("screen.name", LumenHostValue.FromString(screen));
            for (var drum = 1; drum <= 2; drum++)
                player.Publish("player.joined", LumenHostValue.FromBoolean((joined & drum) != 0), drum);
            player.Publish("app.arcade", LumenHostValue.FromBoolean(!seats));
            player.Publish("card.busy", LumenHostValue.FromBoolean(busy));
            player.Publish("credits.joinable", LumenHostValue.FromBoolean(joinable));
            player.Publish("seat.open", LumenHostValue.FromBoolean(seats));
            player.Publish("credits.shown", LumenHostValue.FromBoolean(true));
            player.Publish("credits.freePlay", LumenHostValue.FromBoolean(credits is null));
            player.Publish("credits.service", credits is null ? LumenHostValue.Undefined : LumenHostValue.FromBoolean(false));
            foreach (var (name, value) in new[] { ("credits.count", credits), ("credits.toJoin", credits is { } has ? Math.Max(0, 1 - has) : null), ("credits.toPair", credits is { } two ? Math.Max(0, 2 - two) : null) })
                player.Publish(name, value is { } number ? LumenHostValue.FromNumber(number) : LumenHostValue.Undefined);
            player.Emit("screen.told");
            var all = told(player);
            var added = all[length..];
            length = all.Length;
            return added;
        }

        // Free play, one player on the left: the message is the other drum's; a partner online takes it, and leaves.
        var calls = tick("select", 1);
        Assert.Contains("SetVisibieMsg(true,", calls, StringComparison.Ordinal);
        Assert.Contains("SetMsgNum(0,-1,", calls, StringComparison.Ordinal);
        Assert.Contains("SetMsgNum(1,0,", calls, StringComparison.Ordinal);
        Assert.Empty(tick("select", 1)); // nothing changed: nothing said, or its fade starts over
        Assert.Contains("SetVisibieMsg(false,", tick("select", 1, joinable: false), StringComparison.Ordinal);
        Assert.Contains("SetVisibieMsg(true,", tick("select", 1), StringComparison.Ordinal);
        Assert.Contains("SetMsgNum(0,0,", tick("result", 1) + tick("select", 2), StringComparison.Ordinal); // the right drum plays

        // Both drums choose who plays: no message.
        calls = tick("entry", 1, seats: true);
        Assert.True(calls.LastIndexOf("SetVisibieMsg(false,", StringComparison.Ordinal) > calls.LastIndexOf("SetVisibieMsg(true,", StringComparison.Ordinal));

        // Coins, a card read at the entry: no message over its dialog, not even by a coin.
        tick("title", 0, credits: 0);
        tick("entry", 0, credits: 0);
        Assert.Contains("SetVisibieMsg(false,", tick("entry", 0, busy: true, credits: 0), StringComparison.Ordinal);
        calls = tick("entry", 0, busy: true, credits: 1);
        Assert.Contains("SetCoinNum(1,", calls, StringComparison.Ordinal);
        Assert.DoesNotContain("SetMsgNum", calls, StringComparison.Ordinal);
        calls = tick("entry", 0, credits: 1);
        Assert.Contains("SetVisibieMsg(true,", calls, StringComparison.Ordinal);
        Assert.Contains("SetMsgNum(1,1,", calls, StringComparison.Ordinal);

        // The left drum joins: the panel opens on the right one, its message 0.85 s later (traced). Then that one joins.
        Assert.Contains("SetVisibleSplitPanel(false,true,", tick("entry", 1, credits: 0), StringComparison.Ordinal);
        calls = "";
        for (var wait = 0; wait < 51; wait++)
            calls += tick("entry", 1, credits: 0);
        Assert.Contains("SetVisibieMsg(true,", calls, StringComparison.Ordinal);
        Assert.Contains("SetVisibleSplitPanel(false,false,", tick("entry", 3, credits: 0), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTutorialMovesDonBetweenTheLaneAndTheBalloons()
    {
        hearTheApp();
        var player = show("tutorial", static player => player.Publish("player.joined", LumenHostValue.FromBoolean(true), 1));
        Assert.Contains("SetPlayerStatus(true,", told(player), StringComparison.Ordinal);
        Assert.Equal(["don.stand don1p,gameplay", "don.motion -,don_normal,1", "sound.play VO_HOWTOPLAY#0"], _asked);
        _asked.Clear();
        foreach (var trigger in new double[] { 17, 16, 18, 21, 21, 23 }) // traced
            ask(player, "AskTrigger", 0, trigger);
        Assert.Equal(["don.stand don1pM,balloon", "don.motion don_balloon_loop,don_balloon_nobeat,1", "don.motion don_balloon_success,don_balloon_nobeat,1",
            "don.stand don1pM,kusudama", "don.motion don_kusu1P_in,don_kusu1P_nobeat,1", "don.stand don1pM,kusudama", "don.motion don_kusu1P_loop,don_kusu1P_nobeat,1",
            "don.stand don1p,gameplay", "don.motion -,don_normal,1"], _asked);
        _asked.Clear();
        ask(player, "AskEffect", 0, 1);
        ask(player, "AskEffect", 0, 4);
        ask(player, "AskVoice", 0, 2);
        Assert.Equal(["sound.play SE_COM#3", "sound.play SE_HOWTOPLAY#2", "sound.play VO_HOWTOPLAY#1"], _asked);
    }

    [Fact]
    public void TheModeTutorialsAskByTheirOwnNumbersAndEnd()
    {
        hearTheApp();
        LumenHostValue lumen(LumenPlayer player, string name, params LumenHostValue[] arguments)
        {
            Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString(name), .. arguments], out var answer));
            return answer;
        }
        static LumenHostValue number(double value) => LumenHostValue.FromNumber(value);

        var waiwai = show("waiwai_tutorial", static _ => { });
        Assert.Single(told(waiwai).Split("Start(")[1..]);
        for (var id = 0; id <= 5; id += 5)
            lumen(waiwai, "PlayVO", number(id));
        foreach (var id in new[] { 0, 8, 9, 12, 13, 14, 15 }) // traced; the last is none of its
            lumen(waiwai, "PlaySE", number(id), number(-1));
        Assert.Equal(["sound.play VO_WAIATTR#0", "sound.play VO_WAIATTR#6", "sound.play SE_WAITUTOR#0", "sound.play SE_WAITUTOR#8", "sound.play SE_WAITUTOR#10",
            "sound.play SE_WAITUTOR#13", "sound.play SE_WAITUTOR#15", "sound.play SE_WAITUTOR#17"], _asked);
        Assert.False(over(waiwai));
        lumen(waiwai, "AllFinish");
        Assert.True(over(waiwai));

        _asked.Clear();
        var ai = show("ai_tutorial", static player => player.Publish("player.joined", LumenHostValue.FromBoolean(true), 2));
        Assert.Contains("SetPlayerJoin(undefined,true,", told(ai), StringComparison.Ordinal);
        Assert.True(told(ai).Split("Start(").Length > 4); // every frame
        // Its music starts once, however often it is asked for.
        lumen(ai, "PlayStream");
        for (var time = 0; time < 2; time++)
        {
            lumen(ai, "SetBGM", LumenHostValue.FromString("JINGLE_AIBTL_TUTOR"));
            lumen(ai, "PlayStream");
        }
        lumen(ai, "PlaySound", number(415), number(3));
        Assert.Equal(["screen.music JINGLE_AIBTL_TUTOR", "sound.play VO_AIBTL_INFO#3"], _asked);
        // Two minutes from the first page that starts its time.
        lumen(ai, "StartTimer");
        for (var tick = 0; tick < 7100; tick++)
        {
            if (tick == 3000)
                lumen(ai, "StartTimer");
            ai.Advance();
        }
        Assert.False(over(ai));
        for (var tick = 0; tick < 110; tick++)
            ai.Advance();
        Assert.True(over(ai));
    }

    [Fact]
    public void TheAttractsCommandsPlayAndEnd()
    {
        hearTheApp();
        var title = show("attract", static _ => { });
        LumenHostValue command(string name, params LumenHostValue[] arguments)
        {
            Assert.True(title.TryInvokeCallback("AskCommand", [LumenHostValue.FromString(name), .. arguments], out var answer));
            return answer;
        }
        command("AssignStream", LumenHostValue.FromString("JINGLE_OPENING"));
        Assert.True(command("IsReadyStream").AsBoolean());
        command("PlayStream");
        command("SEPlay", LumenHostValue.FromNumber(2));
        command("VOPlay", LumenHostValue.FromNumber(0));
        command("VOPlay", LumenHostValue.FromNumber(-1));
        Assert.Equal(["screen.music JINGLE_OPENING", "sound.play SE_ATTRACT#2", "sound.play VO_ATTRACT#0"], _asked);
        Assert.False(over(title));
        command("End");
        Assert.True(over(title));
    }

    [Fact]
    public void ANameBoardTakesItsPlayerThenShowsAsTold()
    {
        var board = show("player_name", static _ => { });
        GuestNameBoard.Show(board, 1, "Don", visible: false, cover: true, profile: new(1, "Don") { Title = "Master", TitlePlate = 7 });
        GuestNameBoard.Tell(board, "fadeIn");
        Assert.Equal("SetPlayer(1,undefined,undefined,undefined) SetKinotake(-1,undefined,undefined,undefined) SetTitleName(Master,undefined,undefined,undefined) "
            + "SetTitlePanelID(0,undefined,undefined,undefined) SetDani(0,false,undefined,undefined) SetCover(true,undefined,undefined,undefined) "
            + "SetNameSize(0,undefined,undefined,undefined) Apply(undefined,undefined,undefined,undefined) Fadein(undefined,undefined,undefined,undefined) ", told(board));

        board = show("player_name", static _ => { });
        GuestNameBoard.Show(board, 0, "", profile: new(1, "Don"));
        GuestNameBoard.Tell(board, "fadeOut");
        GuestNameBoard.Tell(board, "hide");
        Assert.EndsWith("SetVisible(true,undefined,undefined,undefined) Fadeout(undefined,undefined,undefined,undefined) SetVisible(false,undefined,undefined,undefined) ",
            told(board), StringComparison.Ordinal);
        Assert.Contains("SetTitleName(,", told(board), StringComparison.Ordinal);
        Assert.Contains("SetCover(false,", told(board), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("entry", false, true, "SetMusicNum(0 SetTime(50 SetShadow(true Start(50,true Pause( Resume( Stop(")]
    [InlineData("entry", true, true, "SetMusicNum(0 SetTime(50 SetShadow(true SetTime(50 Stop( Pause( Resume( Stop(")] // the cabinet's clocks stand
    [InlineData("entry", false, false, "SetMusicNum(0 SetTime(50 SetShadow(true SetVisible(false Start(50,true SetVisible(false Pause( Resume( Stop(")]
    [InlineData("select", false, true, "SetMusicNum(0 SetTime(100 SetFinalStage(true SetMusicNum(3 SetVisible(true Start(50,true Pause( Resume( Stop(")]
    [InlineData("result", false, true, "SetMusicNum(0 SetTime(100 SetVisible(false Tween_FadeIn( Start(50,true Pause( Resume( Stop(")] // the reward shop
    [InlineData(null, false, true, "SetMusicNum(0 SetShadow(true SetVisible(true Start(50,true Pause( Resume( Stop(")] // over a paused song
    public void TheTimerCountsAsItsScreenHasIt(string? screen, bool frozen, bool shown, string calls)
    {
        var counter = show("time_counter", player =>
        {
            if (screen is not null)
                player.Publish("screen.name", LumenHostValue.FromString(screen));
            player.Publish("timer.frozen", LumenHostValue.FromBoolean(frozen));
            player.Publish("timer.shown", LumenHostValue.FromBoolean(shown));
            player.Publish("song.stage", LumenHostValue.FromNumber(3));
            player.Publish("song.finalStage", LumenHostValue.FromBoolean(true));
        });
        counter.Emit("timer.start", LumenHostValue.FromNumber(50));
        counter.Emit("timer.pause", LumenHostValue.FromBoolean(true));
        counter.Emit("timer.pause", LumenHostValue.FromBoolean(false));
        counter.Emit("timer.stop");
        Assert.Equal(calls, string.Join(' ', told(counter).Split(") ", StringSplitOptions.RemoveEmptyEntries)
            .Select(static call => call.Replace(",undefined", "", StringComparison.Ordinal).Replace("undefined", "", StringComparison.Ordinal))));
    }

    [Fact]
    public void TheLegendAndTheMessageBandFollowTheirStates()
    {
        static string calls(LumenPlayer player) => told(player).Replace(",undefined", "", StringComparison.Ordinal);

        var legend = show("indicator", static player => player.Publish("screen.name", LumenHostValue.FromString("select")));
        legend.Publish("player.legend", LumenHostValue.FromNumber(4), 2);
        legend.Publish("player.legend", LumenHostValue.FromNumber(0), 1);
        Assert.Equal("SetScene(2) SetType(0,0) SetType(1,0) SetType(0,2) SetType(1,4) SetType(0,0) ", calls(legend));

        var band = show("over_msg", static _ => { });
        foreach (var (name, step) in new[] { ("card.step", "reading"), ("card.step", "read"), ("card.step", null), ("card.step", "failed"), ("card.step", null),
            ("card.step", "playing"), ("card.step", null), ("shop.server", "connecting"), ("shop.server", "bought"), ("shop.server", null) })
            band.Publish(name, step is null ? LumenHostValue.Undefined : LumenHostValue.FromString(step));
        Assert.Equal("TweenVisible(false,0,0) SetType(0) TweenVisible(true,15,0) SetType(2) TweenVisible(false,15,0) SetType(7) TweenVisible(true,15,0) "
            + "TweenVisible(false,15,0) SetType(11) TweenVisible(true,15,0) TweenVisible(false,15,0) SetType(0) TweenVisible(true,15,0) SetType(27) "
            + "TweenVisible(true,15,0) TweenVisible(false,15,0) ", calls(band));
    }

    [Fact]
    public void TheShopSellsAndShowsACreditsMedals()
    {
        static LumenHostValue number(double value) => LumenHostValue.FromNumber(value);
        static LumenHostValue yes(bool value) => LumenHostValue.FromBoolean(value);
        static string calls(LumenPlayer player) => told(player).Replace(",undefined", "", StringComparison.Ordinal);
        hearTheApp();
        var visit = show("reward_shop", player =>
        {
            player.Publish("shop.open", yes(true));
            player.Publish("shop.season", number(4));
            player.Publish("shop.telop", LumenHostValue.FromString("Winter"));
            player.Publish("shop.medalCap", number(7600));
            player.Publish("player.joined", yes(true), 1);
            player.Publish("shop.medals", number(4950), 1);
            foreach (var (at, no, type, id, price) in new[] { (0, 1, 5, 117, 500), (1, 5, 1, 865, 1300) })
            {
                player.PublishItem("shop.goodNo", at, number(no));
                player.PublishItem("shop.goodType", at, number(type));
                player.PublishItem("shop.goodId", at, number(id));
                player.PublishItem("shop.goodPrice", at, number(price));
                player.PublishItem("shop.goodOwned", at * 2, yes(at == 1));
                player.PublishItem("shop.goodOwned", at * 2 + 1, yes(false));
            }
            player.PublishItem("shop.goodGenre", 1, number(8));
            for (var course = 0; course < 4; course++)
                player.PublishItem("shop.goodStars", 4 + course, number(3 + course));
        });
        Assert.Equal("Settings(1,4) Telop(Winter) PushGoods(1,5,117,500) SetAcquiredGoods(1,false,false) PushGoods(5,1,865,1300) SetAcquiredGoods(5,true,false) "
            + "SetGenreGoods(8) SetStarGoods(3,4,5,6) SetPlayerEnter(1,false,false) SetPlayerEnter(0,true,true) SetPlayerMedal(4950,7600,0,0) ", calls(visit));
        Assert.Equal(["screen.music JINGLE_GOHOBI"], _asked);
        _asked.Clear();

        LumenHostValue lumen(LumenPlayer player, string name, params double[] arguments)
        {
            Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString(name), .. arguments.Select(LumenHostValue.FromNumber)], out var answer));
            return answer;
        }
        // A costume is put on, a song silences the music and gives him his own looks back.
        Assert.True(lumen(visit, "UpdatePreview", 0, 5, 117).AsBoolean());
        Assert.True(lumen(visit, "UpdatePreview", 0, 1, 865).AsBoolean());
        Assert.False(lumen(visit, "UpdatePreview", 0, 1, 865).AsBoolean());
        lumen(visit, "UpdateFillrect", 8, 5, 117);
        lumen(visit, "RequestSE", 0, 12);
        lumen(visit, "RequestVO", 0, 3);
        lumen(visit, "SetMotion", 0, 48, 61);
        lumen(visit, "SendShopServer", 0, 1);
        Assert.Equal(["shop.preview 1,5,117", "screen.music -", "shop.preview 1,1,865", "shop.preview 1,1,865", "shop.picture detail_icon_1p,icon,5,117",
            "sound.play SE_GOHOBI#9", "sound.play VO_GOHOBI#4", "don.motion don_entry1P_cosch_out,don_general_loop,1", "shop.buy 1,1"], _asked);
        _asked.Clear();
        visit.Emit("shop.answer", number(4450));
        Assert.EndsWith("UpdateMedal(4950,0) UpdateMedal(4950,500) ", calls(visit), StringComparison.Ordinal);
        for (var tick = 0; tick < 230; tick++)
            visit.Advance();
        Assert.EndsWith("ResponseServer(0) ", calls(visit), StringComparison.Ordinal);
        Assert.Contains("shop.answered ", _asked);
        visit.Emit("shop.answer"); // refused
        visit.Advance();
        visit.Advance();
        Assert.EndsWith("UpdateMedal(4950,500) ResponseServer(1) ", calls(visit), StringComparison.Ordinal);

        // Its 100 seconds, which stand while it asks for that.
        _asked.Clear();
        lumen(visit, "StartTimer");
        for (var tick = 0; tick < 3000; tick++) visit.Advance();
        lumen(visit, "PauseTimer");
        for (var tick = 0; tick < 3000; tick++) visit.Advance();
        Assert.Equal(50, lumen(visit, "GetSecTimer").AsNumber());
        lumen(visit, "ResumeTimer");
        for (var tick = 0; tick < 2999; tick++) visit.Advance();
        Assert.False(lumen(visit, "IsTimeup").AsBoolean());
        visit.Advance();
        Assert.True(lumen(visit, "IsTimeup").AsBoolean());
        Assert.Equal(["timer.run -", "timer.run -", "timer.run -"], _asked);
        lumen(visit, "NotifyEndSequence");
        visit.Advance();
        Assert.True(over(visit));

        _asked.Clear();
        var medals = show("reward_shop", player =>
        {
            player.Publish("shop.season", number(4));
            player.Publish("shop.telop", LumenHostValue.FromString("Winter"));
            player.Publish("shop.medalCap", number(7600));
            player.Publish("player.joined", yes(true), 2);
            player.Publish("shop.medals", number(1450), 2);
            player.Publish("shop.medalsPaid", number(550));
            player.Publish("shop.bonusDay", yes(true));
            player.Publish("shop.bonusWeek", yes(false));
            player.Publish("shop.bonusMonth", yes(true));
            player.PublishItem("shop.rewardType", 0, number(3));
            player.PublishItem("shop.rewardId", 0, number(43));
        });
        Assert.Equal("Settings(0,4) Telop(Winter) SetPlayerEnter(0,false,false) SetPlayerEnter(1,true,true) SetPlayerBonus(true,false,true) "
            + "SetPlayerMedal(1450,7600,0,550) PushReward(3,43) ", calls(medals));
        Assert.Equal(["screen.music JINGLE_SOGO2"], _asked);
        lumen(medals, "NotifyEndSequence");
        for (var tick = 0; tick < 120; tick++) medals.Advance();
        Assert.False(over(medals)); // its last frame stays up
        medals.Advance();
        Assert.True(over(medals));
    }

    [Fact]
    public void TheCourseListGetsItsCoursesOnceTheyAreLoaded()
    {
        static string calls(LumenPlayer player) => told(player).Replace(",undefined", "", StringComparison.Ordinal);
        hearTheApp();
        var player = show("dani_select", static player =>
        {
            player.Publish("player.joined", LumenHostValue.FromBoolean(false), 1);
            player.Publish("player.joined", LumenHostValue.FromBoolean(true), 2);
        });
        LumenHostValue lumen(string name, params double[] arguments)
        {
            Assert.True(player.TryInvokeCallback("AskLumen", [LumenHostValue.FromString(name), .. arguments.Select(LumenHostValue.FromNumber)], out var answer));
            return answer;
        }
        Assert.False(lumen("IsInitWait").AsBoolean()); // still loading
        Assert.Equal("", calls(player));

        // Two courses: a rank whose songs the library lacks, then a challenge the player has passed.
        DanCourseSong song(string title, int course) => new("key-" + title, course, title, 100, ["chart-" + title]);
        List<DanCourse> courses =
        [
            new(1, "四級", "lacking", [new("goods", [90], [95])], [song("Missing", 2)]),
            new(2, "Trial", "passed", [new("soul_gauge", [98], [100]), new("bads", [10, 9], [5, 4]), new("rolls", [30], [40])], [song("One", 3), song("Two", 4)]),
        ];
        var songs = new List<SongDescriptor?>();
        DaniSelectBoards.Tell(player, "test", [.. courses.Select(static course => DanCourseStatus.Of(course, []))], new Dictionary<string, int> { ["passed"] = 1 },
            static _ => null, static _ => 6, songs);
        Assert.Equal(["Missing", "One", "Two"], songs.Select(static each => each!.Title.Primary));
        Assert.True(lumen("IsInitWait").AsBoolean());
        Assert.True(lumen("IsInitWait").AsBoolean()); // told once
        // None can be played here, so the cursor starts on the first. A requirement of each song's own has no place on the board.
        Assert.Equal($"SetPlayer(1,1,25) AssignDani(30) SetDaniStatus(true,0,0) AssignDani({DanRanks.Of("四級")}) SetDaniStatus(false,100,0) AssignMusic(0,6,2,0) AssignCondition(1,90) "
            + "AssignDani(29) SetDaniStatus(false,200,2) SetChallengeID(1) AssignMusic(1,6,3,0) AssignMusic(2,6,4,0) AssignCondition(0,98) AssignCondition(7,30) ", calls(player));

        // The movie's keys come later: they are the right drum's.
        player.Advance();
        Assert.DoesNotContain("keys", calls(player), StringComparison.Ordinal);
        Assert.True(player.TryInvokeCallback("AskKeys", []));
        player.Advance();
        player.Advance();
        Assert.EndsWith("AssignCondition(7,30) keys+1 keys-0 ", calls(player), StringComparison.Ordinal);
        Assert.True(player.TryInvokeCallback("AskBoards", []));
        Assert.EndsWith("keys-0 ResetBoards7 ", calls(player), StringComparison.Ordinal); // the movie's own still runs

        lumen("RequestFillrect", 9, 2);
        lumen("RequestSE", 5, 57);
        lumen("RequestTaikoSE", 1, 1);
        lumen("SetMotion", 1, 76, 76);
        lumen("LumenTerminate");
        lumen("SetSelectedInfo", 0);
        lumen("LumenTerminate");
        lumen("SetSelectedInfo", 2);
        lumen("LumenTerminate");
        Assert.Equal(["dojo.title fillrect_9,2", "sound.play VO_SELECT#57", "sound.play SE_COM#3", "don.motion don_select2P_out,don_select2P_out,2",
            "dojo.pick ", "dojo.pick ", "dojo.pick 1"], _asked);
    }

    [Fact]
    public void TheMoviesMotionsAndSoundsBecomeRequests()
    {
        // sound.play goes to the app's requests, one for the whole process: only this test reads them.
        var sounds = new List<string>();
        Lumen.Provider.WdRequests.App = new Lumen.Provider.WdRequests("app").Handle("sound.play", arguments =>
        {
            sounds.Add(arguments[0].AsString());
            return null;
        });

        var one = show([Clear], new CreditState { SongInfo = new(0, 1) });
        ask(one, "AskMotion", 1, 40, -1);
        Assert.Equal("don.motion don_result_full_koshibai,-,2", _asked[^1]);
        ask(one, "AskEffect", 1, 1);
        ask(one, "AskEffect", 1, 3);
        ask(one, "AskEffect", 0, 6);
        ask(one, "AskVoice", 1, 5);
        ask(one, "AskVoice", 0, 9);
        Assert.Equal(["SE_RESULT#3", "SE_RESULT#18", "VO_RESULT#9", "VO_RESULT#17"], sounds);

        sounds.Clear();
        var two = show([Clear, Almost], new CreditState { SongInfo = new(0, 1) });
        ask(two, "AskEffect", 2, 1);
        ask(two, "AskEffect", 0, 6);
        ask(two, "AskVoice", 2, 6);
        Assert.Equal(["SE_RESULT#5", "SE_RESULT#22", "VO_RESULT#12"], sounds);

        sounds.Clear();
        var standing = show("remind", static _ => { });
        foreach (var type in new double[] { 0, 1, 420, 421, 7 })
            Assert.True(standing.TryInvokeCallback("AskLumen", [LumenHostValue.FromString("PlaySound"), LumenHostValue.FromNumber(type), LumenHostValue.FromNumber(4)], out _));
        Assert.Equal(["VO_COM#4", "SE_COM#4", "VO_AIBTL_RSLT#4", "SE_AIBTL_RSLT#4"], sounds); // traced (421, 0/1/4)

        sounds.Clear();
        var ai = show([Almost], new CreditState { SongInfo = new(0, 1), AiBattle = true });
        ask(ai, "AskEffect", 1, 1);
        ask(ai, "AskEffect", 0, 6);
        ask(ai, "AskClose");
        Assert.Equal(["SE_AIBTL_RSLT#8", "SE_RESULT#20"], sounds);
        Assert.Equal("result.continue ", _asked[^1]);
        Assert.DoesNotContain("SetEndMessage", told(ai), StringComparison.Ordinal);
        Assert.Contains("SetSupportFlag(false,", told(ai), StringComparison.Ordinal);
    }
}
