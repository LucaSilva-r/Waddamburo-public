using Waddamburo.Platform.Sdl.Media;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Sound;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Home;

/// <summary>
/// Home mode's controls over the running game: Escape's menu (pause in a song; settings and back to the
/// title in the menus), the countdown back into a paused song, the quick restart, the settings' folder
/// picker, and a scene frozen between two ticks while paused. Also, in any mode, the sound fading out
/// while the window is in the background.
/// </summary>
internal sealed class HomeControls : IDisposable
{
    private readonly GameShell _shell;
    private readonly GameplayFlow _gameplay;
    private readonly CalibrationFlow _calibration;
    private readonly HomeMenu _menu;
    private readonly MenuAudio _audio;
    private readonly QuickRestart _restart;
    private readonly HomePauseOverlay? _overlay;

    /// <summary>The menu's artwork, for other panels drawn the same way.</summary>
    private ResumeCountdown? _resume;
    private string? _resumeTick; // the frontend's own sound for a second passed
    private int _resumeSecond;
    private RenderTextureId[] _resumeTextures = [];
    private bool _focused = true;
    private bool _focusBlip;
    private float _lastInterpolation;
    private float _pauseInterpolation;

    public HomeControls(GameShell shell, GameplayFlow gameplay, CalibrationFlow calibration)
    {
        _calibration = calibration;
        _shell = shell;
        _gameplay = gameplay;
        _audio = new MenuAudio(shell.Audio, shell.Sounds, muted => shell.Hosts.MuteAttract(muted));
        _audio.Apply(shell.Arcade);
        _menu = new HomeMenu(() => shell.Arcade, settings =>
        {
            shell.Arcade = settings;
            _audio.Apply(settings);
            shell.ApplyDisplay();
            shell.ApplyControls();
            shell.ApplyRecording();
        }, save, don => shell.Sounds?.Menu(don));

        SettingsCatalog.AudioDevices = shell.Headless ? [] : SdlAudioDevice.PlaybackDeviceNames();
        if (OperatingSystem.IsLinux())
            SettingsCatalog.AlsaDevices = AlsaOutput.PlaybackDevices();
        SettingsCatalog.AsioDrivers = OperatingSystem.IsWindows() ? AsioOutput.DriverNames() : [];
        HomeMenu.RunningAudio = () => shell.AudioOutput.Running.AudioOutputSettings;
        HomeMenu.LayoutNames = gameplay.LayoutNames;
        HomeMenu.ActiveLayout = () => gameplay.ActiveLayout;
        HomeMenu.TwoPlayerLayouts = () => gameplay.TwoPlayerLayouts;
        HomeMenu.LayoutFolder = () => Path.GetFileName(gameplay.LayoutFolder);
        SettingsCatalog.Skins = shell.Skins.Names;
        _restart = new QuickRestart(gameplay.Restart, () => TimeSpan.FromMilliseconds(shell.Arcade.RetryHoldMs));
        _overlay = new HomePauseOverlay(shell.Painter);
    }

    private bool home => _shell.Arcade.Home;

    /// <summary>The Escape menu is up (over a song too: controllers are gamepads in it).</summary>
    public bool MenuOpen => _menu.IsOpen;

    // The Escape menu's Settings: the service menu's home pages, over the darkened game (the menu stays open
    // under it, so the song stays paused and the attract muted). Changes apply as they are made, as on the
    // settings page; the calibration and the bake go to the home menu's own pages.
    private bool _settingsOverlay;

    // The pause choices (and the restart and report prompts shown in their place) in the overlay look: the home menu
    // decides what they are and does what they say (Pick, Back); the overlay draws them and takes the input.
    private OverlayMenu? _pause;
    private OverlayPage? _pausePage, _bakePage, _calibrationPage;
    private HomeMenuAction? _picked;

    // The home menu shows one of its pages in the overlay look: its choices (or a prompt), the texture bake, or the
    // calibration's result (its old settings page is the only one left on its panel).
    private bool overlayPage => _menu.IsOpen && (_menu.ShowsChoices || _menu.Bake is not null || _menu.Calibration is not null);

