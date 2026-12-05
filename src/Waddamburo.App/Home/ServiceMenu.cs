using System.Globalization;
using Waddamburo.App.Hosting;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Row = Waddamburo.App.Home.OverlayRow;

namespace Waddamburo.App.Home;

/// <summary>
/// The arcade cabinet's service (test) menu, opened by Escape (the test switch) from anywhere: a global recovery
/// screen (the shell stops and clears the game first) whose EXIT applies its settings and starts the attract. In home
/// mode, the Escape menu's settings, without the cabinet's pages. The pages are Waddamburo's subset of the cabinet's;
/// how they look and take input is the <see cref="OverlayMenu"/>'s. A value is green at its default and yellow when
/// changed; cyan rows are information.
/// </summary>
internal sealed class ServiceMenu(SdlApplication application, string fontPath, Bookkeeping book) : IDisposable
{
    private static readonly ArcadeSettings Defaults = new();
    private readonly OverlayMenu _menu = new(application, fontPath);

    // Section: one of the settings page's sections (its title in the page's section).
    private enum Page { Main, Coin, Game, Sound, Io, Bookkeeping, Others, Section, Drums, Pads, Buttons, Controller, Touch, Libraries, Network, Releases, WiiReleases, NijiiroInstalls, Lyrics, Skin }

    /// <summary>The settings to preview the lyrics with while the LYRICS page is open, else null.</summary>
    public ArcadeSettings? LyricsPreview => _menu.IsOpen && _menu.Page?.Tag is Page.Lyrics ? _settings : null;

    /// <summary>The active skin's own settings (skin.json), on their page when Waddamburo's frontend runs it.</summary>
    public Waddamburo.Game.Scenes.SkinSettings Skin { get; set; } = Waddamburo.Game.Scenes.SkinSettings.None;

    /// <summary>The server check behind NETWORK OPTIONS (null: no server set).</summary>
    public Online.ServerHealth? Health { get; set; }

    // DRUM CONTROLS: the player and device shown, a pad waiting for its input (guided: pads still to ask for in SET UP
    // ALL PADS, the waiting one included).
    private int _player, _device, _guided;
    private bool _listening;
    // SONG LIBRARIES: the folder picker is open for this library (tja, osu, official).
    private string? _picking;
    private Action<ArcadeSettings>? _apply;
    private Action? _rehash;

    /// <summary>The libraries left out at startup and why (their rows show red, the reason as their hint).</summary>
    public IReadOnlyList<(string Folder, string Why)> LibraryProblems { get; init; } = [];

    // Why the library at folder was left out at startup, null when it wasn't.
    private string? problemOf(string? folder) => folder is null ? null : LibraryProblems
        .Where(problem => string.Equals(Path.GetFullPath(problem.Folder), Path.GetFullPath(folder), StringComparison.Ordinal))
        .Select(static problem => S("service.not_loaded", problem.Why))
        .FirstOrDefault();

    // A folder row: red, with the reason as its hint, when its library was left out at startup.
    private Func<RenderColor>? folderColour(string? folder) => problemOf(folder) is null ? null : static () => OverlayMenu.Red;
    private string _defaultTja = "";
    // Home mode: the settings (no coins, credits, stages or bookkeeping).
    private bool _home;
    private Action<HomeMenuAction>? _command;
    private Action? _openDevices;
    private bool _canCalibrate;
    private static readonly string TimingSection = Strings.T("section.timing");
    private static readonly string[] Devices = [S("service.device.keyboard"), S("service.device.controller"), S("service.device.midi")];

    // The settings page's sections, by title (the language one goes in OTHERS, the volume and sound ones in SOUND).
    private static readonly string LanguageSection = Strings.T("section.language"), VolumeSection = Strings.T("section.volume"),
        SoundSection = Strings.T("section.sound"), AdvancedAudioSection = Strings.T("section.audio_advanced"),
        SongsSection = Strings.T("section.songs"), DisplaySection = Strings.T("section.display"),
        GraphicsSection = Strings.T("section.graphics");

    private int _tick;
    private ArcadeSettings _settings = Defaults;
    private int _credits;
    private readonly int[] _hits = new int[8];
    private readonly bool[] _down = new bool[8];
    private Action<bool>? _drum;
    private Action<ArcadeSettings>? _exit;

    public bool IsOpen => _menu.IsOpen;

    /// <summary>
    /// OTHERS' GAME MODE, once confirmed: saves the settings with the other mode and restarts the game (null: the row is
    /// hidden, the settings can't be saved).
    /// </summary>
    public Action<ArcadeSettings>? SwitchMode { get; init; }

    /// <summary>Without Taiko Green: start the game again into its import (<see cref="Boot.ImportGreenArgument"/>).</summary>
    public Action? ImportGreen { get; init; }

    /// <summary>A pad or button is waiting for its input (every key is that input then, Backspace too).</summary>
    public bool Listening => IsOpen && _listening;

    /// <summary>
    /// Opens on <paramref name="settings"/>; <paramref name="credits"/> were left (shown, then dropped).
    /// <paramref name="drum"/> sounds a don (true) or ka; <paramref name="exit"/> takes the edited settings as it closes.
    /// </summary>
    /// <remarks><paramref name="apply"/>: each change, for what takes effect at once (the drum bindings, tested here);
    /// <paramref name="rehash"/>: SONG LIBRARIES' rehash; <paramref name="defaultTja"/>: the TJA folder when none is set;
    /// <paramref name="command"/>: home mode's rows that start something of the home menu's (the calibration, the texture
    /// bake), the menu closing first.</remarks>
    public void Open(ArcadeSettings settings, int credits, Action<bool> drum, Action<ArcadeSettings> exit,
        Action<ArcadeSettings> apply, Action rehash, string defaultTja, Action<HomeMenuAction>? command = null,
        bool canCalibrate = false, Action? openDevices = null, bool sidebar = false)
    {
        _canCalibrate = canCalibrate;
        // Read again each time: a device plugged in since shows (the output switches without a restart).
        HomeMenu.AudioDevices = Waddamburo.Platform.Sdl.Media.SdlAudioDevice.PlaybackDeviceNames();
        if (OperatingSystem.IsLinux())
            HomeMenu.AlsaDevices = Waddamburo.Platform.Sdl.Media.AlsaOutput.PlaybackDevices();
        HomeMenu.AsioDrivers = OperatingSystem.IsWindows() ? Waddamburo.Platform.Sdl.Media.AsioOutput.DriverNames() : [];
        (_settings, _credits, _drum, _exit, _apply, _rehash, _defaultTja) = (settings, credits, drum, exit, apply, rehash, defaultTja);
        (_home, _command) = (settings.Home, command);
        _openDevices = openDevices;
        (_listening, _picking) = (false, null);
        Array.Clear(_hits);
        // Home: the menus' ka and don as the cursor moves and picks.
        _menu.Sound = _home ? drum : null;
        // A skin's menu may ask for every section at once (home only: the cabinet's menu is the cabinet's).
        _menu.Open(sidebar && _home ? OverlayMenu.Flatten(page(Page.Main)) : page(Page.Main), _home);
        Console.WriteLine($"Service menu opened ({credits} credit(s) dropped).");
    }

