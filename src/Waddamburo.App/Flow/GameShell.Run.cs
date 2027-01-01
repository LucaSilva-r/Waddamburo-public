using System.Diagnostics;
using Waddamburo.App.Cli;
using Waddamburo.App.Presentation;
using Waddamburo.App.Tools;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.App.Home;

namespace Waddamburo.App.Flow;

// The game's run: Run (the error screen around it) and run (the window's loop: ticks, frames, the end).
internal sealed partial class GameShell
{
    public static int Run(GameOptions options)
    {
        // Mobile starts a new shell in the same process after an explicit restart.
        RestartRequested = false;
        RestartArguments = [];
        Presentation.SceneTextures.Reset();
        GameShell? shell = null;
        try
        {
            shell = new GameShell(options);
            shell.run(); // its frame count is for the profiler, not the exit code
            return 0;
        }
        // The window closed while the game loaded, or after its error screen (BootChecks.Fail).
        catch (BootClosedException closed)
        {
            return closed.Data.Contains(BootChecks.FailedKey) ? 1 : 0;
        }
        // A crash while the game runs: everything stops and the error screen takes the window, as a cabinet's would
        // (scripted runs, screenshots or a tick or frame limit, fail as before rather than wait on it).
        catch (Exception exception) when (shell is { Interactive: true } running)
        {
            running.crashed(exception);
            return 1;
        }
        finally
        {
            shell?.Dispose();
        }
    }

    // A person is at the window (no screenshot, tick or frame limit): a crash can wait on its error screen.
    private bool Interactive => !Headless && Options.TickLimit is null && Options.FrameLimit is null;

    private void crashed(Exception exception)
    {
        Audio?.Mixer.StopAll();
        var log = ReleaseConsole.WriteCrashFile(exception);
        Console.Error.WriteLine($"Crash: {exception}");
        var font = Options.ServiceFontPath ?? Options.FontPath;
        if (exception is SkinLockedException locked)
        {
            // A skin's script locked the game: say where, and offer the bundled skin (a skin folder of the player's only).
            var own = Arcade.WaddamburoFrontend && SkinDevReload.Folder is null && Arcade.SkinFolder.Length > 0;
            CrashScreen.Show(Application, font, "30-1", Strings.T("service.crash.skin"), exception, log,
                body:
                [
                    (Strings.T("service.crash.skin_locked", locked.Skin, locked.Hang.Movie), OverlayMenu.White),
                    (Strings.T("service.crash.skin_calls", locked.Hang.Calls), OverlayMenu.Yellow),
                    (Strings.T("service.crash.skin_fix"), OverlayMenu.White),
                ],
                rows: own ? [new OverlayRow(Strings.T("service.crash.safe_mode"), Enter: () =>
                {
                    SaveArcade(Arcade with { SkinFolder = "" });
                    RestartRequested = true;
                })] : null);
            return;
        }
        CrashScreen.Show(Application, font, "99-1", BootChecks.Shown("GAME"), exception, log);
    }

    // The skin in use, by its skin.json name (its folder's when it has none).
    private string skinName()
    {
        var folder = SkinDevReload.Folder ?? MovieContent?.PackageRoot;
        return folder is null ? "Drumhead" : Waddamburo.Game.Scenes.SkinInfo.Read(folder)?.Name ?? Path.GetFileName(folder.TrimEnd('/', '\\'));
    }

    private readonly int _crashAt = int.TryParse(DiagnosticSwitches.CrashAt, out var crashAt) ? crashAt : -1;

    // The startup's check screen, until the attract (or the scene asked for) shows.
    private BootChecks? _boot;

