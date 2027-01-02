using Waddamburo.Game.Scenes;
using System.Diagnostics;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow;

// One 60 Hz tick (tickOnce). Who gets it, in this order; each step may end the tick:
//  1. the service menu (cabinet test switch) takes everything while open;
//  2. F1 / an entry that gave up: back to the attract loop;
//  3. song reload and the input overlays (search, scores, online room, upload prompt): the scene still advances,
//     without input;
//  4. the home menu (pause, settings); online or over the attract, the scene goes on under it;
//  5. the home player setup (it drives the entry's drums; the scene doesn't advance);
//  6. the quick restart hold;
//  7. the scene advances with the keys; results held by the home controls stop here;
//  8. the scene's own tick, or (a transition pending) the switch: after the last voice, under a fade for the entry
//     and Song Select.
// ponytail: an ordered IInputLayer list was planned (docs/development/app-refactor.md) and dropped: the steps differ in
// whether the scene advances and with which keys, so a uniform loop would need a flag per step.
internal sealed partial class GameShell
{
    // One 60 Hz tick: the input first (back to the attract loop, coins, the home controls, the player
    // setup, the quick restart), then the active scene, the overlays, and a pending scene switch.
    // Diagnostic: WADDAMBURO_TICK_STATS=1 prints the game logic's average time and allocation per tick every 600 ticks,
    // with the scene (the Lumen runtime's before/after measure).
    private static readonly bool s_tickStats = DiagnosticSwitches.TickStats;
    private long _tickStatsTicks, _tickStatsBytes;

    private void tick(SdlKeyboardSnapshot keyboard)
    {
        Waddamburo.Lumen.Runtime.LumenScriptProfiler.EndTick();
        // The script costs go to the log every 10 s (headless runs, a Switch log): without the overlay its own window,
        // with it the half-second the overlay shows last.
        if (Waddamburo.Lumen.Runtime.LumenScriptProfiler.Enabled && Tick % 600 == 0 && Tick > 0)
            Console.WriteLine("Script costs (ms a tick, own time for functions): " + string.Join(", ",
                (_performance.Visible ? _performance.Scripts : Waddamburo.Lumen.Runtime.LumenScriptProfiler.Take(10)).Select(static each =>
                    $"{each.Name} {(each.Movie ? each.AverageMs : each.SelfMs):F3} (peak {each.WorstMs:F2}, {each.Calls:F1} calls)")));
        takePointer();
        if (DiagnosticSwitches.ScoresOpen && Tick % 30 == 0 && OpenScores())
            DiagnosticSwitches.ScoresOpen = false;
        if (DiagnosticSwitches.SearchOpen && Tick % 30 == 0 && Tick > 0 && OpenSearch())
            DiagnosticSwitches.SearchOpen = false;
        if (DiagnosticSwitches.MenuOpen && Tick == 120)
            OpenMenu();
        advanceSkinOverlays();
        if (!s_tickStats)
        {
            tickOnce(keyboard);
            publishFrameState();
            return;
        }
        var start = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        tickOnce(keyboard);
        publishFrameState();
        var spent = Stopwatch.GetTimestamp() - start;
        if (Stopwatch.GetElapsedTime(0, spent).TotalMilliseconds > 8) // a tick that drops frames: where it was
            Console.WriteLine(FormattableString.Invariant(
                $"Slow tick {Tick} ({Active.Id}): {Stopwatch.GetElapsedTime(0, spent).TotalMilliseconds:F1} ms, {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1024.0 / 1024:F1} MiB."));
        _tickStatsTicks += spent;
        _tickStatsBytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (Tick % 600 == 0)
        {
            Console.WriteLine(FormattableString.Invariant(
                $"Tick stats at {Tick} ({Active.Id}): {Stopwatch.GetElapsedTime(0, _tickStatsTicks).TotalMilliseconds / 600:F3} ms, {_tickStatsBytes / 600 / 1024.0:F1} KiB per tick."));
            _tickStatsTicks = _tickStatsBytes = 0;
        }
    }