    /// <summary>
    /// One tick: <paramref name="pulses"/> the keys that went down, <paramref name="held"/> those held; <paramref name="escape"/>
    /// (home mode) goes back: out of a value, then the page, then the menu.
    /// </summary>
    public void Tick(SdlKeyboardSnapshot pulses, SdlKeyboardSnapshot held, bool escape = false)
    {
        _tick++;
        if (_picking is { } library && SdlApplication.TryTakePickedFolder(out var folder))
        {
            _picking = null;
            set(s => library switch
            {
                "tja" => s with { TjaFolder = folder },
                "osu" => s with { OsuFolder = folder },
                "osu-stable" => s with { OsuStableFolder = folder },
                _ => HomeControls.AddOfficialFolder(s, folder, _menu.Alert),
            });
        }
        if (_listening)
        {
            listening();
            return;
        }
        if (_touchEditing)
        {
            if (escape || pulses.IsDown(SdlKeyboardKey.Escape))
                TouchDrum.Editing = false;
            if (!TouchDrum.Editing)
            {
                _touchEditing = false;
                set(s => s with { TouchDonLeft = TouchDrum.Dons[0], TouchDonRight = TouchDrum.Dons[1] });
            }
            return;
        }
        // The tests sound each hit; at home SOUND TEST's hits are the menu's own ka and don already.
        var testing = _menu.Page?.Tag is Page.Io || _menu.Page?.Tag is Page.Sound && !_home;
        for (var pad = 0; pad < 8; pad++)
        {
            var down = held.IsDown(SdlInputBindings.Pads[pad]);
            if (down && !_down[pad])
            {
                _hits[pad]++;
                if (testing)
                    _drum?.Invoke(pad % 4 is 1 or 2); // the middle pads are the drum's face (don), the outer its rim
            }
            _down[pad] = down;
        }
        // Backspace there clears instead of going back (it may be the BACK button too).
        if (clearSelected(pulses) || clearLibrary(pulses))
            return;
        _menu.Tick(pulses, held, escape && _home);
    }

    public RenderFrame Frame() => _menu.Frame();

    /// <summary>The menu's quads (home mode: over the game, which the renderer frosts).</summary>
    public List<RenderQuad> Quads() => _touchEditing ? [] : _menu.Quads();

    // Edit Touch Drums: the menu steps aside and touches (or the mouse) move the split circles; back saves them.
    private void editTouchDrum()
    {
        TouchDrum.Dons = [_settings.TouchDonLeft, _settings.TouchDonRight];
        TouchDrum.Editing = _touchEditing = true;
    }

    private bool _touchEditing;

    /// <summary>The split touch drum's circles are being moved (GameShell draws them instead of the menu).</summary>
    public bool EditingTouchDrum => _touchEditing;

    private void open(Page page, string section = "") => _menu.Push(this.page(page, section));

    // A page of this menu: its title and rows, the header where its values have defaults, the drum tests, and the main
    // page's Escape (home: the menu closes, as EXIT).
    private OverlayPage page(Page page, string section = "") => new(
        () => page == Page.Section ? upper(section) : page == Page.Skin ? upper(Skin.Name) : _home && page == Page.Main ? S("service.settings") : title(page),
        () => rowsFor(page, section),
        Defaults: page is Page.Skin or Page.Controller or Page.Touch or Page.Coin or Page.Game or Page.Sound or Page.Others or Page.Section,
        // I/O TEST tests the drum, so it doesn't move there; SOUND TEST is driven by it (each move a ka, each pick a don).
        DrumTest: page is Page.Io,
        Back: page == Page.Main ? close : null,
        Tag: page,
        // The main list keeps its left edge, as the cabinet's; the other pages centre their block.
        Fixed: page == Page.Main);

    private void close()
    {
        _menu.Close();
        _exit?.Invoke(_settings);
    }

    // GAME MODE: a yes/no page; yes saves the settings in the other mode and restarts the game.
    private void confirmFrontend() => _menu.Push(new OverlayPage(
        () => S(_settings.WaddamburoFrontend ? "service.switch_to_green" : "service.switch_to_waddamburo"),
        () =>
        [
            new(S("service.switch.confirm"), Cyan: true),
            new(S("service.no"), Gap: true, Enter: _menu.Pop),
            new(S("service.yes"), Enter: () =>
            {
                _menu.Close();
                SwitchMode?.Invoke(_settings with { WaddamburoFrontend = !_settings.WaddamburoFrontend });
            }),
        ]));

    private void confirmImport() => _menu.Push(new OverlayPage(
        () => S("service.import_green"),
        () =>
        [
            new(S("service.import_green.confirm"), Cyan: true),
            new(S("service.no"), Gap: true, Enter: _menu.Pop),
            new(S("service.yes"), Enter: () =>
            {
                _menu.Close();
                ImportGreen?.Invoke();
            }),
        ]));