    private int run()
    {
        var initialScene = Options.StartScene switch
        {
            StartScene.Boot => FlowScenes.Boot,
            StartScene.Attract => Frontend.ScriptedScreens ? FlowScenes.Boot : FlowScenes.Logo,
            StartScene.Entry => Setup is { SeatFirst: true } ? NewEntry() : FlowScenes.Entry,
            StartScene.SongSelect or StartScene.SongSelect2P or StartScene.AiSongSelect => FlowScenes.SongSelect,
            StartScene.DaniSelect => FlowScenes.DaniSelect,
            StartScene.ResultFail or StartScene.ResultAlmost or StartScene.ResultClear or StartScene.WaiwaiResult
                or StartScene.DaniResultFail or StartScene.DaniResultClear => FlowScenes.Result,
            StartScene.Retry => FlowScenes.Retry,
            StartScene.GameOver or StartScene.DaniGameOver or StartScene.RewardGameOver => FlowScenes.GameOver,
            StartScene.AiRemind => FlowScenes.AiRemind,
            StartScene.AiRankUp => FlowScenes.AiRankUp,
            StartScene.AiReward => FlowScenes.AiReward,
            StartScene.RewardShop or StartScene.RewardShop2P => FlowScenes.RewardShop,
            StartScene.Tutorial => FlowScenes.Tutorial,
            StartScene.WaiwaiTutorial => FlowScenes.WaiwaiTutorial,
            StartScene.AiTutorial => FlowScenes.AiTutorial,
            StartScene.AiStory => FlowScenes.AiStory,
            StartScene.Online => FlowScenes.Online,
            _ => throw new ArgumentOutOfRangeException(nameof(Options.StartScene)),
        };
        if (DiagnosticSwitches.ResultPlayers == "right")
            Players.Join(1);
        if (Options.StartScene == StartScene.DaniSelect)
            Dan.Series = Frontend.ScriptedScreens ? Dan.NijiiroSeries() : Arcade.DanSeries;
        if (Options.StartScene == StartScene.DaniGameOver)
            Catalog.Replace(Screens.DaniGameOver!);
        if (Options.StartScene == StartScene.RewardGameOver)
        {
            // A first credit ever: 900 medals before it, every bonus.
            // Traced session-rewards-6's two kigurumi (43, 44), plus a head and a song.
            Rewards.Show(new(0, 900, Waddamburo.Game.Scores.DonMedals.ForCredit(null, DateOnly.FromDateTime(DateTime.Now)),
                [new(3, 43, null), new(3, 44, null), new(5, 119, null), new(1, 819, "csmclr")]));
            Catalog.Replace(Screens.RewardGameOver!);
        }
        if (Options.StartScene is StartScene.RewardShop or StartScene.RewardShop2P)
        {
            // Green's Winter shop (traced session-rewards-1); purchases succeed locally. 1P: 4950 medals, the first body owned;
            // 2P (reward-shop-2p): 600 medals, the first head owned.
            Waddamburo.Features.Shop.ShopOffer shop(int medals, int ownedNo)
            {
                List<Waddamburo.Game.Scores.ShopGoods> goods =
                [
                    new(1, 5, 117, 500, false), new(2, 4, 117, 500, false), new(3, 5, 135, 500, false), new(4, 4, 146, 500, false),
                    new(5, 1, 865, 1300, false, "589him"), new(6, 1, 864, 1300, false, "tecdrv"),
                    new(7, 1, 858, 1500, false, "kooryu"), new(8, 1, 866, 1500, false, "kooryu"),
                ];
                goods[ownedNo - 1] = goods[ownedNo - 1] with { Owned = true };
                return new(Task.FromResult(new Waddamburo.Game.Scores.ShopState(4, "Winter reward shop", medals, goods)),
                    no => Task.FromResult(new Waddamburo.Game.Scores.ShopPurchase("ok", medals -= goods[no - 1].Price)));
            }
            Shop.Offer(0, shop(4950, 2));
            if (Options.StartScene == StartScene.RewardShop2P)
            {
                Shop.Offer(1, shop(600, 1));
                Credit.TwoPlayers = true;
            }
        }
        if (Options.StartScene is StartScene.Tutorial or StartScene.WaiwaiTutorial or StartScene.AiTutorial or StartScene.AiStory)
            Players.Join(0);
        if (Options.StartScene == StartScene.WaiwaiTutorial) Credit.Waiwai = true;
        // Direct song select skips entry, so join the requested drums here.
        if (Options.StartScene == StartScene.SongSelect2P)
        {
            Players.Join(0);
            Players.Join(1);
            // Exercise the standard two-player course boards directly, bypassing Waiwai entry.
            Credit.Waiwai = false;
            Catalog.Replace(Screens.SongSelect(Players.SongSelectSides, false, false));
        }
        else if (Options.StartScene is StartScene.SongSelect or StartScene.AiSongSelect or StartScene.Online && Players.JoinedSides.Count == 0)
            Players.Join(0);
        if (Options.StartScene is StartScene.AiSongSelect or StartScene.AiTutorial or StartScene.AiStory)
            Players.ChooseMode(aiBattle: true);
        // Diagnostic: start Song Select on one song (headless runs reach its course select with one decide).
        if (DiagnosticSwitches.FocusSong?.Split(':', 2) is [var source, var id] && Enum.TryParse<Waddamburo.Catalog.SongSourceKind>(source, out var kind))
            Select.FocusSong(new Waddamburo.Catalog.SongKey(kind, id));
        _boot?.Begin("SYSTEM SETUP");
        try
        {
            WhileLoading(() => Coordinator.StartAsync(initialScene).AsTask().GetAwaiter().GetResult());
        }
        catch (Exception exception) when (_boot is not null)
        {
            throw _boot.Fail(exception);
        }
        try
        {
            Scenes.Activate();
            Console.WriteLine($"Showing {Active.Id} at launch.");
            var which = Module?.Indicators(this) ?? Frontends.FrontendIndicators.Waddamburo;
            _indicators = new(WhileLoading(() => (LumenGameSceneInstance)_loader.LoadAsync(new SceneDefinition(SceneDefinition.CurrentVersion,
                new SceneId("system-indicators"), which.Movies), CancellationToken.None).AsTask().GetAwaiter().GetResult()), which);
            _home.LoadResume(_loader, which.ResumeTimer);
            loadNoticeMovie();
            loadCardMovie();
            loadSettingsMovie();
            Modal.Settings = SettingsMovie;
            loadScoreMovie();
            if (Arcade.Home && overlayMovie("modal") is { } modal)
            {
                var textures = SceneTextures.Upload(Application, modal);
                Modal.Override = new ModalMovie(modal, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Modal", ResolveSurfaceFunc));
            }
            loadSearchMovie();
            foreach (var (text, index) in (DiagnosticSwitches.Notice ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(static (text, index) => (text, index)))
                Sync.Notices.AddLocal(text, (NoticeSeverity)(index % 3));
            if (DiagnosticSwitches.NoticeOpen)
                _notices?.Toggle();
            _indicatorTextures = SceneTextures.Upload(Application, _indicators.Scene);
            // (a scripted run starts at once: nobody sees its first screens stutter)
            if (_boot is { } boot && Interactive && !Scenes.OnLane)
            {
                boot.Begin("SCREENS");
                _presenter.WarmAtBoot(flowOf(Active.Id).LoadAhead, percent =>
                {
                    boot.Progress(percent);
                    boot.Draw();
                });
            }
            // Everything is up: the check screen goes, the first scene takes the window (black until its scripts, and the
            // menus', have run: they hide what the movies start with).
            _presenter.Hold(Tick, black: true, blackLoadingFrame);
            _boot?.Done();
            _boot?.Dispose();
            _boot = null;
            // (not while the game loads: both would read the same disk)
            if (Boot.HasGreenData && Interactive)
                checkGreenData(Path.GetFullPath(Path.Combine(Options.AssetRoot, "..", "..", "..")));

            ApplyRecording();
            if (s_shots is not null)
                Application.OneTickPerFrame = true;
            var result = Application.Run(
                interpolation => countFrame(interpolation),
                tick,
                Options.FrameLimit,
                Options.TickLimit,
                Options.ScreenshotPath is null ? null : capture => ScreenshotWriter.Write(Options.ScreenshotPath, capture),
                updateFrame: keyboard =>
                {
                    // Presses delivered between frames never reach tick's snapshot: traced here, for the tick to come.
                    if (_traceInput)
                        foreach (var press in keyboard.Presses)
                            Console.WriteLine($"[input] {press.Key}@{Tick + 1}");
                    keyboard = Editor.Frame(keyboard);
                    _input.Frame(keyboard);
                    // ponytail: WADDAMBURO_SHOTS=first:every:last:folder saves a screenshot every few ticks (frame
                    // sequences to compare two movies' animations headless).
                    if (s_shots is { } shots && Tick - ShotsFrom is { } at && at >= Math.Max(shots.First, _nextShot) && at <= shots.Last)
                    {
                        _nextShot = at + shots.Every;
                        Application.CaptureNextFrame = capture => ScreenshotWriter.Write(Path.Combine(shots.Folder, $"t{at:00000}.png"), capture);
                    }
                    if (_gameplay.Reviewing && !keyboard.Presses.IsEmpty && !GameActions.Pressed(keyboard, GameAction.Screenshot))
                        _reviewBar.Poke();
                    if (GameActions.Pressed(keyboard, GameAction.Screenshot))
                        Application.CaptureNextFrame = saveScreenshot;
                    if (!keyboard.Presses.IsEmpty)
                    {
                        _presence.Pressed();
                        _pressedAt = Environment.TickCount64;
                    }
                    // The notice sidebar (live presses only reach this callback; not over a lane, nor while the
                    // search field takes the letters). The attract's demo play is not a song being played.
                    if (_notices is not null && (!Scenes.OnLane || _gameplay.Demo) && !_search.IsOpen && !Room.Typing
                        && Active.Id != FlowScenes.DonRoom && GameActions.Pressed(keyboard, GameAction.Notices))
                        _notices.Toggle();
                    // Arcade: a card shortcut's button inserts its card (card_1p / card_2p) as if read.
                    if (Sync.Pairing is { } cards)
                        foreach (var (button, code) in (ReadOnlySpan<(SdlKeyboardKey, string?)>)[(SdlKeyboardKey.CardP1, Arcade.Card1P), (SdlKeyboardKey.CardP2, Arcade.Card2P)])
                            if (code is not null && keyboard.Presses.Any(press => press.Key == button) && !cards.Insert(code))
                                Console.WriteLine("Card shortcut: no card is taken now (or one is waiting already).");
                    if (Arcade.Home || _service?.IsOpen != true)
                        flowOf(Active.Id).UpdateFrame(keyboard);
                },
                profileFrame: () => Active.Id is var scene && (scene == FlowScenes.Gameplay || scene == FlowScenes.Benchmark) && !Overlay.IsShown,
                togglePerformanceOverlay: _performance.Toggle,
                pointerMoved: (x, y) => { _performance.SetPointer(x, y); _pointer = (x, y); },
                inspectScrolled: notches => _pickDepth += notches < 0 ? 1 : -1,
                performanceVisible: () => _performance.Visible,
                pointerClicked: inspectAt,
                toggleInspect: () => Console.WriteLine($"Inspect {((LumenPlayer.Inspect = !LumenPlayer.Inspect) ? "on: left-click lists what is drawn there" : "off")}."),
                performanceSample: _performance.Record);

            Console.WriteLine($"Active scene: {Active.Id}");
            _gameplay.ReportFinal(Active.Id);
            ReportDiagnostics();
            if (DiagnosticSwitches.Profile)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                using var process = Process.GetCurrentProcess();
                Console.Error.WriteLine($"Profile exit {Active.Id}: managed {GC.GetTotalMemory(false) / 1048576d:F1} MiB, "
                    + $"RSS {process.WorkingSet64 / 1048576d:F1} MiB.");
            }
            if (result.DroppedTicks > 0)
                Console.Error.WriteLine($"Warning PLT_DROPPED_TICKS: dropped {result.DroppedTicks} simulation ticks.");
            return result.RenderedFrames;
        }
        finally
        {
            Application.Recorder?.Dispose();
            Application.Recorder = null;
            foreach (var flow in _scenes.Values.Distinct().OfType<IDisposable>())
                flow.Dispose();
            Overlay.Dispose();
            _presenter.Dispose();
            SceneTextures.Release(Application, _indicatorTextures);
            _home.Dispose();
            _service?.Dispose();
            _search?.Dispose();
            Book.Save();
            Book.Flush();
            _indicators?.Scene.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Coordinator.StopAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