    private void tickOnce(SdlKeyboardSnapshot keyboard)
    {
        Tick++;
        _rumble.Update();
        Sounds?.Bank.Pump();
        AudioOutput.CheckFailure(Audio);
        // Diagnostic: WADDAMBURO_CRASH_AT=<tick> crashes the game there, to see its error screen.
        if (_crashAt == Tick)
            throw new InvalidOperationException($"WADDAMBURO_CRASH_AT asked the game to crash at tick {Tick}.");
        // A skin's script ran out of its budget last tick: the game stops on the error screen that names it.
        if (Waddamburo.Lumen.Runtime.LumenScriptWatchdog.Take() is { } hang)
            throw new SkinLockedException(skinName(), hang);
        var keys = Options.InputTimeline.Apply(Tick, keyboard);
        if (Active.Id == FlowScenes.DonRoom && _notices is not null && keys.Presses.Any(static press => press.Key == SdlKeyboardKey.F8))
        {
            DonRoom.NoticesPressed();
            _notices.Toggle();
        }
        _benchmark?.Tick();
        _skinDev?.Tick();
        _editorLink?.Tick();
        _flowSmoke?.Tick();
        Book.PowerOnTicks++;
        if (_gameplay.Playing)
            Book.PlayTicks++;
        if (Tick % 3600 == 0)
            Book.Save();
        if (Modal.Timed)
        {
            _input.Take(keys);
            _input.TakeCoins(keys);
            var input = _input.Pulses(keys);
            Modal.Tick(input, _input.EscapePressed(input, GameActions.Key(GameAction.Menu)));
            return;
        }
        if (_cabinet.TickServiceMenu(keys))
            return;
        var presses = _input.Take(keys);
        _presence.Report();
        Scenes.FinishContinue();
        Lobby.Tick(Room.IsOpen || Active.Id == FlowScenes.Online);
        Match.Tick();
        // F1 (back to the attract loop) is a home shortcut; a cabinet only gets there through its movies.
        if (backToAttract(Arcade.Home && presses.Attract))
            return;
        _cabinet.TakeCoins(_input.TakeCoins(keys));
        // Diagnostic: WADDAMBURO_INPUT_TRACE=1 prints presses in --press format (KEY@tick).
        if (_traceInput)
            foreach (var press in keys.Presses)
                Console.WriteLine($"[input] {press.Key}@{Tick}");
        var scene = flowOf(Active.Id);
        // Attract demos accept the same click-to-start as movies. Reviews use the wheel for seeking.
        Application.MenuInput = !Scenes.OnLane || _gameplay.Demo || _home.MenuOpen || _gameplay.Reviewing && !_gameplay.Attempting;
        var held = keys;
        var pulses = _input.Pulses(keys);
        keys = scene.MapKeys(pulses);
        var overlayOpen = _home.MenuOpen || _inputOverlays.Any(static overlay => overlay.IsOpen);
        var typingOrCapturing = _search.IsOpen || Room.Typing || DeviceTransfer.Typing || _home.CapturingBinding;
        // Home: on legacy Green screens, Backspace is Escape too, except while editing text or capturing a
        // binding. On provider song select and the free movie skins it is Back only (closes an overlay, or steps back on the screen) and never
        // opens the pause menu — Escape / Start does.
        var greenList = greenListActive();
        var movieBack = backInMenus || greenList || providerEntry() || scene is DonRoomFlow;
        var backAsEscape = Arcade.Home && !typingOrCapturing && (!movieBack || overlayOpen);
        var escape = _input.EscapePressed(keys, menuKey: backAsEscape ? GameActions.Key(GameAction.Menu) : null);
        // The drum's back button: a quick rim trill (left-right-left-right-left, either side first), off the lane or over a menu.
        var drumBack = drumBackGesture(pulses) && !typingOrCapturing && (!Scenes.OnLane || overlayOpen);
        escape |= drumBack && overlayOpen;
        // The trill's last rim is not a move: its moves (left, right, left, right) cancel out, and back finds the cursor
        // where the trill started (in the folder it closes).
        if (drumBack)
        {
            static bool rim(SdlKeyboardKey key) => key == SdlInputBindings.Pads[0] || key == SdlInputBindings.Pads[3]
                || key == SdlInputBindings.Pads[4] || key == SdlInputBindings.Pads[7];
            keys = new SdlKeyboardSnapshot(keys.PressedKeys.Where(static key => !rim(key)), keys.Presses.Where(static press => !rim(press.Key)), keys.Timestamp);
        }
        // The back button (Backspace, a controller's B) steps back in our Entry, Song Select and Dan Select screens, the
        // lobby and TaikOnline's screen; the drum's back trill is the same button on all of them, every skin.
        if (!typingOrCapturing && !overlayOpen && !keys.IsDown(SdlKeyboardKey.Escape)
            && (movieBack && GameActions.Down(keys, GameAction.Menu) || drumBack))
        {
            // A pick waiting for the other player's course: back takes it back (our movie), else the pause menu (Leave room).
            if (scene is SongSelect.SongSelectFlow select)
            {
                if (!select.Back() && Match.Picked)
                    OpenMenu();
            }
            else if (scene is DonRoomFlow room)
                room.StepBack();
            else
                scene.Back();
        }
        // The Don-chan room is a page of the lobby: Escape (B, Backspace) goes back to it, not to the pause menu. The
        // Green lobby likewise steps back (a page, out of the room, then to the entry): it has no back control of its own.
        if (escape && !overlayOpen && (scene is DonRoomFlow || scene is OnlineFlow && taikOnlinePage()))
        {
            if (scene is DonRoomFlow room)
                room.Leave();
            else
                scene.Back();
            escape = false;
        }
        // A second player's join from Song Select: back goes to the songs, not to the pause menu.
        if (escape && !overlayOpen && !providerEntry() && _playerSetup?.CancelRejoin() == true)
            escape = false;
        escape |= _menuAsked;
        _menuAsked = false;
        // Focus is followed whichever overlay takes the keys (the mute in background).
        _home.FollowFocus();
        // Song Select's search field takes the keyboard while open (its Escape closes it, not the menu).
        if (Reload.Tick() || !_home.MenuOpen && overlaysTake(keys, escape))
        {
            scene = flowOf(Active.Id);
            scene.HoldRim(0);
            if (scrollListActive())
                SongSelectFlow.PublishNavigation(0, false, toolbarEdge(true));
            publishAppState(scene);
            // An overlay that only types (the lobby's prompt, which the lobby movie draws) leaves the pointer to the
            // screen: its OK and Cancel are the movie's buttons.
            if (Application.PointerInput && !Application.OverlayOpen)
                foreach (var pointerEvent in Application.PointerEvents)
                    Active.Player.SendPointer(pointerEvent, noticeMovie() is { } toasts && toasts.SendPointer(pointerEvent));
            advance(scene, SdlKeyboardSnapshot.Empty);
            return;
        }
        if (_home.Tick(keys, held, escape))
        {
            // Online, the menu doesn't stop the song: its movies keep moving and it ends as it would. The attract
            // and its demo play go on too (muted).
            if (Match.InSong && Active.Id == FlowScenes.Gameplay || _home.AttractUnderMenu)
            {
                advance(scene, SdlKeyboardSnapshot.Empty);
                scene.Tick(new FlowInput(SdlKeyboardSnapshot.Empty, null, false, false));
            }
            return;
        }
        if (!Scenes.OnLane)
            keys = menuKeys(keys);
        // Home: the player setup runs inside the entry and takes the drums; the movie only animates.
        if (_playerSetup is not null && _playerSetup.Tick(ref keys))
            return;
        // Waddamburo's "who's playing?" takes the drums while it is up (each drum its own choice).
        // Over a lane the only pointer events are touches on the skin's own buttons (SdlApplication.TouchButtonAt).
        var pointerFree = (Application.PointerInput || Scenes.OnLane && Frontend.TakesPointer) && !Application.OverlayOpen;
        if (Setup?.Tick(keys) == true)
            keys = SdlKeyboardSnapshot.Empty; // the pointer still reaches the entry: its seats ask for seat.press
        if (_home.QuickRestart(held))
            return;
        if (!Scenes.OnLane)
            menuDrumHits(keys);
        if (Arcade.Home && !Scenes.OnLane)
        {
            // Movies normally receive one pulse per hit. Keep that path intact and expose sustained input separately.
            bool rim(int index) => held.IsDown(SdlInputBindings.Pads[index]);
            var right = rim(3) || rim(7) || held.IsDown(SdlKeyboardKey.Right) || held.IsDown(SdlKeyboardKey.Down);
            var left = rim(0) || rim(4) || held.IsDown(SdlKeyboardKey.Left) || held.IsDown(SdlKeyboardKey.Up);
            var direction = pointerFree ? (right ? 1 : 0) - (left ? 1 : 0) : 0;
            scene.HoldRim(direction);
            if (scrollListActive())
                SongSelectFlow.PublishNavigation(direction, pointerFree, toolbarEdge(pointerFree));
        }
        publishAppState(scene);
        // The pointer's events reach the movies before their tick, as Flash's do between frames.
        // The notices' toasts sit over the scene: one under the pointer takes it from the scene.
        if (pointerFree)
            foreach (var pointerEvent in Application.PointerEvents)
                Active.Player.SendPointer(pointerEvent, noticeMovie() is { } toasts && toasts.SendPointer(pointerEvent));
        advance(scene, keys);
        var switching = Coordinator.Flow.State == GameFlowState.TransitionPending;
        if (_home.HoldsResults(held, switching))
            return;
        if (!switching)
        {
            escape |= _leaveScene;
            _leaveScene = false;
            scene.Tick(new FlowInput(keys, presses.DrumSide, presses.Skip, escape));
            return;
        }
        // A movie asked for the next scene (entry -> song select); its last voice finishes first.
        if (Sounds?.Bank.IsVoicePlaying == true)
            return;
        if (Active.Id == FlowScenes.Entry && Coordinator.Flow.PendingTransition is { } request)
        {
            Players.ChooseMode(aiBattle: request.SceneNumber == 10);
            // A player's first AI battle opens with its story and tutorial (Green's release info 1), then Song Select.
            if (request.SceneNumber == 10 && Catalog.Contains(FlowScenes.AiStory) && AiBattle.IntroDue())
            {
                Coordinator.Flow.CancelPendingTransition();
                Credit.AiTutorialSeen = true; // Song Select's tutorial folder: just seen
                _home.FadeThen(() => Scenes.Show(FlowScenes.AiStory));
                return;
            }
        }
        // The entry and Song Select fade to black first, as the menu's Restart, Song Select and Title do;
        // not under an intermission (the rainbow into a song covers its own switch), nor where the skin's next screen
        // opens from this one's last picture itself (scenes.json opensFrom: the Drumhead wheel from the entry's drum).
        if (!Overlay.IsShown && PlayRequests.Pending is null && (Active.Id == FlowScenes.Entry || Active.Id == FlowScenes.SongSelect)
            && !opensItself())
        {
            _home.FadeThen(() =>
            {
                if (Coordinator.Flow.State == GameFlowState.TransitionPending)
                    Scenes.ApplyPending();
            });
            return;
        }
        Scenes.ApplyPending();
    }

