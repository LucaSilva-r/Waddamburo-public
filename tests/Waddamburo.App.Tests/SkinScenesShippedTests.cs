using Waddamburo.Formats.Package;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Runtime;
using Waddamburo.App.Frontends;
using Waddamburo.Game.Scenes;
using Waddamburo.Skins.Green;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.App.Tests;

public sealed class SkinScenesShippedTests
{
    [NativeTextureTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void GreenLibraryArtExistsAndDecodesForEveryDestination(int scale)
    {
        var root = Path.Combine(Path.GetDirectoryName(Movies())!, "skins", "green", "song_select", "libraries");
        var folders = Enum.GetNames<Waddamburo.Catalog.SongSourceKind>().Concat(["Search", "Group", "Sort"]);
        foreach (var source in folders)
        {
            var dir = Path.Combine(root, source);
            var patternSvg = File.ReadAllBytes(Path.Combine(dir, "pattern.svg"));
            var pattern = Presentation.SvgTextures.Decode(patternSvg, scale);
            Assert.True(pattern.HasValue, source);
            Assert.Equal((460 * scale, 448 * scale), (pattern.Value.Width, pattern.Value.Height));

            var pngPath = Path.Combine(dir, "illustration.png");
            var svgPath = Path.Combine(dir, "illustration.svg");
            if (source == "Stock")
            {
                Assert.False(File.Exists(pngPath));
                Assert.False(File.Exists(svgPath));
                continue;
            }
            Assert.True(File.Exists(pngPath) || File.Exists(svgPath), source);

            if (File.Exists(pngPath))
            {
                var (width, height, pixels) = Waddamburo.Upscale.PngFile.Read(pngPath);
                Assert.Equal(width * 360u, height * 192u);
                var painted = 0;
                for (var i = 3; i < pixels.Length; i += 4)
                    if (pixels[i] != 0) painted++;
                Assert.InRange(painted, pixels.Length / 100, pixels.Length / 4 - 1);
                if (source is "OsuStable" or "OsuLazer")
                {
                    var centre = ((int)(height / 2) * (int)width + (int)(width / 2)) * 4;
                    var white = 0;
                    for (var i = centre - (int)(width / 4) * 4; i < centre + (int)(width / 4) * 4; i += 4)
                        if (pixels[i + 1] > 245 && pixels[i + 3] > 245) white++;
                    Assert.True(white > 10, source);
                }
            }
            else
            {
                var image = Presentation.SvgTextures.Decode(File.ReadAllBytes(svgPath), scale);
                Assert.True(image.HasValue, source);
                Assert.Equal((192 * scale, 360 * scale), (image.Value.Width, image.Value.Height));
                var pixels = image.Value.Rgba;
                var painted = 0;
                for (var i = 3; i < pixels.Length; i += 4)
                    if (pixels[i] != 0) painted++;
                Assert.InRange(painted, pixels.Length / 100, pixels.Length / 4 - 1);
            }
        }
    }

    [Fact]
    public void GreenLibrarySwapCarriesTheOpenFolderAndReplacesBoardsOnlyBelowTheScreen()
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{kind:"genre", row:4}, {kind:"genre", row:7}];
            list.boards = [];
            for (var i = 0; i < SLOTS.length; i++) list.boards.push({_y:0});
            list.slot = function(i) { return this.boards[i]; };
            list.layers = {_y:10, genreFolder_:{_y:12}, genreName_:{_y:25}, genreDetail_:{_y:40}};
            list.clip = function() { return this.layers; };
            list.cursorShown = function(on) { _root.cursor = on; };
            list.dressAll = function() {
                _root.changedAt = this.clip()._y + this.slot(CENTER)._y;
                _root.row = this.centre().row;
            };
            list.swapStart(7);
            list.swapTick();
            _root.edgesFirst = list.slot(0)._y > list.slot(CENTER)._y;
            for (var frame = 1; frame < SWAP_TIME + CENTER * SWAP_STAGGER; frame++) list.swapTick();
            _root.folder = list.layers.genreFolder_._y;
            _root.detail = list.layers.genreDetail_._y;
            _root.midTitle = list.layers.genreName_._y;
            list.layers.genreName_._y = 31;
            list.swapTick();
            _root.centreFirst = list.slot(CENTER)._y < list.slot(0)._y;
            for (var tick = 0; tick < 60 && list.ls == "swap"; tick++) list.swapTick();
            _root.title = list.layers.genreName_._y;
            _root.parentY = list.layers._y;
            _root.state = list.ls;
            """);
        Assert.Equal(true, player.ReadScriptValue("edgesFirst"));
        Assert.Equal(610d, player.ReadScriptValue("changedAt"));
        Assert.Equal(7d, player.ReadScriptValue("row"));
        Assert.Equal(12d, player.ReadScriptValue("folder"));
        Assert.Equal(40d, player.ReadScriptValue("detail"));
        Assert.Equal(25d, player.ReadScriptValue("midTitle"));
        Assert.Equal(10d, player.ReadScriptValue("parentY"));
        Assert.Equal(true, player.ReadScriptValue("centreFirst"));
        Assert.Equal(31d, player.ReadScriptValue("title"));
        Assert.Equal(true, player.ReadScriptValue("cursor"));
        Assert.Equal("idle", player.ReadScriptValue("state"));
    }

    [Fact]
    public void GreenLibraryLinksAndBrowseOptionsRequestNewRowsWithoutOpeningCourses()
    {
        var opened = new List<int>();
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.rowCount = 3;
            list.mKind = ["folder", "folder", "folder"];
            list.mOpen = [true, false, false];
            list.mDepth = [0, 1, 0];
            list.mReplace = [false, true, true];
            list.mCount = [1];
            list.build();
            _root.library = list.lib;
            list.cur = 1;
            list.decide();
            _root.option = list.ls;
            list.cur = 3;
            list.tapDecide();
            _root.link = list.ls;
            list.rebuilt(true);
            list.mKind = ["folder", "folder"];
            list.mDepth = [0, 0];
            list.rowCount = 2;
            list.scanned();
            _root.state = list.ls;
            _root.target = list.pending;
            """, movie =>
        {
            movie.Publish("selected.row", LumenHostValue.FromNumber(1));
            movie.RequestHandler = (name, args) =>
            {
                if (name == "row.open") opened.Add((int)args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal([1, 2], opened);
        Assert.Equal(-1d, player.ReadScriptValue("library"));
        Assert.Equal("swap", player.ReadScriptValue("option"));
        Assert.Equal("swap", player.ReadScriptValue("link"));
        Assert.Equal("swap", player.ReadScriptValue("state"));
        Assert.Equal(1d, player.ReadScriptValue("target"));
    }

    [Fact]
    public void GreenSearchRebuildsInPlaceOpensFirstResultAndKeepsFolderStyle()
    {
        var opened = new List<int>();
        var selected = new List<int>();
        var player = RunGreenList("""
            var screen = new GreenSongSelect();
            screen.mode = "list";
            var list = new GreenListLogic(screen);
            list.home = [];
            list.boards = [];
            for (var i = 0; i < SLOTS.length; i++) {
                list.home.push(i * 100);
                list.boards.push({_x:0, _y:0, _alpha:100, _visible:true});
            }
            list.slot = function(i) { return this.boards[i]; };
            list.layers = {
                _y:0, _visible:true,
                stop: function() {},
                gotoAndPlay: function(label) { _root.played = label; },
                genreFolder_: {
                    _visible: false,
                    center_: { gotoAndStop: function(s) { _root.frameCenter = s; } },
                    left_: { rest: function(n, s) { _root.frameLeft = s; }, open: function(n, s) {}, edge: function() { return 0; } },
                    right_: { rest: function(n, s) { _root.frameRight = s; }, open: function(n, s) {}, edge: function() { return 0; } }
                },
                expand_: { _alpha: 0 },
                musicDetail_: { _visible: false, _alpha: 0 }
            };
            list.clip = function() { return this.layers; };
            list.cursorShown = function(on) { _root.cursor = on; };
            list.dressAll = function() { _root.dressedRow = this.centre().row; };

            // Dynamic search rebuild (replace=false, openAfter=true) jumps to Search (row 0) and opens it.
            list.rebuilt(false, true);
            _root.afterTrigger = list.ls;
            list.rowCount = 2;
            list.mKind = ["folder", "folder"];
            list.mOpen = [false, false];
            list.mDepth = [0, 0];
            list.mReplace = [false, false];
            list.mCount = [2, 5];
            list.mStyle = ["wd:07", "J-POP"];
            list.scanned();
            _root.stateAfterOpenTrigger = list.ls;
            _root.savedPos = list.lastPos[list.posKey(0)];

            // Simulate the Search folder now open with two songs of different source styles.
            list.rowCount = 4;
            list.mKind = ["folder", "song", "song", "folder"];
            list.mOpen = [true, false, false, false];
            list.mDepth = [0, 1, 1, 0];
            list.mReplace = [false, false, false, false];
            list.mCount = [2, 0, 0, 5];
            list.mStyle = ["wd:07", "J-POP", "バラエティ", "J-POP"];
            list.scanThen = "open";
            list.t = true;
            list.scanned();
            list.opened();
            var c = list.centre();
            _root.openedKind = c.kind;
            _root.openedRow = c.row;
            _root.songStyle = list.styleOf(c);
            _root.folderStyle = list.folderStyleOf(c);

            // Empty search (0 results) stays on the closed Search folder without opening.
            list.rebuilt(false, true);
            list.rowCount = 2;
            list.mKind = ["folder", "folder"];
            list.mOpen = [false, false];
            list.mDepth = [0, 0];
            list.mCount = [0, 5];
            list.mStyle = ["wd:07", "J-POP"];
            list.scanned();
            _root.emptyState = list.ls;
            """, movie =>
        {
            movie.Publish("selected.row", LumenHostValue.FromNumber(0));
            movie.RequestHandler = (name, args) =>
            {
                if (name == "row.open") opened.Add((int)args[0].AsNumber());
                if (name == "select.row") selected.Add((int)args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal("wait", player.ReadScriptValue("afterTrigger"));
        Assert.Equal("genre", player.ReadScriptValue("stateAfterOpenTrigger"));
        Assert.Equal("ジャンル決定（通常）", player.ReadScriptValue("played"));
        Assert.Equal(1d, player.ReadScriptValue("savedPos"));
        Assert.Equal([0], opened);
        Assert.Equal("song", player.ReadScriptValue("openedKind"));
        Assert.Equal(1d, player.ReadScriptValue("openedRow"));
        Assert.Equal([0, 1], selected); // the folder being opened, then its first song
        Assert.Equal("J-POP", player.ReadScriptValue("songStyle"));
        Assert.Equal("wd:07", player.ReadScriptValue("folderStyle"));
        Assert.Equal("wd:07", player.ReadScriptValue("frameCenter"));
        Assert.Equal("idle", player.ReadScriptValue("emptyState"));
    }

    [Fact]
    public void GreenBoardKeepsFolderBackingStyleOnMixedSourceSongsWhenScrolledOutside()
    {
        var player = RunGreenList("""
            var board = new GreenBoard();
            board.fill = { _alpha: 0 };
            board.gotoAndStop = function(s) { _root.boardState = s; };
            board.base_ = {
                gotoAndStop: function(s) { _root.baseStyle = s; },
                expand_: { _alpha: 100, _visible: true, gotoAndStop: function(s) {} },
                backboard_: { _alpha: 0 },
                folder_: {
                    _alpha: 0,
                    left_: { _alpha: 100, _x: 0 },
                    right_: { _alpha: 100, _x: 0 },
                    center_: { _xscale: 100, _x: 0 }
                }
            };
            board.spine_ = {
                _visible: false,
                gotoAndStop: function(s) { _root.spineStyle = s; },
                expand_: { _visible: true, gotoAndStop: function(s) {} },
                folder_: { _visible: true },
                backboard_: { _visible: true }
            };
            board.accessory_ = { _visible: false, _alpha: 100, gotoAndStop: function(s) {}, icon_: { _visible: false }, crown_: {} };
            board.folderaccessory_ = { icon_: { _visible: false, gotoAndStop: function(s) {} } };
            board.backword_ = { _alpha: 0 };

            // Song inside Search (folder wd:07) with source colour J-POP, viewed while cursor is outside Search.
            board.dress({ kind: "song", row: 1, folder: 0, pos: 1, size: 3 }, 2, "J-POP", "wd:07", false);
            _root.splitBase = _root.baseStyle;
            _root.splitSpine = _root.spineStyle;
            _root.splitBaseExpandAlpha = board.base_.expand_._alpha;
            _root.splitSpineVisible = board.spine_._visible;
            _root.splitSpineFolderVisible = board.spine_.folder_._visible;
            _root.splitBaseFolderAlpha = board.base_.folder_._alpha;

            // Widening hides both base_.expand_ and spine_.expand_.
            board.expand(true);
            _root.expandedSpineVisible = board.spine_.expand_._visible;

            // Ordinary same-style song disables split and restores base_.expand_.
            board.dress({ kind: "song", row: 4, folder: 3, pos: 1, size: 3 }, 2, "J-POP", "J-POP", false);
            _root.normalBase = _root.baseStyle;
            _root.normalBaseExpandAlpha = board.base_.expand_._alpha;
            _root.normalSpineVisible = board.spine_._visible;
            """);
        Assert.Equal("wd:07", player.ReadScriptValue("splitBase"));
        Assert.Equal("J-POP", player.ReadScriptValue("splitSpine"));
        Assert.Equal(0d, player.ReadScriptValue("splitBaseExpandAlpha"));
        Assert.Equal(true, player.ReadScriptValue("splitSpineVisible"));
        Assert.Equal(false, player.ReadScriptValue("splitSpineFolderVisible"));
        Assert.Equal(100d, player.ReadScriptValue("splitBaseFolderAlpha"));
        Assert.Equal(false, player.ReadScriptValue("expandedSpineVisible"));
        Assert.Equal("J-POP", player.ReadScriptValue("normalBase"));
        Assert.Equal(100d, player.ReadScriptValue("normalBaseExpandAlpha"));
        Assert.Equal(false, player.ReadScriptValue("normalSpineVisible"));
    }

    [Fact]
    public void GreenReturnFromSongStartsOnClosedFolderAndOpensToRememberedSong()
    {
        var selected = new List<int>();
        var player = RunGreenList("""
            var screen = new GreenSongSelect();
            screen.refreshIcons = function() {};
            var list = new GreenListLogic(screen);
            list.home = [];
            list.boards = [];
            for (var i = 0; i < SLOTS.length; i++) {
                list.home.push(i * 100);
                list.boards.push({_x:0, _y:0, _alpha:100, _visible:true});
            }
            list.slot = function(i) { return this.boards[i]; };
            list.layers = {
                _y:0, _visible:true,
                gotoAndPlay: function(label) {},
                genreFolder_: {
                    _visible: false,
                    center_: { gotoAndStop: function(s) {} },
                    left_: { rest: function(n, s) {}, open: function(n, s) {}, edge: function() { return 0; } },
                    right_: { rest: function(n, s) {}, open: function(n, s) {}, edge: function() { return 0; } }
                },
                expand_: { _alpha: 0 },
                musicDetail_: { _visible: false, _alpha: 0 }
            };
            list.clip = function() { return this.layers; };
            list.cursorShown = function(on) {};
            list.dressAll = function() {};

            // Start on closed folder row 1 with remembered song index 16 (after the 15-song mid-folder Back board).
            list.scanThen = "start";
            list.rowCount = 2;
            list.mKind = ["folder", "folder"];
            list.mOpen = [false, false];
            list.mDepth = [0, 0];
            list.mReplace = [false, false];
            list.mExit = [false, false];
            list.mCount = [5, 20];
            list.mStyle = ["J-POP", "アニメ"];
            list.scanned();
            _root.startKind = list.centre().kind;
            _root.startRow = list.centre().row;
            _root.rememberedPos = list.lastPos[list.posKey(1)];

            // Opening folder 1 should land directly on song index 16 (row 18 = 1 + 1 + 16).
            list.decide();
            list.rowCount = 22;
            list.mKind = ["folder", "folder"];
            list.mOpen = [false, true];
            list.mDepth = [0, 0];
            list.mReplace = [false, false];
            list.mExit = [false, false];
            list.mCount = [5, 20];
            list.mStyle = ["J-POP", "アニメ"];
            for (var s = 0; s < 20; s++) {
                list.mKind.push("song");
                list.mOpen.push(false);
                list.mDepth.push(1);
                list.mReplace.push(false);
                list.mExit.push(false);
                list.mCount.push(0);
                list.mStyle.push("アニメ");
            }
            list.scanThen = "open";
            list.t = true;
            list.scanned();
            list.opened();
            _root.openedKind = list.centre().kind;
            _root.openedRow = list.centre().row;
            _root.openedPos = list.centre().pos;
            """, movie =>
        {
            movie.Publish("selected.row", LumenHostValue.FromNumber(1));
            movie.Publish("select.startFolder", LumenHostValue.FromNumber(1));
            movie.Publish("select.startSong", LumenHostValue.FromNumber(16));
            movie.RequestHandler = (name, args) =>
            {
                if (name == "select.row") selected.Add((int)args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal("genre", player.ReadScriptValue("startKind"));
        Assert.Equal(1d, player.ReadScriptValue("startRow"));
        Assert.Equal(18d, player.ReadScriptValue("rememberedPos"));
        Assert.Equal("song", player.ReadScriptValue("openedKind"));
        Assert.Equal(18d, player.ReadScriptValue("openedRow"));
        Assert.Equal(18d, player.ReadScriptValue("openedPos"));
        Assert.Equal([1, 18], selected); // the folder being opened, then the remembered song
    }

    [Fact]
    public void GreenExitFoldersPlayFinishTweenBeforeOpeningTutorialOrModeSwitch()
    {
        var opened = new List<int>();
        var player = RunGreenList("""
            var screen = new GreenSongSelect();
            var list = new GreenListLogic(screen);
            list.layers = { gotoAndPlay: function(label) { _root.played = label; } };
            list.clip = function() { return this.layers; };
            list.cursorShown = function(on) { _root.cursor = on; };
            list.rowCount = 3;
            list.mKind = ["folder", "folder", "folder"];
            list.mOpen = [false, false, false];
            list.mDepth = [0, 0, 0];
            list.mReplace = [false, false, false];
            list.mExit = [true, true, false];
            list.mCount = [0, 0, 5];
            list.build();

            // Tutorial (row 0, mExit=true, mCount=0) plays finish animation, then requests row.open at end.
            list.cur = 0;
            list.decide();
            _root.state = list.ls;
            _root.openedBeforeEnd = _root.played;
            list.listFinish("genre_decide_finish_end");

            // Mode switch (row 1) also works via tapDecide.
            list.ls = "idle";
            list.cur = 1;
            list.tapDecide();
            list.listFinish("genre_decide_finish_end");
            """, movie =>
        {
            movie.RequestHandler = (name, args) =>
            {
                if (name == "row.open") opened.Add((int)args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal("exit", player.ReadScriptValue("state"));
        Assert.Equal("ジャンル決定（終了）", player.ReadScriptValue("played"));
        Assert.Equal([0, 1], opened);
    }

    [Fact]
    public void GreenWaiwaiHidesMsg1stMapsTutorialBackgroundAndShowsSwitchBadge()
    {
        var player = RunGreenList("""
            var screen = new GreenSongSelect();
            screen.courseSelect_ = {};
            screen.courseStar_ = {};
            screen.coursestarView_ = {};
            screen.scoreView_ = {};
            screen.rankingView_ = {};
            screen.backGround_ = { genre_: { gotoAndStop: function(label) { _root.bg = label; } } };
            screen.backGround_behind_ = { genre_: { gotoAndStop: function(label) { _root.bgBehind = label; } } };
            screen.msg1st = { _visible: true, stop: function() { _root.msg1stStopped = true; } };
            _global.SS = screen;

            var list = new GreenListLogic(screen);
            list.hideOtherLayers();
            _root.msg1stVisible = screen.msg1st._visible;
            _root.hasWaiwaiArt = _global.hasGenreArt("ワイワイあそびかた");
            list.mStyle = ["ワイワイあそびかた"];
            list.entries = [{kind: "genre", row: 0, folder: -1}];
            list.cur = 0;
            list.background();

            function makeBoard() {
                var b = new GreenBoard();
                b.gotoAndStop = function(label) {};
                b.base_ = {
                    gotoAndStop: function(label) {},
                    expand_: { _visible: false, gotoAndStop: function(label) {} },
                    backboard_: { _alpha: 100 },
                    folder_: { left_: {}, right_: {}, center_: {} }
                };
                b.accessory_ = { gotoAndStop: function(label) {}, _visible: false, _alpha: 100 };
                b.folderaccessory_ = { icon_: { _visible: false, gotoAndStop: function(label) { this.label = label; } } };
                b.backword_ = { _alpha: 0 };
                b.fill = { _alpha: 0 };
                return b;
            }

            // Waiwai (msg1st present): To Normal spine shows the "always" badge until expanded.
            var waiwaiBoard = makeBoard();
            waiwaiBoard.dress({kind: "genre", row: 0, folder: -1}, 0, "通常とワイワイ移動", "通常とワイワイ移動", false);
            _root.waiwaiIconVisible = waiwaiBoard.folderaccessory_.icon_._visible;
            _root.waiwaiIconLabel = waiwaiBoard.folderaccessory_.icon_.label;
            waiwaiBoard.expand(true);
            _root.waiwaiIconExpanded = waiwaiBoard.folderaccessory_.icon_._visible;

            // Normal (no msg1st): To Waiwai spine does not request the Waiwai-only "always" label.
            screen.msg1st = undefined;
            var normalBoard = makeBoard();
            normalBoard.dress({kind: "genre", row: 0, folder: -1}, 0, "通常とワイワイ移動", "通常とワイワイ移動", false);
            _root.normalIconVisible = normalBoard.folderaccessory_.icon_._visible;
            """);
        Assert.Equal(false, player.ReadScriptValue("msg1stVisible"));
        Assert.Equal(true, player.ReadScriptValue("msg1stStopped"));
        Assert.Equal(true, player.ReadScriptValue("hasWaiwaiArt"));
        Assert.Equal("あそびかた説明", player.ReadScriptValue("bg"));
        Assert.Equal(true, player.ReadScriptValue("waiwaiIconVisible"));
        Assert.Equal("always", player.ReadScriptValue("waiwaiIconLabel"));
        Assert.Equal(false, player.ReadScriptValue("waiwaiIconExpanded"));
        Assert.Equal(false, player.ReadScriptValue("normalIconVisible"));
    }

    [Fact]
    public void GreenAiBattleSupportMenuDrivesLevelsNavigationCancelAndStart()
    {
        var requests = new List<string>();
        var player = RunGreenList("""
            function makeSupportMenu() {
                var m = new GreenSupportMenu();
                m.gotoAndStop = function(label) { this.label = label; };
                m.gotoAndPlay = function(label) { this.label = label; };
                var sc = {
                    gotoAndStop: function(label) { this.panel = label; },
                    support_mode: {
                        gotoAndStop: function(label) { this.mode = label; },
                        player_mark: { gotoAndStop: function(label) { this.mark = label; } }
                    }
                };
                for (var i = 0; i < 4; i++) {
                    sc["kanban" + i] = {
                        _visible: true,
                        gotoAndStop: function(frame) { this.frame = frame; },
                        bunki: {
                            gotoAndPlay: function(label) { this.state = label; },
                            gotoAndStop: function(label) { this.state = label; }
                        },
                        cursor: {
                            gotoAndPlay: function(label) { this.state = label; },
                            gotoAndStop: function(label) { this.state = label; }
                        }
                    };
                }
                m.support_selected = {
                    gotoAndStop: function(label) { this.label = label; },
                    gotoAndPlay: function(label) { this.label = label; },
                    support_course: sc,
                    support_arrows: { arrowL: { _visible: false }, arrowR: { _visible: false } }
                };
                return m;
            }

            var screen = new GreenSongSelect();
            _global.SS = screen;
            screen.joined = function(p) { return p == 0; };
            screen.mode = "course";
            screen.state = ["course", "out"];
            screen.cursorState = ["undecided", "undecided"];
            screen.cursor = [SETTINGS + 3, SETTINGS];
            screen.moving = [0, 0];
            screen.bumpWait = [0, 0];
            screen.decisionWait = [0, 0];
            screen.supportCourse = [-1, -1];
            screen.supportLevel = [0, 0];
            screen.maniaOpen = true;
            screen.courseSelect_ = {
                board_course0: { face: "top", _x: 0 },
                board_course1: { face: "top", _x: 100 },
                board_course2: { face: "top", _x: 200 },
                board_course3: { face: "top", _x: 300 },
                cursor_1p_: {
                    _visible: true, type: "solo",
                    gotoAndPlay: function(label) { this.label = label; },
                    border: { gotoAndStop: function(l) {} },
                    effect: { body: { gotoAndStop: function(l) {} } }
                },
                cursor_2p_: {
                    _visible: false, type: "solo",
                    gotoAndPlay: function(label) { this.label = label; },
                    border: { gotoAndStop: function(l) {} },
                    effect: { body: { gotoAndStop: function(l) {} } }
                }
            };
            screen.courseBG_1p_ = {
                select: function(c) { this.selected = c; },
                decide: function() { this.decided = this.selected; }
            };
            screen.courseBG_2p_ = { select: function(c) {}, decide: function() {} };
            screen.support_gray_filter = {
                gotoAndStop: function(label) { this.label = label; },
                gotoAndPlay: function(label) { this.label = label; }
            };
            var menu = makeSupportMenu();
            screen.support_menu_1p = menu;
            SONG.stars = [3, 5, 7, 9, 0, 0, 0, 10];
            SONG.badges = { branches: 4 }; // Hard has branches
            SONG.support = "0,3,3,2";
            menu.setup(0);

            // Extract with mania closed vs open, and check panel3 when < 4 entries.
            menu.extract(false);
            _root.closedCount = menu.entries.length; // 1 + 4 + 4 = 9
            SONG.support = "0,0,0,0";
            menu.extract(false);
            menu.syncPreview(0);
            _root.smallPanel = menu.support_selected.support_course.panel; // panel3
            SONG.support = "0,3,3,2";

            // Preview Oni with mania open: window shows frames 9 (Hard), 10, 11, 13 (Oni).
            menu.preview(3, true);
            menu.StartUp("main");
            var sc = menu.support_selected.support_course;
            _root.previewPanel = sc.panel;
            _root.previewFrames = sc.kanban0.frame + "," + sc.kanban1.frame + "," + sc.kanban2.frame + "," + sc.kanban3.frame;
            _root.previewBunki = sc.kanban0.bunki.state + "," + sc.kanban1.bunki.state;
            _root.previewArrows = menu.support_selected.support_arrows.arrowL._visible + "," + menu.support_selected.support_arrows.arrowR._visible;

            // Decide Oni -> decide_course -> FinishTween -> courseFrame -> to_select_lv + gray filter + extend.
            screen.decide(0);
            _root.afterDecideState = screen.state[0];
            menu.FinishTween("decide_course");
            screen.courseFrame();
            _root.selectState = screen.state[0];
            _root.grayFilter = screen.support_gray_filter.label;
            menu.StartUp("select_lv");
            _root.selectArrows = menu.support_selected.support_arrows.arrowL._visible + "," + menu.support_selected.support_arrows.arrowR._visible;
            _root.initialCursor = sc.kanban3.cursor.state;
            menu.FinishTween("cursor_on_end");

            // Move left 3 times: Oni lv1 -> Oni lv2 -> Hard lv0 (crosses into Hard and updates glow).
            screen.supportInput(0, true, false, false);
            menu.FinishTween("cursor_on_end");
            _root.lvAfter1 = menu.selectedEntry().localLv;
            screen.supportInput(0, true, false, false);
            menu.FinishTween("cursor_on_end");
            _root.lvAfter2 = menu.selectedEntry().localLv;
            screen.supportInput(0, true, false, false);
            menu.FinishTween("cursor_on_end");
            _root.courseAfter3 = menu.selectedEntry().course;
            _root.glowAfter3 = screen.courseBG_1p_.selected;

            // Backspace cancels support back to course selection and restores cursor visibility.
            screen.courseSelect_.cursor_1p_._visible = false;
            screen.backPressed();
            _root.afterCancelState = screen.state[0];
            _root.afterCancelCursorVisible = screen.courseSelect_.cursor_1p_._visible;
            _root.afterCancelGray = screen.support_gray_filter.label;

            // Re-decide Oni, move left once (localLv = 1), confirm, and start song.
            screen.decide(0);
            menu.FinishTween("decide_course");
            screen.courseFrame();
            menu.StartUp("select_lv");
            menu.FinishTween("cursor_on_end");
            screen.supportInput(0, true, false, false);
            menu.FinishTween("cursor_on_end");
            screen.supportInput(0, false, false, true);
            screen.beginSong();

            // Ura bypasses support menu and sends support level 0.
            screen.mode = "course";
            screen.state = ["course", "out"];
            screen.courseSelect_.board_course3.face = "back";
            screen.decide(0);
            _root.uraState = screen.state[0];
            _root.uraSupport = screen.supportLevel[0];
            screen.beginSong();
            """, movie => movie.RequestHandler = (name, args) =>
        {
            var argText = string.Join(",", args.Select(static a => a.Kind switch
            {
                LumenHostValueKind.Text => a.AsString(),
                LumenHostValueKind.Number => a.AsNumber().ToString(System.Globalization.CultureInfo.InvariantCulture),
                LumenHostValueKind.Boolean => a.AsBoolean() ? "true" : "false",
                _ => ""
            }));
            requests.Add(argText.Length == 0 ? name : $"{name}({argText})");
            return null;
        });
        Assert.Equal(9d, player.ReadScriptValue("closedCount"));
        Assert.Equal("panel3", player.ReadScriptValue("smallPanel"));
        Assert.Equal("panel4", player.ReadScriptValue("previewPanel"));
        Assert.Equal("9,10,11,13", player.ReadScriptValue("previewFrames"));
        Assert.Equal("loop,sleep", player.ReadScriptValue("previewBunki"));
        Assert.Equal("false,false", player.ReadScriptValue("previewArrows"));
        Assert.Equal("supportDecide", player.ReadScriptValue("afterDecideState"));
        Assert.Equal("support", player.ReadScriptValue("selectState"));
        Assert.Equal("start", player.ReadScriptValue("grayFilter"));
        Assert.Equal("true,false", player.ReadScriptValue("selectArrows"));
        Assert.Equal("on", player.ReadScriptValue("initialCursor"));
        Assert.Equal(1d, player.ReadScriptValue("lvAfter1"));
        Assert.Equal(2d, player.ReadScriptValue("lvAfter2"));
        Assert.Equal(2d, player.ReadScriptValue("courseAfter3"));
        Assert.Equal(2d, player.ReadScriptValue("glowAfter3"));
        Assert.Equal("course", player.ReadScriptValue("afterCancelState"));
        Assert.Equal(true, player.ReadScriptValue("afterCancelCursorVisible"));
        Assert.Equal("sleep", player.ReadScriptValue("afterCancelGray"));
        Assert.Equal("end", player.ReadScriptValue("uraState"));
        Assert.Equal(0d, player.ReadScriptValue("uraSupport"));
        Assert.Equal([
            "select.extend(support)",
            "select.extend(support)",
            "select.course(oni,1)",
            "select.support(1)",
            "song.start",
            "select.course(ura,1)",
            "select.support(0)",
            "song.start"
        ], requests);
    }

    [Fact]
    public void GreenMovieToolsFollowTheBoardAndReserveSpaceForPerformance()
    {
        var requests = new List<string>();
        var player = RunGreenList("""
            _global.SS = _root;
            var screen = new GreenSongSelect();
            _root.updateToolbar = screen.updateToolbar;
            _root.toolAt = screen.toolAt;
            _root.joined = function(p) { return p == 0; };
            _root.mode = "list";
            _root.list = new GreenListLogic(_root);
            list.entries = [{kind:"back"}, {kind:"song"}, {kind:"genre"}];
            list.cur = 0;
            list.ls = "idle";
            _root.onEnterFrame = function() {
                list.cur = Wd.get("select.held");
                _root.updateToolbar();
                _root.hit = _root.toolAt();
            };
            """);
        player.RequestHandler = (name, _) => { requests.Add(name); return null; };
        player.Publish("select.pointer", LumenHostValue.FromBoolean(true));
        player.Publish("select.toolbar", LumenHostValue.FromNumber(1152));
        player.Publish("allow.scores", LumenHostValue.FromBoolean(true));
        void click(int row, int x)
        {
            player.Publish("select.held", LumenHostValue.FromNumber(row));
            player.Advance();
            player.SendPointer(new(LumenPointerKind.Down, x - 640, -320));
            player.SendPointer(new(LumenPointerKind.Up, x - 640, -320));
            player.Advance();
        }
        click(0, 1112);
        click(2, 952);
        click(1, 1240);
        Assert.Empty(requests);
        click(1, 1112);
        click(1, 952);
        click(0, 1032);
        Assert.Equal(["scores.show", "favourite.toggle", "search.open"], requests);
        // These two requests go to the app, outside the scene handler.
        click(2, 872);
        Assert.Equal("notices.open", player.ReadScriptValue("hit"));
        click(2, 792);
        Assert.Equal("app.back", player.ReadScriptValue("hit"));
        // No scores (an online room, two players): the others pack to the right.
        player.Publish("allow.scores", LumenHostValue.FromBoolean(false));
        click(1, 1112);
        Assert.Equal("search.open", player.ReadScriptValue("hit"));
    }

    [Fact]
    public void GreenEventArtFollowsTheFolderIncludingInsideItsSongList()
    {
        var requests = new List<(int Row, string Fill, string Form)>();
        var player = RunGreenList("""
            var detail = new GreenGenreDetail();
            detail.type_ = {feature_board_image_00:{_visible:false}, feature_board_image_01:{_visible:true}};
            detail.FeatureImageSet();
            _root.picture = detail.type_.feature_board_image_00._visible;
            _root.extra = detail.type_.feature_board_image_01._visible;
            var list = new GreenListLogic(new GreenSongSelect());
            list.mStyle = [EVENT_STYLE, EVENT_STYLE];
            list.mCount = [1];
            list.headersFor({kind:"genre", row:0, folder:-1});
            list.headersFor({kind:"song", row:1, folder:0});
            var board = new GreenBoard();
            board.dress({kind:"genre", row:0, folder:-1}, CENTER + 1, EVENT_STYLE, false);
            """, movie => movie.RequestHandler = (name, args) =>
        {
            if (name == "row.art")
                requests.Add(((int)args[0].AsNumber(), args[1].AsString(), args[2].AsString()));
            return null;
        });
        Assert.Equal(true, player.ReadScriptValue("picture"));
        Assert.Equal(false, player.ReadScriptValue("extra"));
        Assert.Equal([
            (0, "feature_board_yoko_00", "banner"), (0, "feature_board_image_00", "image"),
            (0, "feature_board_yoko_00", "banner"), (0, "feature_board_image_00", "image"),
            (0, "musicBoard_right1_/feature_board_tate_00", "spine"),
            (0, "musicBoard_right1_/feature_board_icon_00", "icon")
        ], requests);
    }

    [Fact]
    public void GreenBackPlaysCancelOnlyForAcceptedTransitions()
    {
        var player = RunGreenList("""
            _root.cancels = 0;
            Wd.request = function(name, cue) {
                if (name == "sound.play" && cue == "ui.cancel") _root.cancels++;
            };
            var root = new GreenSongSelect();
            root.mode = "course";
            root.state = ["course", "out"];
            root.backLocked = true;
            root.backPressed();
            _root.blocked = _root.cancels;
            root.backLocked = false;
            root.backPressed();
            root.backPressed();
            _root.course = _root.cancels;
            root.mode = "list";
            root.list = new GreenListLogic(root);
            root.list.ls = "idle";
            root.list.entries = [{kind:"song", folder:1, pos:2}];
            root.backPressed();
            root.backPressed();
            """);
        Assert.Equal(0d, player.ReadScriptValue("blocked"));
        Assert.Equal(1d, player.ReadScriptValue("course"));
        Assert.Equal(2d, player.ReadScriptValue("cancels"));
    }

    [Fact]
    public void GreenPointerUsesTheJoinedDrumAndMovesItsMascotWithThePanel()
    {
        var player = RunGreenList("""
            _root.cues = "";
            Wd.request = function(name, cue, drum) {
                if (name == "sound.play") _root.cues += cue + (drum == undefined ? "" : "/" + drum) + " ";
            };
            var root = new GreenSongSelect();
            root.joined = function(p) { return p == 1; };
            var list = new GreenListLogic(root);
            list.entries = [{kind:"song"}];
            list.ls = "idle";
            list.decide = function() {};
            list.tap(0);
            root.state = ["out", "course"];
            root.cursor = [3, 3];
            root.cursorState = ["undecided", "undecided"];
            root.moving = root.bumpWait = [0, 0];
            root.cursorClip = function(p) { return _root.spine; };
            root.cursorX = function(i) { return i * 100; };
            root.move = function(p, i) { this.cursor[p] = i; };
            root.don_2p = {gotoAndPlay:function(label) { _root.motion = label; }};
            var panel = new GreenTonePanel();
            root.toneChange_2p_ = panel;
            root.courseTap(248, 0);
            _root.raised = _root.motion;
            root.courseTap(420, 120);
            panel.busy = false;
            root.toneInput = function(p, left, right, don) {};
            root.courseTap(510, 120);
            root.courseTap(420, 120);
            root.cancelPanel(1, panel);
            """);
        Assert.Equal("ui.don/2 ui.don/2 select.tone/2 ui.cancel ", player.ReadScriptValue("cues"));
        Assert.Equal("option4_up", player.ReadScriptValue("raised"));
        Assert.Equal("option4_down", player.ReadScriptValue("motion"));
    }

    [Fact]
    public void GreenBackWaitsForPanelMotionAndCancelsWithoutConfirming()
    {
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            root.mode = "course";
            root.state = ["tone", "out"];
            var panel = {busy:true, closed:false, frame_:{cursor_:{}}};
            root.toneChange_1p_ = panel;
            panel.gotoAndPlay = function(label) { _root.action = label; };
            panel.decide = function() { _root.action = "saved"; };
            root.backPressed();
            root.toneInput(0, false, false, false);
            _root.waited = _root.action == undefined;
            panel.busy = false;
            root.toneInput(0, false, false, true);
            """);
        Assert.Equal(true, player.ReadScriptValue("waited"));
        Assert.Equal("slideout", player.ReadScriptValue("action"));
    }

    [Fact]
    public void GreenPointerCancelsADragWithoutTappingAndCountsWheelNotches()
    {
        var player = RunGreenList("""
            _global.SS = _root;
            _root.mode = "list";
            _root.list = new GreenListLogic(_root);
            list.ls = "idle";
            list.travel = 0;
            list.startScroll = function() { return true; };
            list.scrollBy = function(dx) { _root.distance = dx; };
            list.tap = function(x) { _root.tapped = true; };
            _root.tapped = false;
            _root.onEnterFrame = function() {
                _root.dragging = list.dragging;
                _root.travel = list.travel;
            };
            """);
        player.Publish("select.pointer", LumenHostValue.FromBoolean(true));
        player.SendPointer(new(LumenPointerKind.Down, 150, 100));
        player.SendPointer(new(LumenPointerKind.Move, 25, 100));
        player.Advance();
        Assert.Equal(true, player.ReadScriptValue("dragging"));
        Assert.Equal(1.25d, player.ReadScriptValue("distance"));
        player.SendPointer(new(LumenPointerKind.Leave, 25, 100));
        player.SendPointer(new(LumenPointerKind.Up, 25, 100));
        player.SendPointer(new(LumenPointerKind.Wheel, 25, 100, -2));
        player.Advance();
        Assert.Equal(false, player.ReadScriptValue("dragging"));
        Assert.Equal(false, player.ReadScriptValue("tapped"));
        Assert.Equal(2d, player.ReadScriptValue("travel"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void GreenScrollFollowsTheCentreCurveAndWidensOnlyOnRelease(int direction)
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{kind:"genre"}, {kind:"genre"}, {kind:"genre"}];
            list.home = [-600,-500,-400,-300,-200,-100,150,400,500,600,700,800,900];
            list.ls = "scroll";
            list.offset = 0;
            list.velocity = 0;
            list.travel = _root.direction;
            list.boards = [];
            for (var i = 0; i < 13; i++) list.boards.push({icon:function(on) {}});
            list.slot = function(i) { return this.boards[i]; };
            list.syncStart = function() {};
            list.dressAll = function(passing) {
                for (var i = 0; i < 13; i++) this.slot(i)._x = this.home[i];
            };
            list.cursorShown = function(on) {};
            _root.titles = 0;
            list.headers = function() { _root.titles++; };
            list.frameFolder = function() {};
            list.widen = function(e, board) { _root.atWiden = _root.titles; };
            list.clip = function() { return {genreFolderTab:{}, gotoAndPlay:function(label) { _root.label = label; }}; };
            for (var i = 0; i < 4; i++) list.scrollTick(0);
            _root.outgoing = list.slot(6)._x;
            _root.incoming = list.slot(6 + _root.direction)._x;
            _root.outside = list.slot(2)._x;
            for (var j = 0; j < 5; j++) list.scrollTick(0);
            _root.finalRow = list.cur;
            _root.landing = list.ls;
            for (var k = 0; k < 6; k++) list.tick(false, false, false);
            _root.beforeWiden = _root.titles;
            list.listStartup(_root.label);
            """, _ => { }, direction);
        Assert.Equal(0d, player.ReadScriptValue("beforeWiden"));
        Assert.Equal(1d, player.ReadScriptValue("atWiden"));
        Assert.Equal(150d - direction * 187.5, player.ReadScriptValue("outgoing"));
        Assert.Equal(150d + direction * 62.5, player.ReadScriptValue("incoming"));
        Assert.Equal(-400d - direction * 75, player.ReadScriptValue("outside"));
        Assert.Equal(direction == 1 ? 1d : 2d, player.ReadScriptValue("finalRow"));
        Assert.Equal("landing", player.ReadScriptValue("landing"));
        Assert.Equal(direction == 1 ? "appear_mbs_right" : "appear_mbs_left", player.ReadScriptValue("label"));
    }

    // As the game's: a drum sounds only where its hit does something, a rim in course select even at the row's end.
    [Fact]
    public void GreenDrumsSoundOnlyWhereAHitDoesSomething()
    {
        var player = RunGreenList("""
            _root.cues = "";
            Wd.request = function(name, cue, side) {
                if (name == "sound.play") _root.cues += cue + (side == undefined ? "" : "/" + side) + " ";
            };
            var root = new GreenSongSelect();
            root.joined = function(p) { return true; };
            var list = new GreenListLogic(root);
            list.hits = [];
            list.inputTick = 0;
            list.ls = "idle";
            list.rotateBadges = function() {};
            list.startMove = function(d) { this.ls = "move"; this.nextStep = this.inputTick + 5; };
            list.moveTick = function(left, right) {};
            list.entries = [{kind:"genre", row:0, folder:-1}];
            list.mCount = []; list.mReplace = []; list.mExit = []; list.mRolls = []; list.mStyle = ["x"];
            list.hitter = 1;
            list.browseInput(true, true, false);     // no folder to close
            list.browseInput(false, false, true);    // an empty folder
            list.browseInput(false, true, false);    // moves
            list.hitter = 0;
            list.browseInput(false, true, false);    // waits for the move
            _root.cues += "| ";
            for (var i = 0; i < 5; i++) list.browseInput(false, false, false);
            root.state = ["course", "session"];
            root.moving = root.bumpWait = [0, 0];
            root.pressed = function(p, codes, bit) { return bit == 1; };
            root.moveLeft = function(p) {};
            root.option_2p_ = {busy:true};
            root.player(0);
            root.player(1);                          // the panel is still sliding in
            root.rowBusy = true;
            root.player(0);
            """);
        Assert.Equal("ui.error ui.ka/2 | ui.ka/1 ui.ka/1 ", player.ReadScriptValue("cues"));
    }

    // At the course row's end every rim is heard, also those the end's hold ignores; the reveals have their own sounds.
    [Fact]
    public void GreenCourseRowEndSoundsEveryRimAndTheUraFlip()
    {
        var player = RunGreenList("""
            var kas = 0;
            var others = "";
            Wd.request = function(name, cue) {
                if (name != "sound.play") return;
                if (cue == "ui.ka") kas++;
                else others += cue + " ";
            };
            SONG.stars = [1, 1, 1, 1, 0, 0, 0, 1];
            SONG.paged = false;
            var root = new GreenSongSelect();
            root.state = ["course", "out"];
            root.cursorState = ["undecided", "undecided"];
            root.cursor = [SETTINGS + 3, SETTINGS];
            root.moving = [0, 0];
            root.bumpWait = [0, 0];
            root.presses = [0, 0];
            root.held = [0, 0];
            root.maniaOpen = true;
            root.rowBusy = root.switching = root.expiring = false;
            root.glow = function(p) {};
            root.courseSelect_ = {};
            for (var c = 0; c < 4; c++) root.courseSelect_["board_course" + c] = {flip: function() { return true; }};
            var down = false;
            root.pressed = function(p, codes, bit) { return bit == 2 && down; };
            var hits = 0;
            for (var i = 0; i < 120 && !root.switching; i++) {
                down = i % 2 == 0; // a rim every other tick: twice as fast as the end takes them
                if (down) hits++;
                root.player(0);
            }
            down = true;
            root.player(0); // while the boards flip
            _root.missed = hits + 1 - kas;
            _root.others = others;
            """);
        Assert.Equal(0d, player.ReadScriptValue("missed"));
        Assert.Equal("select.ura ", player.ReadScriptValue("others"));
    }

    [Fact]
    public void GreenFastDragVisitsEveryCentreAndCanReverseMidSlide()
    {
        var player = RunGreenList("""
            _root.ka = 0;
            Wd.request = function(name, cue) {
                if (name == "sound.play" && cue == "ui.ka") _root.ka++;
            };
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{}, {}, {}, {}];
            list.ls = "scroll";
            list.offset = list.travel = list.velocity = 0;
            list.dragging = true;
            list.slot = function(i) { return {icon:function(on) {}}; };
            list.syncStart = function() {};
            list.slidePhase = function(t) {};
            list.dressAll = function(passing) {};
            list.scrollBy(3);
            _root.visits = "";
            for (var i = 0; i < 9; i++) {
                list.scrollTick(0);
                if (list.offset == 0) _root.visits += list.cur;
            }
            list.scrollBy(0.25);
            list.scrollTick(0);
            list.scrollBy(-0.25);
            list.scrollTick(0);
            _root.reversed = list.cur == 3 && list.offset == 0;
            """);
        Assert.Equal(3d, player.ReadScriptValue("ka"));
        Assert.Equal("123", player.ReadScriptValue("visits"));
        Assert.Equal(true, player.ReadScriptValue("reversed"));
    }

    // Letting go of a held direction just past a board goes on to the next one; right on a board it stays there.
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void GreenHoldReleaseNeverSlidesBack(int direction)
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{}, {}, {}, {}, {}, {}, {}];
            list.ls = "scroll";
            list.offset = list.travel = list.velocity = 0;
            list.heldTicks = 18; // an eighth of a board a tick
            list.slot = function(i) { return {icon:function(on) {}}; };
            list.syncStart = function() {};
            list.slidePhase = function(t) {};
            list.dressAll = function(passing) {};
            list.settle = function(activate) { this.ls = "landing"; };
            list.scrollTick(_root.direction);
            _root.back = false;
            var last = 0;
            while (list.ls == "scroll") {
                list.scrollTick(0);
                if (list.offset != 0 && list.offset * _root.direction < last) _root.back = true;
                if (list.offset != 0) last = list.offset * _root.direction;
            }
            _root.first = list.cur;
            list.ls = "scroll";
            for (var i = 0; i < 8; i++) list.scrollTick(_root.direction);
            _root.centred = list.offset == 0;
            list.scrollTick(0);
            _root.second = list.cur;
            _root.settled = list.ls;
            """, _ => { }, direction);
        Assert.Equal(false, player.ReadScriptValue("back"));
        Assert.Equal(direction == 1 ? 1d : 6d, player.ReadScriptValue("first"));
        Assert.Equal(true, player.ReadScriptValue("centred"));
        Assert.Equal(direction == 1 ? 2d : 5d, player.ReadScriptValue("second"));
        Assert.Equal("landing", player.ReadScriptValue("settled"));
    }

    // A fling of any speed, let go anywhere past the point of no return, only ever moves its own way.
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void GreenFlingNeverSlidesBack(int direction)
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{}, {}, {}, {}, {}, {}, {}, {}, {}];
            list.slot = function(i) { return {icon:function(on) {}}; };
            list.syncStart = function() {};
            list.slidePhase = function(t) {};
            list.shiftBoards = function(passing) { _root.boards += this.dir; };
            list.settle = function(activate) { this.ls = "landing"; };
            _root.back = 0;
            _root.flings = 0;
            for (var speed = 0.126; speed <= 0.45; speed += 0.009) {
                for (var from = 0; from < 1; from += 0.3) {
                    _root.boards = 0;
                    list.ls = "scroll";
                    list.dir = _root.direction;
                    list.offset = from * _root.direction;
                    list.travel = 0;
                    list.heldScroll = 0;
                    list.velocity = speed * _root.direction;
                    var last = from;
                    for (var i = 0; i < 200 && list.ls == "scroll"; i++) {
                        list.scrollTick(0);
                        var at = (_root.boards + list.offset) * _root.direction;
                        if (at < last - 0.0001) _root.back++;
                        last = at;
                    }
                    if (list.ls == "landing") _root.flings++;
                }
            }
            """, _ => { }, direction);
        Assert.Equal(0d, player.ReadScriptValue("back"));
        Assert.True(player.ReadScriptValue("flings") is double and > 100);
    }

    [Fact]
    public void GreenHoldPreservesTheFirstHitAndDrumInterruptsScrolling()
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.ls = "idle";
            list.rotateBadges = function() {};
            list.startMove = function(d) { _root.hit = d; };
            list.startScroll = function() { this.ls = "scroll"; };
            list.scrollTick = function(d) { _root.directionHeld = d; };
            list.settle = function(activate) { this.ls = "idle"; _root.activated = activate; };
            list.tick(false, true, false);
            _root.first = _root.hit;
            for (var i = 1; i < 17; i++) list.tick(false, false, false);
            _root.beforeHold = list.ls;
            list.tick(false, false, false);
            list.tick(true, false, false);
            """, movie =>
        {
            movie.Publish("select.pointer", LumenHostValue.FromBoolean(true));
            movie.Publish("select.held", LumenHostValue.FromNumber(1));
        });
        Assert.Equal(1d, player.ReadScriptValue("first"));
        Assert.Equal("idle", player.ReadScriptValue("beforeHold"));
        Assert.Equal(1d, player.ReadScriptValue("directionHeld"));
        Assert.Equal(false, player.ReadScriptValue("activated"));
        Assert.Equal(-1d, player.ReadScriptValue("hit"));
    }

    [Theory]
    [InlineData("song", 0, "pick")]
    [InlineData("genre", 3, "pick")]
    [InlineData("genre", 0, "right")]
    [InlineData("back", 0, "right")]
    [InlineData("top", 0, "right")]
    public void GreenListExpiryOverridesBufferedInputAndUsesCurrentBoard(string kind, int count, string expected)
    {
        var player = RunGreenList($$"""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{kind:"{{kind}}", row:0}];
            list.mCount = [{{count}}];
            list.ls = "idle";
            list.hits = [{action:"left", expires:20}];
            list.decide = function() { _root.action = "pick"; };
            list.startMove = function(d) { _root.action = d == 1 ? "right" : "left"; };
            list.tick(true, false, false);
            _root.early = _root.action == undefined;
            list.tick(false, false, true);
            _root.queued = list.hits.length;
            """, movie => movie.Publish("timer.left", LumenHostValue.FromNumber(0)));
        Assert.Equal(true, player.ReadScriptValue("early"));
        Assert.Equal(expected, player.ReadScriptValue("action"));
        Assert.Equal(0d, player.ReadScriptValue("queued"));
    }

    [Theory]
    [InlineData("むずかしさから曲をえらぶ", true, "right")]
    [InlineData("むずかしさから曲をえらぶ", false, "pick")]
    [InlineData("おすすめ", true, "right")]
    [InlineData("J-POP", true, "pick")]
    public void GreenListExpiryKeepsGuestsOutOfCardFolders(string style, bool guest, string expected)
    {
        var player = RunGreenList($$"""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{kind:"genre", row:0}];
            list.mCount = [3];
            list.mStyle = ["{{style}}"];
            list.ls = "idle";
            list.decide = function() { _root.action = "pick"; };
            list.startMove = function(d) { _root.action = d == 1 ? "right" : "left"; };
            list.tick(false, false, false);
            list.tick(false, false, false);
            """, movie =>
        {
            movie.Publish("timer.left", LumenHostValue.FromNumber(0));
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 1);
            movie.Publish("player.joined", LumenHostValue.FromBoolean(false), 2);
            movie.Publish("player.guest", LumenHostValue.FromBoolean(guest), 1);
            movie.Publish("player.guest", LumenHostValue.FromBoolean(true), 2);
        });
        Assert.Equal(expected, player.ReadScriptValue("action"));
    }

    [Fact]
    public void GreenOnlineGuestOpensTheHostsSongWithoutACountdown()
    {
        var player = RunGreenList("""
            var list = new GreenListLogic(new GreenSongSelect());
            list.entries = [{kind:"song", row:0}];
            list.mCount = [0];
            list.ls = "idle";
            list.decide = function() { _root.action = "pick"; };
            list.tick(false, false, false);
            list.tick(false, false, false);
            """, movie => movie.Publish("select.forced", LumenHostValue.FromBoolean(true)));
        Assert.Equal("pick", player.ReadScriptValue("action"));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(30, false)]
    [InlineData(29, true)]
    [InlineData(0, true)]
    public void GreenOnlyLocksBackWhenCourseTimeIsExtended(int seconds, bool locked)
    {
        var requests = new List<string>();
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            root.ensureCourseTime();
            root.cursor = [1, 3];
            root.presses = [0, 0];
            root.move = function(p, index) { this.cursor[p] = index; };
            root.moveLeft(0);
            _root.cursor = root.cursor[0];
            _root.locked = root.backLocked == true;
            """, movie =>
        {
            if (seconds >= 0) movie.Publish("timer.left", LumenHostValue.FromNumber(seconds));
            movie.RequestHandler = (name, args) =>
            {
                requests.Add(name + "/" + args[0].AsString());
                return null;
            };
        });
        Assert.Equal(locked, player.ReadScriptValue("locked"));
        Assert.Equal(locked ? 1d : 0d, player.ReadScriptValue("cursor"));
        if (locked) Assert.Equal("select.extend/course", Assert.Single(requests));
        else Assert.Empty(requests);
    }

    [Fact]
    public void GreenSettingsExpiryWaitsForPartnerAndMovesToFirstPlayableCourse()
    {
        var requests = new List<string>();
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            SONG.stars = [0, 0, 5, 6];
            root.state = ["course", "end"];
            root.cursor = [2, 6];
            root.decisionWait = [0, 12];
            root.moving = [0, 0];
            root.bumpWait = [0, 0];
            root.held = [0, 0];
            root.mode = "course";
            root.move = function(p, index) { this.cursor[p] = index; this.moving[p] = 5; };
            root.board = function(index) { return {shadow:{}}; };
            for (var i = 0; i < 11; i++) root.courseFrame();
            _root.waiting = root.state[0];
            root.courseFrame();
            _root.settingsLocked = root.settingsLocked;
            _root.resumed = root.state[0];
            _root.first = root.cursor[0];
            _root.partner = root.state[1];
            """, movie =>
        {
            movie.Publish("timer.left", LumenHostValue.FromNumber(0));
            movie.RequestHandler = (name, args) =>
            {
                requests.Add(name + "/" + args[0].AsString());
                return null;
            };
        });
        Assert.Equal("ready", player.ReadScriptValue("waiting"));
        Assert.Equal("course", player.ReadScriptValue("resumed"));
        Assert.Equal("end", player.ReadScriptValue("partner"));
        Assert.Equal(5d, player.ReadScriptValue("first"));
        Assert.Equal(true, player.ReadScriptValue("settingsLocked"));
        Assert.Equal("select.extend/options", Assert.Single(requests));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void GreenSongSelectBringsInOnlyJoinedDons(bool left, bool right)
    {
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            root.don_1p = {gotoAndPlay:function(label) { _root.leftEntry = label; }};
            root.don_2p = {gotoAndPlay:function(label) { _root.rightEntry = label; }};
            root.showDons();
            _root.leftShown = root.don_1p._visible;
            _root.rightShown = root.don_2p._visible;
            """, movie =>
        {
            movie.Publish("player.joined", LumenHostValue.FromBoolean(left), 1);
            movie.Publish("player.joined", LumenHostValue.FromBoolean(right), 2);
        });
        Assert.Equal(left, player.ReadScriptValue("leftShown"));
        Assert.Equal(right, player.ReadScriptValue("rightShown"));
        Assert.Equal(left ? "フレームイン" : null, player.ReadScriptValue("leftEntry"));
        Assert.Equal(right ? "フレームイン" : null, player.ReadScriptValue("rightEntry"));
    }

    [Fact]
    public void GreenReportsItsScreenOnlyWhenItChanges()
    {
        var sent = new List<string>();
        RunGreenList("""
            var root = new GreenSongSelect();
            root.mode = "course";
            root.songFocused = true;
            root.state = ["tone", "course"];
            root.cursorState = ["undecided", "decided"];
            root.toneChange_1p_ = { tone: 3 };
            root.don_1p = { raised: true };
            root.report();
            root.report();
            root.state[0] = "course";
            root.report();
            """, movie => movie.RequestHandler = (name, args) =>
        {
            if (name == "select.state")
                sent.Add($"{args[0].AsString()}/{args[2].AsNumber()}={(args[1].Kind == LumenHostValueKind.Text ? args[1].AsString() : args[1].Kind == LumenHostValueKind.Boolean ? args[1].AsBoolean() : args[1].AsNumber())}");
            return null;
        });
        Assert.Equal(["mode/0=course", "songFocused/0=True", "decided/1=False", "raised/1=True", "panel/1=tone", "drawer/1=False", "value/1=3",
            "decided/2=True", "raised/2=False", "panel/2=", "drawer/2=False", "panel/1="], sent);
    }

    [Fact]
    public void GreenConfirmationWaitsForBothDrumsAndStartsOnce()
    {
        var requests = new List<string>();
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            root.started = true;
            root.mode = "course";
            root.state = ["end", "course"];
            root.cursor = [3, 4];
            root.startWhenAllDecided();
            _root.waiting = root.mode;
            root.state[1] = "end";
            root.startWhenAllDecided();
            for (var i = 0; i < 58; i++) root.onEnterFrame();
            _root.before = root.mode;
            root.onEnterFrame();
            _root.after = root.mode;
            root.onEnterFrame();
            """, movie => movie.RequestHandler = (name, args) =>
        {
            if (name is "drum.sounds" or "select.state") return null;
            requests.Add(name == "song.start" ? name : name + "/" + args[0].AsString());
            return null;
        });
        Assert.Equal("course", player.ReadScriptValue("waiting"));
        Assert.Equal("confirm", player.ReadScriptValue("before"));
        Assert.Equal("starting", player.ReadScriptValue("after"));
        Assert.Equal(["select.course/easy", "select.course/normal", "song.start"], requests);
    }

    [Theory]
    [InlineData(5, null, 1, 4, 3)] // the first drum's chart picks the page
    [InlineData(null, 6, 1, 3, 5)]
    [InlineData(5, 2, 1, 4, 3)] // a partner's chart on another page: their cursor starts on the first board
    [InlineData(null, null, 0, 3, 3)] // another set played last: its first chart, not the last course's column
    public void GreenPagedSetReopensOnEachDrumsLastChart(int? left, int? right, int page, int leftBoard, int rightBoard)
    {
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            root.joined = function(p) { return true; };
            root.maniaOpen = true;
            SONG.paged = true;
            SONG.charts = [1, 2, 3, 4, 5, 6, 7];
            SONG.page = root.lastPage();
            pageStars();
            _root.page = SONG.page;
            _root.left = root.startBoard(0);
            _root.right = root.startBoard(1);
            """, movie =>
        {
            for (var drum = 1; drum <= 2; drum++)
            {
                movie.Publish("player.lastCourse", LumenHostValue.FromNumber(3), drum);
                movie.Publish("player.lastChart", (drum == 1 ? left : right) is { } chart
                    ? LumenHostValue.FromNumber(chart) : LumenHostValue.Undefined, drum);
            }
        });
        Assert.Equal((double)page, player.ReadScriptValue("page"));
        Assert.Equal((double)leftBoard, player.ReadScriptValue("left"));
        Assert.Equal((double)rightBoard, player.ReadScriptValue("right"));
    }

    [Fact]
    public void GreenSongIconsRotateAndRecycledBadgesClear()
    {
        var player = RunGreenList("""
            var frame = function(label) { this.label = label; };
            var icon = {gotoAndStop:frame};
            var spine = {gotoAndStop:frame};
            var l = new GreenListLogic({genreSelect_:{musicDetail_:{icon:icon}}});
            var badges = songBadges(0);
            l.entries = [{badges:badges}];
            l.slot = function(i) { return {accessory_:{icon_:spine}}; };
            showBadge(icon, badges.detail, 0);
            l.badgeTicks = 58;
            l.rotateBadges();
            _root.first = icon.label;
            l.rotateBadges();
            _root.detail = icon.label;
            _root.spineIcon = spine.label;
            var rank = {gotoAndStop:frame, gotoAndPlay:frame, body_:{gotoAndStop:frame}};
            l.newRanks = [];
            l.dressRank(rank, {badges:badges, rankFrame:42});
            _root.badge = rank.body_.label;
            _root.phase = rank.label;
            l.dressRank(rank, {});
            showBadge(icon, undefined, 0);
            _root.stale = rank._visible || icon._visible;
            stop();
            """, movie =>
        {
            movie.PublishItem("row.icons", 0, LumenHostValue.FromString("time_new,entry2players,officialcup"));
            movie.PublishItem("row.songRank", 0, LumenHostValue.FromNumber(10));
        });
        Assert.Equal("time_new", player.ReadScriptValue("first"));
        Assert.Equal("officialcup", player.ReadScriptValue("detail"));
        Assert.Equal("entry2players", player.ReadScriptValue("spineIcon"));
        Assert.Equal("_10", player.ReadScriptValue("badge"));
        Assert.Equal(42d, player.ReadScriptValue("phase"));
        Assert.Equal(false, player.ReadScriptValue("stale"));
    }

    [Fact]
    public void GreenBranchMarkDistinguishesOniFromUraAndResetsForMissingCharts()
    {
        var player = RunGreenList("""
            var frame = function(label) { this.label = label; };
            var effect = {gotoAndStop:frame, gotoAndPlay:frame};
            var badges = songBadges(0);
            branchMark(effect, badges, 2, 6);
            _root.hard = effect.label;
            branchMark(effect, badges, 3, 8);
            _root.oni = effect.label;
            branchMark(effect, badges, 4, 9);
            _root.ura = effect.label;
            branchMark(effect, badges, 4, 0);
            _root.empty = effect.label;
            stop();
            """, movie => movie.PublishItem("row.branches", 0, LumenHostValue.FromNumber(20)));
        Assert.Equal("分岐", player.ReadScriptValue("hard"));
        Assert.Equal("なし", player.ReadScriptValue("oni"));
        Assert.Equal("分岐", player.ReadScriptValue("ura"));
        Assert.Equal("なし", player.ReadScriptValue("empty"));
    }

    [Theory]
    [InlineData(true, false, 24, 44)]
    [InlineData(false, true, 4, 24)]
    [InlineData(true, true, 4, 44)]
    public void GreenSpineCentresEitherSoloCrownWithoutDrifting(bool left, bool right, int x0, int x1)
    {
        var player = RunGreenList("""
            var clip = {player0:{_x:4}, player1:{_x:44}};
            var wins = [["clear"], ["fullCombo"]];
            drawCrowns(clip, wins, -1);
            drawCrowns(clip, wins, -1);
            _root.x0 = clip.player0._x;
            _root.x1 = clip.player1._x;
            _root.visible0 = clip.player0._visible;
            _root.visible1 = clip.player1._visible;
            """, movie =>
        {
            movie.Publish("player.joined", LumenHostValue.FromBoolean(left), 1);
            movie.Publish("player.joined", LumenHostValue.FromBoolean(right), 2);
        });
        Assert.Equal((double)x0, player.ReadScriptValue("x0"));
        Assert.Equal((double)x1, player.ReadScriptValue("x1"));
        Assert.Equal(left, player.ReadScriptValue("visible0"));
        Assert.Equal(right, player.ReadScriptValue("visible1"));
    }

    [Fact]
    public void GreenCrownsUseEachDrumsHardestClearAndEachChartsOwnMedal()
    {
        var player = RunGreenList("""
            var list = new GreenListLogic({});
            list.scan("start");
            list.scanWait = 0;
            list.scanTick();
            var wins = list.mCrowns[0];
            var frame = function(label) { this.label = label; };
            var clip = {gotoAndStop:frame, player0:{gotoAndStop:frame}, player1:{gotoAndStop:frame}};
            drawCrowns(clip, wins, -1);
            _root.spine = clip.label + "/" + clip.player0.label + "/" + clip.player1.label;
            drawCrowns(clip, wins, 1);
            _root.normal = clip.player0.label + "/" + clip.player1.label;
            _root.outline = clip.player1._visible;
            drawCrowns(clip, wins, 4);
            _root.ura = clip.player1.label;
            drawCrowns(clip, undefined, -1);
            _root.stale = clip.player0._visible || clip.player1._visible;
            stop();
            """, movie =>
        {
            movie.Publish("rows.count", LumenHostValue.FromNumber(1));
            movie.PublishItem("row.kind", 0, LumenHostValue.FromString("song"));
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 1);
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 2);
            movie.PublishItem("row.crowns", 0, LumenHostValue.FromString(",fullCombo,,clear,"), 1);
            movie.PublishItem("row.crowns", 0, LumenHostValue.FromString("clear,,,,dondaful"), 2);
        });
        Assert.Equal("duet/silver_mania/gold_extreme", player.ReadScriptValue("spine"));
        Assert.Equal("gold/none", player.ReadScriptValue("normal"));
        Assert.Equal(true, player.ReadScriptValue("outline"));
        Assert.Equal("gold", player.ReadScriptValue("ura"));
        Assert.Equal(false, player.ReadScriptValue("stale"));
    }

    [Fact]
    public void GreenLateRankingsRestartTheHoverDelayOnce()
    {
        var player = RunGreenList("""
            _root.hover = new GreenRankings({rankingView_:{}});
            _root.hover.show = function(course, alpha) { _root.opacity = alpha; };
            _root.song = {ls:"idle", mLevels:["2"], centre:function() { return {kind:"song", row:0}; }};
            _root.onEnterFrame = function() { this.hover.browse(this.song); };
            stop();
            """);
        for (var tick = 0; tick < 60; tick++) player.Advance();
        player.PublishItem("ranking.count", 0, LumenHostValue.FromNumber(1));
        for (var tick = 0; tick < 120; tick++) player.Advance();
        Assert.Null(player.ReadScriptValue("opacity"));
        player.Advance();
        Assert.Equal(10d, player.ReadScriptValue("opacity"));
    }

    [Fact]
    public void GreenRankingsWaitFadeRotateAndFollowEachCursor()
    {
        var player = RunGreenList("""
            var label = function(frame) { this.label = frame; };
            var digits = function() {
                var clip = {};
                for (var d = 0; d < 7; d++) clip["digit" + d] = {gotoAndStop:label};
                return clip;
            };
            var panel = function() {
                return {gotoAndStop:label, rank1name:{}, rank1score:digits(), rank2score:digits(), rank3score:digits()};
            };
            var left = panel();
            var right = panel();
            var view = {rankingPanel_1p_:left, rankingPanel_2p_:right};
            var root = {rankingView_:view, joined:function(p) { return true; }, page:function(p) { return p == 0 ? 7 : 0; }};
            var ranks = new GreenRankings(root);
            var list = {ls:"idle", mLevels:["2,4,0"], centre:function() { return {kind:"song", row:0}; }};
            for (var i = 0; i < 120; i++) ranks.browse(list);
            _root.waiting = view._visible;
            ranks.browse(list);
            _root.first = view._alpha;
            _root.name1 = left.rank1name.text;
            _root.digits = left.rank1score.digit1.label + left.rank1score.digit0.label;
            _root.leading = left.rank1score.digit2._visible;
            _root.empty = left.rank2score.digit0.label;
            ranks.age = 239;
            ranks.browse(list);
            _root.next = left.label;
            _root.cleared = left.rank1name.text;
            list.ls = "move";
            ranks.browse(list);
            _root.hidden = view._visible;
            ranks.courseMode = true;
            ranks.show(0, 100);
            _root.courses = left.label + "/" + right.label;
            _root.names = left.rank1name.text + "/" + right.rank1name.text;
            stop();
            """, movie =>
        {
            movie.PublishItem("ranking.count", 0, LumenHostValue.FromNumber(1));
            movie.PublishItem("ranking.name", 0, LumenHostValue.FromString("Red"));
            movie.PublishItem("ranking.score", 0, LumenHostValue.FromNumber(40));
            movie.PublishItem("ranking.count", 4, LumenHostValue.FromNumber(1));
            movie.PublishItem("ranking.name", 12, LumenHostValue.FromString("Blue"));
            movie.PublishItem("ranking.score", 12, LumenHostValue.FromNumber(200));
        });
        Assert.Equal(false, player.ReadScriptValue("waiting"));
        Assert.Equal(10d, player.ReadScriptValue("first"));
        Assert.Equal("Red", player.ReadScriptValue("name1"));
        Assert.Equal("_4_0", player.ReadScriptValue("digits"));
        Assert.Equal(false, player.ReadScriptValue("leading"));
        Assert.Equal("_0", player.ReadScriptValue("empty"));
        Assert.Equal("normal", player.ReadScriptValue("next"));
        Assert.Equal("", player.ReadScriptValue("cleared"));
        Assert.Equal(false, player.ReadScriptValue("hidden"));
        Assert.Equal("mania_ura/easy", player.ReadScriptValue("courses"));
        Assert.Equal("Blue/Red", player.ReadScriptValue("names"));
    }

    [Fact]
    public void GreenGenreContinuesWideningAfterTheListStops()
    {
        var player = RunGreenList("""
            var l = new GreenListLogic({cursor_:{}});
            var face = {gotoAndPlay:function(frame) { _root.resumed = frame; }};
            var incoming = {base_:{expand_:{_currentframe:13}}};
            var centre = {base_:{expand_:face}};
            l.slot = function(i) { return i == CENTER ? centre : incoming; };
            l.entry = function(d) { return {kind:"genre"}; };
            l.shiftBoards = function(passing) { incoming.base_.expand_._currentframe = 1; };
            l.widened = true;
            l.dir = -1;
            l.finishMove();
            l.tick(false, false, false);
            _root.pending = l.resumeFrame != undefined;
            stop();
            """);
        Assert.Equal(13d, player.ReadScriptValue("resumed"));
        Assert.Equal(false, player.ReadScriptValue("pending"));
    }

    [Fact]
    public void GreenGenreUsesTheSongCountLayoutAndDecimalDigits()
    {
        var player = RunGreenList("""
            var l = new GreenListLogic({});
            var set = function(label) { this.label = label; };
            var n = {gotoAndStop:set, digit0:{gotoAndStop:set}, digit1:{gotoAndStop:set}, digit2:{gotoAndStop:set}};
            l.songCount(n, 105);
            _root.three = n.label + n.digit2.label + n.digit1.label + n.digit0.label;
            l.songCount(n, 27);
            _root.two = n.label + n.digit1.label + n.digit0.label;
            l.songCount(n, 0);
            _root.one = n.label + n.digit0.label;
            l.songCount(n, 1000);
            _root.overflow = n._visible;
            stop();
            """);
        Assert.Equal("num3_1_0_5", player.ReadScriptValue("three"));
        Assert.Equal("num2_2_7", player.ReadScriptValue("two"));
        Assert.Equal("num1_0", player.ReadScriptValue("one"));
        Assert.Equal(false, player.ReadScriptValue("overflow"));
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1, 0, true)]
    [InlineData(1, -1, false)]
    public void GreenDragRestoresOnlyTheOpenFolderTitleBeforeRelease(int start, int direction, bool visible)
    {
        var player = RunGreenList($$$"""
            var tab = {_visible:false, name:{_visible:false}, tab:{}};
            var list = new GreenListLogic({genreSelect_:{genreFolderTab:tab}});
            list.entries = [{kind:"genre", folder:-1, row:0}, {kind:"back", folder:1, row:1}];
            list.mStyle = ["a", "b"];
            list.cur = {{{start}}};
            list.dir = {{{direction}}};
            list.ls = "scroll";
            list.dragging = true;
            list.crossing = {entering:list.cur == 0};
            list.dressAll = function(passing) {};
            list.shiftBoards(true);
            _root.visibleTitle = tab._visible && tab.name._visible;
            """);
        Assert.Equal(visible, player.ReadScriptValue("visibleTitle"));
    }

    [Fact]
    public void GreenFolderEndBridgesTheGapAndWidensOutward()
    {
        const string scenario = """
            var tab = {tab:{_y:0, _yscale:100}, name:{}};
            var l = new GreenListLogic({genreSelect_: {genreFolderTab:tab}});
            l.entry = function(i) { return {}; };
            l.styleOf = function(e) { return "a"; };
            var f = {center_:{}, left_:{}, right_:{}};
            l.slot = function(i) { return {_x:i * 250, base_:{folder_:f}}; };
            l.crossing = {index:6, inward:1, entering:true, step:-1};
            l.syncTick();
            _root.startX = f.center_._x;
            l.widened = true;
            l.syncTick();
            _root.firstEdge = f.left_._x;
            for (var i = 0; i < 8; i++) l.syncTick();
            _root.leftEdge = f.left_._x;
            _root.titleAlpha = tab.name._alpha;
            l.crossing = {index:6, inward:-1, entering:true, step:-1};
            for (var j = 0; j < 9; j++) l.syncTick();
            _root.rightEdge = f.right_._x;
            _root.endX = f.center_._x;
            stop();
            """;
        var player = RunGreenList(scenario);
        Assert.Equal(136d, player.ReadScriptValue("startX"));
        Assert.Equal(11d, player.ReadScriptValue("firstEdge"));
        Assert.Equal(-139d, player.ReadScriptValue("leftEdge"));
        Assert.Equal(100d, player.ReadScriptValue("titleAlpha"));
        Assert.Equal(237d, player.ReadScriptValue("rightEdge"));
        Assert.Equal(37d, player.ReadScriptValue("endX"));
    }

    [Theory]
    [InlineData(9, 1)]
    [InlineData(8, 0)]
    public void GreenListKeepsDonForFifteenTicksIncludingTheHit(int hit, int decisions)
    {
        var player = RunGreenList($$"""
            var l = new GreenListLogic({});
            l.ls = "move";
            l.moveTick = function() {};
            l.rotateBadges = function() {};
            _root.decisions = 0;
            l.decide = function() { _root.decisions++; };
            for (var t = 1; t < 23; t++) l.tick(false, false, t == {{hit}});
            _root.early = _root.decisions;
            l.ls = "idle";
            l.tick(false, false, false);
            l.tick(false, false, false);
            """);
        Assert.Equal(0d, player.ReadScriptValue("early"));
        Assert.Equal((double)decisions, player.ReadScriptValue("decisions"));
    }

    [Fact]
    public void GreenListQueuesRimsInOrderAndDoesNotSkipPastDon()
    {
        var player = RunGreenList("""
            var l = new GreenListLogic({});
            l.ls = "move";
            l.nextStep = 5;
            _root.events = "";
            l.moveTick = function(left, right) {
                if (left) _root.events += "L";
                if (right) _root.events += "R";
            };
            l.rotateBadges = function() {};
            l.decide = function() { _root.events += "D"; };
            l.tick(false, true, false);
            l.tick(true, false, false);
            _root.locked = _root.events;
            l.tick(false, false, false);
            l.tick(false, false, false);
            _root.beforeStep = _root.events;
            l.tick(false, false, true);
            l.tick(false, true, false);
            l.tick(false, false, false);
            _root.moving = _root.events;
            l.ls = "idle";
            l.tick(false, false, false);
            _root.remaining = l.hits.length;
            """);
        Assert.Equal("", player.ReadScriptValue("locked"));
        Assert.Equal("", player.ReadScriptValue("beforeStep"));
        Assert.Equal("RL", player.ReadScriptValue("moving"));
        Assert.Equal("RLD", player.ReadScriptValue("events"));
        Assert.Equal(0d, player.ReadScriptValue("remaining"));
    }

    [Fact]
    public void GreenListChainedMoveOnlyFadesToTheGenreWhereItStops()
    {
        const string scenario = """
            var l = new GreenListLogic({cursor_: {}, genreSelect_: {}, backGround_behind_: {}});
            l.entries = [{row:0}, {row:1}, {row:2}];
            l.mStyle = ["a", "b", "c"];
            l.bgLabel = "a";
            l.home = [];
            l.slot = function(i) { return {}; };
            l.follow = function() {};
            l.headersFor = function(c) {};
            l.frameFolder = function() {};
            l.showCentre = function(fade) { _root.rested = this.bgLabel; };
            l.startMove(1);
            l.moveTick(false, true);
            _root.locked = l.centre().row;
            l.listStartup("skip_right");
            _root.cursor = l.root.cursor_._visible;
            l.moveTick(false, true);
            _root.passing = l.centre().row;
            _root.background = l.bgLabel;
            _root.early = _root.rested != undefined;
            l.listStartup("skip_right");
            l.listFinish("right_stopped");
            _root.finalGenre = l.bgLabel;
            stop();
            """;
        var player = RunGreenList(scenario);
        Assert.Equal(0d, player.ReadScriptValue("locked"));
        Assert.Equal(true, player.ReadScriptValue("cursor"));
        Assert.Equal(1d, player.ReadScriptValue("passing"));
        Assert.Equal("a", player.ReadScriptValue("background"));
        Assert.Equal(false, player.ReadScriptValue("early"));
        Assert.Equal("a", player.ReadScriptValue("rested"));
        Assert.Equal("c", player.ReadScriptValue("finalGenre"));
    }

    [Fact]
    public void GreenFolderKeepsItsFrameBehindTheTitleUntilCancelEnds()
    {
        const string scenario = """
            var frame = {center_: {}, left_: {}, right_: {}, _visible:false};
            var board = {_visible:true};
            var l = new GreenListLogic({cursor_: {}, genreSelect_: {genreFolder_:frame}});
            l.slot = function(i) { return board; };
            l.mStyle = ["a"];
            l.entries = [{row:0, kind:"genre", folder:-1}];
            l.mCount = [1];
            l.decide();
            _root.opening = frame._visible && !board._visible;
            l.dressAll = function() { frame._visible = false; board._visible = true; };
            l.closed();
            _root.closing = frame._visible && board._visible;
            l.listFinish("cancel_end");
            _root.finished = !frame._visible && board._visible;
            stop();
            """;
        var player = RunGreenList(scenario);
        Assert.Equal(true, player.ReadScriptValue("opening"));
        Assert.Equal(true, player.ReadScriptValue("closing"));
        Assert.Equal(true, player.ReadScriptValue("finished"));
    }

    [Fact]
    public void GreenSpineInterpolatesSlidesButNeverSlidesBackWhenReassigned()
    {
        const string scenario = """
            _root.list = new GreenListLogic({});
            _root.list.entries = [{row:0, folder:-1}];
            _root.list.mStyle = ["a"];
            _root.list.home = [100];
            _root.list.slot = function(i) { return i == 0 ? _root.spine : {}; };
            _root.spine.dress = function() {};
            _root.list.step = 0;
            _root.onEnterFrame = function() {
                if (this.list.step == 1) this.list.dressSlots();
                if (this.list.step == 2) this.spine._x = 80;
            };
            stop();
            """;
        var player = RunGreenList(scenario);
        float X(float fraction) => Assert.Single(player.CreateRenderSnapshot(fraction).Quads).TopLeft.X;
        Assert.Equal(0f, X(1));
        Assert.True(player.TryWriteScriptValue("list.step", 1d));
        player.Advance();
        Assert.Equal(100f, X(1));
        Assert.Equal(100f, X(0.5f));
        Assert.True(player.TryWriteScriptValue("list.step", 2d));
        player.Advance();
        Assert.Equal(90f, X(0.5f));
    }

    [Fact]
    public void GreenMusicTitleEntersOnceAndReturnsAfterTheCoursePanelCloses()
    {
        var player = RunGreenList("""
            var root = new GreenSongSelect();
            _global.SS = root;
            root.started = true;
            root.mode = "list";
            root.list = {returnBoards:function() { _root.boards = true; }};
            root.announceList = true;
            _root.entries = 0;
            root.modeTitle_ = {gotoAndPlay:function(label) { if (label == "fadein") _root.entries++; }};
            root.onEnterFrame();
            root.onEnterFrame();
            _root.initial = _root.entries;
            root.coursePanel_ = new GreenCoursePanel();
            root.courseSelect_ = {modeTitle_:{}};
            root.courseFade = 10;
            root.closeCourse();
            for (var i = 0; i < 11; i++) root.onEnterFrame();
            _root.closing = root.mode;
            _root.hidden = root.modeTitle_._visible;
            root.coursePanel_.FinishTween("大クローズ");
            _root.before = _root.entries;
            root.onEnterFrame();
            _root.shown = root.modeTitle_._visible;
            _root.returned = root.mode;
            _root.early = _root.boards == true;
            var title = new GreenMusicTitle();
            title.FinishTween("fadein");
            """);
        Assert.Equal(false, player.ReadScriptValue("early"));
        Assert.Equal(true, player.ReadScriptValue("boards"));
        Assert.Equal(1d, player.ReadScriptValue("initial"));
        Assert.Equal("panelClosing", player.ReadScriptValue("closing"));
        Assert.Equal(false, player.ReadScriptValue("hidden"));
        Assert.Equal(1d, player.ReadScriptValue("before"));
        Assert.Equal(2d, player.ReadScriptValue("entries"));
        Assert.Equal(true, player.ReadScriptValue("shown"));
        Assert.Equal("list", player.ReadScriptValue("returned"));
    }

    [Fact]
    public void GreenCourseOpeningWaitsForThePanelThenFadesTheRowBeforeTheTitle()
    {
        const string scenario = """
            var root = new GreenSongSelect();
            _global.SS = root;
            root.started = true;
            root.modeTitle_ = new GreenMusicTitle();
            root.coursePanel_ = new GreenCoursePanel();
            root.courseSelect_ = {modeTitle_: new GreenCourseTitle()};
            root.openCourse("3,4,5,7,9");
            _root.stage1 = root.mode;
            root.modeTitle_.FinishTween("fadeout");
            _root.stage2 = root.mode;
            root.coursePanel_.FinishTween("大オープン");
            _root.stage3 = root.mode;
            root.onEnterFrame();
            _root.hidden = root.courseSelect_._alpha;
            for (var i = 0; i < 5; i++) root.onEnterFrame();
            _root.halfway = root.courseSelect_._alpha;
            for (var j = 0; j < 5; j++) root.onEnterFrame();
            _root.shown = root.courseSelect_._alpha;
            _root.stage4 = root.mode;
            root.courseSelect_.modeTitle_.FinishTween("fadein");
            for (var k = 0; k < 29; k++) root.onEnterFrame();
            _root.holding = root.mode;
            root.onEnterFrame();
            _root.ready = root.mode;
            stop();
            """;
        var player = RunGreenList(scenario);
        Assert.Equal("musicTitle", player.ReadScriptValue("stage1"));
        Assert.Equal("panel", player.ReadScriptValue("stage2"));
        Assert.Equal("panelReady", player.ReadScriptValue("stage3"));
        Assert.Equal(0d, player.ReadScriptValue("hidden"));
        Assert.Equal(50d, player.ReadScriptValue("halfway"));
        Assert.Equal(100d, player.ReadScriptValue("shown"));
        Assert.Equal("courseTitle", player.ReadScriptValue("stage4"));
        Assert.Equal("courseHold", player.ReadScriptValue("holding"));
        Assert.Equal("course", player.ReadScriptValue("ready"));
    }

    [Theory]
    [InlineData(0, -1, 14)]
    [InlineData(14, 1, 0)]
    [InlineData(1, 1, 2)]
    [InlineData(10, 1, 11)]
    public void GreenPanelCommitsTheExactSpeedOnlyForItsDrum(int initial, int direction, int expected)
    {
        const string scenario = """
            var panel = new GreenSessionPanel();
            panel.setup(1);
            panel.open();
            panel.FinishTween("slidein_end");
            panel.next();
            panel.move(_root.direction);
            _root.previewSpeed = panel.values[1];
            _root.beforeCommit = panel.saved[1];
            panel.FinishTween("right_end");
            panel.next();
            panel.next();
            panel.next();
            panel.next();
            stop();
            """;
        var options = TaikoPlayOptions.None with { SpeedIndex = initial };
        var player = RunGreenList(scenario, movie =>
        {
            for (var i = 0; i < TaikoPlayOptions.Speeds.Length; i++)
                movie.PublishItem("options.speeds", i, LumenHostValue.FromNumber(TaikoPlayOptions.Speeds[i]));
            movie.Publish("player.speedIndex", LumenHostValue.FromNumber(initial), 2);
            movie.RequestHandler = (name, args) =>
            {
                Assert.Equal("options.step", name);
                Assert.Equal("speed", args[0].AsString());
                Assert.Equal(2d, args[2].AsNumber());
                options = options.Step(args[0].AsString(), (int)args[1].AsNumber())!.Value;
                return null;
            };
        }, direction);
        Assert.Equal((double)expected, player.ReadScriptValue("previewSpeed"));
        Assert.Equal((double)initial, player.ReadScriptValue("beforeCommit"));
        Assert.Equal(expected, options.SpeedIndex);
    }

    [Fact]
    public void GreenTonePanelsSkipLockedSoundsAndConfirmOnlyTheChoosingDrum()
    {
        const string scenario = """
            var left = new GreenTonePanel();
            var right = new GreenTonePanel();
            var digit = function(label) { this.label = label; };
            var n = {numerator0:{gotoAndStop:digit}, numerator1:{gotoAndStop:digit},
                     denominator0:{gotoAndStop:digit}, denominator1:{gotoAndStop:digit}};
            right.frame_ = {number_:n};
            left.setup(0);
            right.setup(1);
            left.move(1);
            right.move(-1);
            _root.counter = n.numerator1.label + n.numerator0.label + "/" + n.denominator1.label + n.denominator0.label;
            right.FinishTween("left_end");
            right.decide();
            stop();
            """;
        var calls = new List<(string, int, int)>();
        var player = RunGreenList(scenario, movie =>
        {
            movie.Publish("tone.count", LumenHostValue.FromNumber(17));
            for (var drum = 1; drum <= 2; drum++)
                for (var i = 0; i < 17; i++)
                    movie.PublishItem("tone.available", i, LumenHostValue.FromBoolean(drum != 1 || i != 2), drum);
            movie.Publish("player.tone", LumenHostValue.FromNumber(1), 1);
            movie.Publish("player.tone", LumenHostValue.FromNumber(0), 2);
            movie.RequestHandler = (name, args) =>
            {
                calls.Add((name, (int)args[0].AsNumber(), (int)args[1].AsNumber()));
                if (name == "tone.choose") Assert.False(args[2].AsBoolean());
                return null;
            };
        });
        Assert.Equal("_1_7/_1_7", player.ReadScriptValue("counter"));
        Assert.Equal([("tone.preview", 3, 1), ("tone.preview", 16, 2), ("tone.choose", 16, 2)], calls);
    }

    // The by-difficulty scene on stand-in clips: songs on Normal ★3 (4) and Oni ★8 (2) only; hits are played by frame.
    private const string GreenStarsScene = """
        var clip = function() {
            var c = {_visible:false, _alpha:100, _xscale:100, _yscale:100, _y:0};
            c.gotoAndStop = function(label) { this.at = label; };
            c.gotoAndPlay = function(label) {
                this.at = label;
                if (label == "decide") this.owner.decided = true;
            };
            c.swapDepths = function() {};
            return c;
        };
        var holder = function(names) {
            var h = clip();
            for (var i = 0; i < names.length; i++) {
                var b = clip();
                b.owner = h;
                b.arrows = {arrowL:{}, arrowR:{}};
                h[names[i]] = b;
            }
            return h;
        };
        var scene = clip();
        scene.modeTitle_ = clip();
        scene.backpanel_ = clip();
        scene.backshadow_ = clip();
        scene.selection_ = holder(["board_setting0", "board_course0", "board_course1", "board_course2", "board_course3",
            "board_course_rec", "board_course_his"]);
        scene.selection_.board_setting0.shadow = {};
        scene.selection_.whichdialog_ = holder(["board0", "board1", "board2"]);
        scene.selectstar_ = holder(["board_star", "board_decide", "board_course"]);
        scene.selectstar_.stararrow = {arrowL:{}, arrowR:{}};
        scene.selectstar_.starpanel = clip();
        scene.selectstar_.starpanel.nomusic = {};
        var view = clip();
        view.panel_1p_ = holder(["panel", "title", "courseicon", "staricon"]);
        view.panel_2p_ = holder(["panel", "title", "courseicon", "staricon"]);
        var root = {courseStar_:scene, coursestarView_:view, closed:0, hit:undefined};
        root.joined = function(p) { return Wd.get("player.joined", p + 1) == true; };
        root.showOni = function() { return true; };
        root.starsClosed = function() { this.closed++; };
        root.pressed = function(p, codes, bit) { return this.hit == bit && p == this.hitter; };
        _global.stars = new GreenStars(root);
        stars.start();
        // A hit once the scene is at rest, then its animations.
        var hit = function(p, bit) {
            for (var i = 0; i < 60; i++) stars.frame(); // what opened takes no don at first
            root.hitter = p;
            root.hit = bit;
            stars.frame();
            root.hit = undefined;
            for (var k = 0; k < 60; k++) stars.frame();
        };
        """;

    private static LumenPlayer RunGreenStars(string scenario, bool twoPlayers = false, double? timeLeft = null) =>
        RunGreenList(GreenStarsScene + scenario + "\nstop(); this.onEnterFrame = undefined;", movie =>
        {
            for (var index = 0; index < 40; index++)
            {
                movie.PublishItem("stars.songs", index, LumenHostValue.FromNumber(index switch { 12 => 4, 37 => 2, _ => 0 }));
                movie.PublishItem("stars.clears", index, LumenHostValue.FromNumber(index == 12 ? 1 : 0), 1);
            }
            for (var drum = 1; drum <= 2; drum++)
            {
                movie.Publish("player.joined", LumenHostValue.FromBoolean(drum == 1 || twoPlayers), drum);
                movie.Publish("stars.last", LumenHostValue.FromNumber(drum == 1 ? 12 : 37), drum);
            }
            if (timeLeft is { } left)
                movie.Publish("timer.left", LumenHostValue.FromNumber(left));
            movie.RequestHandler = static (_, _) => null;
        });

    [Fact]
    public void GreenStarsPicksACourseThenAStarWithSongs()
    {
        var player = RunGreenStars("""
            hit(0, 2);                                 // Easy: no songs
            _root.refused = stars.refuses(0) + "," + stars.refuses(1);
            hit(0, 4);
            _root.stayed = stars.phase + stars.types[stars.at];
            hit(0, 2);                                 // Normal
            hit(0, 4);
            _root.pick = stars.phase + stars.shown + stars.refuses(0);
            hit(0, 2); hit(0, 2);                      // ★3
            _root.three = stars.refuses(0);
            _root.songs = view.panel_1p_._visible + "," + view.panel_2p_._visible;
            hit(0, 4);
            _root.confirm = stars.phase + stars.at;
            hit(0, 1); hit(0, 4);                      // ★ again: back on ★3
            _root.again = stars.phase + stars.shown;
            hit(0, 4); hit(0, 4);                      // yes
            for (var i = 0; i < 30; i++) stars.frame();
            _root.result = stars.pick() + "," + stars.label() + "," + stars.type + "," + (root.closed > 0) + "," + scene._visible;
            """);
        Assert.Equal("true,false", player.ReadScriptValue("refused"));
        Assert.Equal("boards0", player.ReadScriptValue("stayed"));
        Assert.Equal("pick1true", player.ReadScriptValue("pick"));
        Assert.Equal(false, player.ReadScriptValue("three"));
        Assert.Equal("true,false", player.ReadScriptValue("songs"));
        Assert.Equal("confirm1", player.ReadScriptValue("confirm"));
        Assert.Equal("pick3", player.ReadScriptValue("again"));
        Assert.Equal("12,normal_3,1,true,false", player.ReadScriptValue("result"));
    }

    [Fact]
    public void GreenStarsAsksWhoseLastPlayWithTwoPlayers()
    {
        var player = RunGreenStars("""
            hit(1, 1);                                 // nothing left of Back
            for (var i = 0; i < 6; i++) hit(1, 2);     // 前回
            hit(0, 4);
            hit(1, 2);                                 // the right player's
            _root.asked = stars.phase + stars.at;
            hit(0, 4);
            for (var k = 0; k < 60; k++) stars.frame();
            _root.result = stars.pick() + "," + stars.type + "," + (root.closed > 0);
            """, twoPlayers: true);
        Assert.Equal("which2", player.ReadScriptValue("asked"));
        Assert.Equal("37,5,true", player.ReadScriptValue("result"));
    }

    [Fact]
    public void GreenStarsChoosesByItselfOnceTheTimeIsUp()
    {
        var player = RunGreenStars("""
            for (var i = 0; i < 2000 && root.closed == 0; i++) stars.frame();
            _root.result = stars.label() + "," + (root.closed > 0);
            """, timeLeft: 0);
        Assert.Equal("normal_3,true", player.ReadScriptValue("result"));
    }

    [Theory]
    [InlineData(false, "absent", false, "normal,dress")]
    [InlineData(false, "locked", false, "normal,dress,shop")]
    [InlineData(true, "open", true, "normal,ai,dress,shop,online")]
    public void GreenEntryBuildsOnlyAvailableModes(bool battle, string shop, bool online, string expected)
    {
        var player = RunGreenScript("entry", """
            var choices = availableModes();
            var names = choices[0].id;
            for (var i = 1; i < choices.length; i++) names += "," + choices[i].id;
            _root.result = names;
            """, movie =>
        {
            movie.Publish("entry.battle", LumenHostValue.FromBoolean(battle));
            movie.Publish("entry.shop", LumenHostValue.FromString(shop));
            movie.Publish("lobby.available", LumenHostValue.FromBoolean(online));
        });
        Assert.Equal(expected, player.ReadScriptValue("result"));
    }

    [Theory]
    [InlineData(2, 118, 224)]
    [InlineData(3, 216, 322)]
    [InlineData(4, 294, 348)]
    [InlineData(5, 352, 387)]
    public void GreenEntrySpacesBoardsAroundTheCursor(int count, int focused, int outer)
    {
        var player = RunGreenScript("entry", $$"""
            _root.left = boardX(0, 0, {{count}});
            _root.last = boardX({{count - 1}}, 0, {{count}});
            _root.first = boardX(0, {{count - 1}}, {{count}});
            """, null);
        Assert.Equal(-(double)focused, player.ReadScriptValue("left"));
        Assert.Equal((double)outer, player.ReadScriptValue("last"));
        Assert.Equal(-(double)outer, player.ReadScriptValue("first"));
    }

    [Fact]
    public void GreenEntryPublishesOwnedItemsAndWornPresetOnTheirOwnDrum()
    {
        var movie = RunGreenScript("entry", "stop();", null);
        var look = new Game.Scores.DonLook([0, 7, 8, 3, 4], "#ffffff", "#ffffff", "#ffffff")
        {
            Presets = [[0, 2, 1, 0], [0, 7, 8, 4], [9, 0, 0, 0]],
        };
        var host = new EntrySceneHost(new IndicatorParts(IndicatorPartsScene.Entry, countdown: false), new Game.Flow.EntrySession())
        {
            PlayerLook = side => side == 1 ? look : null,
            OwnedCostumes = (_, _) => [0, 2],
        };
        host.AttachEntry(movie);
        Assert.True(host.Session.TryJoin(1));
        Assert.Equal(3, movie.Provided("costume.head.count", 2).AsNumber());
        Assert.Equal(7, movie.ProvidedItem("costume.head", 2, 2).AsNumber());
        Assert.Equal(7, movie.ProvidedItem("costume.outfit", 6, 2).AsNumber());
        Assert.Equal(4, movie.ProvidedItem("costume.outfit", 9, 2).AsNumber());
        Assert.True(host.Session.TryJoin(0));
        Assert.Equal(4, movie.Provided("costume.whole.count", 1).AsNumber());
        Assert.Equal(9, movie.ProvidedItem("costume.whole", 2, 2).AsNumber());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void GreenArcadeWaitsForCreditBeforeAskingForADrum(int missing, int requests)
    {
        var joins = new List<double>();
        RunGreenScript("entry", """
            arcade = true;
            hit("left", "ka", 2); // A rim never joins or spends a credit.
            hit("left", "don", 2);
            """, movie =>
        {
            movie.Publish("credits.toJoin", LumenHostValue.FromNumber(missing));
            movie.RequestHandler = (name, args) =>
            {
                if (name == "player.join") joins.Add(args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal(requests, joins.Count);
        Assert.All(joins, drum => Assert.Equal(2, drum));
    }

    [Fact]
    public void GreenCardReadHasItsOwnClockAndBlocksOtherReads()
    {
        var movie = RunGreenScript("entry", "stop();", null);
        var host = new EntrySceneHost(new IndicatorParts(IndicatorPartsScene.Entry, countdown: true), new Game.Flow.EntrySession())
        {
            Arcade = true,
        };
        host.AttachEntry(movie);
        Assert.True(host.InsertCard(new(1, "Alice")));
        Assert.False(host.InsertCard(new(2, "Bob")));
        host.Advance();
        Assert.Equal(-1, movie.Provided("card.dialog").AsNumber());
        for (var i = 0; i < 68; i++) host.Advance();
        Assert.Equal(20, movie.Provided("card.dialog").AsNumber());
        for (var i = 0; i < 73; i++) host.Advance();
        Assert.Equal(20, movie.Provided("card.dialog").AsNumber());
        host.Advance();
        Assert.Equal(19, movie.Provided("card.dialog").AsNumber());
        for (var i = 0; i < 1140; i++) host.Advance();
        Assert.Equal(0, movie.Provided("card.dialog").AsNumber());
        Assert.Null(host.Session.TimeLeft);
    }

    [Theory]
    [InlineData(true, 30)]
    [InlineData(false, 50)]
    public void GreenArcadeKeepsThePaidDrumOnReturn(bool fromSongs, int seconds)
    {
        var movie = RunGreenScript("entry", "stop();", null);
        var session = new Game.Flow.EntrySession();
        session.PreJoin(1);
        var host = new EntrySceneHost(new IndicatorParts(IndicatorPartsScene.Entry, countdown: false), session)
        {
            Arcade = true,
            PreJoined = fromSongs ? 1 : null,
            PlayerName = side => side == 1 ? "Alice" : null,
            ShopAvailable = () => true,
            AiBattleAvailable = true,
        };
        host.AttachEntry(movie);
        host.InitInfo();
        Assert.Equal(seconds, session.TimeLeft);
        Assert.True(session.IsJoined(1));
        Assert.False(session.IsJoined(0));
        Assert.Equal("open", movie.Provided("entry.shop").AsString());
        Assert.True(movie.Provided("entry.battle").AsBoolean());
        Assert.True(movie.Provided("costume.body.count", 2).AsNumber() > 0);
    }

    [Fact]
    public void GreenArcadeCardChoiceAndConfirmationAreSeparate()
    {
        var movie = RunGreenScript("entry", """
            arcade = true;
            reading = true;
            hit("left", "don", 1);
            _root.question = confirming;
            hit("left", "don", 1);
            hit("right", "ka", 1);
            _root.choice = cardSide;
            """, m => m.Publish("card.dialog", LumenHostValue.FromNumber(10)));
        Assert.Equal(true, movie.ReadScriptValue("question"));
        Assert.Equal(1d, movie.ReadScriptValue("choice"));
    }

    [Theory]
    [InlineData(10, false, "num2")]
    [InlineData(9, false, "num1")]
    [InlineData(5, true, "num1")]
    public void GreenCardCounterUsesTheMovieLayout(int seconds, bool confirm, string layout)
    {
        var movie = RunGreenScript("entry", $$"""
            confirming = {{(confirm ? "true" : "false")}};
            var digits = {gotoAndStop:function(label) { _root.layout = label; } };
            paintCard({localtimer:{counter:digits} }, {{seconds}});
            """, null);
        Assert.Equal(layout, movie.ReadScriptValue("layout"));
    }

    [Fact]
    public void GreenArcadeTimeoutClosesBothCostumePanels()
    {
        var movie = RunGreenScript("entry", """
            choosing = true;
            openPanels();
            cabinet();
            _root.finished = leaving && !dressing && selected == 0;
            """, m => m.Publish("entry.timeLeft", LumenHostValue.FromNumber(0)));
        Assert.Equal(true, movie.ReadScriptValue("finished"));
    }

    [Fact]
    public void GreenEntryWaitsForBothCostumeChoices()
    {
        var player = RunGreenScript("entry", """
            openPanels();
            panels[1].wait = 0;
            panels[2].wait = 0;
            pick(1, -1);
            _root.wrap = panels[1].cursor;
            pick(2, 0);
            _root.waiting = dressing && panels[2].done;
            panels[1].wait = 0;
            smoke[1] = true;
            pick(1, 0);
            _root.refused = panels[1].part == "";
            smoke[1] = false;
            pick(1, 0);
            _root.items = panels[1].count;
            panels[1].wait = 0;
            pick(1, 0);
            _root.finished = leaving && !dressing;
            """, movie =>
        {
            for (var drum = 1; drum <= 2; drum++)
                movie.Publish("player.joined", LumenHostValue.FromBoolean(true), drum);
            movie.Publish("costume.whole.count", LumenHostValue.FromNumber(3), 1);
            movie.PublishItem("costume.whole", 0, LumenHostValue.FromNumber(0), 1);
        });
        Assert.Equal(6d, player.ReadScriptValue("wrap"));
        Assert.Equal(true, player.ReadScriptValue("waiting"));
        Assert.Equal(true, player.ReadScriptValue("refused"));
        Assert.Equal(3d, player.ReadScriptValue("items"));
        Assert.Equal(true, player.ReadScriptValue("finished"));
    }

    [Fact]
    public void GreenEntryShowsDisabledBattleOnBothDrums()
    {
        var player = RunGreenScript("entry", """
            modes = availableModes();
            selected = 1;
            _root.board = modes[selected].art;
            decide(1);
            decide(2);
            _root.decided = leaving;
            """, movie =>
        {
            movie.Publish("entry.battle", LumenHostValue.FromBoolean(true));
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 1);
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 2);
            movie.RequestHandler = (_, _) => throw new InvalidOperationException();
        });
        Assert.Equal("演奏バトルグレー", player.ReadScriptValue("board"));
        Assert.Equal(false, player.ReadScriptValue("decided"));
    }

    [Fact]
    public void GreenEntryOnlineStartsDirectlyWithoutBoardDeparture()
    {
        var requests = new List<string>();
        var player = RunGreenScript("entry", """
            modes = availableModes();
            selected = modes.length - 1;
            decide(1);
            _root.decided = leaving;
            """, movie =>
        {
            movie.Publish("lobby.available", LumenHostValue.FromBoolean(true));
            movie.RequestHandler = (name, args) =>
            {
                requests.Add(name + "/" + args[0].AsString());
                return null;
            };
        });
        Assert.Equal(["session.start/online"], requests);
        Assert.Equal(false, player.ReadScriptValue("decided"));
    }

    [Fact]
    public void GreenEntryPointerChoosesOnRightAndBackCancelsBothPanels()
    {
        var requests = new List<string>();
        var player = RunGreenScript("entry", """
            choosing = true;
            openPanels();
            panels[1].wait = 0;
            panels[2].wait = 0;
            """, movie =>
        {
            for (var drum = 1; drum <= 2; drum++)
            {
                movie.Publish("player.joined", LumenHostValue.FromBoolean(true), drum);
                movie.Publish("player.guest", LumenHostValue.FromBoolean(true), drum);
            }
            movie.RequestHandler = (name, _) => { requests.Add(name); return null; };
        });
        player.SendPointer(new(LumenPointerKind.Down, 1026, 215));
        player.SendPointer(new(LumenPointerKind.Up, 1026, 215));
        Assert.Equal(0d, player.ReadScriptValue("panels.1.cursor"));
        Assert.Equal(1d, player.ReadScriptValue("panels.2.cursor"));
        player.Emit("entry.back");
        Assert.Equal(["entry.consumeBack"], requests);
        Assert.Equal(false, player.ReadScriptValue("dressing"));
        Assert.Equal(true, player.ReadScriptValue("choosing"));
    }

    [Fact]
    public void GreenEntryPointerChoosesOnEachStand()
    {
        var requests = new List<string>();
        var player = RunGreenScript("entry", "started = true;", movie =>
        {
            movie.RequestHandler = (name, args) =>
            {
                requests.Add($"{name} {args[0].AsNumber()} {args[1].AsString()}");
                return null;
            };
        });
        void tap(int x, int y)
        {
            player.SendPointer(new(LumenPointerKind.Down, x, y));
            player.SendPointer(new(LumenPointerKind.Up, x, y));
        }
        tap(300, 430);
        tap(980, 430);
        tap(640, 430);
        tap(150, 475);
        tap(1105, 680);
        Assert.Equal(["seat.press 1 right", "seat.press 2 left", "seat.press 1 don", "seat.press 2 don"], requests);
    }

    [Fact]
    public void GreenEntryOnlyJoinsFromModesAndSkipsLockedDecisions()
    {
        var requests = new List<string>();
        var player = RunGreenScript("entry", """
            modes = availableModes();
            hit("left", "don", 2);
            choosing = true;
            hit("left", "don", 2);
            hit("left", "ka", 1);
            hit("right", "ka", 1);
            slide = 0;
            hit("right", "ka", 1);
            slide = 0;
            hit("left", "don", 1);
            _root.cursor = selected;
            _root.decided = leaving;
            """, movie =>
        {
            movie.Publish("entry.shop", LumenHostValue.FromString("locked"));
            movie.Publish("player.joined", LumenHostValue.FromBoolean(true), 1);
            movie.RequestHandler = (name, args) =>
            {
                requests.Add(name);
                Assert.Equal(2d, args[0].AsNumber());
                return null;
            };
        });
        Assert.Equal(["player.join"], requests);
        Assert.Equal(2d, player.ReadScriptValue("cursor"));
        Assert.Equal(false, player.ReadScriptValue("decided"));
    }

    private static LumenPlayer RunGreenList(string scenario, Action<LumenPlayer>? configure = null, int direction = 0)
        => RunGreenScript("song_select", scenario, configure, direction);

    private static LumenPlayer RunGreenScript(string screen, string scenario, Action<LumenPlayer>? configure, int direction = 0)
    {
        const string movie = """
            {
              "format":2, "root":"main", "textures":{"t":"t.png"},
              "shapes":{"rect":{"texture":"t","rect":[0,0,20,40]}},
              "sprites":{
                "board":{"frames":1,"layers":[{"character":"rect","keys":[{"frame":0}]}]},
                "main":{"frames":1,"scripts":{"0":"main.as"},
                        "layers":[{"character":"board","name":"spine","keys":[{"frame":0}]}]}
              }
            }
            """;
        var script = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Movies())!, "skins", "green", screen, "main.as"));
        var data = MoviePackage.Assemble(movie, _ => "stop();");
        var definition = LmbSemanticReader.Read(LmbFile.Parse(data.Lmb), validationContext: new LmbSemanticValidationContext(1)).Value;
        // The first frame runs in the constructor, before providers attach.
        if (configure is not null)
            scenario = $"this.onEnterFrame = function() {{ _root.direction = {direction};\n" + scenario + "\n}; stop();";
        var player = new LumenPlayer(MovieRescript.Apply(definition, script + "\n" + scenario, "main.as"), 1280, 720);
        configure?.Invoke(player);
        player.Advance();
        return player;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void GreenLobbyFollowsTheJoinedSideAndMovesThroughAllFiveChoices(int side)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, "skins", "green", "online", "lobby");
        var art = new Waddamburo.Skins.Green.LobbyArtwork().ForPackage(folder, "online/packeddata.ddp", "lobby/lobby.lm");
        Assert.NotNull(art);
        // No archive in this folder. All optional textures must fall back to the authored skin.
        var content = Waddamburo.Game.LumenMovieContent.LoadPackage(folder, static _ => (1, 1, new byte[4]), resolveTexture: art);
        var player = content.CreatePlayer();
        player.Publish("lobby.page", LumenHostValue.FromString("home"));
        player.Publish("player.side", LumenHostValue.FromNumber(side));
        player.Advance();
        Assert.True(player.TryGetInstanceTransform("mascot", out var mascot));
        Assert.Equal(side == 1, mascot.X > 640);
        Assert.True(player.IsInstanceVisible("festival/lanterns"));
        Assert.True(player.TryGetInstanceTransform("festival/players", out var banner));
        Assert.Equal(1f, banner.M22);
        Assert.Equal(575f, banner.Y);
        Assert.Equal(side == 0, player.IsInstanceVisible("festival/standLeft"));
        Assert.Equal(side == 1, player.IsInstanceVisible("festival/standRight"));
        Assert.False(player.IsInstanceVisible("keys"));
        string[] artNames = ["bolt", "home", "find", "key", "wdb"];
        void CheckCentre()
        {
            Assert.True(player.TryGetInstanceTransform("buttons/b0", out var left));
            Assert.True(player.TryGetInstanceTransform("buttons/b4/hit", out var right));
            Assert.Equal(640f, (left.X + right.X + 4 * right.M11) / 2, 1);
        }
        CheckCentre();
        for (var tick = 0; tick < 8; tick++) player.Advance();
        for (var i = 0; i < 5; i++)
        {
            for (var tileIndex = 0; tileIndex < artNames.Length; tileIndex++)
            {
                var path = $"buttons/b{tileIndex}/";
                Assert.Equal(tileIndex == i, player.IsInstanceVisible(path + "i_" + artNames[tileIndex]));
                Assert.Equal(tileIndex == i, player.IsInstanceVisible(path + "expanded"));
                Assert.Equal(tileIndex != i, player.IsInstanceVisible(path + "choice"));
            }
            Assert.Equal(i > 0, player.IsInstanceVisible("leftArrow"));
            Assert.Equal(i < 4, player.IsInstanceVisible("rightArrow"));
            Assert.True(player.IsInstanceVisible($"buttons/b{i}/wide"));
            player.EmitFor(side + 1, "drum.hit", LumenHostValue.FromString("right"), LumenHostValue.FromString("ka"));
            player.Advance();
            CheckCentre();
            if (i < 4)
            {
                Assert.False(player.IsInstanceVisible("leftArrow"));
                Assert.False(player.IsInstanceVisible($"buttons/b{i + 1}/flash"));
                Assert.True(player.TryGetInstanceTransform($"buttons/b{i + 1}", out var moving));
                for (var tick = 1; tick < 8; tick++) player.Advance();
                Assert.True(player.TryGetInstanceTransform($"buttons/b{i + 1}", out var settled));
                Assert.True(settled.X < moving.X);
                Assert.False(player.IsInstanceVisible("rightArrow"));
                player.Advance();
                Assert.True(player.IsInstanceVisible($"buttons/b{i + 1}/flash"));
            }
        }
        // Past the last card the cursor wraps to the first: home has no Connection or Back controls of its own.
        Assert.False(player.IsInstanceVisible("conn"));
        Assert.False(player.IsInstanceVisible("backBtn"));
        Assert.False(player.IsInstanceVisible("leftArrow"));
        // A short synthetic track exercises the installed-motion path without game content.
        Assert.True(player.TryWriteScriptValue("entryMotion.start", 1d));
        foreach (var (key, values) in new Dictionary<string, double[]>
        {
            ["width"] = [0, 0.25, 1], ["border"] = [1, 0], ["travel"] = [0, -4, -11], ["opacity"] = [1, 0.5, 0]
        })
            for (var n = 0; n < values.Length; n++)
                Assert.True(player.TryWriteScriptValue($"entryMotion.{key}.{n}", values[n]));
        player.EmitFor(side + 1, "drum.hit", LumenHostValue.FromString("left"), LumenHostValue.FromString("ka"));
        for (var tick = 0; tick < 3; tick++) player.Advance();
        Assert.False(player.IsInstanceVisible("leftArrow"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("leftArrow"));
        Assert.True(player.TryGetInstanceTransform("leftArrow", out var arrow));
        Assert.True(player.TryGetInstanceTransform("buttons/b4", out var tile));
        Assert.Equal(tile.X - 12, arrow.X, 1);
        player.Advance();
        Assert.True(player.TryGetInstanceTransform("leftArrow", out var next));
        Assert.Equal(arrow.X - 7, next.X, 1);
        // Find a room keeps the festival: the cards fade out and the rooms' rows (here only the note) come in.
        player.Publish("lobby.page", LumenHostValue.FromString("rooms"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.True(player.IsInstanceVisible("mascot"));
        Assert.False(player.IsInstanceVisible("board"));
        Assert.True(player.IsInstanceVisible("buttons"));
        for (var tick = 0; tick < 10; tick++) player.Advance();
        Assert.False(player.IsInstanceVisible("buttons"));
        Assert.True(player.IsInstanceVisible("roomList/q0"));
        Assert.False(player.IsInstanceVisible("roomList/q0/pointer"));
        Assert.False(player.IsInstanceVisible("roomList/q1"));
        // A room with a password: the lock at its left; the cursor on it.
        player.Publish("rooms.count", LumenHostValue.FromNumber(1));
        player.PublishItem("rooms.name", 0, LumenHostValue.FromString(new string('W', 80)));
        player.PublishItem("rooms.locked", 0, LumenHostValue.FromBoolean(true));
        player.PublishItem("rooms.host", 0, LumenHostValue.FromString("Don"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("roomList/q0/lock"));
        Assert.True(player.IsInstanceVisible("roomList/q0/pointer"));
        Assert.False(player.IsInstanceVisible("roomList/q1"));
        // A room the player hosts, nobody else in it yet: still the festival, the code on its plaque, the three settings.
        player.Publish("lobby.page", LumenHostValue.FromString("room"));
        player.Publish("room.isHost", LumenHostValue.FromBoolean(true));
        player.Publish("room.code", LumenHostValue.FromString("ABC123"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.False(player.IsInstanceVisible("board"));
        Assert.True(player.IsInstanceVisible("codePlaque"));
        Assert.True(player.IsInstanceVisible("partnerNote"));
        Assert.True(player.IsInstanceVisible("setList/s2"));
        Assert.True(player.IsInstanceVisible("setList/s0/pointer"));
        Assert.False(player.IsInstanceVisible("setList/s3"));
        // The connection question: the entry's information board over the festival, its two answers in a row.
        player.Publish("lobby.page", LumenHostValue.FromString("warning"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.True(player.IsInstanceVisible("infoDialog/a1"));
        Assert.False(player.IsInstanceVisible("infoDialog/a2"));
        Assert.True(player.IsInstanceVisible("infoDialog/a0/pointer"));
        Assert.False(player.IsInstanceVisible("board"));
        // A password: dani select's question box, OK carrying the arrow.
        player.Publish("lobby.page", LumenHostValue.FromString("prompt"));
        player.Publish("lobby.prompt", LumenHostValue.FromString("password"));
        player.Advance();
        Assert.False(player.IsInstanceVisible("infoDialog"));
        Assert.True(player.IsInstanceVisible("modal/fieldBox"));
        Assert.True(player.IsInstanceVisible("modal/ok/pointer"));
        Assert.False(player.IsInstanceVisible("modal/cancel/pointer"));
    }

    [Fact]
    public void DrumheadHidesOnlyTheDecorativeRingsForFullScreenVideos()
    {
        var folder = Path.Combine(Movies(), "enso_system", "common", "lane_obi");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        foreach (var video in new[] { false, true, false })
        {
            player.Publish("play.fullScreenVideo", LumenHostValue.FromBoolean(video));
            player.Advance();
            foreach (var ring in new[] { "ring0", "ring1", "ring2" })
                Assert.Equal(!video, player.IsInstanceVisible(ring));
            Assert.True(player.IsInstanceVisible("disc"));
        }
    }

    [Theory]
    [InlineData("movies")]
    [InlineData("skins/starter")]
    public void GameplaySceneryIsSeparateFromTheLane(string skin)
    {
        var root = Path.Combine(Path.GetDirectoryName(Movies())!, skin);
        var scenes = SkinScenes.Find([root]);
        Assert.NotNull(scenes);
        var background = Assert.Single(scenes.Layers("gameplay")!, layer => layer.Role == LayerRoles.Background);
        Assert.True(File.Exists(Path.Combine(root, background.Movie, "movie.json")));

        var folder = Path.Combine(root, "enso_system", "common", "lane");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.Advance();
        Assert.True(player.TryInspectBounds("", out var strip));
        Assert.Equal(176f, strip.Height, 1);
    }

    [Theory]
    [InlineData("movies")]
    [InlineData("skins/green")]
    public void ReplayChoicesUseThePausePage(string skin)
    {
        var root = Path.Combine(Path.GetDirectoryName(Movies())!, skin, "indicator");
        Assert.False(File.Exists(Path.Combine(root, "modal", "movie.json")));
        var folder = Path.Combine(root, "settings");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        var calls = new List<int>();
        player.RequestHandler = (name, args) =>
        {
            if (name == "item.press") calls.Add((int)args[0].AsNumber());
            return null;
        };
        player.Publish("page.revision", LumenHostValue.FromNumber(1));
        player.Publish("page.depth", LumenHostValue.FromNumber(1));
        player.Publish("page.centred", LumenHostValue.FromBoolean(true));
        player.Publish("page.title", LumenHostValue.FromString("Replay"));
        player.Publish("page.message", LumenHostValue.FromString("Choose an action"));
        player.Publish("ui.scale", LumenHostValue.FromNumber(1));
        player.Publish("item.count", LumenHostValue.FromNumber(3));
        player.Publish("item.selected", LumenHostValue.FromNumber(0));
        string[] labels = ["Watch", "Challenge", "Cancel"];
        for (var i = 0; i < labels.Length; i++)
            player.PublishItem("item.label", i, LumenHostValue.FromString(labels[i]));
        player.Advance();
        for (var y = 280; y <= 550; y += 5)
        {
            player.SendPointer(new(LumenPointerKind.Down, 640, y));
            player.SendPointer(new(LumenPointerKind.Up, 640, y));
        }
        Assert.Equal([0, 1, 2], calls.Distinct());
    }

    [Fact]
    public void GreenConfirmationCentresTheMessageAndPreservesLabelProportions()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, "skins", "green", "indicator", "settings");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.Publish("page.revision", LumenHostValue.FromNumber(1));
        player.Publish("page.depth", LumenHostValue.FromNumber(1));
        player.Publish("page.centred", LumenHostValue.FromBoolean(true));
        player.Publish("page.title", LumenHostValue.FromString("Keep display settings?"));
        player.Publish("page.message", LumenHostValue.FromString("Reverting in 7 s"));
        player.Publish("item.count", LumenHostValue.FromNumber(2));
        player.Publish("item.selected", LumenHostValue.FromNumber(1));
        player.PublishItem("item.label", 0, LumenHostValue.FromString("Revert"));
        player.PublishItem("item.label", 1, LumenHostValue.FromString("Keep"));
        player.Advance();
        Assert.True(player.TryGetInstanceTransform("ask/c0/title", out var title));
        Assert.True(player.TryGetInstanceTransform("ask/c1/label", out var message));
        Assert.True(player.TryGetInstanceTransform("ask/c3/picked", out var bar));
        Assert.Equal((title.Y + 24 + bar.Y) / 2, message.Y, 1);
        foreach (var path in new[] { "ask/c2/label", "ask/c3/label" })
        {
            Assert.True(player.TryGetInstanceTransform(path, out var label));
            Assert.Equal(label.M11, label.M22, 3);
        }
    }

    [Fact]
    public void OptionalModalButtonsFollowThePublishedChoices()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, "samples", "modal", "indicator", "modal");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        var calls = new List<string>();
        player.RequestHandler = (name, args) =>
        {
            calls.Add(name + " " + args[0].AsNumber());
            return null;
        };
        player.Publish("modal.title", LumenHostValue.FromString("Replay"));
        player.Publish("modal.message", LumenHostValue.FromString("Choose an action"));
        for (var i = 0; i < 3; i++)
            player.PublishItem("modal.label", i, LumenHostValue.FromString($"Choice {i}"));
        void show(int revision, int count)
        {
            player.Publish("modal.revision", LumenHostValue.FromNumber(revision));
            player.Publish("modal.count", LumenHostValue.FromNumber(count));
            player.Publish("modal.selected", LumenHostValue.FromNumber(count - 1));
            player.Advance();
        }
        void tap(int y)
        {
            player.SendPointer(new(LumenPointerKind.Down, 640, y));
            player.SendPointer(new(LumenPointerKind.Up, 640, y));
        }
        show(1, 3);
        tap(338);
        tap(408);
        tap(478);
        show(2, 1);
        tap(478);
        tap(408);
        show(3, 2);
        tap(373);
        tap(443);
        Assert.Equal(["modal.drawn 1", "modal.press 0", "modal.press 1", "modal.press 2",
            "modal.drawn 2", "modal.press 0", "modal.drawn 3", "modal.press 0", "modal.press 1"], calls);
    }

    [Theory]
    [InlineData("movies", 1137, 221, 46)]
    [InlineData("skins/green", 1201, 241, 60)]
    public void LeaderboardLinksTakeOnlyTheirOwnTaps(string skin, int x, int y, int step)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, skin, "indicator", "scores");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        var calls = new List<string>();
        player.RequestHandler = (name, args) =>
        {
            if (name != "board.drawn") calls.Add(name + " " + args[0].AsString());
            return null;
        };
        player.Publish("board.revision", LumenHostValue.FromNumber(1));
        player.Publish("board.count", LumenHostValue.FromNumber(3));
        player.Publish("board.selected", LumenHostValue.FromNumber(0));
        player.Publish("board.linkSelected", LumenHostValue.FromBoolean(true));
        player.Publish("board.list", LumenHostValue.FromString("mine"));
        player.Publish("ui.scale", LumenHostValue.FromNumber(1));
        for (var i = 0; i < 3; i++)
        {
            player.PublishItem("board.name", i, LumenHostValue.FromString("12/12/2026"));
            player.PublishItem("board.crown", i, LumenHostValue.FromString(i == 2 ? "local" : "clear"));
            player.PublishItem("board.crownText", i, LumenHostValue.FromString(i == 2 ? "Local replay" : "Clear"));
            player.PublishItem("board.score", i, LumenHostValue.FromNumber(1002340));
            player.PublishItem("board.judges", i, LumenHostValue.FromString("1 / 0 / 0"));
            if (i < 2) player.PublishItem("board.replayId", i, LumenHostValue.FromString($"play{i}"));
        }
        player.Advance();
        void tap(int left, int top)
        {
            player.SendPointer(new(LumenPointerKind.Down, left, top));
            player.SendPointer(new(LumenPointerKind.Up, left, top));
        }
        tap(x, y);
        tap(x, y + step);
        tap(x, y + 2 * step); // local play
        tap(x - 100, y);
        Assert.Equal(["board.openReplay play0", "board.openReplay play1", "board.press play", "board.press play"], calls);
    }

    // The repository's movies/, found up from the test's own folder (a CI build maps source paths to /_/).
    private static string Movies()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Waddamburo.slnx")))
                return Path.Combine(folder.FullName, "movies");
        throw new DirectoryNotFoundException("The repository root (Waddamburo.slnx) was not found.");
    }

    private static string[] Describe(SceneDefinition scene) =>
        [scene.Id.ToString()!, .. scene.Layers.Select(static layer => $"{layer.ArchiveId} {layer.MovieId} {layer.HostId} {layer.Transform.X},{layer.Transform.Y}")];

    // The skin's scenes.json was written from the built-in screens: until a skin changes it, the screens are the same.
    [Fact]
    public void TheShippedScenesAreTheBuiltInScreens()
    {
        var scenes = SkinScenes.Find([Movies()]);
        Assert.NotNull(scenes);
        var builtIn = new WaddamburoScreens();
        var skinned = new WaddamburoScreens { Skin = scenes };
        foreach (var screens in new Func<WaddamburoScreens, SceneDefinition>[]
        {
            static screens => screens.SongSelect([0]), static screens => screens.SongSelect([1, 0]), static screens => screens.DaniSelect(1),
            static screens => screens.Results, static screens => screens.DaniResults, static screens => screens.Rainbow,
            static screens => screens.Shutter, static screens => screens.Fade, static screens => screens.DanCover,
            static screens => screens.DanExitCover, static screens => screens.DanShutter,
        })
            Assert.Equal(Describe(screens(builtIn)), Describe(screens(skinned)));
        Assert.Equal(builtIn.Initial([]).SelectMany(Describe), skinned.Initial([]).SelectMany(Describe));
    }
    // As the game reads a skin's movie: its shared parts ("parts:name") copied in, their scripts read from the parts folder.
    private static Waddamburo.Formats.Package.MoviePackage.Assembled assemble(string folder)
    {
        var parts = Waddamburo.Formats.Package.MovieParts.FolderOf(folder);
        var json = Waddamburo.Formats.Package.MovieParts.Resolve(File.ReadAllText(Path.Combine(folder, "movie.json")),
            () => parts is null ? null : File.ReadAllText(Path.Combine(parts, "movie.json")));
        return Waddamburo.Formats.Package.MoviePackage.Assemble(json, file => file.StartsWith(Waddamburo.Formats.Package.MovieParts.Prefix, StringComparison.Ordinal)
            ? File.ReadAllText(Path.Combine(parts!, file[Waddamburo.Formats.Package.MovieParts.Prefix.Length..]))
            : File.ReadAllText(Path.Combine(folder, file)));
    }
}

public sealed class SkinPlaceTests
{
    // An ensolayout.bin as Green's: every point at (0, 184).
    private static byte[] greenLike()
    {
        const string signature = "serialization::archive";
        var data = new byte[0x35 + 28 * 12];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data, (uint)signature.Length);
        System.Text.Encoding.ASCII.GetBytes(signature).CopyTo(data, 4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0x31), 28);
        for (var index = 0; index < 28; index++)
        {
            var record = data.AsSpan(0x35 + index * 12, 12);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(record, index);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(record[4..], 0);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(record[8..], 184);
        }
        return data;
    }

    // A place moves that movie alone: the lane moves, its gauge stays at the layout's place; the second lane keeps its own.
    [Fact]
    public void ThePlacesMoveEachGameplayMovieOnItsOwn()
    {
        var screens = new WaddamburoScreens
        {
            Skin = SkinScenes.Parse("""{ "format": 1, "scenes": { "gameplay": { "layers": [], "places": { "lane": { "x": 300, "y": 280, "rotation": 5 } } } } }"""),
        };
        var layout = WaddamburoScreens.Layout; // the standard one, the lane at the left edge as Green's data has it
        var scene = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), layout);
        var lane = scene.Layers.Single(static layer => layer.MovieId == "lane/lane.lm");
        Assert.Equal((300f, 280f), (lane.Transform.X, lane.Transform.Y));
        Assert.NotEqual(0, lane.Transform.M12);
        var gauge = scene.Layers.First(static layer => layer.MovieId.StartsWith("gage_don_1p_", StringComparison.Ordinal));
        Assert.Equal((layout[14].X, layout[14].Y), (gauge.Transform.X, gauge.Transform.Y));
        // The game data's own ensolayout.bin (Green's puts the lane's point at 0, 184) moves nothing of ours: our movies
        // are made for Waddamburo's layout.
        var green = Waddamburo.Formats.Layout.EnsoLayout.Parse(greenLike());
        var onGreen = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), green);
        var greenGauge = onGreen.Layers.First(static layer => layer.MovieId.StartsWith("gage_don_1p_", StringComparison.Ordinal));
        Assert.Equal((layout[14].X, layout[14].Y), (greenGauge.Transform.X, greenGauge.Transform.Y));
        var two = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), layout, twoPlayers: true);
        Assert.Single(two.Layers, static layer => layer.MovieId == "lane/lane.lm" && layer.Transform.X == 300);
    }
}