    private void confirmMode() => _menu.Push(new OverlayPage(
        () => S(_home ? "service.switch_to_arcade" : "service.switch_to_home"),
        () =>
        [
            new(S("service.switch.confirm"), Cyan: true),
            new(S("service.no"), Gap: true, Enter: _menu.Pop),
            new(S("service.yes"), Enter: () =>
            {
                _menu.Close();
                SwitchMode?.Invoke(_settings with { Home = !_home });
            }),
        ]));

    // Home: a row that starts something of the home menu's; the menu closes for it.
    private void run(HomeMenuAction action)
    {
        close();
        _command?.Invoke(action);
    }

    private void set(Func<ArcadeSettings, ArcadeSettings> change)
    {
        _settings = change(_settings);
        _apply?.Invoke(_settings);
    }

    // The platform holds the next input back for the pad; Escape there cancels (ending SET UP ALL PADS).
    private void listening()
    {
        if (application.Capturing)
            return;
        if (application.TakeCaptured() is not { } captured)
            _listening = false;
        else if (ControlBindings.DeviceOf(captured) != _device)
            application.BeginCapture(); // another device's input is not for this page
        else
        {
            _drum?.Invoke(true);
            var target = selectedBinding;
            set(s => target < 4
                ? s with { Controls = ControlBindings.Bind(s.Controls, _player * 4 + target, captured, replace: _guided > 0, _device) }
                : s with { Buttons = ControlBindings.BindButton(s.Buttons, buttons[target - 4], captured) });
            if (_guided > 1)
            {
                _menu.Selection++;
                listen(_guided - 1);
            }
            else
                _listening = false;
        }
    }

    private void listen(int pads)
    {
        (_guided, _listening) = (pads, true);
        application.BeginCapture();
    }

    private void pick(string library, string? start)
    {
        _picking = library;
        application.PickFolder(start);
    }

    // The coin switch's place in ArcadeSettings.Buttons (the service switch's follows).
    private const int CoinButton = 7, ScreenshotButton = 9;

    // The buttons on DRUM CONTROLS (indexes in ArcadeSettings.Buttons): a cabinet's coin and service switches; at home
    // the buttons beside the drum.
    private int[] buttons => _home ? [.. Enumerable.Range(0, CoinButton), ScreenshotButton] : [CoinButton, CoinButton + 1, ScreenshotButton, ScreenshotButton + 1, ScreenshotButton + 2];

    private string[] buttonNames => _home ? [.. HomeMenu.ButtonLabels.Select(static name => upper(Strings.T(name.Label)))] : [S("service.button.coin"), S("service.button.service"), S("service.button.screenshot"), S("service.button.card_1p"), S("service.button.card_2p")];

    private const int FirstPadRow = 3; // Player, Device, Set Up All Pads
    private int selectedBinding => _menu.Page?.Tag switch
    {
        Page.Pads when _menu.Selection - FirstPadRow is >= 0 and < 4 => _menu.Selection - FirstPadRow,
        Page.Buttons when _menu.Selection >= 1 && _menu.Selection <= buttons.Length => _menu.Selection - 1 + 4,
        _ => -1,
    };

    private Row deviceRow() =>
        new(S("service.device"), 400, () => $"{{{Devices[_device]}}}", 640, step => _device = wrap(_device, step, 0, PlatformInfo.IsMobile ? 1 : 2), () => true);

    private Row bindingRow(string name, int pad) => new(name, 400,
        () => _listening && selectedBinding == pad ? (_tick / 18 % 2 == 0 ? Prompts[_device] : "") : padValue(pad), 640,
        Enter: () => listen(0), Hint: S("service.pad.hint"));

    // A pad's (0-3) or a button's (4 on, see buttons) inputs on the shown device, by name.
    // line: a drum pad's second line, its inputs after the first four.
    private string padValue(int pad, int line = 0)
    {
        var names = ControlBindings.Inputs(pad < 4 ? _settings.Controls[_player * 4 + pad] : _settings.Buttons[buttons[pad - 4]])
            .Where(token => ControlBindings.OnDevice(token, _device)).Select(ControlBindings.Describe).ToArray();
        if (line == 1)
            // Controllers and MIDI take any number: past the eighth, how many more.
            return upper(string.Join(" / ", names.Skip(4).Take(4))) + (names.Length > 8 ? $" +{names.Length - 8}" : "");
        // A line has room for about four; the buttons have no second line.
        return names.Length == 0 ? S("service.not_set")
            : upper(string.Join(" / ", names.Take(4))) + (pad >= 4 && names.Length > 4 ? $" +{names.Length - 4}" : "");
    }

    // DRUM CONTROLS: Backspace or Delete on a pad or button clears its inputs on the shown device. True when it did.
    private bool clearSelected(SdlKeyboardSnapshot pulses)
    {
        var target = selectedBinding;
        if (target < 0
            || !(pulses.IsDown(SdlKeyboardKey.Backspace) || pulses.IsDown(SdlKeyboardKey.Delete)))
            return false;
        string kept(string list) => string.Join(", ", ControlBindings.Inputs(list).Where(token => !ControlBindings.OnDevice(token, _device)));
        set(s => target < 4
            ? s with { Controls = s.Controls.With(_player * 4 + target, kept(s.Controls[_player * 4 + target])) }
            : s with { Buttons = s.Buttons.With(buttons[target - 4], kept(s.Buttons[buttons[target - 4]])) });
        _drum?.Invoke(false);
        return true;
    }

    // An osu! library's row: the folder set, or (green, its path as the hint) the install found without one.
    private Row osuRow(string label, string library, string? folder, Func<string?, string?> find) =>
        new(label, 400, () => folderName(folder), 640, Enter: () => pick(library, folder ?? find(null)),
            Hint: problemOf(folder) ?? S(folder is null ? "service.folder.hint" : "service.folder.clear_hint"), Colour: folderColour(folder));

    // LIBRARIES: Delete on an osu! library clears its folder (the library is off).
    private bool clearLibrary(SdlKeyboardSnapshot pulses)
    {
        if (_menu.Page?.Tag is not Page.Libraries || _menu.Selection is not (1 or 2) || !pulses.IsDown(SdlKeyboardKey.Delete))
            return false;
        set(s => _menu.Selection == 1 ? s with { OsuFolder = null } : s with { OsuStableFolder = null });
        return true;
    }