    // The pending switch leads to a screen of our skin that opens from the active one by itself.
    private bool opensItself() => Coordinator.Flow.PendingTransition is { } request
        && Catalog.TryResolve(Active.Id, request, out var target) && SkinOpensItself(target!.Id);

    /// <summary>A screen of our skin that becomes <paramref name="scene"/> opens from the active one by itself
    /// (scenes.json opensFrom): the switch is a cut, not a fade.</summary>
    internal bool SkinOpensItself(SceneId scene) => SkinOpensItself(scene, Active.Id);

    internal bool SkinOpensItself(SceneId scene, SceneId from) => Arcade.WaddamburoFrontend
        && Frontends.WaddamburoScreens.Instance.Skin is { } skin && skin.OpensFrom(scene, from);

    // An open overlay takes the tick's input; with none open, each may open on its own key (Tab, R).
    private bool _menuAsked;

    /// <summary>The home menu opens on the next tick, as for Escape (a movie's select.menu).</summary>
    public void OpenMenu() => _menuAsked = true;

    // The drum's back gesture: a quick trill, BackHits alternating rim hits all within BackWindow ticks (0.3 s); a
    // centre hit breaks it. Quick enough that wandering over the rims doesn't close things. Once it fires, the drum
    // must rest BackRest ticks (0.5 s, no rim hit) before it can fire again: someone drumming on in Song Select steps
    // back once, not all the way out to the entry.
    private const int BackHits = 5, BackWindow = 18, BackRest = 30;
    private int _backHits, _backSide = -1;
    private long _backStart = -100, _backFired = -1, _backLastRim = -100;

