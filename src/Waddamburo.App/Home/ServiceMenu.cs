using Page = Waddamburo.App.Home.SettingsPage;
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

    /// <summary>The settings to preview the lyrics with while the LYRICS page is open, else null.</summary>
    public ArcadeSettings? LyricsPreview => _menu.IsOpen && _menu.Page?.Tag is Page.Lyrics ? _settings : null;

    /// <summary>The skin's options.</summary>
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
    private readonly string[] _devices = [S("service.device.keyboard"), S("service.device.controller"), S("service.device.midi")];

    private int _tick;
    private ArcadeSettings _settings = Defaults;
    private ArcadeSettings _original = Defaults;
    public Action<ArcadeSettings, Action<bool>>? PreviewDisplay { get; init; }

    internal static ArcadeSettings WithMode(ArcadeSettings settings, ArcadeSettings mode) => settings with
    {
        Fullscreen = mode.Fullscreen, ExclusiveFullscreen = mode.ExclusiveFullscreen,
        FullscreenWidth = mode.FullscreenWidth, FullscreenHeight = mode.FullscreenHeight, RefreshRate = mode.RefreshRate,
    };
    private int _credits;
    private readonly int[] _hits = new int[8];
    private readonly bool[] _down = new bool[8];
    private Action<bool>? _drum;
    private Action<ArcadeSettings>? _exit;

    public bool IsOpen => _menu.IsOpen;

    /// <summary>
    /// SYSTEM's GAME MODE, once confirmed: saves the settings with the other mode and restarts the game (null: the row is
    /// hidden, the settings can't be saved).
    /// </summary>
    public Action<ArcadeSettings>? SwitchMode { get; init; }

    /// <summary>The texture bake, started or already running (null: no upscaler).</summary>
    public Func<Presentation.TextureBake?>? StartBake { get; init; }

    /// <summary>Without Taiko Green: start the game again into its import (<see cref="Boot.ImportGreenArgument"/>).</summary>
    /// <remarks>True: there is a whole Green already, which stays until the new one is whole.</remarks>
    public Action<bool>? ImportGreen { get; init; }

    /// <summary>Start the game again into a frontend module's own import (<see cref="Boot.ImportGameArgument"/>), with the
    /// folder picked as a library of songs, if it is for one.</summary>
    public Action<FrontendKind, string?>? ImportGame { get; init; }

    /// <summary>A pad or button is waiting for its input (every key is that input then, Backspace too).</summary>
    public bool Listening => IsOpen && (_listening || _typing is not null);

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
        // Read again each time: a device plugged in since shows (the output switches without a restart).
        if (OperatingSystem.IsWindows())
        {
            SettingsCatalog.DisplayModes = application.FullscreenModes();
            SettingsCatalog.NativeResolution = application.DesktopResolution;
        }
        SettingsCatalog.AudioDevices = Waddamburo.Platform.Sdl.Media.SdlAudioDevice.PlaybackDeviceNames();
        if (OperatingSystem.IsLinux())
            SettingsCatalog.AlsaDevices = Waddamburo.Platform.Sdl.Media.AlsaOutput.PlaybackDevices();
        if (!Waddamburo.Platform.Sdl.PlatformInfo.IsMobile && !Waddamburo.Platform.Sdl.PlatformInfo.IsSwitch)
            SettingsCatalog.SerialPorts = Online.BanapassReader.PortNames();
        SettingsCatalog.AsioDrivers = OperatingSystem.IsWindows() ? Waddamburo.Platform.Sdl.Media.AsioOutput.DriverNames() : [];
        (_credits, _drum, _exit, _apply, _rehash, _defaultTja, _command) = (credits, drum, exit, apply, rehash, defaultTja, command);
        var root = Root(settings, canCalibrate, openDevices);
        (_listening, _picking) = (false, null);
        Array.Clear(_hits);
        // Home: the menus' ka and don as the cursor moves and picks.
        _menu.Sound = _home ? drum : null;
        // A skin's menu may ask for every section at once (home only: the cabinet's menu is the cabinet's).
        _menu.Open(sidebar && _home ? OverlayMenu.Flatten(root) : root, _home);
        Console.WriteLine($"Service menu opened ({credits} credit(s) dropped).");
    }

    /// <summary>
    /// One tick: <paramref name="pulses"/> the keys that went down, <paramref name="held"/> those held; <paramref name="escape"/>
    /// goes back: out of a value, then the page, then the menu (Escape or Backspace in the cabinet's).
    /// </summary>
    public void Tick(SdlKeyboardSnapshot pulses, SdlKeyboardSnapshot held, bool escape = false)
    {
        _tick++;
        if (_picking is { } library && SdlApplication.TryTakePickedFolder(out var folder))
        {
            _picking = null;
            picked(library, folder);
        }
        if (_archives.TryDequeue(out var archive))
            addSongs(archive);
        if (_listening)
        {
            listening();
            return;
        }
        if (_typing is not null)
        {
            typing(pulses, escape);
            return;
        }
        if (_touchEditing)
        {
            if (escape || pulses.IsDown(SdlKeyboardKey.Escape))
                TouchDrum.Editing = false;
            // Kept while editing: once the back button ends it, the frame puts the saved circles back before this tick.
            if (TouchDrum.Editing)
                _edited = [TouchDrum.Dons[0], TouchDrum.Dons[1]];
            else
            {
                _touchEditing = false;
                set(s => s with { TouchDonLeft = _edited[0], TouchDonRight = _edited[1] });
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
        _menu.Tick(pulses, held, escape);
    }

    public RenderFrame Frame() => _menu.Frame();

    /// <summary>The menu's quads (home mode: over the game, which the renderer frosts).</summary>
    public List<RenderQuad> Quads() => _touchEditing ? [] : _menu.Quads();

    // Edit Touch Drums: the menu steps aside and touches (or the mouse) move the split circles; back saves them.
    private void editTouchDrum()
    {
        TouchDrum.Dons = _edited = [_settings.TouchDonLeft, _settings.TouchDonRight];
        TouchDrum.Editing = _touchEditing = true;
    }

    private bool _touchEditing;
    private (float X, float Y, float R)[] _edited = [];

    /// <summary>The split touch drum's circles are being moved (GameShell draws them instead of the menu).</summary>
    public bool EditingTouchDrum => _touchEditing;

    // Build the navigation tree independently of device discovery and rendering.
    internal OverlayPage Root(ArcadeSettings settings, bool canCalibrate = false, Action? openDevices = null)
    {
        _original = settings;
        (_settings, _home, _canCalibrate, _openDevices) = (settings, settings.Home, canCalibrate, openDevices);
        return page(Page.Main);
    }

    private void open(Page page) => _menu.Push(this.page(page));

    // A page of this menu: its title and rows, the header where its values have defaults, the drum tests, and the main
    // page's Escape (home: the menu closes, as EXIT).
    private OverlayPage page(Page page) => new(
        () => title(page),
        () => rowsFor(page),
        Defaults: page is not (Page.Main or Page.Io or Page.Bookkeeping or Page.Connection or Page.Pads
            or Page.Buttons or Page.AddSongs or Page.TjaFolders or Page.Releases or Page.WiiReleases or Page.GreenGame or Page.NijiiroInstalls),
        // I/O TEST tests the drum, so it doesn't move there; SOUND TEST is driven by it (each move a ka, each pick a don).
        DrumTest: page is Page.Io,
        Back: page == Page.Main ? close : null,
        Tag: page,
        // The main list keeps its left edge, as the cabinet's; the other pages centre their block.
        Fixed: page == Page.Main);

    private void close() => finish(() => _exit?.Invoke(_settings));

    private void finish(Action after)
    {
        var previous = WithMode(_settings, _original);
        if (previous != _settings && PreviewDisplay is { } preview)
            preview(_settings, complete);
        else
            complete(true);

        void complete(bool keep)
        {
            if (!keep) _settings = previous;
            _menu.Close();
            _apply?.Invoke(_settings);
            after();
        }
    }

    /// <summary>A frontend as the menu names it.</summary>
    internal static string FrontendName(FrontendKind kind) => S(kind switch
    {
        FrontendKind.Green => "service.frontend.green",
        FrontendKind.Nijiiro => "service.frontend.nijiiro",
        _ => "service.frontend.waddamburo",
    });

    private void chooseFrontend() => _menu.Push(new OverlayPage(
        () => S("service.frontend"),
        () =>
        [
            .. Frontends.FrontendModules.All.Where(static module => module.Offered).Select(module => frontendRow(module.Kind)),
            frontendRow(FrontendKind.Waddamburo),
            new(S("service.exit"), Gap: true, Enter: _menu.Pop),
        ]));

    private Row frontendRow(FrontendKind kind) => kind == _settings.Frontend
        ? new(FrontendName(kind), Cyan: true)
        : new(FrontendName(kind), Enter: () => confirmFrontend(kind));

    private void confirmFrontend(FrontendKind kind)
    {
        if (Frontends.FrontendModules.For(kind)?.Problem(_settings, full: true) is { } problem)
        {
            _menu.Push(new OverlayPage(() => FrontendName(kind), () => [.. importRows(Frontends.FrontendModules.For(kind)!), new(S("service.exit"), Enter: _menu.Pop)],
                Centred: true, Body: () => [(problem, OverlayMenu.White)]));
            return;
        }
        _menu.Push(new OverlayPage(
            () => S(kind switch
            {
                FrontendKind.Green => "service.switch_to_green",
                FrontendKind.Nijiiro => "service.switch_to_nijiiro",
                _ => "service.switch_to_waddamburo",
            }),
            () =>
            [
                new(S("service.switch.confirm"), Cyan: true),
                new(S("service.no"), Gap: true, Enter: _menu.Pop),
                new(S("service.yes"), Enter: () => finish(() => SwitchMode?.Invoke(_settings with { Frontend = kind }))),
            ]));
    }

    private void confirmImport(string title, Action import) => _menu.Push(new OverlayPage(
        () => title,
        () =>
        [
            new(S("service.import_green.confirm"), Cyan: true),
            new(S("service.no"), Gap: true, Enter: _menu.Pop),
            new(S("service.yes"), Enter: () =>
            {
                _menu.Close();
                import();
            }),
        ]));

    private void confirmMode() => _menu.Push(new OverlayPage(
        () => S(_home ? "service.switch_to_arcade" : "service.switch_to_home"),
        () =>
        [
            new(S("service.switch.confirm"), Cyan: true),
            // The only way back here on a phone, and it has no button.
            .. _home && PlatformInfo.IsMobile ? [new(S("service.switch.swipe"), Cyan: true)] : (Row[])[],
            new(S("service.no"), Gap: true, Enter: _menu.Pop),
            new(S("service.yes"), Enter: () =>
            {
                finish(() => SwitchMode?.Invoke(_settings with { Home = !_home }));
            }),
        ]));

    // The cabinet's bake page, over this menu: stopped first, then left (home shows it in the pause menu).
    private void bake()
    {
        if (StartBake?.Invoke() is not { } bake)
            return;
        void back()
        {
            if (bake.Running)
                bake.Stop();
            else
                _menu.Pop();
        }
        _menu.Push(new OverlayPage(() => S("menu.title.bake"),
            () => [new(S(bake.Running ? "menu.stop" : "menu.back"), Enter: back)],
            Centred: true, Message: () => HomeControls.BakeMessage(bake), Back: back));
    }

    // Home: a row that starts something of the home menu's; the menu closes for it.
    private void run(HomeMenuAction action)
    {
        finish(() =>
        {
            _exit?.Invoke(_settings);
            _command?.Invoke(action);
        });
    }

    // BANAPASS CARDS: the drum whose card number is being typed; a number is 20 digits, whatever is between them.
    private const int CardDigits = 20;
    private int? _typing;
    private readonly OverlayTextField _card = new(CardDigits, static letter => char.IsAsciiDigit(letter) ? letter : null);

    private void typeCard(int drum)
    {
        _typing = drum;
        _card.Set((drum == 0 ? _settings.Card1P : _settings.Card2P) ?? "");
        application.TakeTypedText();
        application.StartTextInput();
    }

    // Enter keeps a whole number (none: the card is removed), Escape what was there.
    private void typing(SdlKeyboardSnapshot pulses, bool escape)
    {
        _menu.Tick(SdlKeyboardSnapshot.Empty, SdlKeyboardSnapshot.Empty, false); // the blink only
        escape |= pulses.IsDown(SdlKeyboardKey.Escape);
        if (!escape)
        {
            _card.Edit(application.TakeTypedText(), pulses);
            if (_card.OpenSystemKeyboard(application, S("service.card_number"), pulses)
                || !pulses.IsDown(SdlKeyboardKey.Enter) || _card.Text.Length is not (0 or CardDigits))
                return;
            var number = _card.Text.Length == 0 ? null : _card.Text;
            set(s => _typing == 0 ? s with { Card1P = number } : s with { Card2P = number });
            _drum?.Invoke(true);
        }
        _typing = null;
        application.StopTextInput();
    }

    // The number whole only while it is typed: anyone who reads it can play on the card.
    private Row cardRow(int drum) => new(S("service.card_number"), 400,
        () => _typing == drum ? _card.Shown(typing: true)
            : (drum == 0 ? _settings.Card1P : _settings.Card2P) is { Length: > 4 } number ? $"**** {number[^4..]}" : S("service.not_set"), 640,
        Enter: () => typeCard(drum),
        Hint: _typing == drum ? S("service.card_number.typing", _card.Text.Length, CardDigits) : S("service.card_number.hint"));

    private void set(Func<ArcadeSettings, ArcadeSettings> change)
    {
        _settings = change(_settings);
        _apply?.Invoke(WithMode(_settings, _original));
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
                : s with { Buttons = ControlBindings.BindButton(s.Buttons, target - 4, captured) });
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
        if (PlatformInfo.IsSwitch) // no system folder picker: the SD card's folders on the menu
        {
            Sync.SetupScreen.BrowseFolders(_menu, "/", folder => picked(library, folder));
            return;
        }
        _picking = library;
        application.PickFolder(start);
    }

    private void picked(string library, string folder) => set(s => library switch
    {
        "tja" => HomeControls.AddTjaFolder(s, folder, _defaultTja, _menu.Alert),
        "osu" => s with { OsuFolder = folder },
        "osu-stable" => s with { OsuStableFolder = folder },
        _ => HomeControls.AddOfficialFolder(s, folder, _menu.Alert, guide(folder)),
    });

    // The coin switch's place in ArcadeSettings.Buttons (the service switch's follows).
    private const int CoinButton = 7, ScreenshotButton = 9, CardButton = 10;

    // The buttons on DRUM CONTROLS (indexes in ArcadeSettings.Buttons): a cabinet's coin and service switches; at home
    // the buttons beside the drum.
    private int[] buttons => _home ? [.. Enumerable.Range(0, CoinButton), ScreenshotButton] : [CoinButton, CoinButton + 1, ScreenshotButton];

    private string[] buttonNames => _home ? [.. HomeMenu.ButtonLabels.Select(static name => Strings.T(name.Label))] : [S("service.button.coin"), S("service.button.service"), S("service.button.screenshot")];

    private const int FirstPadRow = 3; // Player, Device, Set Up All Pads
    // The selected row's binding: a drum pad (0-3), or a button's place in ArcadeSettings.Buttons + 4; -1: none.
    private int selectedBinding => _menu.Page?.Tag switch
    {
        Page.Pads when _menu.Selection - FirstPadRow is >= 0 and < 4 => _menu.Selection - FirstPadRow,
        Page.Buttons when _menu.Selection >= 1 && _menu.Selection <= buttons.Length => buttons[_menu.Selection - 1] + 4,
        // Device, then each drum's number and key.
        Page.BanapassCards when _menu.Selection is 2 or 4 => CardButton + _menu.Selection / 2 - 1 + 4,
        _ => -1,
    };

    private Row deviceRow() =>
        new(S("service.device"), 400, () => $"{{{_devices[_device]}}}", 640, step => _device = wrap(_device, step, 0, PlatformInfo.IsMobile ? 1 : 2), () => true);

    private Row bindingRow(string name, int pad, string? hint = null) => new(name, 400,
        () => _listening && selectedBinding == pad ? (_tick / 18 % 2 == 0 ? _prompts[_device] : "") : padValue(pad), 640,
        Enter: () => listen(0), Hint: hint ?? S("service.pad.hint"));

    // A pad's (0-3) or a button's (4 on, see selectedBinding) inputs on the shown device, by name.
    // line: a drum pad's second line, its inputs after the first four.
    private string padValue(int pad, int line = 0)
    {
        var names = ControlBindings.Inputs(pad < 4 ? _settings.Controls[_player * 4 + pad] : _settings.Buttons[pad - 4])
            .Where(token => ControlBindings.OnDevice(token, _device)).Select(ControlBindings.Describe).ToArray();
        if (line == 1)
            // Controllers and MIDI take any number: past the eighth, how many more.
            return string.Join(" / ", names.Skip(4).Take(4)) + (names.Length > 8 ? $" +{names.Length - 8}" : "");
        // A line has room for about four; the buttons have no second line.
        return names.Length == 0 ? S("service.not_set")
            : string.Join(" / ", names.Take(4)) + (pad >= 4 && names.Length > 4 ? $" +{names.Length - 4}" : "");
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
            : s with { Buttons = s.Buttons.With(target - 4, kept(s.Buttons[target - 4])) });
        _drum?.Invoke(false);
        return true;
    }

    // An osu! library's row: the folder set, or (green, its path as the hint) the install found without one.
    private Row osuRow(string label, string library, string? folder, Func<string?, string?> find) =>
        new(label, 400, () => folderName(folder), 640, Enter: () => pick(library, folder ?? find(null)),
            Hint: problemOf(folder) ?? S(folder is null ? "service.folder.hint" : "service.folder.clear_hint"), Colour: folderColour(folder),
            Clear: () => set(s => library == "osu" ? s with { OsuFolder = null } : s with { OsuStableFolder = null }));

    // LIBRARIES: Delete on an osu! library clears its folder (the library is off).
    private bool clearLibrary(SdlKeyboardSnapshot pulses)
    {
        if (!pulses.IsDown(SdlKeyboardKey.Delete) || _menu.Page is not { } current ||
            current.Rows().Where(row => row.Selectable).ElementAtOrDefault(_menu.Selection)?.Clear is not { } clear)
            return false;
        clear();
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
        path is null ? S("service.not_set") : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
    private static int wrap(int value, int step, int min, int max) =>
        value + Math.Sign(step) > max ? min : value + Math.Sign(step) < min ? max : value + Math.Sign(step);

    private Row[] rowsFor(Page page) => page switch
    {
        Page.Main =>
        [
            link(Page.General) with { Cyan = true },
            link(Page.Game),
            link(Page.Drums),
            link(Page.Sound),
            link(Page.Display),
            .. _settings.WaddamburoFrontend ? [link(Page.Skin)] : Frontends.Frontend.For(_settings).Layouts ? [link(Page.Visuals)] : (Row[])[],
            link(Page.Libraries),
            link(Page.Network),
            .. _home ? (Row[])[] : [link(Page.Coin), link(Page.Bookkeeping)],
            .. SettingsCatalog.Any(Page.Developer, _settings) ? [link(Page.Developer)] : (Row[])[],
            new(S("service.exit"), Gap: true, Enter: close),
            .. _home ? (Row[])[] :
            [
                new(S("service.last_game_status"), 440),
                new(S("service.coin_use"), 460),
                new(S("service.left_credit"), 460, () => $"{_credits}", 610),
                new(S("service.use_credit"), 460, () => $"{_settings.CreditsOnePlayer}", 610),
            ],
        ],
        Page.General =>
        [
            .. options(page),
            new(S("service.version"), 400, () => SelfUpdate.WindowTitle, 560, Gap: true, Cyan: true),
            // A phone build behind a release: the release page, where the new APK is (no updates in place there).
            .. Online.UpdateGate.Newer is not { } newer ? (Row[])[] :
            [
                new(S("service.download_update"), 400, () => $"{{{newer.Tag}}}", 560, Colour: static () => OverlayMenu.Yellow,
                    Enter: () => SdlApplication.OpenUrl(newer.Page), Hint: S("service.download_update.hint")),
            ],
            new(S("service.clock"), 400, () => DateTime.Now.ToString("yyyy/MM/dd ddd HH:mm:ss", CultureInfo.InvariantCulture).ToUpperInvariant(), 560, Cyan: true),
            // A phone's files (custom songs, screenshots, config.cfg, logs) in the system's file screen, which MIUI and others hide.
            .. gameFiles(),
            // The frontend: Taiko Green's screens, Nijiiro's, or Waddamburo's own (frontends.md). Restarts the game.
            .. SwitchMode is null ? (Row[])[] :
            [
                new(S("service.frontend"), 400, () => $"{{{FrontendName(_settings.Frontend)}}}", 560,
                    Enter: chooseFrontend, Colour: static () => OverlayMenu.Green, Hint: S("service.frontend.hint")),
            ],
            // Waddamburo's frontend is home only: no arcade mode to switch to.
            .. SwitchMode is null || _settings.WaddamburoFrontend ? (Row[])[] :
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
        Page.Coin =>
        [
            .. options(page),
            submenu(Page.Cards, "section.cards.hint"),
            new(S("service.exit"), Gap: true, Enter: _menu.Pop),
        ],
        Page.Game =>
        [
            .. options(page),
            .. _home && _canCalibrate
                ? [new Row(Strings.T("settings.calibrate"), 400, Enter: () => run(HomeMenuAction.Calibrate),
                    Hint: Strings.T("settings.calibrate.hint"))] : (Row[])[],
            // What shows during a song is with a game's visuals; Waddamburo's Skin page is the skin's own.
            .. Frontends.Frontend.For(_settings).Layouts ? [] : songVisuals(),
            .. _settings.WaddamburoFrontend || !SettingsCatalog.Any(Page.SongSelect, _settings) ? (Row[])[] : [submenu(Page.SongSelect, "section.song_select.hint")],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        // A song's lyrics (#45): on/off and their look, previewed over the menu while this page is open.
        Page.Lyrics =>
        [
            .. options(page),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Sound =>
        [
            .. options(page),
            submenu(Page.AudioAdvanced, "section.audio_advanced.hint") with { Gap = true },
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
            new(S("service.sound_test.note"), 400),
        ],
        Page.Io =>
        [
            .. Enumerable.Range(0, 8).Select(pad => new Row($"{pad / 4 + 1}P {_padNames[pad % 4]}",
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
        Page.Visuals =>
        [
            .. options(page),
            submenu(Page.Stage, "section.stage.hint"),
            submenu(Page.Lane, "section.lane.hint"),
            submenu(Page.Hud, "section.hud.hint"),
            .. songVisuals(),
            new(S("section.reset_visuals"), 400, Gap: true, Enter: () => set(static s => s.WithVisuals(default))),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Display or Page.Scaling or Page.Performance or Page.AudioAdvanced or Page.SongSelect
            or Page.Developer or Page.Video or Page.Stage or Page.Lane or Page.Hud or Page.Cards =>
        [
            .. options(page),
            .. page == Page.Display && !PlatformInfo.IsMobile ? [submenu(Page.Scaling, "section.scaling.hint")] : (Row[])[],
            .. page == Page.Display ? [submenu(Page.Performance, "section.performance.hint")] : (Row[])[],
            .. page == Page.Performance && !PlatformInfo.IsMobile
                ? [new Row(Strings.T("settings.bake"), 400, Gap: true, Enter: _home ? () => run(HomeMenuAction.BakeTextures) : bake,
                    Hint: Strings.T("settings.bake.hint"))] : (Row[])[],
            .. _home && page == Page.Performance && !PlatformInfo.IsMobile
                ? [new Row(Strings.T("settings.benchmark"), 400, Enter: () => run(HomeMenuAction.RunBenchmark),
                    Hint: Strings.T("settings.benchmark.hint"))] : (Row[])[],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Skin =>
        [
            .. options(page),
            .. SettingsCatalog.Installed.Where(skin => !skin.Compatible)
                .Select(skin => new Row(Strings.T("settings.skin.other", skin.Name), 400, Colour: static () => new RenderColor(.55f, .55f, .55f, 1))),
            .. skinOptions(),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Network =>
        [
            .. options(page),
            .. _home && _openDevices is { } openDevices ? [new Row(S("sync.devices"), 400, Enter: openDevices)] : (Row[])[],
            submenu(Page.Connection, "section.connection.hint"),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Connection =>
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
            .. options(page),
            link(Page.Controller) with { X = 400 },
            link(Page.Pads) with { X = 400 },
            link(Page.Buttons) with { X = 400 },
            submenu(Page.BanapassCards, "service.banapass_cards.hint"),
            .. PlatformInfo.IsMobile ? [link(Page.Touch) with { X = 400 }] : (Row[])[],
            link(Page.Io) with { X = 400 },
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Controller =>
        [
            .. options(page, 640),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Pads =>
        [
            new(S("service.player"), 400, () => $"{{{_player + 1}P}}", 640, _ => _player = 1 - _player, () => true),
            deviceRow(),
            new(S("service.set_up_all_pads"), 400, Gap: true, Enter: () => { _menu.Selection = FirstPadRow; listen(4); },
                Hint: S("service.set_up_all_pads.hint")),
            .. _padNames.SelectMany((name, pad) => new Row[] {
                bindingRow(name, pad), new("", 400, () => padValue(pad, line: 1), 640),
            }),
            new(S("service.reset_to_default"), 400, Enter: () => set(s => s with { Controls = ControlBindings.Reset(s.Controls, _player, _device) }),
                Hint: S("service.reset_to_default.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Buttons =>
        [
            deviceRow(),
            .. buttonNames.Select((name, index) => bindingRow(name, buttons[index] + 4,
                _home ? $"{Strings.T(HomeMenu.ButtonLabels[index].Hint)} {S("service.button.hint")}" : null)),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.BanapassCards =>
        [
            deviceRow(),
            .. Enumerable.Range(0, 2).SelectMany(drum => new Row[]
            {
                new(S(drum == 0 ? "service.button.card_1p" : "service.button.card_2p"), 400, Gap: true, Cyan: true),
                cardRow(drum),
                bindingRow(S("service.card_key"), CardButton + drum + 4, S("service.card_key.hint")),
            }),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.Touch =>
        [
            .. options(page, 640),
            .. _settings.TouchDrumLayout == TouchDrumLayout.Whole ? (Row[])[] :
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
        // The games whose screens Waddamburo can show (one copy of each, its songs with it), then the libraries of songs alone.
        Page.Libraries =>
        [
            new(S("service.games"), 400, Cyan: true),
            .. greenRow(),
            .. Frontends.FrontendModules.For(FrontendKind.Nijiiro) is { } module ? [nijiiroRow(module)] : (Row[])[],
            new(S("service.songs"), 400, Gap: true, Cyan: true),
            new(title(Page.AddSongs), 400, Enter: () => open(Page.AddSongs), Colour: static () => OverlayMenu.Green, Hint: S("service.add_songs.hint")),
            PlatformInfo.IsMobile
                ? new(S("service.tja_songs"), 400, () => folderName(_settings.TjaFolders(_defaultTja)[0]), 640, Enter: Boot.OpenGameFiles, Hint: S("service.game_files.hint"))
                : _settings.TjaFolders(_defaultTja) is [var only] ? new(S("service.tja_songs"), 400, () => folderName(only), 640, Enter: () => open(Page.TjaFolders),
                    Hint: problemOf(only) ?? S("service.tja_songs.hint"), Colour: folderColour(only))
                : groupRow(S("service.tja_songs"), Page.TjaFolders, _settings.TjaFolders(_defaultTja)) with { Hint = S("service.tja_songs.hint") },
            // osu!lazer's database can't be read on the Switch (no Realm there).
            .. PlatformInfo.IsMobile || PlatformInfo.IsSwitch ? (Row[])[]
                : [osuRow(S("service.osu_songs"), "osu", _settings.OsuFolder, Providers.OsuLazer.OsuLazerCatalogProvider.FindDataFolder)],
            .. PlatformInfo.IsMobile ? (Row[])[] :
            [
                osuRow(S("service.osu_stable_songs"), "osu-stable", _settings.OsuStableFolder, Providers.OsuLazer.OsuLazerCatalogProvider.FindStableFolder),
                // Each on its own page (a list of every release no longer fits one).
                groupRow(S("service.arcade_releases"), Page.Releases, arcadeFolders()),
                groupRow(S("service.wii_releases"), Page.WiiReleases, wiiFolders()),
            ],
            .. options(page).Select(static (row, index) => index == 0 ? row with { Gap = true } : row),
            new(S("service.rehash"), 400, Enter: () => _rehash?.Invoke(),
                Hint: S("service.rehash.hint")),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        // Where from: only what this device can do.
        Page.AddSongs =>
        [
            new(S("service.add_archive"), 400, Enter: pickArchive, Hint: S("service.add_archive.hint")),
            .. PlatformInfo.IsMobile ? (Row[])[] : [new(S("service.add_official"), 400, Enter: () => pick("official", null), Hint: S("service.add_official.hint"))],
            .. _home && _openDevices is { } devices ? [new(S("service.add_from_pc"), 400, Enter: devices, Hint: S("service.add_from_pc.hint"))] : (Row[])[],
            .. gameFiles(),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        // The first has the last word on a song several have, and takes the songs added from archives.
        Page.TjaFolders =>
        [
            .. _settings.TjaFolders(_defaultTja).Select((folder, index) => new Row(S("service.game.folder"), 400, () => folderName(folder), 640,
                // The standard folder alone is what there is without a choice.
                Enter: _settings.TjaFolder is null ? null : () => set(s => s with { TjaFolder = ArcadeSettings.JoinFolders(ArcadeSettings.Folders(s.TjaFolder).Where(f => f != folder)) }),
                Hint: (problemOf(folder) ?? folder) + (index == 0 ? " · " + S("service.tja_first.hint") : "") + (_settings.TjaFolder is null ? "" : " · " + S("service.remove.hint")),
                Colour: folderColour(folder))),
            new(S("service.tja_add"), 400, Gap: true, Enter: () => pick("tja", _settings.TjaFolders(_defaultTja)[0]), Colour: static () => OverlayMenu.Green,
                Hint: S("service.tja_add.hint")),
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
        // A game that is there: its songs, its import. (One that isn't goes straight to its import.)
        Page.GreenGame =>
        [
            .. options(page),
            // Never over a Green a PC uses where the player keeps it.
            .. ImportGreen is not null && !greenInPlace ? [new(S("service.import_again"), 400, Enter: importGreen, Colour: static () => OverlayMenu.Green,
                Hint: S("service.import_again.hint"))] : (Row[])[],
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        Page.NijiiroInstalls =>
        [
            .. options(page),
            .. Frontends.FrontendModules.For(FrontendKind.Nijiiro) is { } nijiiro ? importRows(nijiiro) : [],
            // Where it is used from (more of them come by Add Songs); a phone's is the one it imported.
            .. (PlatformInfo.IsMobile ? [] : ArcadeSettings.Folders(_settings.NijiiroFolder)).Select(folder => new Row(S("service.game.folder"), 400, () => folderName(folder), 640,
                Enter: () => set(s => s with { NijiiroFolder = ArcadeSettings.JoinFolders(ArcadeSettings.Folders(s.NijiiroFolder).Where(f => f != folder)) }),
                Hint: problemOf(folder) ?? S("service.remove.hint"), Colour: folderColour(folder))),
            new(S("service.exit"), 400, Gap: true, Enter: _menu.Pop),
        ],
        _ => [],
    };

    // A phone's files (custom songs, screenshots, config.cfg, logs) in the system's file screen, which MIUI and others hide.
    private static IEnumerable<Row> gameFiles() => Boot.OpenGameFiles is { } files
        ? [new(S("menu.game_files"), 400, Enter: files, Colour: static () => OverlayMenu.Green, Hint: S("service.game_files.hint"))] : [];

    private static bool greenInstalled => Boot.HasGreenData && !Boot.GreenIncomplete;

    // A PC's Green outside the folder an import fills.
    private static bool greenInPlace => !PlatformInfo.IsMobile && !PlatformInfo.IsSwitch && Boot.GreenRoot is { } root
        && Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) != Cli.GameDataLayout.ImportRoot;

    private void importGreen() => confirmImport(S("service.import_green"), () => ImportGreen?.Invoke(greenInstalled));

    // Taiko Green: how it is, and its page; its import when it is not there or lacks files.
    private IEnumerable<Row> greenRow()
    {
        if (!greenInstalled && ImportGreen is null)
            return [];
        return [new Row(S("service.frontend.green"), 400,
            () => S(greenInstalled ? "service.game.installed" : Boot.HasGreenData ? "service.game.incomplete" : "service.game.not_installed"), 640,
            // A cabinet's in its own place has neither a choice of songs nor an import.
            Enter: !greenInstalled ? importGreen : greenInPlace && !options(Page.GreenGame).Any() ? null : () => open(Page.GreenGame), Colour: greenInstalled ? static () => OverlayMenu.Green : static () => OverlayMenu.Yellow,
            Hint: S(greenInstalled ? "service.game.hint" : "service.import_green.hint"))];
    }

    // Taiko Nijiiro: how it is, and its page; its import when it is not there.
    private Row nijiiroRow(Frontends.FrontendModule module)
    {
        var folders = ArcadeSettings.Folders(_settings.NijiiroFolder);
        var (state, problem) = nijiiroState(module, folders);
        return new Row(FrontendName(module.Kind), 400, () => S(state), 640,
            Enter: folders.Count == 0 && importRows(module).FirstOrDefault() is { } import ? import.Enter : () => open(Page.NijiiroInstalls),
            Colour: folders.Any(folder => problemOf(folder) is not null) || problem ? static () => OverlayMenu.Red
                : folders.Count > 0 ? static () => OverlayMenu.Green : static () => OverlayMenu.Yellow,
            Hint: folders.Select(problemOf).FirstOrDefault(static why => why is not null) ?? S(folders.Count > 0 ? "service.game.hint" : "service.import_game.hint"));
    }

    // Worked out once for the folders set: the rows are asked for every frame, and an SD card answers slowly.
    private (string Folders, string State, bool Problem)? _nijiiro;

    private (string State, bool Problem) nijiiroState(Frontends.FrontendModule module, IReadOnlyList<string> folders)
    {
        if (_nijiiro is not { } known || known.Folders != (_settings.NijiiroFolder ?? ""))
        {
            var (state, problem) = folders.Count == 0 ? ("service.game.not_installed", false)
                : module.Problem(_settings, full: false) is null ? ("service.game.installed", false)
                : folders.Any(static folder => Sync.ImportMark.Finished(folder, songs: true)) ? ("service.game.songs_only", false)
                : ("service.game.incomplete", true);
            _nijiiro = known = (_settings.NijiiroFolder ?? "", state, problem);
        }
        return (known.State, known.Problem);
    }

    // The pickers answer on other threads.
    private readonly System.Collections.Concurrent.ConcurrentQueue<Sync.ImportSource> _archives = new();

    private void pickArchive()
    {
        void picked(IReadOnlyList<Sync.ImportSource> sources)
        {
            foreach (var source in sources.Take(1))
                _archives.Enqueue(source);
        }
        if (PlatformInfo.IsSwitch)
            Sync.SetupScreen.BrowseFiles(_menu, "/", [".zip", ".7z", ".rar"], picked);
        else if (Boot.PickArchive is { } pick)
            pick(picked);
        else
            SdlApplication.PickFiles("zip, 7z, rar", "zip;7z;rar", many: false, files => picked([.. files.Select(static file =>
                new Sync.ImportSource(Path.GetFileName(file), new FileInfo(file).Length, () => File.OpenRead(file)))]));
    }

    // Custom songs out of an archive, on a page of its own until it is over; the library lists them at the next start,
    // which leaving the settings asks for.
    private void addSongs(Sync.ImportSource source)
    {
        var stop = new CancellationTokenSource();
        Cli.DumpImport? import = null;
        Tuple<string, RenderColor>? ended = null; // a reference: set by the import's thread
        var library = _settings.TjaFolders(_defaultTja)[0];
        _ = Task.Run(() =>
        {
            Tuple<string, RenderColor> result;
            try
            {
                var charts = Cli.SongArchive.Add(source, library, started => Volatile.Write(ref import, started), stop.Token);
                result = charts == 0 ? new(S("service.add_archive.none", source.Name), OverlayMenu.Red)
                    : new(S("service.add_archive.done", charts, folderName(library)), OverlayMenu.Green);
            }
            catch (OperationCanceledException)
            {
                result = new(S("service.add_archive.cancelled"), OverlayMenu.Yellow);
            }
            catch (Exception exception) // whatever a damaged or locked archive makes its reader throw
            {
                Console.Error.WriteLine($"Songs not added from an archive: {exception}");
                result = new(S("transfer.failed", exception.Message), OverlayMenu.Red);
            }
            Volatile.Write(ref ended, result);
        }, CancellationToken.None);
        void back()
        {
            if (Volatile.Read(ref ended) is null)
                stop.Cancel();
            else
                _menu.Pop();
        }
        _menu.Push(new OverlayPage(() => title(Page.AddSongs),
            () => [new(S(Volatile.Read(ref ended) is null ? "transfer.cancel" : "service.ok"), Enter: back)],
            Centred: true, Back: back, Body: () =>
            [
                (source.Name, OverlayMenu.White),
                Volatile.Read(ref ended) is { } end ? (end.Item1, end.Item2)
                    : (S("service.add_archive.adding", Volatile.Read(ref import)?.Progress ?? 0), OverlayMenu.Yellow),
            ]));
    }

    // A module's import: the game starts again into it.
    private IEnumerable<Row> importRows(Frontends.FrontendModule module)
    {
        if (ImportGame is { } import && module.Import is not null)
            yield return new Row(string.IsNullOrEmpty(_settings.NijiiroFolder) ? module.ImportLabel : S("service.import_again"), 400, Enter: () => confirmImport(module.ImportLabel, () => import(module.Kind, null)),
                Colour: static () => OverlayMenu.Green, Hint: S("service.import_game.hint"));
    }

    // A Nijiiro folder picked for its songs that lacks its keys: its import asks for it.
    private Action? guide(string folder) => ImportGame is { } import && Frontends.FrontendModules.For(FrontendKind.Nijiiro) is { Import: not null } module
        ? () => confirmImport(module.ImportLabel, () => import(module.Kind, folder)) : null;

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

    private RenderColor linkColour() => Health?.IconType switch { 0 => OverlayMenu.Green, 2 => OverlayMenu.Red, _ => OverlayMenu.Yellow };

    // A page's options as rows: those that apply, stepped within their range; green at the value a fresh settings file has.
    private IEnumerable<Row> options(Page page, int valueX = 800) => SettingsCatalog.On(page, _settings)
        .Select(setting => new Row(setting.Label, 400, () => $"{{{setting.Show(_settings)}}}", valueX,
            step => set(s => setting.Set(s, Math.Clamp(setting.Step(setting.Get(s), step), setting.Minimum, setting.Maximum))),
            () => setting.Get(_settings) == setting.Get(Defaults), Hint: setting.Hint));

    private IEnumerable<Row> skinOptions() => !_home ? [] :
        Skin.Options.Select(option => new Row(option.Label, 400, () => $"{{{option.Show(Skin.Get(option.Key)!)}}}", 800,
                step => Skin.Set(option, option.Stepped(Skin.Get(option.Key)!, step)),
                () => System.Text.Json.Nodes.JsonNode.DeepEquals(Skin.Get(option.Key), option.Default), Hint: option.Hint));

    private Row[] songVisuals() => [submenu(Page.Video, "section.video.hint"), submenu(Page.Lyrics, "service.lyrics.hint")];

    private Row submenu(Page page, string hint) => link(page) with { X = 400, Hint = S(hint) };

    // The sidebar expands only the links on the main page.
    private Row link(Page page) => new(title(page), Enter: () => open(page), Opens: () => this.page(page));

    private readonly string[] _padNames = [S("service.pad.ka_left"), S("service.pad.don_left"), S("service.pad.don_right"), S("service.pad.ka_right")];
    private readonly string[] _prompts = [S("service.prompt.key"), S("service.prompt.button"), S("service.prompt.pad")];

    // H:MM'SS, as the cabinet counts its hours.
    private static string time(long ticks)
    {
        var span = TimeSpan.FromSeconds(ticks / 60d);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}'{span.Seconds:00}");
    }

    private string title(Page page) => page switch
    {
        Page.General => S("section.general"),
        Page.Video => S("section.video"),
        Page.Scaling => S("section.scaling"),
        Page.Performance => S("section.performance"),
        Page.Stage => S("section.stage"),
        Page.Lane => S("section.lane"),
        Page.Hud => S("section.hud"),
        Page.Cards => S("section.cards"),
        Page.Connection => S("section.connection"),
        Page.Main => S(_home ? "service.settings" : "service.menu"),
        Page.Skin => Strings.T("section.skin"),
        Page.Display => Strings.T("section.display"),
        Page.AudioAdvanced => Strings.T("section.audio_advanced"),
        Page.SongSelect => Strings.T("section.song_select"),
        Page.Visuals => Strings.T("section.green_visuals"),
        Page.Developer => Strings.T("section.developer"),
        Page.Coin => S("service.coin_options"),
        Page.Game => S("service.game_options"),
        Page.Sound => Strings.T("section.sound"),
        Page.Io => S("service.io_test"),
        Page.Bookkeeping => S("service.bookkeeping"),
        Page.Network => S("service.network_options"),
        Page.Lyrics => S("service.lyrics"),
        Page.Drums => S("service.drum_controls"),
        Page.Controller => S("service.device.controller"),
        Page.Pads => S("service.pad_bindings"),
        Page.Buttons => S("service.button_bindings"),
        Page.BanapassCards => S("service.banapass_cards"),
        Page.Touch => S("settings.touch_drum"),
        Page.Libraries => S("service.song_libraries"),
        Page.AddSongs => S("service.add_songs"),
        Page.TjaFolders => S("service.tja_songs"),
        Page.Releases => S("service.arcade_releases"),
        Page.WiiReleases => S("service.wii_releases"),
        Page.GreenGame => S("service.frontend.green"),
        Page.NijiiroInstalls => S("service.frontend.nijiiro"),
        _ => "",
    };

    /// <summary>The menu as it stands (what a skin's menu movie draws).</summary>
    public OverlayMenu Menu => _menu;

    public void Dispose() => _menu.Dispose();
}