    // A group of official libraries: how many, red when one of them was left out at startup.
    private Row groupRow(string label, Page page, IReadOnlyList<string> folders) =>
        new(label, 400, () => $"{folders.Count}", 640, Enter: () => open(page),
            Colour: folders.Any(folder => problemOf(folder) is not null) ? static () => OverlayMenu.Red : null);

    private IReadOnlyList<string> arcadeFolders() => [.. ArcadeSettings.Folders(_settings.StockFolders).Where(folder => !isWii(folder))];

    private IReadOnlyList<string> wiiFolders() => [.. ArcadeSettings.Folders(_settings.StockFolders).Where(isWii)];

    // A Wii or Wii U disc among the releases; remembered, as the rows are built every frame.
    private readonly Dictionary<string, bool> _wii = new(StringComparer.Ordinal);

    private bool isWii(string folder) => _wii.TryGetValue(folder, out var wii) ? wii
        : _wii[folder] = Providers.Stock.WiiCatalogProvider.FindRoot(folder) is not null || Providers.Stock.WiiUCatalogProvider.FindRoot(folder) is not null;

    private static string folderName(string? path) =>
        path is null ? S("service.not_set") : upper(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
    private static int wrap(int value, int step, int min, int max) =>
        value + Math.Sign(step) > max ? min : value + Math.Sign(step) < min ? max : value + Math.Sign(step);

    private Row[] rowsFor(Page page, string section) => page switch
    {
        Page.Main =>
        [
            .. _home ? (Row[])[] : [new(S("service.coin_options"), Enter: () => open(Page.Coin), Opens: () => this.page(Page.Coin))],
            new(S("service.game_options"), Enter: () => open(Page.Game), Opens: () => this.page(Page.Game)),
            new(S("service.network_options"), Enter: () => open(Page.Network), Opens: () => this.page(Page.Network)),
            // SOUND: the volumes, the sound settings and the drum's sound test on one page (I/O TEST is in DRUM CONTROLS).
            new(upper(SoundSection), Enter: () => open(Page.Sound), Opens: () => this.page(Page.Sound)),
            // The rest of Waddamburo's settings, a page per section of the home settings.
            .. HomeMenu.Sections.Where(static section => section.Title != LanguageSection && section.Title != VolumeSection
                    && section.Title != SoundSection && section.Title != AdvancedAudioSection && section.Title != SongsSection && section.Title != GraphicsSection
                    && section.Title != HomeMenu.GreenSection)
                .Select(section => new Row(upper(section.Title), Enter: () => open(Page.Section, section.Title), Opens: () => this.page(Page.Section, section.Title))),
            // The skin's own settings: Taiko Green's on its frontend, else what the skin package declares.
            .. !_settings.WaddamburoFrontend ? [new Row(upper(HomeMenu.GreenSection), Enter: () => open(Page.Section, HomeMenu.GreenSection), Opens: () => this.page(Page.Section, HomeMenu.GreenSection))]
                : Skin.Options.Count > 0 ? [new Row(upper(Skin.Name), Enter: () => open(Page.Skin), Opens: () => this.page(Page.Skin))] : (Row[])[],
            new(S("service.drum_controls"), Enter: () => open(Page.Drums), Opens: () => this.page(Page.Drums)),
            // A phone's libraries are its folders (Custom Songs, Arcade, Wii, Wii U): no folders to pick here.
            .. PlatformInfo.IsMobile ? (Row[])[] : [new(S("service.song_libraries"), Enter: () => open(Page.Libraries), Opens: () => this.page(Page.Libraries))],
            .. _home && _openDevices is { } openDevices ? [new Row(S("sync.devices"), Enter: openDevices)] : (Row[])[],
            .. _home ? (Row[])[] : [new(S("service.bookkeeping"), Enter: () => open(Page.Bookkeeping), Opens: () => this.page(Page.Bookkeeping))],
            new(S("service.others"), Enter: () => open(Page.Others), Opens: () => this.page(Page.Others), Cyan: true), // the language is there // the language is there
            new(S("service.exit"), Gap: true, Enter: close),
            .. _home ? (Row[])[] :
            [
                new(S("service.last_game_status"), 440),
                new(S("service.coin_use"), 460),
                new(S("service.left_credit"), 460, () => $"{_credits}", 610),
                new(S("service.use_credit"), 460, () => $"{_settings.CreditsOnePlayer}", 610),
            ],
        ],
        Page.Coin =>
        [
            new(S("service.coin_value"), Value: () => S("service.coin_value.value", _settings.CreditsPerCoin),
                Step: step => set(s => s with { CreditsPerCoin = wrap(s.CreditsPerCoin, step, 1, 9) }),
                IsDefault: () => _settings.CreditsPerCoin == Defaults.CreditsPerCoin),
            new(S("service.game_cost_one"), Value: () => S("service.credits.value", _settings.CreditsOnePlayer),
                Step: step => set(s => wrap(s.CreditsOnePlayer, step, 1, 9) is var cost
                    ? s with { CreditsOnePlayer = cost, CreditsTwoPlayers = Math.Max(cost, s.CreditsTwoPlayers) } : s),
                IsDefault: () => _settings.CreditsOnePlayer == Defaults.CreditsOnePlayer),
            // Two players never cost less than one (the settings file refuses it).
            new(S("service.game_cost_two"), Value: () => S("service.credits.value", _settings.CreditsTwoPlayers),
                Step: step => set(s => s with { CreditsTwoPlayers = wrap(s.CreditsTwoPlayers, step, s.CreditsOnePlayer, 9) }),
                IsDefault: () => _settings.CreditsTwoPlayers == Defaults.CreditsTwoPlayers),
            new(S("service.free_play"), Value: () => $"{{{S(_settings.FreePlay ? "service.on" : "service.off")}}}",
                Step: _ => set(s => s with { FreePlay = !s.FreePlay }), IsDefault: () => _settings.FreePlay == Defaults.FreePlay),
            new(S("service.exit"), Gap: true, Enter: _menu.Pop),
        ],
        Page.Game =>
        [
            .. _home ? (Row[])[] :
            [
                new(S("service.stages"), 400, () => S("service.stages.value", _settings.SongsPerSession), 800,
                    Step: step => set(s => s with { SongsPerSession = wrap(s.SongsPerSession, step, 1, 5) }),
                    IsDefault: () => _settings.SongsPerSession == Defaults.SongsPerSession),
            ],
            .. shared(SongsSection),
            new(S("service.lyrics"), 400, Enter: () => open(Page.Lyrics), Hint: S("service.lyrics.hint")),
            new(S("service.background_video"), 400, () => $"{{{S(_settings.BackgroundVideo switch
                {
                    BackgroundVideoMode.Off => "service.off",
                    BackgroundVideoMode.UnderLane => "service.background_video.under_lane",
                    _ => "service.on",
                })}}}", 800,
                Step: step => set(s => s with { BackgroundVideo = (BackgroundVideoMode)wrap((int)s.BackgroundVideo, step, 0, 2) }),
                IsDefault: () => _settings.BackgroundVideo == Defaults.BackgroundVideo, Hint: S("service.background_video.hint")),
            new(S("service.background_video_dim"), 400, () => $"{_settings.BackgroundVideoDim}%", 800,
                Step: step => set(s => s with { BackgroundVideoDim = Math.Clamp(s.BackgroundVideoDim + 10 * step, 0, 90) }),
                IsDefault: () => _settings.BackgroundVideoDim == Defaults.BackgroundVideoDim, Hint: S("service.background_video_dim.hint")),
            new(S("service.background_video_fps"), 400, () => $"{_settings.BackgroundVideoFps}", 800,
                Step: _ => set(s => s with { BackgroundVideoFps = s.BackgroundVideoFps >= 60 ? 30 : 60 }),
                IsDefault: () => _settings.BackgroundVideoFps == Defaults.BackgroundVideoFps, Hint: S("service.background_video_fps.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        // A song's lyrics (#45): on/off and their look, previewed over the menu while this page is open.
        Page.Lyrics =>
        [
            new(S("service.lyrics"), 400, () => $"{{{S(_settings.Lyrics ? "service.on" : "service.off")}}}", 800,
                Step: _ => set(s => s with { Lyrics = !s.Lyrics }), IsDefault: () => _settings.Lyrics == Defaults.Lyrics,
                Hint: S("service.lyrics.hint")),
            lyricsNumber("service.lyrics_x", static s => s.LyricsX, static (s, v) => s with { LyricsX = v }, -640, 640),
            lyricsNumber("service.lyrics_y", static s => s.LyricsY, static (s, v) => s with { LyricsY = v }, -700, 0),
            lyricsNumber("service.lyrics_scale", static s => s.LyricsScale, static (s, v) => s with { LyricsScale = v }, 50, 200, "%"),
            lyricsNumber("service.lyrics_red", static s => s.LyricsOutline >> 16 & 0xFF,
                static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0x00FFFF | v << 16 }, 0, 255),
            lyricsNumber("service.lyrics_green", static s => s.LyricsOutline >> 8 & 0xFF,
                static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0xFF00FF | v << 8 }, 0, 255),
            lyricsNumber("service.lyrics_blue", static s => s.LyricsOutline & 0xFF,
                static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0xFFFF00 | v }, 0, 255),
            lyricsNumber("service.lyrics_background", static s => s.LyricsBackground, static (s, v) => s with { LyricsBackground = v }, 0, 100, "%"),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Sound =>
        [
            .. shared(VolumeSection),
            .. shared(SoundSection),
            new(upper(AdvancedAudioSection), 400, Gap: true, Enter: () => open(Page.Section, AdvancedAudioSection),
                Hint: Strings.T("section.audio_advanced.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
            new(S("service.sound_test.note"), 400),
        ],
        Page.Io =>
        [
            .. Enumerable.Range(0, 8).Select(pad => new Row($"{pad / 4 + 1}P {PadNames[pad % 4]}",
                Value: () => (_down[pad] ? $"{{{S("service.on")}}} " : S("service.off") + " ") + _hits[pad].ToString(CultureInfo.InvariantCulture))),
            new(S("service.exit"), Gap: true, Enter: _menu.Pop),
        ],
        Page.Bookkeeping =>
        [
            new(S("service.power_on_time"), Value: () => time(book.PowerOnTicks), ValueX: 730),
            new(S("service.total_play_time"), Value: () => time(book.PlayTicks), ValueX: 730),
            new(S("service.average_play_time"), Value: () => time(book.PlayCount == 0 ? 0 : book.PlayTicks / book.PlayCount), ValueX: 730),
            new(S("service.play_on_ratio"), Value: () => string.Create(CultureInfo.InvariantCulture,
                $"{(book.PowerOnTicks == 0 ? 0 : 100d * book.PlayTicks / book.PowerOnTicks):0.0}%"), ValueX: 730),
            new(S("service.play_count"), Value: () => $"{book.PlayCount}", ValueX: 730),
            new(S("service.coin_count"), Value: () => $"{book.CoinCount}", ValueX: 730),
            new(S("service.free_play_count"), Value: () => $"{book.FreePlayCount}", ValueX: 730),
            new(S("service.power_on_count"), Value: () => $"{book.PowerOnCount}", ValueX: 730, Cyan: true),
            new(S("service.bookkeeping_initialize"), Gap: true, Enter: book.Reset),
            new(S("service.exit"), Enter: _menu.Pop),
        ],
        Page.Others =>
        [
            new(S("service.version"), 400, () => SelfUpdate.WindowTitle, 560, Cyan: true),
            // A phone build behind a release: the release page, where the new APK is (no updates in place there).
            .. Online.UpdateGate.Newer is not { } newer ? (Row[])[] :
            [
                new(S("service.download_update"), 400, () => $"{{{newer.Tag}}}", 560, Colour: static () => OverlayMenu.Yellow,
                    Enter: () => SdlApplication.OpenUrl(newer.Page), Hint: S("service.download_update.hint")),
            ],
            new(S("service.clock"), 400, () => DateTime.Now.ToString("yyyy/MM/dd ddd HH:mm:ss", CultureInfo.InvariantCulture).ToUpperInvariant(), 560, Cyan: true),
            .. shared(LanguageSection),
            .. _settings.WaddamburoFrontend ? HomeMenu.Installed.Where(skin => !skin.Compatible)
                .Select(skin => new Row(Strings.T("settings.skin.other", skin.Name), 400, Colour: static () => new RenderColor(.55f, .55f, .55f, 1))) : [],
            // The frontend: Taiko Green's screens, or Waddamburo's own (frontends.md). Restarts the game.
            // Without Green: its import instead (the game starts again into it); Green's frontend once it is there.
            .. ImportGreen is not null && !Boot.HasGreenData
                ? [new Row(S("service.import_green"), 400, Enter: confirmImport, Colour: static () => OverlayMenu.Green, Hint: S("service.import_green.hint"))]
                : (Row[])[],
            .. SwitchMode is null || !Boot.HasGreenData ? (Row[])[] :
            [
                new(S("service.frontend"), 400, () => $"{{{S(_settings.WaddamburoFrontend ? "service.frontend.waddamburo" : "service.frontend.green")}}}", 560,
                    Enter: confirmFrontend, Colour: static () => OverlayMenu.Green, Hint: S("service.frontend.hint")),
            ],
            // Waddamburo's frontend is home only: no arcade mode to switch to.
            .. SwitchMode is null || PlatformInfo.IsMobile || _settings.WaddamburoFrontend ? (Row[])[] :
            [
                new(S("service.game_mode"), 400, () => $"{{{S(_home ? "service.game_mode.home" : "service.game_mode.arcade")}}}", 560, Enter: confirmMode, Colour: static () => OverlayMenu.Green,
                    Hint: S("service.game_mode.hint")),
            ],
            .. Hosting.DesktopEntry.AppImage is null ? (Row[])[] :
            [
                new(S("service.desktop_entry"), 400, () => $"{{{S(Hosting.DesktopEntry.Installed ? "service.desktop_entry.added" : "service.desktop_entry.not_added")}}}", 560,
                    Enter: () => Hosting.DesktopEntry.Install(), Colour: static () => OverlayMenu.Green, Hint: S("service.desktop_entry.hint")),
            ],
            .. !PlatformInfo.IsSwitch ? (Row[])[] :
            [
                new(S("service.forwarder"), 400, () => $"{{{S(SwitchForwarder.Last switch
                    {
                        SwitchForwarder.Result.Made => "service.forwarder.made",
                        SwitchForwarder.Result.NoKeys => "service.forwarder.no_keys",
                        SwitchForwarder.Result.KeysIncomplete => "service.forwarder.keys_incomplete",
                        SwitchForwarder.Result.NroUnreadable => "service.forwarder.no_nro",
                        SwitchForwarder.Result.WriteFailed => "service.forwarder.write_failed",
                        _ => File.Exists(SwitchForwarder.NspPath) ? "service.forwarder.made" : "service.forwarder.not_made",
                    })}}}", 560, Enter: () => SwitchForwarder.Make(), Colour: static () => OverlayMenu.Green, Hint: S("service.forwarder.hint")),
            ],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        // DISPLAY takes the graphics settings too (one page for the picture).
        Page.Section =>
        [
            .. shared(section), .. section == DisplaySection ? shared(GraphicsSection) : [],
            // Green's timers (entry, Song Select, results): stopped, in home mode too.
            .. section == HomeMenu.GreenSection
                ? [new Row(S("service.timer_freeze"), 400, () => $"{{{S(_settings.TimerFreeze ? "service.on" : "service.off")}}}", 800,
                    Step: _ => set(s => s with { TimerFreeze = !s.TimerFreeze }), IsDefault: () => _settings.TimerFreeze == Defaults.TimerFreeze)] : (Row[])[],
            // Home: the home menu's calibration and texture bake (they show on its own pages).
            .. _home && _canCalibrate && section == TimingSection
                ? [new Row(upper(Strings.T("settings.calibrate")), 400, Gap: true, Enter: () => run(HomeMenuAction.Calibrate),
                    Hint: Strings.T("settings.calibrate.hint"))] : (Row[])[],
            .. _home && section == DisplaySection && !PlatformInfo.IsMobile
                ? [new Row(upper(Strings.T("settings.bake")), 400, Gap: true, Enter: () => run(HomeMenuAction.BakeTextures),
                    Hint: Strings.T("settings.bake.hint")),
                    new Row(upper(Strings.T("settings.benchmark")), 400, Enter: () => run(HomeMenuAction.RunBenchmark),
                    Hint: Strings.T("settings.benchmark.hint"))] : (Row[])[],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Skin =>
        [
            .. Skin.Options.Select(option => new Row(upper(option.Label), 400, () => $"{{{upper(option.Show(Skin.Get(option.Key)!))}}}", 800,
                step => Skin.Set(option, option.Stepped(Skin.Get(option.Key)!, step)),
                () => System.Text.Json.Nodes.JsonNode.DeepEquals(Skin.Get(option.Key), option.Default), Hint: option.Hint)),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Network =>
        [
            new(S("service.server"), 400, () => _settings.Server is { } server ? server.ToString().ToUpperInvariant() : S("service.not_set"), 640, Cyan: true),
            .. _home ? (Row[])[] :
            [
                new(S("service.cabinet_id"), 400, () => Online.CabinetPairing.CabinetId.ToUpperInvariant(), 640, Cyan: true),
                new(S("service.cabinet_token"), 400, () => S(_settings.CabinetToken is null ? "service.not_set" : "service.set"), 640, Cyan: true),
            ],
            new(S("service.status"), 400, () => $"{{{linkText()}}}", 640, Gap: true, Colour: linkColour),
            new(S("service.last_check"), 400, () => Health?.LastCheck is { } at
                ? S("service.last_check.value", at.ToString("HH:mm:ss", CultureInfo.InvariantCulture), (int)(DateTime.Now - at).TotalSeconds) : "-", 640),
            new(S("service.response_time"), 400, () => Health?.RoundTrip is { } trip
                ? string.Create(CultureInfo.InvariantCulture, $"{(int)trip.TotalMilliseconds} MS") : "-", 640),
            new(S("service.test_connection"), 400, Gap: true, Enter: () => Health?.CheckNow(),
                Hint: S(_home ? "service.test_connection.hint.home" : "service.test_connection.hint.arcade")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Drums =>
        [
            new(title(Page.Controller), 400, Enter: () => open(Page.Controller)),
            new(title(Page.Pads), 400, Enter: () => open(Page.Pads)),
            new(title(Page.Buttons), 400, Enter: () => open(Page.Buttons)),
            .. PlatformInfo.IsMobile ? [new Row(title(Page.Touch), 400, Enter: () => open(Page.Touch))] : (Row[])[],
            new(S("service.io_test"), 400, Enter: () => open(Page.Io)),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Controller =>
        [
            new(S("service.controller_menus"), 400,
                () => $"{{{S(_settings.PadMenusAsDrum ? "service.controller_menus.drum" : "service.controller_menus.gamepad")}}}", 640,
                Step: _ => set(s => s with { PadMenusAsDrum = !s.PadMenusAsDrum }),
                IsDefault: () => _settings.PadMenusAsDrum == Defaults.PadMenusAsDrum, Hint: S("service.controller_menus.hint")),
            new(S("service.vibration"), 400, () => $"{{{S(_settings.ControllerVibration switch
                {
                    ControllerVibration.Off => "service.off",
                    ControllerVibration.AllNotes => "service.vibration.all_notes",
                    ControllerVibration.EveryHit => "service.vibration.every_hit",
                    _ => "service.vibration.big_notes",
                })}}}", 640,
                Step: step => set(s => s with { ControllerVibration = (ControllerVibration)wrap((int)s.ControllerVibration, step, 0, 3) }),
                IsDefault: () => _settings.ControllerVibration == Defaults.ControllerVibration, Gap: true, Hint: S("service.vibration.hint")),
            new(S("service.first_controller"), 400, () => $"{{{(_settings.FirstControllerP2 ? 2 : 1)}P}}", 640,
                Step: _ => set(s => s with { FirstControllerP2 = !s.FirstControllerP2 }),
                IsDefault: () => _settings.FirstControllerP2 == Defaults.FirstControllerP2, Hint: S("service.first_controller.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Pads =>
        [
            new(S("service.player"), 400, () => $"{{{_player + 1}P}}", 640, _ => _player = 1 - _player, () => true),
            deviceRow(),
            new(S("service.set_up_all_pads"), 400, Gap: true, Enter: () => { _menu.Selection = FirstPadRow; listen(4); },
                Hint: S("service.set_up_all_pads.hint")),
            .. PadNames.SelectMany((name, pad) => new Row[] {
                bindingRow(name, pad), new("", 400, () => padValue(pad, line: 1), 640),
            }),
            new(S("service.reset_to_default"), 400, Enter: () => set(s => s with { Controls = ControlBindings.Reset(s.Controls, _player, _device) }),
                Hint: S("service.reset_to_default.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Buttons =>
        [
            deviceRow(),
            .. buttonNames.Select((name, index) => bindingRow(name, index + 4)),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Touch =>
        [
            new(S("settings.touch_drum"), 400, () => $"{{{S(_settings.TouchDrum switch
                {
                    TouchDrumMode.On => "service.on",
                    TouchDrumMode.Off => "service.off",
                    _ => "service.auto",
                })}}}", 640,
                Step: step => set(s => s with { TouchDrum = (TouchDrumMode)wrap((int)s.TouchDrum, step, 0, 2) }),
                IsDefault: () => _settings.TouchDrum == Defaults.TouchDrum, Hint: S("settings.touch_drum.hint")),
            new(S("settings.touch_drum_layout"), 400, () => $"{{{S(_settings.TouchDrumLayout == TouchDrumLayout.Split
                    ? "settings.touch_drum_layout.split" : "settings.touch_drum_layout.single")}}}", 640,
                Step: step => set(s => s with { TouchDrumLayout = (TouchDrumLayout)wrap((int)s.TouchDrumLayout, step, 0, 1) }),
                IsDefault: () => _settings.TouchDrumLayout == Defaults.TouchDrumLayout, Hint: S("settings.touch_drum_layout.hint")),
            .. _settings.TouchDrumLayout == TouchDrumLayout.Whole ? (Row[])
            [
                new(S("settings.touch_drum_size"), 400, () => $"{_settings.TouchDrumSize}%", 640,
                    Step: step => set(s => s with { TouchDrumSize = Math.Clamp(s.TouchDrumSize + 10 * step, 50, 150) }),
                    IsDefault: () => _settings.TouchDrumSize == Defaults.TouchDrumSize, Hint: S("settings.touch_drum_size.hint")),
            ] :
            [
                new(S("settings.touch_drum_edit"), 400, Enter: editTouchDrum, Hint: S("settings.touch_drum_edit.hint")),
                new(S("settings.touch_drum_reset"), 400, Enter: () => set(s => s with
                {
                    TouchDonLeft = Defaults.TouchDonLeft,
                    TouchDonRight = Defaults.TouchDonRight,
                }), Hint: S("settings.touch_drum_reset.hint")),
            ],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Libraries =>
        [
            new(S("service.tja_songs"), 400, () => folderName(_settings.TjaFolder ?? _defaultTja), 640,
                Enter: () => pick("tja", _settings.TjaFolder ?? _defaultTja),
                Hint: problemOf(_settings.TjaFolder ?? _defaultTja) ?? S("service.folder.hint"), Colour: folderColour(_settings.TjaFolder ?? _defaultTja)),
            // Rows 1 and 2: clearLibrary.
            osuRow(S("service.osu_songs"), "osu", _settings.OsuFolder, Providers.OsuLazer.OsuLazerCatalogProvider.FindDataFolder),
            osuRow(S("service.osu_stable_songs"), "osu-stable", _settings.OsuStableFolder, Providers.OsuLazer.OsuLazerCatalogProvider.FindStableFolder),
            // The official libraries, each on its own page (a list of every release no longer fits one).
            new(S("service.official_songs"), 400, Gap: true),
            groupRow(S("service.arcade_releases"), Page.Releases, arcadeFolders()),
            groupRow(S("service.wii_releases"), Page.WiiReleases, wiiFolders()),
            groupRow(S("service.nijiiro_installs"), Page.NijiiroInstalls, ArcadeSettings.Folders(_settings.NijiiroFolder)),
            new(S("service.add_official"), 400, Enter: () => pick("official", null),
                Hint: S("service.add_official.hint")),
            new(S("service.rehash"), 400, Gap: true, Enter: () => _rehash?.Invoke(),
                Hint: S("service.rehash.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Releases or Page.WiiReleases =>
        [
            .. (page == Page.Releases ? arcadeFolders() : wiiFolders()).Select(folder => new Row(S("service.release").Trim(), 400, () => folderName(folder), 640,
                Enter: () => set(s => s with { StockFolders = ArcadeSettings.JoinFolders(ArcadeSettings.Folders(s.StockFolders).Where(f => f != folder)) }),
                Hint: problemOf(folder) ?? S("service.remove.hint"), Colour: folderColour(folder))),
            new(S("service.add_official"), 400, Gap: true, Enter: () => pick("official", null), Hint: S("service.add_official.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.NijiiroInstalls =>
        [
            .. ArcadeSettings.Folders(_settings.NijiiroFolder).Select(folder => new Row(S("service.nijiiro").Trim(), 400, () => folderName(folder), 640,
                Enter: () => set(s => s with { NijiiroFolder = ArcadeSettings.JoinFolders(ArcadeSettings.Folders(s.NijiiroFolder).Where(f => f != folder)) }),
                Hint: problemOf(folder) ?? S("service.remove.hint"), Colour: folderColour(folder))),
            new(S("service.add_official"), 400, Gap: true, Enter: () => pick("official", null), Hint: S("service.add_official.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        _ => [],
    };

    // ponytail: the cabinet's upper case is the built-in look's (OverlayMenu draws labels, values and titles upper
    // case); the words stay as written for a skin's menu.
    private static string upper(string text) => text;

    // The menu's own words (Languages/*.json, service.*).
    private static string S(string key) => Strings.T(key);

    private static string S(string key, params object?[] values) => Strings.T(key, values);

    // The link as the last check found it: green online, yellow for what the cabinet can fix (its token), red when the
    // server can't be reached.
    private string linkText() => Health is not { } health ? S("service.link.offline") : health.State switch
    {
        Online.LinkState.Checking => S("service.link.checking"),
        Online.LinkState.Online => S(_settings.Home ? "service.link.online" : "service.link.online_cabinet"),
        Online.LinkState.NoInternet => S("service.link.no_internet"),
        Online.LinkState.Unreachable => S("service.link.unreachable"),
        Online.LinkState.Timeout => S("service.link.timeout"),
        Online.LinkState.ServerError => S("service.link.server_error", health.StatusCode),
        Online.LinkState.NoToken => S("service.link.no_token"),
        _ => S("service.link.unauthorized"),
    };

    // A LYRICS number: the arrows step it within its range, green at its default.
    private Row lyricsNumber(string key, Func<ArcadeSettings, int> get, Func<ArcadeSettings, int, ArcadeSettings> with,
        int minimum, int maximum, string unit = "") =>
        new(S(key), 400, () => $"{{{get(_settings).ToString(CultureInfo.InvariantCulture)}{unit}}}", 800,
            Step: step => set(s => with(s, Math.Clamp(get(s) + step, minimum, maximum))),
            IsDefault: () => get(_settings) == get(Defaults), Hint: S(key + ".hint"));

    private RenderColor linkColour() => Health?.IconType switch { 0 => OverlayMenu.Green, 2 => OverlayMenu.Red, _ => OverlayMenu.Yellow };

    // A section of the home settings as service rows: shown ones only, stepped within their range; green at the
    // value a fresh settings file has.
    private IEnumerable<Row> shared(string section) => HomeMenu.Sections.Where(entry => entry.Title == section)
        .SelectMany(static entry => entry.Settings)
        .Where(setting => setting.Shown?.Invoke(_settings) ?? true)
        .Select(setting => new Row(upper(setting.Label), 400, () => $"{{{upper(setting.Show(_settings))}}}", 800,
            step => set(s => setting.Set(s, Math.Clamp(setting.Step(setting.Get(s), step), setting.Minimum, setting.Maximum))),
            () => setting.Get(_settings) == setting.Get(Defaults), Hint: setting.Hint));

    private static readonly string[] PadNames = [S("service.pad.ka_left"), S("service.pad.don_left"), S("service.pad.don_right"), S("service.pad.ka_right")];
    private static readonly string[] Prompts = [S("service.prompt.key"), S("service.prompt.button"), S("service.prompt.pad")];

    // H:MM'SS, as the cabinet counts its hours.
    private static string time(long ticks)
    {
        var span = TimeSpan.FromSeconds(ticks / 60d);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}'{span.Seconds:00}");
    }

    private static string title(Page page) => page switch
    {
        Page.Main => S("service.menu"),
        Page.Coin => S("service.coin_options"),
        Page.Game => S("service.game_options"),
        Page.Sound => upper(SoundSection),
        Page.Io => S("service.io_test"),
        Page.Bookkeeping => S("service.bookkeeping"),
        Page.Others => S("service.others"),
        Page.Network => S("service.network_options"),
        Page.Lyrics => S("service.lyrics"),
        Page.Drums => S("service.drum_controls"),
        Page.Controller => S("service.device.controller"),
        Page.Pads => S("service.pad_bindings"),
        Page.Buttons => S("service.button_bindings"),
        Page.Touch => S("settings.touch_drum"),
        Page.Libraries => S("service.song_libraries"),
        Page.Releases => S("service.arcade_releases"),
        Page.WiiReleases => S("service.wii_releases"),
        Page.NijiiroInstalls => S("service.nijiiro_installs"),
        _ => "",
    };

    /// <summary>The menu as it stands (what a skin's menu movie draws).</summary>
    public OverlayMenu Menu => _menu;

    public void Dispose() => _menu.Dispose();
}