    private static readonly int[] FacePads = [1, 2, 5, 6], RimPads = [0, 4, 3, 7], LeftRimPads = [0, 4], RightRimPads = [3, 7],
        RightRimFirst = [1, 0], LeftRimFirst = [0, 1];

    private bool drumBackGesture(SdlKeyboardSnapshot keys)
    {
        // keys: this tick's hits (InputLatches.Pulses), so a tap between ticks counts and a held rim doesn't repeat.
        // Every tick: fixed pad lists and a plain loop (a lambda here allocated each tick).
        bool down(int[] pads)
        {
            foreach (var index in pads)
                if (keys.IsDown(SdlInputBindings.Pads[index]))
                    return true;
            return false;
        }
        if (down(FacePads))
            _backHits = 0;
        var rim = down(RimPads);
        if (_backFired >= 0)
        {
            if (rim)
                _backLastRim = Tick;
            if (Tick - _backLastRim <= BackRest)
                return false;
            _backFired = -1;
        }
        var fired = false;
        // Both rims in one tick (a fast roll): the side not hit last first.
        foreach (var side in _backSide == 0 ? RightRimFirst : LeftRimFirst)
        {
            if (!down(side == 0 ? LeftRimPads : RightRimPads))
                continue;
            var goesOn = side != _backSide && _backHits > 0 && Tick - _backStart <= BackWindow;
            (_backHits, _backSide) = (goesOn ? _backHits + 1 : 1, side);
            if (!goesOn)
                _backStart = Tick;
            if (_backHits >= BackHits)
                (fired, _backHits, _backFired, _backLastRim) = (true, 0, Tick, Tick);
        }
        return fired;
    }