    // The bake's page: what it is doing, a bar of how far, and Stop (Back once it's over).
    internal static string BakeMessage(TextureBake bake)
    {
        var fraction = bake.Phase switch
        {
            TextureBake.BakePhase.Scanning => bake.ArchivesTotal == 0 ? 0 : (double)bake.ArchivesScanned / bake.ArchivesTotal,
            TextureBake.BakePhase.Done => 1,
            _ => bake.PixelsTotal == 0 ? 1 : (double)bake.PixelsDone / bake.PixelsTotal,
        };
        var filled = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 30);
        var lines = HomePauseOverlay.bakeText(bake);
        return $"{lines[0]}\n[{new string('#', filled)}{new string('-', 30 - filled)}] {Math.Floor(fraction * 100):0}%\n{lines[1]}";
    }

    private object? _pauseChoices;

    private OverlayMenu pause()
    {
        _pause ??= new OverlayMenu(_shell.Application, _shell.Options.ServiceFontPath ?? _shell.Options.FontPath)
        {
            Sound = don => _shell.Sounds?.Menu(don),
        };
        // A movie press queued for the list must never activate a row on the next page.
        if (!ReferenceEquals(_pauseChoices, _menu.PageIdentity))
        {
            _pauseChoices = _menu.PageIdentity;
            _pausePage = null;
        }
        _pausePage ??= new OverlayPage(() => _menu.Title,
            () => [.. _menu.Rows.Select((label, index) => new OverlayRow(label, Enter: () => _picked = _menu.Pick(index)))],
            Centred: !_menu.ScrollLayouts, Message: () => _menu.Message, Back: () => _picked = _menu.Back());
        _bakePage ??= new OverlayPage(() => _menu.Title,
            () => [new OverlayRow(Strings.T(_menu.Bake?.Running == true ? "menu.stop" : "menu.back"), Enter: () => _picked = _menu.BakeChoice())],
            Centred: true, Message: () => _menu.Bake is { } bake ? BakeMessage(bake) : "", Back: () => _picked = _menu.BakeChoice());
        _calibrationPage ??= new OverlayPage(() => _menu.Title,
            () => [new OverlayRow(Strings.T("menu.save"), Enter: () => _picked = _menu.FinishCalibration(true)),
                new OverlayRow(Strings.T("menu.discard"), Enter: () => _picked = _menu.FinishCalibration(false))],
            Centred: true, Message: () => _menu.Calibration is { } calibration
                ? Strings.T("calibration.result", Strings.T("value.ms",
                    calibration.AudioOffsetMs.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture))) : null,
            Back: () => _picked = _menu.FinishCalibration(false));
        var page = _menu.Calibration is not null ? _calibrationPage : _menu.Bake is not null ? _bakePage : _pausePage;
        if (!ReferenceEquals(_pause.Page, page))
        {
            _pause.Open(page, home: true);
            if (page == _pausePage)
                _pause.Selection = _menu.Selection;
        }
        return _pause;
    }

    private HomeMenuAction pauseInput(SdlKeyboardSnapshot keys, SdlKeyboardSnapshot held, bool escape)
    {
        var menu = pause();
        _picked = null;
        menu.Tick(keys, held, escape);
        if (_picked is not { } action)
            return HomeMenuAction.None;
        // A prompt opening or closing moves the selection; the menu closing takes the page with it.
        menu.Selection = _menu.Selection;
        if (!_menu.IsOpen)
            menu.Close();
        return action;
    }

    /// <summary>The game under an overlay menu, frosted: dimmed to this so its text reads.</summary>
    public const float BackdropBrightness = 0.42f;

    /// <summary>
    /// The settings show the built-in look whatever the skin (Shift+Escape, or a controller's Start and B): the way back
    /// when a skin's settings can't be used. Until they close.
    /// </summary>
    public bool BuiltInSettings { get; private set; }

    /// <summary>The settings are open and the skin's movie draws them.</summary>
    public bool SkinnedSettings => _settingsOverlay && !BuiltInSettings && _shell.SettingsMovie is { Failed: false };

    /// <summary>
    /// The menu the skin's settings movie draws now: the settings, or the pause menu's choices (its bake and
    /// calibration pages too), or the paired devices; null when the built-in look draws it (or nothing is open).
    /// </summary>
    public OverlayMenu? SkinnedMenu => _shell.SettingsMovie is not { Failed: false } || BuiltInSettings ? null
        : _shell.DeviceTransfer.IsOpen ? _shell.DeviceTransfer.Menu
        : _settingsOverlay ? _shell.Service?.Menu
        : overlayPage ? pause() : null;

    private void openSettings()
    {
        if (_shell.Service is not { } settings)
            return;
        _settingsOverlay = true;
        settings.Health = _shell.Sync.Health;
        var originalSkin = _shell.Arcade.SkinFolder;
        settings.Open(_shell.Arcade, 0, don => _shell.Sounds?.Menu(don),
            selected =>
            {
                if (selected.SkinFolder == originalSkin) return;
                save();
                // ponytail: a restart rebuilds the screens after the player has finished choosing.
                _shell.RequestRestart();
            }, applySettings, _shell.RehashLibrary, _shell.Options.TjaRoot, command,
            canCalibrate: _menu.CalibrationOffered, openDevices: _shell.DeviceTransfer.Open,
            sidebar: SkinnedSettings && _shell.SettingsMovie!.Sidebar);

        void command(HomeMenuAction action)
        {
            _settingsOverlay = false;
            switch (action)
            {
                // As the settings page's Calibrate: saved, the menu closes, Song Select covers and the lane opens.
                case HomeMenuAction.Calibrate:
                    save();
                    _menu.Close();
                    _audio.HoldMenuMusic(false);
                    _audio.MuteAttract(false);
                    _calibration.Requested = true;
                    break;
                case HomeMenuAction.RunBenchmark:
                    save();
                    _shell.RequestBenchmark();
                    break;
                case HomeMenuAction.BakeTextures when _shell.StartBake() is { } bake:
                    _menu.ShowBake(bake);
                    break;
                default:
                    _menu.SettingsOverlayClosed();
                    if (_pause is not null) _pause.Selection = _menu.Selection;
                    break;
            }
        }
    }

    // The audio output's settings changed: back to the attract on the new output (a restart when it can't).
    private void switchAudio()
    {
        if (!_shell.SwitchAudioOutput())
            _shell.RequestRestart();
    }

    private void applySettings(ArcadeSettings settings)
    {
        _shell.Arcade = settings;
        _audio.Apply(settings);
        _shell.ApplyDisplay();
        _shell.ApplyControls();
    }

    /// <summary>The menu is capturing a binding: Backspace is that binding, not Escape.</summary>
    public bool CapturingBinding => _shell.Service?.Listening == true;

    private SceneId active => _shell.Active.Id;

    /// <summary>Home: loads the resume countdown drawn over a song coming out of pause.</summary>
    /// <param name="loader">Reads the movie.</param>
    /// <param name="own">The frontend's own timer; null: the indicators' time_counter.</param>
    public void LoadResume(LumenGameSceneLoader loader, (SceneLayerDefinition Movie, string Tick)? own = null)
    {
        if (!home)
            return;
        _resume = new ResumeCountdown(_shell.WhileLoading(() => (LumenGameSceneInstance)loader
            .LoadAsync(ResumeCountdown.Definition(new SceneId("resume-countdown"), own?.Movie), CancellationToken.None)
            .AsTask().GetAwaiter().GetResult()));
        _resumeTick = own?.Tick;
        _resumeTextures = SceneTextures.Upload(_shell.Application, _resume.Scene);
    }

    /// <summary>
    /// One tick, before the scene: focus, the resume countdown, opening the menu, the open menu's input,
    /// then the quick restart. True: the controls took the tick (the scene does not advance).
    /// </summary>
    /// <summary>The menu is open over the attract or its demo play, which go on under it (muted).</summary>
    public bool AttractUnderMenu => _menu.IsOpen && (_shell.InAttract || active == FlowScenes.Gameplay && _gameplay.Demo);

    /// <summary>The attract goes silent while it plays on under the fade into the entry.</summary>
    public void MuteAttract(bool muted) => _audio.MuteAttract(muted);

    /// <summary>
    /// The service menu resets the game: the menu, its fades and the quick restart are dropped, the menus' music is
    /// let go and the output is back at full volume (a fade to black leaves it silent).
    /// </summary>
    public void Reset()
    {
        _shell.DeviceTransfer.Close();
        _menu.Close();
        _restart.Reset();
        _resume?.Cancel();
        _audio.HoldMenuMusic(false);
        _audio.MuteAttract(false);
        _shell.Audio?.Mixer.FadeOutput(1, TimeSpan.Zero);
    }

    /// <summary>Settings changed elsewhere (the service menu) take effect: volumes, display and controls.</summary>
    public void Apply(ArcadeSettings settings)
    {
        _shell.Arcade = settings;
        _audio.Apply(settings);
        _shell.ApplyDisplay();
        _shell.ApplyControls();
    }

    public bool Tick(SdlKeyboardSnapshot keys, SdlKeyboardSnapshot held, bool escape)
    {
        FollowFocus();
        previewHidden();
        return _restart.UpdateMenuAction() || resumeCountdown(escape) || calibrationDone() || builtInSettings(keys) || openMenu(escape)
            || menuInput(keys, held, escape);
    }

    /// <summary>
    /// Fades picture and sound to black, then (sounds stopped) runs <paramref name="action"/> unseen; the
    /// new scene fades in once it draws. Once: a fade under way is kept.
    /// </summary>
    public void FadeThen(Action action)
    {
        if (_restart.MenuPending)
            return;
        _shell.Audio?.Mixer.FadeOutput(0, Home.QuickRestart.MenuFade);
        _restart.FromMenu(() =>
        {
            _shell.Sounds?.StopAll();
            action();
            if (_focused || !_shell.Arcade.MuteInBackground)
                _shell.Audio?.Mixer.FadeOutput(1, Home.QuickRestart.MenuFade);
            return true;
        });
    }

    /// <summary>A switch's held frame is up: the black stays until the new scene draws.</summary>
    public void HoldBlack() => _restart.HoldBlack();

    /// <summary>The screen is black under a restart or the menu's Song Select or Title: a switch goes unseen.</summary>
    public bool Covering => _restart.Covering;

    /// <summary>The quick restart's tick (after the player setup): true when the song restarted.</summary>
    public bool QuickRestart(SdlKeyboardSnapshot held) => _restart.Update(home && (active == FlowScenes.Result
        || active == FlowScenes.Gameplay && _gameplay.CanQuickRestart), held,
        // Holding Q restarts a play only: a replay or practice keeps Q (practice's loop start).
        holdAllowed: !_gameplay.Reviewing);

    /// <summary>
    /// The results wait while a quick restart is being held or was asked for from the menu
    /// (<paramref name="switching"/>: the results asked for their next scene).
    /// </summary>
    public bool HoldsResults(SdlKeyboardSnapshot held, bool switching) => home && active == FlowScenes.Result
        && (held.IsDown(SdlKeyboardKey.Q) || (switching ? _restart.Holding : _restart.MenuPending));

    /// <summary>The frame's blend between ticks: frozen where it stopped while the menu or countdown is up.</summary>
    public float Interpolation(double fraction)
    {
        if (_menu.IsOpen || _resume?.Running == true && !_timerPreview)
            return _pauseInterpolation;
        return _lastInterpolation = (float)fraction;
    }

    /// <summary>The resume countdown, the menu and the quick restart's black over a frame (home only).</summary>
    private readonly List<RenderQuad> _extra = [];

    public RenderFrame Draw(RenderFrame frame)
    {
        if (_overlay is null)
            return frame;
        // The pause menu's own choices take the overlay look; its other pages (the old settings page, the bake, the
        // calibration's result) keep their panel.
        var pauseChoices = overlayPage && !_settingsOverlay;
        // The resume countdown is the layout's "timer" element, drawn on the stage (squeezed with it on a 4:3 screen).
        // Every frame, mostly empty: one reused list.
        var extra = _extra;
        extra.Clear();
        if (_resume is { Running: true } countdown)
            extra.AddRange(SceneTextures.Compose(countdown.CreateSnapshot(1, layer => _shell.Gameplay.PlaceOverlay(layer, "timer")),
                _resumeTextures, "Resume", _shell.ResolveSurfaceFunc).Quads);
        var fittedFrom = extra.Count;
        if (SkinnedMenu is null && _shell.DeviceTransfer.IsOpen)
            extra.AddRange(_shell.DeviceTransfer.Quads());
        else if (SkinnedMenu is null && _settingsOverlay && _shell.Service is { } settings)
            extra.AddRange(settings.Quads());
        else if (SkinnedMenu is null && pauseChoices)
            extra.AddRange(pause().Quads());
        extra.AddRange(_overlay.Quads(_restart.Black, _menu.IsOpen || active != FlowScenes.Calibration ? null : _calibration.Calibration));
        _shell.FitInPlace(extra, fittedFrom, centred: true);
        // The skin's settings place themselves on the stage (their anchors).
        if (SkinnedMenu is not null)
            extra.AddRange(_shell.ShrunkTo43(_shell.SettingsMovie!.Quads(1)));
        // Nothing on top (most frames): keep the frame rather than copying all its quads.
        if (extra.Count == 0)
            return frame;
        // The settings overlay and the pause choices frost the game under them.
        return new RenderFrame(frame.ClearColor, frame.Quads.AddRange(extra), frame.ContentAspectRatio)
        {
            // (Or what the frame frosted already: the online lobby's Song Select.)
            BlurredQuads = _settingsOverlay || pauseChoices ? frame.Quads.Length : frame.BlurredQuads,
            BackdropBrightness = BackdropBrightness,
        };
    }

    public void Dispose()
    {
        _pause?.Dispose();
        SceneTextures.Release(_shell.Application, _resumeTextures);
        _resume?.Scene.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    // Going to the background: the sound fades out (when set); a home song pauses (openMenu).
    /// <summary>
    /// Every tick, whoever takes it: the menus' volume follows the scene, and the output fades as the
    /// window loses or regains focus (mute in background).
    /// </summary>
    public void FollowFocus()
    {
        _audio.Scope(_shell.InAttract || active == FlowScenes.Gameplay && _gameplay.Demo ? MenuVolumeScope.Attract
            : active == FlowScenes.Entry || active == FlowScenes.SongSelect || active == FlowScenes.DaniSelect
                ? MenuVolumeScope.Menus : MenuVolumeScope.Song);
        // Lost and back within one poll (the Switch's HOME menu suspends the game): the pause check still sees it
        // (FollowFocus runs twice a tick, so this is a flag the check consumes, not _focused).
        if (_shell.Application.TakeFocusLoss() && _shell.Application.Focused)
            _focusBlip = true;
        if (_shell.Application.Focused == _focused)
            return;
        _focused = _shell.Application.Focused;
        if (_shell.Arcade.MuteInBackground || _focused)
            _shell.Audio?.Mixer.FadeOutput(_focused ? 1 : 0, TimeSpan.FromMilliseconds(300));
    }

    // A finished audio calibration shows its result in the menu (the lane stays under it).
    private bool calibrationDone()
    {
        if (_menu.IsOpen || active != FlowScenes.Calibration
            || _calibration.Calibration is not { Done: true } calibration)
            return false;
        _pauseInterpolation = _lastInterpolation;
        _menu.Open(gameplay: false);
        _menu.Calibration = calibration;
        return true;
    }

    // The layout editor's "Show hidden": the countdown counts 3-2-1 over and over, silent, never resuming the song; the
    // 100-combo announcement pops up again whenever it is gone.
    private bool _timerPreview, _previewingElements;

    private void previewHidden()
    {
        var show = _shell.Editor.ShowHiddenElements;
        if (show || _previewingElements) _shell.Gameplay.ShowHiddenElements(show);
        _previewingElements = show;
        if (_resume is not { } countdown || !show && !_timerPreview) return;
        if (!show) { _timerPreview = false; countdown.Cancel(); return; }
        if (!_timerPreview || !countdown.Running) { _timerPreview = true; countdown.Start(); }
        countdown.Advance(static _ => { });
    }

    // Resume's countdown: the song stays held until it ends; Escape or leaving the window pauses again.
    private bool resumeCountdown(bool escape)
    {
        if (_timerPreview || _resume is not { Running: true } countdown)
            return false;
        if (escape || !_focused)
        {
            countdown.Cancel();
            _menu.Open(gameplay: true, replayable: _gameplay.CanInstantReplay, reviewing: _gameplay.Reviewing, reportable: _gameplay.CanReport, noResume: _gameplay.InCourse,
                inRoom: _shell.Match.InSong, layout: _gameplay.CanEditLayout);
        }
        else if (countdown.Advance(seconds =>
                 {
                     if (_resumeTick is { } tick && seconds > 0 && seconds < _resumeSecond)
                         _shell.Sounds?.Play(new SoundRequest(tick));
                     _resumeSecond = seconds;
                     _shell.Hosts.ResumeCountdown(seconds);
                 }))
            resumeSong();
        return true;
    }

    // Escape opens the menu: settings and back to the title in the attract, the entry and Song Select (a
    // cabinet's operator too); home, a song pauses under it. A home song still unpausable when the window
    // lost focus (under the rainbow) pauses once it can; once every note and long note is over (the song's
    // tail), leaving the window no longer pauses. A cabinet's song keeps Escape (it ends the song). A dan
    // course only pauses on Escape: its pause can't be resumed, which leaving the window shouldn't cost.
    // Shift+Escape (a controller's Start and B): the built-in settings, opened (over the pause choices) or shown instead
    // of the skin's.
    private bool builtInSettings(SdlKeyboardSnapshot keys)
    {
        if (!home || !keys.IsDown(SdlKeyboardKey.BuiltInMenu) || _shell.Service is null)
            return false;
        BuiltInSettings = true;
        if (_settingsOverlay)
            return true;
        if (!_menu.IsOpen && !openMenu(true))
            return false;
        if (_menu.IsOpen)
            openSettings();
        return true;
    }

    private bool openMenu(bool escape)
    {
        // The effects workspace owns its own exit/unsaved prompt; Space still controls practice playback.
        if (_shell.Editor.IsOpen) return false;
        // Online, the song goes on whatever this player does: leaving the window doesn't stop it.
        var online = _shell.Match.InSong && active == FlowScenes.Gameplay;
        // A developer option; and never while the skin editor runs beside the game (it has the focus).
        var focusPause = !(BuildInfo.Dev && _shell.Arcade.DevNoFocusPause) && !_shell.SkinEditing;
        var unfocused = !_focused || _focusBlip;
        _focusBlip = false;
        if (_menu.IsOpen || !(escape || home && !online && unfocused && focusPause && active == FlowScenes.Gameplay && !_gameplay.ChartOver && !_gameplay.InCourse))
            return false;
        // The attract's demo play: like an online song, it goes on muted under the attract's menu.
        if (home && active == FlowScenes.Gameplay && _gameplay.Demo)
        {
            // Leaving the window doesn't stop a demo; while it fades out, Escape waits for the logo.
            if (!escape || _shell.Scenes.FadePending)
                return escape;
            _pauseInterpolation = _lastInterpolation;
            _menu.Open(gameplay: false, attract: true, quit: true);
            _audio.MuteAttract(true);
            return true;
        }
        if (active == FlowScenes.Gameplay)
        {
            if (!home)
                return false;
            if (_restart.Black != 0 || !_gameplay.CanPause)
                return false;
            // The notes are over (the banner's up): nothing to pause, Escape goes on to the results.
            if (escape && _gameplay.SkipToShutter())
                return true;
            _restart.CancelHold();
            _pauseInterpolation = _lastInterpolation;
            // Online, Escape opens the menu over a song that keeps playing.
            if (!online)
                _gameplay.SetPaused(true, _pauseInterpolation);
            _menu.Open(gameplay: true, replayable: _gameplay.CanInstantReplay, reviewing: _gameplay.Reviewing, reportable: _gameplay.CanReport, noResume: _gameplay.InCourse,
                inRoom: _shell.Match.InSong, layout: _gameplay.CanEditLayout);
            return true;
        }
        // The attract, the entry (and its player setup), Song Select, the dan select and the shop: settings, a step back.
        if (!_shell.InAttract && active != FlowScenes.Entry && active != FlowScenes.SongSelect && active != FlowScenes.DaniSelect && active != FlowScenes.RewardShop)
            return false;
        if (_shell.Overlay.IsShown || _shell.Scenes.FadePending || _shell.Coordinator.Flow.State == GameFlowState.TransitionPending || _restart.Black != 0)
            return true;
        _pauseInterpolation = _lastInterpolation;
        _menu.Open(gameplay: false, attract: _shell.InAttract, songSelect: active == FlowScenes.SongSelect, danSelect: active == FlowScenes.DaniSelect,
            inRoom: active == FlowScenes.SongSelect && _shell.Room.Session is not null, quit: home,
            rewards: active == FlowScenes.SongSelect && _shell.Frontend.Rewards && _shell.Rewards.PendingSide(_shell.Players.JoinedSides) is not null);
        // The attract goes on muted under the menu; the entry's and Song Select's music hold.
        if (_shell.InAttract)
            _audio.MuteAttract(true);
        else
            _audio.HoldMenuMusic(true);
        return true;
    }

    // The open menu takes the input and carries out its choice.
    private bool menuInput(SdlKeyboardSnapshot keys, SdlKeyboardSnapshot held, bool escape)
    {
        if (!_menu.IsOpen)
            return false;
        if (_shell.DeviceTransfer.IsOpen)
        {
            _shell.DeviceTransfer.Tick(keys, held, escape);
            return true;
        }
        // The settings overlay takes the input; closed, the pause choices are back.
        if (_settingsOverlay && _shell.Service is { } settings)
        {
            settings.Tick(keys, held, escape);
            if (!settings.IsOpen && _settingsOverlay)
            {
                _settingsOverlay = false;
                BuiltInSettings = false;
                _menu.SettingsOverlayClosed();
                if (_pause is not null) _pause.Selection = _menu.Selection;
            }
            return true;
        }
        var action = pauseInput(keys, held, escape);
        if (!_menu.IsOpen)
        {
            _audio.HoldMenuMusic(false);
            _audio.MuteAttract(false);
        }
        switch (action)
        {
            case HomeMenuAction.Settings:
                openSettings();
                break;
            // A reviewed play carries on at once: there is nothing to get ready for.
            case HomeMenuAction.Resume when active == FlowScenes.Gameplay && !_shell.Match.InSong && _resume is { } resume && !_gameplay.Reviewing
                && !_gameplay.Demo:
                resume.Start();
                _shell.Hosts.ResumeCountdown(null);
                _resumeSecond = ResumeCountdown.Seconds;
                _shell.Hosts.ResumeCountdown(ResumeCountdown.Seconds);
                break;
            case HomeMenuAction.Resume:
                resumeSong();
                break;
            case HomeMenuAction.InstantReplay when active == FlowScenes.Gameplay:
                _gameplay.StartInstantReplay();
                break;
            case HomeMenuAction.UseLayout or HomeMenuAction.EditLayout or HomeMenuAction.NewLayout or HomeMenuAction.RemoveLayout
                when active == FlowScenes.Gameplay:
                layoutAction(action, _menu.LayoutName);
                break;
            case HomeMenuAction.Report when active == FlowScenes.Gameplay:
                _gameplay.Report(_menu.ReportReason);
                resumeSong();
                break;
            case HomeMenuAction.Restart:
                resumeSong();
                _restart.FromMenu();
                break;
            // Out of a song: fade to black like Restart (the switch, and its memory clean-up, happen unseen).
            case HomeMenuAction.SongSelect when active == FlowScenes.Gameplay && _gameplay.CanQuickRestart:
                resumeSong();
                FadeThen(_gameplay.Abandon);
                break;
            case HomeMenuAction.SongSelect when active == FlowScenes.DaniSelect:
                _shell.LeaveScene();
                break;
            case HomeMenuAction.SongSelect:
                resumeSong();
                _gameplay.Abandon();
                break;
            // Mid-song: the song ends for this player (the other is told the room is gone) and Song Select comes back.
            case HomeMenuAction.LeaveRoom when active == FlowScenes.Gameplay:
                resumeSong();
                _gameplay.Abandon();
                _shell.Room.Leave();
                break;
            // Song Select lays itself out again once the partner's gone (RoomOverlay.showPartner).
            case HomeMenuAction.LeaveRoom:
                _shell.OnlineMode.LeaveRoom();
                break;
            case HomeMenuAction.Entry:
                _shell.BackToEntry();
                break;
            case HomeMenuAction.Title:
                _shell.ClosePlayerSetup();
                FadeThen(() => _shell.GoToAttract());
                break;
            case HomeMenuAction.Calibrate:
                _calibration.Requested = true;
                break;
            case HomeMenuAction.Rewards:
                _shell.ShowRewards();
                break;
            case HomeMenuAction.EndCalibration:
                _calibration.Leave();
                break;
            case HomeMenuAction.Quit:
                _shell.Application.RequestQuit();
                break;
            case HomeMenuAction.RestartGame:
                save();
                _shell.RequestRestart();
                break;
            case HomeMenuAction.SwitchAudio:
                save();
                switchAudio();
                break;
            case HomeMenuAction.BakeTextures when _shell.StartBake() is { } bake:
                _menu.Bake = bake;
                break;
        }
        return true;
    }

    private void resumeSong()
    {
        if (active == FlowScenes.Gameplay)
            _gameplay.SetPaused(false);
    }

    public bool CloseForEffectsEditor()
    {
        if (_settingsOverlay || _menu.Bake is not null || _menu.Calibration is not null) return false;
        _menu.Close(); _pause?.Close(); _resume?.Cancel();
        _audio.HoldMenuMusic(false); _audio.MuteAttract(false);
        resumeSong();
        return true;
    }

    // A folder added to the official songs: another release's game data, or a Nijiiro installation; anything else is
    // said and left out.
    /// <summary>
    /// A folder added to the official songs: another release's game data, or a Nijiiro installation; anything else
    /// (or a Nijiiro one it can't read) is told to <paramref name="warn"/> and left out. <paramref name="guide"/>: asks the
    /// player for what a Nijiiro one lacks instead (its keys), and adds it then.
    /// </summary>
    public static ArcadeSettings AddOfficialFolder(ArcadeSettings arcade, string folder, Action<string> warn, Action? guide = null)
    {
        if (Waddamburo.Providers.Stock.StockCatalogProvider.FindDataRoot(folder) is not null
            || Waddamburo.Providers.Stock.WiiCatalogProvider.FindRoot(folder) is not null
            || Waddamburo.Providers.Stock.WiiUCatalogProvider.FindRoot(folder) is not null)
            return arcade with { StockFolders = ArcadeSettings.JoinFolders([.. ArcadeSettings.Folders(arcade.StockFolders), folder]) };
        if (new Waddamburo.Providers.Stock.NijiiroCatalogProvider(folder,
            keys: Waddamburo.Providers.Stock.NijiiroKeys.Parse(arcade.NijiiroDatatableKey, arcade.NijiiroFumenKey)) is { Exists: true } installation)
        {
            if (guide is not null && (installation.Problem is not null || !installation.OpensCharts()))
            {
                guide();
                return arcade;
            }
            // One it can't read (a plain dump's loader has no keys) is said, and not added.
            if (HomeMenu.NijiiroProblemText(installation) is { } problem)
            {
                warn(problem);
                return arcade;
            }
            return arcade with { NijiiroFolder = ArcadeSettings.JoinFolders([.. ArcadeSettings.Folders(arcade.NijiiroFolder), folder]) };
        }
        warn(Strings.T("library.no_official"));
        return arcade;
    }

    /// <summary>
    /// A folder of custom songs added to those set. <paramref name="standard"/> (custom_songs), used while none is set, stays
    /// among them when it has charts. One already listed, by itself or by a folder around it, is told to <paramref name="warn"/>.
    /// </summary>
    public static ArcadeSettings AddTjaFolder(ArcadeSettings arcade, string folder, string standard, Action<string> warn)
    {
        static string full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        IEnumerable<string> set = arcade.TjaFolder is not null ? arcade.TjaFolders(standard)
            : Directory.Exists(standard) && Directory.EnumerateFiles(standard, "*.tja", new EnumerationOptions { RecurseSubdirectories = true }).Any()
                ? [standard] : [];
        if (set.FirstOrDefault(known => full(folder).StartsWith(full(known), StringComparison.Ordinal)) is { } listed)
        {
            warn(Strings.T("library.already_in", listed));
            return arcade;
        }
        return arcade with { TjaFolder = ArcadeSettings.JoinFolders([.. set, folder]) };
    }

    // A layout picked in the pause menu: the active one changes (saved with the settings), the song takes it at once,
    // and Edit/New open the layout editor on it.
    private void layoutAction(HomeMenuAction action, string? name)
    {
        var folder = _gameplay.LayoutFolder;
        try
        {
            if (action == HomeMenuAction.NewLayout) name = PlayerLayouts.Create(folder);
            if (action == HomeMenuAction.RemoveLayout && name is not null) PlayerLayouts.Remove(folder, name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Layout not changed: {exception.Message}");
            resumeSong();
            return;
        }
        var layout = action == HomeMenuAction.RemoveLayout ? name == _gameplay.ActiveLayout ? null : _gameplay.ActiveLayout : name;
        _shell.Arcade = _gameplay.WithActiveLayout(_shell.Arcade, layout);
        save();
        _gameplay.ReapplyLayout();
        resumeSong();
        if (action is HomeMenuAction.EditLayout or HomeMenuAction.NewLayout)
            _shell.Editor.Open(layout: true);
    }

    private void save()
    {
        if (_shell.Options.ArcadePath is not { } path) return;
        try
        {
            ArcadeSettings.SaveMenuSettings(path, _shell.Arcade);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error SETTINGS_SAVE: {exception.Message}");
        }
    }
}