    // Every menu sounds here, as every screen's drum hits do in menuDrumHits: a step is a ka, the centre a don, unless the
    // overlay played its own. Not while typing: the letters are the drum's keys too.
    private bool overlaysTake(SdlKeyboardSnapshot keys, bool escape)
    {
        if (_inputOverlays.LastOrDefault(static overlay => overlay.IsOpen) is not { } open)
            return anyOverlayOpens(keys, escape);
        var (typing, played) = (_search.IsOpen || Room.Typing, Sounds?.MenuCount);
        open.Tick(keys, escape);
        if (!typing && played == Sounds?.MenuCount && Waddamburo.App.Home.MenuFocus.Sound(keys) is { } don)
            Sounds?.Menu(don);
        return true;
    }

    // Its own method: the lambda captures keys, which allocates its closure on entry.
    private bool anyOverlayOpens(SdlKeyboardSnapshot keys, bool escape) => _inputOverlays.Any(overlay => overlay.Tick(keys, escape));

    // F1 (testing convenience, not cabinet behaviour) or an entry that gave up: drop the credit and
    // return to the attract loop from any menu scene (not mid-song, whose music the gameplay flow owns).
    private bool backToAttract(bool f1)
    {
        var toAttract = f1 || _returnToAttract;
        _returnToAttract = false;
        if (!toAttract || Scenes.OnLane || Active.Id == FlowScenes.Boot)
            return false;
        // Fade out first; the switch below then runs under the black (Covering).
        if (!_home.Covering)
        {
            _home.FadeThen(() => GoToAttract());
            return false;
        }
        Sounds?.StopAll();
        SongSelectFlow.AbandonCover();
        Don?.SetDialogDon(false);
        Players.Reset();
        Credit.SongsPlayed = 0; // a new credit starts at the first song
        Scenes.Show(Home());
        return true;
    }

    // This tick's pointer events (SdlApplication.PointerEvents) and who takes them. Our frontend's screens take the
    // pointer (mouse and touch) off the lane, and the settings and pause menus on it: the touch drum is for songs only.
    // ponytail: Green's screens keep the old mouse (a click is a don) and the touch drum until they get touch layouts.
    // The boot and the attract stay as they were: any touch or click there goes on to the entry.
    private void takePointer()
    {
        var menu = _home.MenuOpen || CustomUploadPrompt.IsOpen;
        var (scores, inbox) = updatePointerModes();
        if (ScriptedTouches.TryGetValue(Tick, out var touches))
            foreach (var touch in touches)
                SdlApplication.PushFinger(touch.Kind, touch.X / 1280, touch.Y / 720);
        Application.TakePointerEvents(ScriptedClicks.TryGetValue(Tick, out var clicks) ? [.. clicks] : []);
        var overButton = Modal.IsOpen ? Modal.Skinned && Modal.Movie!.Scene.Player.PointerOverButton
            : menu || PromptMenu is not null ? SettingsMovie?.Scene.Player.PointerOverButton == true
            : scores ? _scores.Movie?.PointerOverButton == true
            : _search.Skinned ? _search.Movie?.PointerOverButton == true
            : Active.Player.PointerOverButton || noticeMovie()?.PointerOverButton == true;
        // PointerInput routes clicks. Only cabinet mode hides the cursor.
        Application.SetCursor(Arcade.Home, overButton);
    }

    // Backspace steps back on the screens (free_movies: ours stand in for the game's).
    private bool backInMenus => Frontend.TakesPointer || Arcade.FreeMovies;

    private bool providerEntry() => Active.Id == FlowScenes.Entry && _playerSetup is not null && Hosts.Entry?.Movie?.UsesProvider == true;

    // A game's song list on our own script, at home: it scrolls under a held key, a mouse or a finger.
    private bool scrollListActive() => Arcade.Home && Frontend.SharedMenus && Active.Id == FlowScenes.SongSelect
        && SongSelectFlow.HasSongProvider;

    // The online lobby and TaikOnline's screen of the games' frontends: the engine draws their back and notices buttons.
    private bool taikOnlinePage() => Frontend.SharedMenus && (Active.Id == FlowScenes.Online || Active.Id == FlowScenes.DonRoom);

    private bool greenListActive() => !Frontend.TakesPointer && scrollListActive();

    // Who takes the pointer now (PointerInput: the screen; OverlayPointer: the open overlay), and whether the skin's
    // leaderboard or notices panel is that overlay. Again when a frame is drawn: a menu opened since the tick shows no
    // touch buttons of Green's for a frame.
    private bool _skinOverlay;

    private (bool Scores, bool Inbox) updatePointerModes()
    {
        var menu = _home.MenuOpen || CustomUploadPrompt.IsOpen;
        // Our own menus (settings, service, search, rooms) take it wherever they open, over Green's screens too, which
        // otherwise keep the old mouse; the startup screens don't (any touch goes on to the entry).
        var builtIn = Modal.IsOpen || menu || _service is { IsOpen: true } || _search.IsOpen || Room.IsOpen || _scores.IsOpen || _notices is { Open: true }
            || _playerSetup is { SignInOpen: true };
        // Green's own movies (the online lobby) have buttons: clicks go to them, not to the old mouse's don.
        var greenList = greenListActive();
        var pointer = greenList || providerEntry();
        Application.BackInMenus = backInMenus || pointer;
        Application.RightClickBack = pointer && !builtIn;
        // A held direction already plays one Ka per passing board. SDL repeats would add unrelated hits.
        Application.ContinuousNavigation = scrollListActive() && !builtIn && SongSelectFlow.BrowsingSongList;
        Application.PointerInput = builtIn || pointer || taikOnlinePage()
            // A cabinet's touch screen is its drum (CabinetTouch).
            || Arcade.Home && flowOf(Active.Id).TakesPointer && !Scenes.OnLane && Active.Id != FlowScenes.Boot
            && Active.Id != FlowScenes.Logo && Active.Id != FlowScenes.Title && Active.Id != FlowScenes.Caution && Active.Id != FlowScenes.Movie;
        // A skinned overlay up takes it: the menus' movie, or the leaderboard's.
        var scores = !menu && _scores.Skinned;
        var inbox = !menu && !scores && _notices is { Open: true } && noticeMovie() is not null;
        // The search and the rooms are menus that read the pointer themselves (OverlayMenu), the built-in leaderboard and
        // notices too: no click is a don.
        Application.OverlayPointer = Modal.IsOpen || menu || _scores.IsOpen || _notices is { Open: true } || _search.IsOpen || Room.IsOpen || _service is { IsOpen: true }
            || _playerSetup is { SignInOpen: true };
        // The skin draws the open overlay, its close button too (built-in ones, the rooms, have none of their own).
        _skinOverlay = Modal.Skinned || menu && _home.SkinnedMenu is not null || PromptMenu is not null || scores || inbox || _search.Skinned;
        return (scores, inbox);
    }

    // The notices' movie while it draws (not failed, not hidden on a lane).
    private Presentation.NoticeMovie? noticeMovie() => _notices?.Movie is { Failed: false, Hidden: false } movie ? movie : null;

    // The skin's overlay movies (notices, settings) every tick, whoever takes the input: a menu holds the scene, not them.
    private void advanceSkinOverlays()
    {
        _assetBridge?.Tick(Application, DonRenderer, Options.DonRoot);
        _notices?.Movie?.Advance();
        _cardMovie?.Advance();
        if (Modal.IsOpen) return;
        if (Application.OverlayPointer && !_home.MenuOpen && !CustomUploadPrompt.IsOpen && _scores.Skinned)
            _scores.Movie?.SendPointer(Application.PointerEvents);
        else if (Application.OverlayPointer && _notices is { Open: true } && noticeMovie() is { } inbox)
            foreach (var pointerEvent in Application.PointerEvents)
                inbox.SendPointer(pointerEvent);
        else if (Application.OverlayPointer && !_home.MenuOpen && !CustomUploadPrompt.IsOpen)
        {
            // The built-in looks (no skin movie, or a failed one).
            _scores.Pointer(Application.PointerEvents);
            _notices?.Pointer(Application.PointerEvents);
        }
        _scores.Feed();
        if (Application.OverlayPointer && !_home.MenuOpen && _search.Skinned)
            _search.Movie?.SendPointer(Application.PointerEvents);
        _search.Feed();
        if (SettingsMovie is { } settingsMovie)
        {
            if ((_home.SkinnedMenu ?? PromptMenu) is { } menu)
            {
                settingsMovie.Show(menu);
                if (Application.OverlayPointer)
                    foreach (var pointerEvent in Application.PointerEvents)
                        // Drawn at 3/4 height on a 4:3 layout (ShrunkTo43): a click is taken back to its stage.
                        settingsMovie.Scene.Player.SendPointer(Application.Squeeze43
                            ? pointerEvent with { Y = 360 + (pointerEvent.Y - 360) / .75f } : pointerEvent);
            }
            else
                settingsMovie.Hidden = true;
            settingsMovie.Advance();
        }
    }

    // The scene's movies and the overlays drawn with it advance one tick.
    private void advance(FlowScene scene, SdlKeyboardSnapshot keys)
    {
        scene.Advance(LumenInputAdapter.CreateSnapshot(keys,
            Scenes.OnLane ? LumenInputMode.PresentationOnly : LumenInputMode.AuthoredControls));
        Overlay.Advance();
        // Diagnostic: WADDAMBURO_DUMP_TREE=<tick> prints the active scene's display lists.
        if (_dumpTreeTick == Tick)
            foreach (var (layer, index) in Active.Layers.Select((layer, index) => (layer, index)))
            {
                Console.WriteLine($"== layer {index} {layer.Definition.MovieId}");
                foreach (var line in Active.Player.Layers[index].Player.DescribeDisplayList())
                    Console.WriteLine(line);
            }
        if (_indicators is null)
            return;
        publishIndicators(_indicators.Scene, scene);
        _indicators.Advance();
    }

    // Everything the game is doing stops and its state goes: sounds, fades, menus, the song (dropped unsaved), a
    // pending scene switch or play, the room, the credit's players; the active flow cleans up as it leaves for the
    // session's first screen (Home: the attract's logo, or the entry), which waits (not ticked) under the service menu.
    private void resetForService()
    {
        Audio?.Mixer.StopAll();
        Sounds?.StopAll();
        Scenes.CancelFade();
        _home.Reset();
        _search.Close();
        ClosePlayerSetup();
        if (Room.Session is not null)
            Room.Leave();
        if (Active.Id == FlowScenes.Gameplay)
            _gameplay.Discard();
        Coordinator.Flow.CancelPendingTransition();
        Reload.Cancel();
        SongSelectFlow.AbandonCover(); // a pick's rainbow and its pending play
        Overlay.Clear();
        Don?.SetDialogDon(false);
        Players.Reset();
        Credit.SongsPlayed = 0;
        _returnToAttract = false;
        Coins?.Clear();
        Scenes.Show(Home());
        Audio?.Mixer.StopAll(); // anything the switch started
        Console.WriteLine($"Service menu: game reset at tick {Tick}.");
    }

    /// <summary>--click=X:Y@TICK[,X:Y@TICK...]: a click at a 1280-stage point at the tick (headless pointer tests).</summary>
    private static readonly Dictionary<int, List<LumenPointerEvent>> ScriptedClicks = parseClicks(CommandLine("--click="));

    /// <summary>--touch=, as --click=: a finger on the screen, through the same events as a real one (the window 16:9).</summary>
    private static readonly Dictionary<int, List<LumenPointerEvent>> ScriptedTouches = parseClicks(CommandLine("--touch="));

    // X:Y@TICK clicks there; X:Y@TICK:down, :move or :up is only that (a scripted drag).
    private static Dictionary<int, List<LumenPointerEvent>> parseClicks(string? option)
    {
        var clicks = new Dictionary<int, List<LumenPointerEvent>>();
        foreach (var item in (option ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split('@', ':');
            if (parts.Length is not (3 or 4) || !float.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var y) || !int.TryParse(parts[2], out var tick)
                || parts.Length == 4 && parts[3] is not ("down" or "move" or "up"))
                throw new ArgumentException($"Invalid click '{item}'; use --click=X:Y@TICK[:down|move|up][,...].");
            if (!clicks.TryGetValue(tick, out var events))
                clicks[tick] = events = [];
            events.Add(new(LumenPointerKind.Move, x, y));
            if (parts.Length == 3 || parts[3] == "down")
                events.Add(new(LumenPointerKind.Down, x, y));
            if (parts.Length == 3 || parts[3] == "up")
                events.Add(new(LumenPointerKind.Up, x, y));
        }
        return clicks;
    }
}
