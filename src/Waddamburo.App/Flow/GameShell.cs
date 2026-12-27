using Waddamburo.Features;
using System.Collections.Concurrent;
using System.Globalization;
using Waddamburo.App.Cli;
using Waddamburo.App.Hosting;
using Waddamburo.App.Presentation;
using Waddamburo.App.Tools;
using Waddamburo.Catalog;
using Waddamburo.Formats.Layout;
using Waddamburo.Game.Dan;
using Waddamburo.Skins.Green.Don;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Game.Sound;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.App.Home;
using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.App.Flow;

/// <summary>How the game is launched (command line).</summary>
internal sealed record GameOptions(
    string AssetRoot,
    string? DonRoot,
    int WindowWidth,
    int WindowHeight,
    int? FrameLimit,
    int? TickLimit,
    string? ScreenshotPath,
    SdlKeyboardTimeline InputTimeline,
    string TjaRoot,
    string FontPath,
    string? JinglePath,
    string? SoundRoot,
    bool Countdown = true,
    StartScene StartScene = StartScene.Boot,
    ArcadeSettings? Arcade = null,
    string? ArcadePath = null,
    AccountBook? Accounts = null,
    string? ScoresPath = null,
    bool Autoplay = false,
    bool Fullscreen = false,
    string? ServiceFontPath = null,
    bool RecordPerformance = false,
    BenchmarkMode Benchmark = BenchmarkMode.Off,
    FlowSmokeMode FlowSmoke = FlowSmokeMode.Off,
    string? FlowSmokeSong = null,
    DirectPlay? Play = null);

/// <summary>
/// --play: a chart (TJA) played by the bot straight away, no menus, then the game quits. Headless (--screenshot), song
/// time follows ticks and ticks run as fast as they can, so a run is quick and the same every time.
/// </summary>
internal sealed record DirectPlay(string Chart, TaikoCourse Course, int Players, string? Layout = null, string? Enso = null,
    DirectPlayTest? Test = null);

/// <summary>--play-test: a person plays it, not the bot, over its song and from a place in it (the chart editor's test play).</summary>
internal sealed record DirectPlayTest(string? Song, TimeSpan From);

/// <summary>--benchmark: off, run and quit, or run and start the game again (Settings > Display > Performance > Run Benchmark).</summary>
// Paced: the benchmark at the player's own vsync, frame cap and frame queue (it quits at the end), to count missed refreshes.
internal enum BenchmarkMode { Off, Quit, Restart, Paced }

/// <summary>
/// The running game: builds the services, owns the window loop, the active scene and what is drawn
/// over it (intermission, system indicators), the cabinet's coins and the credit's players, and hands
/// each tick to the active scene's <see cref="FlowScene"/>.
/// </summary>
internal sealed partial class GameShell : IDisposable
{
    public GameOptions Options { get; }
    /// <summary>The settings (the home menu changes them while the game runs).</summary>
    public ArcadeSettings Arcade { get; set; }

    public SdlApplication Application { get; }

    /// <summary>The effects and layout editors over the song on screen.</summary>
    public EffectsEditorHost Editor { get; private set; } = null!;

    /// <summary>The audio output the settings ask for, with its fallbacks and live switch.</summary>
    public AudioOutputHost AudioOutput { get; }

    private Rumble _rumble = null!;
    private PresenceReporter _presence = null!;
    // The screenshot button (#27): the frame as presented, a PNG in screenshots/ beside config.cfg, encoded off the
    // render thread.
    private void saveScreenshot(RenderCapture capture)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Options.ArcadePath ?? Options.ScoresPath) ?? ".", "screenshots");
        var name = $"Screenshot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}";
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                ScreenshotWriter.WritePng(Path.Combine(folder, name + ".png"), capture);
                Console.WriteLine($"Screenshot: {Path.Combine(folder, name)}.png");
                Sync.Notices.AddLocal(Strings.T("screenshot.saved", name));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Screenshot not saved: {exception.Message}");
                Sync.Notices.AddLocal(exception.Message, NoticeSeverity.Warning);
            }
        });
    }

    /// <summary>Applies settings the game changed by itself and keeps them in config.cfg.</summary>
    public void SaveArcade(ArcadeSettings settings)
    {
        Arcade = settings;
        if (Options.ArcadePath is not { } config) return;
        try
        {
            ArcadeSettings.SaveMenuSettings(config, settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error SETTINGS_SAVE: {exception.Message}");
        }
    }

    public SdlDonRenderer? DonRenderer { get; }
    private readonly Waddamburo.App.Sync.AssetBridge? _assetBridge; // TaikOnline's icons and Don preview
    public DonPresentationController? Don { get; }
    public AudioEngine? Audio { get; }
    public GameSounds? Sounds { get; }

    /// <summary>The skin the game shows (Green's, from the user's install).</summary>
    /// <summary>The frontend running (config.cfg's frontend, read at start): what it shows and offers.</summary>
    public Frontends.Frontend Frontend => Frontends.Frontend.For(Arcade);

    /// <summary>Green's skin: the game's movies' adapters, its Don-chan.</summary>
    public Waddamburo.Skins.Green.GreenSkin GreenSkin { get; } = new();

    /// <summary>The frontend's skin: Green's, or Waddamburo's (its movies read the provider; nothing to drive).</summary>
    public Waddamburo.Game.ISkin Skin => Frontend.GameMovies ? GreenSkin
        : _ownSkin ??= Frontend.ScriptedScreens ? new Frontends.NijiiroSkin() : new Frontends.WaddamburoSkin();
    private Waddamburo.Game.ISkin? _ownSkin;

    /// <summary>The game's screens' sound controllers (its movies ask for bank cues); null without audio.</summary>
    public GreenScreenSounds? GreenSounds { get; private set; }
    public SongPreviewController? Previews { get; }

    /// <summary>The main menu's music player (our entry movie only); null without audio.</summary>
    public MenuJukebox? Jukebox { get; }
    private readonly MprisPlayer? _mpris;
    private readonly AudioSpectrum? _spectrum;
    private readonly byte[] _audioTextureBytes = new byte[AudioSpectrum.TextureWidth * AudioSpectrum.TextureHeight];
    private long _spectrumTick = -1;
    private readonly SongBackgroundService _songBackgrounds;

    // The menu's song's title, as the song list shows it.
    private string? jukeboxTitle() => Jukebox?.Song?.Descriptor.Title is { } title ? TitleOf(title) : null;

    /// <summary>A song's title in the language the title setting picks.</summary>
    public string TitleOf(SongTitle title) => (Arcade.EnglishTitles ? title.English : title.Japanese) ?? title.Primary;

    /// <summary>A song's subtitle, likewise.</summary>
    public string? SubtitleOf(SongDescriptor song) => Arcade.EnglishTitles ? song.EnglishSubtitle ?? song.Subtitle : song.Subtitle;

    public SongTitleTextureCache Titles { get; }
    public CoinBank? Coins { get; internal set; } // the cabinet controls replace it as the service menu closes

    /// <summary>Chart key -> hash, stored with the scores (matches server bests to the library).</summary>
    public ChartHashes ChartHashes { get; }

    /// <summary>Hashes the whole library again (Settings > Libraries), then matches the dan courses again.</summary>
    // WADDAMBURO_MOBILE=1 is a phone to the skins too (their touch buttons, a pause button over the lane).
    private static readonly LumenHostValue s_platform = LumenHostValue.FromString(PlatformInfo.IsSwitch ? "switch"
        : OperatingSystem.IsAndroid() || PlatformInfo.Emulated ? "android" : OperatingSystem.IsIOS() ? "ios" : "pc");

    /// <summary>Songs in every library together (0: none yet).</summary>
    public int SongCount => _libraries.Snapshot.Songs.Count;

    public void RehashLibrary() => ChartHashes.Rehash(_libraries.Snapshot.Songs.Values, Dan.Rematch);

    /// <summary>Events: TaikOnline's running event (Song Select's event folder).</summary>
    public Waddamburo.Features.Events.EventsModule Events { get; }

    /// <summary>The score database and the server side (uploads, bests, rankings, cabinet pairing).</summary>
    public ScoreSync Sync { get; }

    /// <summary>Songs play themselves: --autoplay, or the home setting (not in an online match).</summary>
    /// <summary>Home with the arcade HUD off: no timer, song number or free-play line (they don't count there).</summary>
    /// <summary>The active scene and its mode, for the log: "gameplay (AI battle, dev autoplay)".</summary>
    public string DescribeScene()
    {
        // The audio thread asks during boot too, before there is a switcher.
        if (Scenes?.Active is not { } active)
            return "starting";
        var gameplay = active.Id == FlowScenes.Gameplay && _scenes.TryGetValue(active.Id, out var flow) ? flow as GameplayFlow : null;
        string[] modes =
        [
            Arcade.Home ? "home" : "arcade",
            .. Credit.AiBattle ? ["AI battle"] : Array.Empty<string>(),
            .. Credit.Waiwai ? ["Waiwai"] : Array.Empty<string>(),
            .. gameplay?.Demo == true ? ["attract demo"] : Array.Empty<string>(),
            .. gameplay is not null && Autoplay ? ["autoplay"] : Array.Empty<string>(),
            .. gameplay is not null && DevAutoplay ? ["dev autoplay"] : Array.Empty<string>(),
            .. SkinEditing ? ["skin editor"] : Array.Empty<string>(),
        ];
        return $"{active.Id} ({string.Join(", ", modes)})";
    }

    public bool HideArcadeHud => Arcade.Home && !Arcade.ArcadeHud;

    /// <summary>Development builds: the player's lane is drummed live by the bot (Settings > Developer).</summary>
    public bool DevAutoplay => BuildInfo.Dev && Arcade.DevAutoplay;

    /// <summary>The skin editor (--skin) runs this game as its live preview: plays count for nothing, the window may lose focus.</summary>
    public bool SkinEditing => _editorLink is not null;

    public bool Autoplay => Options.Autoplay || (Arcade.Home && Arcade.Autoplay && Match?.InSong != true);

    /// <summary>The accounts stored on this PC (home mode; empty in arcade).</summary>
    public AccountBook? Accounts => Arcade.Home ? Options.Accounts : null;

    /// <summary>The home pause/settings menu is open (it takes the keys).</summary>
    public bool HomeMenuOpen => _home.MenuOpen;

    /// <summary>The stored account that joins the first drum by itself (home).</summary>
    public ScoreAccount? DefaultAccount => Accounts?.Default;

    // Home: the "who's playing?" screen before the entry (stored accounts, guests, friends, in-game login).
    private readonly PlayerSetupController? _playerSetup;
    internal PlayerSetupController? PlayerSetup => _playerSetup;

    // Waddamburo's frontend: the players' avatar pictures (none on Green's frontend).
    private readonly Frontends.AvatarCache? _avatars;

    /// <summary>Waddamburo's "who's playing?" at home (each drum chooses; friends join with a code; Sign in adds accounts).</summary>
    internal Frontends.WaddamburoSetup? Setup { get; private set; }

    private readonly PairingPill _pill;
    private readonly PerformanceOverlay _performance;
    private bool _performanceSetting;
    // Home only: a cabinet's notices are for its operator (their view comes later).
    private readonly NoticeOverlay? _notices;
    private readonly TimingMarkOverlay _timingMarks;
    private readonly ReviewOverlay _reviewBar;

    private readonly ConcurrentDictionary<string, CatalogAssetKey> _uploadCharts;

    public void RememberUploadChart(ChartKey chart, CatalogAssetKey asset) => _uploadCharts.TryAdd(chart.ToString(), asset);

    private bool CanUploadChart(string chartKey) => chartKey.StartsWith("Stock:", StringComparison.Ordinal)
        || chartKey.StartsWith("Nijiiro:", StringComparison.Ordinal)
        || _uploadCharts.TryGetValue(chartKey, out var asset) && !Assets.UploadBlocked(asset);

    public CatalogAssetRouter Assets { get; }

    /// <summary>The players' own modcharts: &lt;chart hash&gt;.wddmod, one per chart and course (ChartModFile).</summary>

    public string? Modcharts { get; private set; }
    public SongSelectCatalogView SongCatalog { get; }
    public TaikoGameplayPresentation Gameplay { get; }
    public GameplaySkinResolver Skins { get; }

    public Waddamburo.Skins.Green.LobbyArtwork LobbyArt { get; } = new();
    public DirectoryLumenMovieContentSource MovieContent { get; }

    /// <summary>The active scene's textures and the frame held across a scene switch.</summary>
    private readonly ScenePresenter _presenter;

    /// <summary>The scene on screen and the switches between scenes (show, fade, prefetch).</summary>
    public SceneSwitcher Scenes { get; }

    /// <summary>The texture upscaler and its cache (null: unavailable on this machine).</summary>
    public UpscaleTool? Upscale { get; private set; }

    /// <summary>A texture bake started from the Settings menu (running or finished).</summary>
    public TextureBake? Bake { get; private set; }

    /// <summary>Starts upscaling every texture of the frontend in use, or gives the bake already running (null: no upscaler).</summary>
    public TextureBake? StartBake() => Upscale is not { } upscale ? null : Bake is { Running: true } running ? running
        : Bake = TextureBake.Start(Skin, upscale, Options.AssetRoot, MovieContent.NulmRoot);

    public EnsoLayout EnsoLayout { get; }
    public PlayRequestState PlayRequests { get; } = new();
    public SceneCatalog Catalog { get; }

    /// <summary>The frontend's screens: Green's traced compositions, or Waddamburo's own movies only.</summary>
    public IScreenCompositions Screens => Frontend.GameMovies ? Waddamburo.Skins.Green.GreenScreens.Instance
        : Frontend.ScriptedScreens ? Frontends.NijiiroScreens.Instance : Frontends.WaddamburoScreens.Instance;
    public IScreenHosts Hosts { get; }

    /// <summary>Song Select's score windows from the server (null offline).</summary>
    /// <summary>Rankings: the online top three per course of the song under the cursor (null offline).</summary>
    public Waddamburo.Features.Rankings.RankingsModule? Rankings { get; private set; }

    /// <summary>A drum's player's crowns by chart key (null: a guest, or no scores).</summary>
    public IReadOnlyDictionary<string, TaikoCrown>? Crowns(int side) => Sync.Scores is not { } scores ? null
        : TaikoGuest.Profiles[side] is { } profile ? scores.Crowns(profile.Baid)
        : Arcade.Home ? scores.Crowns(ScoreProfile.LocalGuestBaid) : null;

    /// <summary>A drum's player's best score and crown on a chart (null: a guest, no scores, or never played).</summary>
    public (long Score, TaikoCrown Crown)? Best(int side, string chartKey) => Sync.Scores is not { } scores ? null
        : TaikoGuest.Profiles[side] is { } profile ? scores.Best(profile.Baid, chartKey)
        : Arcade.Home ? scores.Best(ScoreProfile.LocalGuestBaid, chartKey) : null;

    /// <summary>Whether the active screen's movies are done with it (the skin answers).</summary>
    public bool ScreenEnded => Hosts.Ended(Active.Id, [.. Active.Player.Layers.Select(static layer => layer.Player)]);
    public GameFlowCoordinator Coordinator { get; }
    public IntermissionOverlay Overlay { get; }

    /// <summary>Headless (--screenshot): time follows ticks, not the clock.</summary>
    public bool Headless => Options.ScreenshotPath is not null;

    private static readonly (long First, long Every, long Last, string Folder)? s_shots =
        Environment.GetEnvironmentVariable("WADDAMBURO_SHOTS")?.Split(':', 4) is [var first, var every, var last, var folder]
            ? (long.Parse(first, CultureInfo.InvariantCulture), long.Parse(every, CultureInfo.InvariantCulture), long.Parse(last, CultureInfo.InvariantCulture), folder) : null;
    private long _nextShot;

    public int Tick { get; private set; }
    public LumenGameSceneInstance Active => Scenes.Active;

    /// <summary>Who is playing this credit (joined drums, songs played, a replay's player, online two-player).</summary>
    public PlayerSession Players { get; }

    /// <summary>The credit's mode, players and what a play hands its results .</summary>
    public CreditState Credit { get; } = new();

    /// <summary>The reward shop: each drum's card's goods and medals for the credit.</summary>
    public Waddamburo.Features.Shop.ShopModule Shop => _shop ??= new(Credit);
    private Waddamburo.Features.Shop.ShopModule? _shop;

    /// <summary>Don Medals and rewards: the credit end's medal screen, home's "New rewards".</summary>
    public Waddamburo.Features.Rewards.RewardsModule Rewards => _rewards ??= new(Credit, Sync.ServerFor, () => Sync.Scores, () => Arcade.UploadCustomSongs, CanUploadChart);
    private Waddamburo.Features.Rewards.RewardsModule? _rewards;

    /// <summary>AI battle: ranks, AI-don levels, standings, what a battle earns, the last battle's results.</summary>
    public Waddamburo.Features.AiBattle.AiBattleModule AiBattle => _aiBattle ??= new(Credit, () => Arcade.Home, () => Sync.Scores);
    private Waddamburo.Features.AiBattle.AiBattleModule? _aiBattle;

    /// <summary>The dan dojo's credit: series, course, run result, bests, keeping a passed run.</summary>
    public Waddamburo.Features.Dan.DanModule Dan => _dan ??= new(Credit, () => Sync.Scores,
        static () => Strings.Language.StartsWith("ja", StringComparison.Ordinal));
    private Waddamburo.Features.Dan.DanModule? _dan;

    /// <summary>What the next Song Select lists and where it starts.</summary>
    public SongSelectSetup Select { get; private set; } = null!;

    /// <summary>Where the next Song Select starts.</summary>
    public SongSelectMemory SelectMemory => Select.Memory;

    private readonly SongLibraries _libraries;
    private readonly LumenGameSceneLoader _loader;

    // Where the overlays' movies (leaderboard, notices…) load from: the skin's, or on Green's frontend the Green look's
    // own (skins/green), since Green's data has none.
    private readonly LumenGameSceneLoader _overlayLoader;
    private readonly DirectoryLumenMovieContentSource _overlayContent;

    // The game's own art and text in the movies' native fills.
    private readonly NativeArt _art;

    /// <summary>The game's own art for movies' fill slots (costume icons...).</summary>
    internal NativeArt Art => _art;
    private readonly AttractFlow _attract;
    private readonly GameplayFlow _gameplay;

    public GameplayFlow GameplayFlow => _gameplay;
    private readonly HomeControls _home;
    private readonly SongSearch _search;
    public ModalDialog Modal { get; }
    private readonly ScoreListOverlay _scores;
    // Overlays that take the keyboard (topmost last) and the painter Waddamburo's own overlays draw with.
    public CustomUploadPrompt CustomUploadPrompt { get; }

    /// <summary>Settings › Network › Devices.</summary>
    public DeviceTransfer DeviceTransfer { get; }
    private readonly IInputOverlay[] _inputOverlays;

    /// <summary>Song Select's flow (an online host's cover is cancelled through it).</summary>
    public SongSelectFlow SongSelectFlow { get; private set; } = null!;

    /// <summary>A song played with the room's other player.</summary>
    public OnlineMatch Match { get; private set; } = null!;

    /// <summary>The home menu's artwork (panel, buttons, the entry's drum stand), when the game data has it.</summary>

    /// <summary>The online lobby, and the room it holds.</summary>
    public RoomOverlay Room { get; private set; } = null!;

    /// <summary>The online lobby's state and actions (Green draws it with <see cref="Room"/>, our skins on their lobby screen).</summary>
    public OnlineLobby Lobby { get; private set; } = null!;

    /// <summary>How this frontend fits online play (the lobby screen, or Green's Song Select).</summary>
    public OnlineFrontend OnlineMode { get; private set; } = null!;
    public OverlayPainter Painter { get; }

    /// <summary>Song Select's quick reload (library, grouping, order, search).</summary>
    public SongSelectReload Reload { get; }

    private SkinDevReload? _skinDev;

    /// <summary>The translation project given on the command line (--translation=, the Studio's Test), or null.</summary>
    public static string? TranslationProject { get; } = CommandLine("--translation=") is { Length: > 0 } project ? Path.GetFullPath(project) : null;

    private static string? CommandLine(string prefix) =>
        Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
    private SkinEditorLink? _editorLink;

    // A saved package's movie in its layer's place on the shown screen (SkinDevReload), its textures after the scene's.
    private void swapMovie(int index, Waddamburo.Game.LumenMovieContent content)
    {
        _presenter.AddSceneTextures(content);
        Active.Swap(index, content);
    }

    private readonly Dictionary<SceneId, FlowScene> _scenes;
    private readonly WaiwaiOutcome? _diagnosticWaiwai;
    private ISystemIndicators? _indicators;
    private RenderTextureId[] _indicatorTextures = [];
    private SceneId? _indicatorScene;
    private readonly InputLatches _input = new();
    private bool _returnToAttract; // the entry gave up (applied on the next tick, outside its callbacks)
    // Arcade: the service menu (Escape, the test switch), the coin switches and the cabinet's running totals.
    private readonly ServiceMenu? _service;
    private readonly CabinetControls _cabinet;

    /// <summary>The service menu (arcade) or the settings overlay (home).</summary>
    public ServiceMenu? Service => _service;

    /// <summary>The cabinet's bookkeeping (the service menu's counts).</summary>
    public Bookkeeping Book { get; }
    private readonly bool _traceInput = DiagnosticSwitches.InputTrace;
    private readonly int _dumpTreeTick =
        int.TryParse(DiagnosticSwitches.DumpTree, out var dumpAt) ? dumpAt : -1;

    /// <summary>The game closed to start again (the caller relaunches it once everything is released).</summary>
    public static bool RestartRequested { get; private set; }

    /// <summary>The arguments the relaunch adds (--benchmark=restart from the settings), or none.</summary>
    public static string[] RestartArguments { get; private set; } = [];

    /// <summary>The randomness of what should repeat in a benchmark (demo songs, scene parts); shared otherwise.</summary>
    public Random Random { get; private set; } = Random.Shared;

    private readonly BenchmarkRun? _benchmark;
    private readonly FlowSmokeRun? _flowSmoke;

    /// <summary>Settings > Display > Performance > Run Benchmark: the game starts again into the benchmark, then again as usual.</summary>
    public void RequestBenchmark()
    {
        RestartArguments = ["--benchmark=restart"];
        RequestRestart();
    }

    /// <summary>Closes the game to start it again (see <see cref="RestartRequested"/>).</summary>
    public void RequestRestart()
    {
        RestartRequested = true;
        Application.RequestQuit();
    }

    /// <summary>Applies the drum pads' keys, buttons and MIDI notes (<paramref name="warn"/>: report the ones not understood).</summary>
    /// <returns>The bindings not understood (reported only with <paramref name="warn"/>).</returns>
    public List<string> ApplyControls(bool warn = false)
    {
        List<string> problems = [];
        GameActions.Buttons = Arcade.Buttons;
        Application.Bindings = SdlInputBindings.Parse(Arcade.Controls, Arcade.Buttons,
            warn ? problem =>
            {
                problems.Add(problem);
                Console.Error.WriteLine($"Warning CONTROLS: {ArcadeSettings.FileName}: {problem}.");
            } : null);
        Application.PadsAsGamepad = !Arcade.PadMenusAsDrum;
        Application.BackInMenus = !Frontend.GameMovies || Arcade.FreeMovies;
        Application.SwapFirstControllers = Arcade.FirstControllerP2;
        Application.MouseControls = Arcade.MouseControls && !PlatformInfo.Emulated; // a phone acted on a desktop: the mouse is its finger
        return problems;
    }

    // In the menus the arrows and Enter also work the drum: Left/Up and Right/Down are its rims, Enter its
    // centre (player 1's, or player 2's when they play alone; the revival is always driven as player 1's).
    private void menuDrumHits(SdlKeyboardSnapshot keys)
    {
        var ours = Active.Player.Layers.Select(static layer => layer.Player).Where(static player => player.UsesProvider).ToArray();
        if (ours.Length == 0)
            return;
        for (var pad = 0; pad < SdlInputBindings.Pads.Length; pad++)
        {
            if (!keys.IsDown(SdlInputBindings.Pads[pad]))
                continue;
            // A drum's pads: left rim, left face, right face, right rim.
            var (drum, place) = (pad / 4 + 1, pad % 4);
            var don = place is 1 or 2;
            var played = _skinSounds;
            foreach (var movie in ours)
                movie.EmitFor(drum, "drum.hit", LumenHostValue.FromString(place < 2 ? "left" : "right"),
                    LumenHostValue.FromString(don ? "don" : "ka"), LumenHostValue.FromNumber(drum));
            // A press the movie answered with a sound of its own (sound.play) has no tick of the engine's.
            if (played == _skinSounds && !ours.Contains(OwnDrumSounds))
                Sounds?.Play(new SoundRequest(don ? "ui.don" : "ui.ka", drum - 1), trace: false);
        }
    }

    private SdlKeyboardSnapshot menuKeys(SdlKeyboardSnapshot keys)
    {
        // first_controller = 2p: the menus' arrows are the right drum until someone joins (the entry joins them as 2P).
        var right = Credit.PlayerSide == 1 || Arcade.FirstControllerP2 && Players.JoinedSides.Count == 0;
        var drum = right && !Credit.TwoPlayers && Active.Id != FlowScenes.Retry ? 4 : 0;
        Application.ClickPad = drum + 1;
        return keys.IsEmpty ? keys : menuKeys(keys, drum); // most ticks: nothing to map
    }

    // Its own method: the mapping's lambdas capture drum, which allocates their closure on entry.
    private static SdlKeyboardSnapshot menuKeys(SdlKeyboardSnapshot keys, int drum)
    {
        IEnumerable<SdlKeyboardKey> drumToo(SdlKeyboardKey key) => key switch
        {
            SdlKeyboardKey.Left or SdlKeyboardKey.Up => [key, SdlInputBindings.Pads[drum]],
            SdlKeyboardKey.Right or SdlKeyboardKey.Down => [key, SdlInputBindings.Pads[drum + 3]],
            SdlKeyboardKey.Enter => [key, SdlInputBindings.Pads[drum + 1]],
            // The wheel is the first player's rims (the input adapter); a lone right-drum player's too.
            SdlKeyboardKey.WheelUp when drum != 0 => [key, SdlInputBindings.Pads[drum]],
            SdlKeyboardKey.WheelDown when drum != 0 => [key, SdlInputBindings.Pads[drum + 3]],
            _ => [key],
        };
        return new SdlKeyboardSnapshot(keys.PressedKeys.SelectMany(drumToo),
            keys.Presses.SelectMany(press => drumToo(press.Key).Select(key => press with { Key = key })), keys.Timestamp);
    }

    // --start-scene=dani-result-fail or dani-result-clear: 五級 with made-up numbers.
    private static DanCourseResult diagnosticDan(bool clear)
    {
        var course = new DanCourse(7, "五級", "", [new("soul_gauge", [94], [97]), new("bads", [55], [44]), new("hits", [610], [640])],
            [new("a", 3, null, 400, []), new("b", 3, null, 400, []), new("c", 3, null, 400, [])]);
        var total = clear ? new DanProgress(100, 900, 200, 20, 400, 120, 900_000) : new DanProgress(51, 209, 37, 59, 136, 165, 646_920);
        DanSongCounts song(int goods, int oks, int bads, int rolls) => new(goods, oks, bads, rolls);
        return new DanCourseResult(course, [
            new(0, 3, 7, clear ? song(300, 60, 8, 40) : song(65, 5, 52, 45)),
            new(1, 3, 8, clear ? song(300, 70, 6, 40) : song(144, 32, 7, 120)),
            new(2, 3, 9, clear ? song(300, 70, 6, 40) : default)],
            clear ? 3 : 2, total, DanCourseResult.LevelOf(course, total));
    }

    /// <summary>Applies the display settings (vsync, fullscreen, letterbox) and sizes the upscaled textures for them.</summary>
    /// <summary>
    /// Starts or ends the performance report as the setting (or --benchmark-record) asks; ending it writes the file.
    /// </summary>
    public void ApplyRecording()
    {
        // ponytail: not on iOS, where .NET can't read the process's CPU time or memory (the report and the scene
        // switch's profile line need them); add a mach task_info reader if iOS reports matter.
        var wanted = (Options.RecordPerformance || Options.Benchmark != BenchmarkMode.Off || Arcade.RecordPerformance) && !Headless
            && !OperatingSystem.IsIOS();
        if (wanted && Application.Recorder is null)
        {
            var version = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(GameShell).Assembly)?.InformationalVersion ?? "?";
            Application.Recorder = new PerformanceRecorder(
                Path.Combine(ReleaseConsole.CrashFolder, $"{(Options.Benchmark != BenchmarkMode.Off ? "benchmark" : "performance")}-{DateTime.Now:yyyyMMdd-HHmmss}.txt"),
                Options.Benchmark != BenchmarkMode.Off ? "benchmark (attract 3 min, song select scroll, stress song)" : "session",
                [$"version\t{version}", .. Application.DescribeRendering(),
                    $"settings\t{(Options.Benchmark is BenchmarkMode.Quit or BenchmarkMode.Restart ? "uncapped (benchmark), " : "")}vsync {Arcade.Vsync}, frame queue {Arcade.FrameLatency}, fps cap {Arcade.FpsCap}, fullscreen {Arcade.Fullscreen}"
                    + $"{(Arcade.Fullscreen ? Arcade.ExclusiveFullscreen ? " (exclusive)" : " (borderless)" : "")}, "
                    + $"textures {(MovieContent.KeepCompressed ? "BC1/BC3 kept" : "decoded to RGBA")}, "
                    + $"refresh {Arcade.RefreshRate}, mode {(Arcade.Home ? "home" : "arcade")}, skin {Arcade.GameplaySkin}, "
                    + $"audio {Arcade.AudioOutput switch
                    {
                        AudioOutputMode.Exclusive => $"exclusive period {Arcade.AudioExclusivePeriod}, device {Arcade.AudioDevice ?? "default"}",
                        AudioOutputMode.Asio => $"asio {Arcade.AsioDriver ?? "first driver"} buffer {Arcade.AsioBufferFrames}",
                        _ => $"buffer {Arcade.AudioBufferFrames}, device {Arcade.AudioDevice ?? "default"}",
                    }}",
                    // Upscaled textures are 9x the pixels (BC7 on the GPU when it has it, else RGBA): they change memory and load times most.
                    $"upscaled textures\t{(Upscale is not { } upscale ? "unavailable (no model)"
                        : !Arcade.UpscaleTextures ? "off" : $"on, shown {Application.ShowUpscaled}, scale {upscale.Scale.ToString("0.#", CultureInfo.InvariantCulture)}x, "
                            + $"{upscale.CachedCount} cached, {(Application.SupportsBc7 ? "BC7" : "RGBA")} on the GPU, {Arcade.UpscaleThreads} threads")}"]);
            PerformanceRecorder.Scene = Active?.Id.ToString() ?? "-";
        }
        else if (!wanted && Application.Recorder is { } recorder)
        {
            Application.Recorder = null;
            recorder.Dispose();
        }
    }

    // Green with files missing (a copy cut short, a broken dump) still starts, on stand-ins: say so, or its screens just
    // look like two skins mixed. In the background: a phone's storage takes seconds over the ~2,500 files.
    private void checkGreenData(string root) => _ = Task.Run(() =>
    {
        try
        {
            if (Cli.GreenData.MissingPlayed(root) is not { Count: > 0 } missing)
                return;
            Boot.GreenIncomplete = true;
            Console.WriteLine($"Taiko Green is missing {missing.Count} files: {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? ", ..." : "")}");
            if (Arcade.Home && Frontend.GameMovies)
                Sync.Notices.AddLocal(Strings.T("boot.green_incomplete", missing.Count), NoticeSeverity.Warning);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Taiko Green's files were not checked: {exception.Message}");
        }
    });

    // osu! libraries are read only once chosen (#46): the first start finding an install not set yet offers it, off
    // until the player turns it on. Escape asks again next start.
    // The screens' movies decoded and up, their jingles decoded, before the game starts: no file is read where a screen
    // changes (a Switch's SD card took 0.3-1.2 s there).
    private void askOsuLibraries(BootChecks boot)
    {
        var lazer = string.IsNullOrEmpty(Arcade.OsuFolder) ? Waddamburo.Providers.OsuLazer.OsuLazerCatalogProvider.FindDataFolder(null) : null;
        var stable = string.IsNullOrEmpty(Arcade.OsuStableFolder) ? Waddamburo.Providers.OsuLazer.OsuLazerCatalogProvider.FindStableFolder(null) : null;
        if (lazer is null && stable is null)
            return;
        bool useLazer = false, useStable = false;
        // Settings' own option rows: Enter picks one, the arrows switch it, green at its default (off).
        OverlayRow option(string name, string path, Func<bool> on, Action flip) =>
            new(OverlayMenu.upper(Strings.T(name)), 400, () => $"{{{Strings.T(on() ? "service.on" : "service.off")}}}", 640,
                Step: _ => flip(), IsDefault: () => !on(), Hint: OverlayMenu.upper(Strings.T("osu_found.hint", path)));
        boot.Ask(close => new OverlayPage(() => OverlayMenu.upper(Strings.T("osu_found.title")), () =>
        [
            .. lazer is null ? (OverlayRow[])[] : [option("osu_found.lazer", lazer, () => useLazer, () => useLazer = !useLazer)],
            .. stable is null ? (OverlayRow[])[] : [option("osu_found.stable", stable, () => useStable, () => useStable = !useStable)],
            new(Strings.T("service.ok"), 400, Gap: true, Enter: () =>
            {
                SaveArcade(Arcade with
                {
                    OsuFolder = useLazer ? lazer : Arcade.OsuFolder,
                    OsuStableFolder = useStable ? stable : Arcade.OsuStableFolder,
                    OsuLibrariesAsked = true,
                });
                close();
            }),
        ], Defaults: true));
    }

    private void previewDisplay(ArcadeSettings proposed, Action<bool> complete)
    {
        ApplyDisplay(proposed);
        Modal.OpenTimed(Strings.T("display.confirm"), 15, seconds => Strings.T("display.countdown", seconds),
            (Strings.T("display.revert"), () => { ApplyDisplay(); complete(false); }),
            (Strings.T("display.keep"), () => complete(true)), _home.BuiltInSettings || !Arcade.Home);
    }

    // The settings file sits in USRDIR/waddamburo, the caches under it unless cache_folder moves them.
    private string? cacheRoot => Options.ArcadePath is { } settings
        ? ArcadeSettings.CacheRoot(Path.GetDirectoryName(Path.GetFullPath(settings))!, Arcade.CacheFolder) : null;

    // Don-chan's face, body and limbs.
    private static readonly (uint, uint, uint) DonColors = (0xF94C2Cu, 0x6CC3C6u, 0xF8F0DCu);

    public void ApplyDisplay(ArcadeSettings? preview = null)
    {
        // The setting shows or hides it when it changes; F5 (or a phone's development build) in between is left alone.
        if (Arcade.PerformanceOverlay != _performanceSetting)
        {
            _performanceSetting = Arcade.PerformanceOverlay;
            if (_performance.Visible != _performanceSetting)
                _performance.Toggle();
        }
        if (Headless)
            return;
        // Exclusive fullscreen on Windows only: Linux compositors only emulate it.
        var mode = preview ?? Arcade;
        var exclusive = mode.ExclusiveFullscreen && OperatingSystem.IsWindows();
        // A benchmark runs uncapped (no vsync, no fps cap; the settings stay as they are): frame rates then
        // compare across machines and changes instead of all reading the refresh rate.
        var uncapped = Options.Benchmark is BenchmarkMode.Quit or BenchmarkMode.Restart;
        var display = new DisplaySettings(Arcade.Vsync && !uncapped, mode.Fullscreen, exclusive, mode.FullscreenWidth,
            mode.FullscreenHeight, mode.RefreshRate, Arcade.LetterboxSize / 100f, Arcade.LetterboxX / 100f, Arcade.LetterboxY / 100f,
            exclusive && mode.Fullscreen || uncapped ? 0 : Arcade.FpsCap, Arcade.RenderHeight, Arcade.FrameLatency,
            Arcade.NijiiroFiltering switch { TextureFiltering.On => true, TextureFiltering.Off => false, _ => null });
        Application.ApplyDisplay(display);
        // The stage is 720 lines: 1080p loads textures at 1.5x, 1440p at 2x, 4K at the model's 3x.
        var lines = Application.StageHeight(display);
        if (lines > 0)
            SettingsCatalog.ScreenLines = lines;
        if (Upscale is not null)
            Upscale.Scale = Math.Clamp(Math.Ceiling((Arcade.RenderHeight > 0 ? Math.Min(Arcade.RenderHeight, lines) : lines) / 720d * 2) / 2, 1, 3);
    }

    private GameShell(GameOptions options)
    {
        Options = options;
        Players = new PlayerSession(this);
        AudioOutput = new AudioOutputHost(this);
        Arcade = options.Arcade ?? new ArcadeSettings();
        if (options.FlowSmoke != FlowSmokeMode.Off)
            Arcade = FlowSmokeRun.Configure(Arcade, options.FlowSmoke);
        // Home: a PC plays free, without countdowns (the endless credit is the host factory's).
        if (Arcade.Home)
        {
            Arcade = Arcade with { FreePlay = true };
            options = options with { Countdown = false };
            Options = options;
        }
        var assetRoot = options.AssetRoot;
        // The cabinet's credit counter: lives until the process exits (coin mode only).
        Coins = Arcade.FreePlay ? null : new CoinBank(Arcade);
        // The game's own songs live beside the Lumen data (<data>/lumendata/packed).
        var dataRoot = Path.GetFullPath(Path.Combine(assetRoot, "..", ".."));
        // The window first, and the check screen in it while everything else loads (it took ~8 s on a big library
        // before anything showed, 4 s of them without a window).
        Application = new SdlApplication(
            Waddamburo.App.Hosting.SelfUpdate.WindowTitle,
            options.WindowWidth,
            options.WindowHeight,
            debugGpu: false,
            resizable: !Headless,
            highPixelDensity: !Headless,
            fullscreen: options.Fullscreen && !Headless,
            showCursor: Arcade.Home);
        Console.WriteLine($"Renderer: {Application.DescribeRendering()[0].Split('\t')[^1]}");
        Console.WriteLine($"System priority: {SystemPriority.Request()}.");
        _boot = new BootChecks(Application, options.ServiceFontPath ?? options.FontPath, interactive: Interactive);
        try
        {
            _boot.Begin("NETWORK SERVICE");
            Sync = new ScoreSync(Arcade, options.ScoresPath, Accounts, () => Arcade.UploadCustomSongs, CanUploadChart, () => Arcade.CardReader);
            // Not fatal: the game plays offline (scores wait for the server). Its first answer, up to 3 s.
            if (Sync.Health is { } health)
            {
                var link = _boot.Await(() =>
                {
                    for (var waited = 0; health.State == Online.LinkState.Checking && waited < 3000; waited += 50)
                        Thread.Sleep(50);
                    return health.State;
                });
                if (link != Online.LinkState.Online)
                    _boot.Warn(link switch
                    {
                        Online.LinkState.Checking or Online.LinkState.Timeout => "No answer",
                        Online.LinkState.NoInternet => "No internet",
                        Online.LinkState.Unreachable => "Server unreachable",
                        Online.LinkState.ServerError => $"Server error {health.StatusCode}",
                        Online.LinkState.NoToken => "No cabinet token",
                        _ => "Cabinet token refused",
                    });
            }
            // Not in scripted runs (benchmark, flow smoke, tick or frame limits): nobody is there to answer.
            if (Arcade.Home && !PlatformInfo.IsMobile && !Arcade.OsuLibrariesAsked && Interactive
                && Options.Benchmark == BenchmarkMode.Off && Options.FlowSmoke == FlowSmokeMode.Off)
                askOsuLibraries(_boot);
            _libraries = _boot.Background("SONG LIBRARY", () => SongLibraries.Load(dataRoot, Arcade, options.TjaRoot, _boot.Progress,
                () => _boot.Note(Strings.T("boot.building_cache"))));
            // Not fatal: the libraries that load are listed (the settings say what's wrong with the others).
            if (_libraries.Problems is { Count: > 0 } problems)
            {
                // A toast too: the boot's NG flashes by, and the library's other songs still list as if nothing were wrong.
                foreach (var (folder, why) in problems)
                    Sync.Notices.AddLocal(Strings.T("library.left_out", Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), why), NoticeSeverity.Critical);
                _boot.Warn(problems.Count == 1 ? "1 library left out" : $"{problems.Count} libraries left out",
                    problems.Select(static problem => $"{problem.Folder}: {problem.Why}"));
            }
            // The installations' folders are checked in the background after the start: the notices menu shows how far.
            if (_libraries.MetadataCache is { } metadataCache)
            {
                Waddamburo.Game.Flow.JobBoard.Job? checking = null;
                var jobs = Sync.Jobs;
                metadataCache.CheckProgress = (done, total) =>
                {
                    lock (jobs)
                    {
                        checking ??= jobs.Start(Strings.T("job.check_libraries"), total, quiet: true);
                        checking.Report(done);
                        if (done >= total)
                            checking.Complete();
                    }
                };
            }
            _boot.Begin("SONG CATALOG");
            var snapshot = _libraries.Snapshot;
            Assets = new CatalogAssetRouter([.. _libraries.Providers, ReceivedSongs]);
            _uploadCharts = new ConcurrentDictionary<string, CatalogAssetKey>(snapshot.Songs.Values.SelectMany(static song => song.Charts)
                .Select(static chart => new KeyValuePair<string, CatalogAssetKey>(chart.Key.ToString(), chart.ChartAsset)), StringComparer.Ordinal);
            Sync.UploadPending();
            // Next to the settings file (USRDIR/waddamburo), like the favourites; none without one.
            Modcharts = Options.ArcadePath is { } settingsFile ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFile))!, "modcharts") : null;
            // The one layout of earlier versions becomes the first of the list, and stays the active one.
            if (Modcharts is not null && Options.ArcadePath is { } config && Waddamburo.App.Gameplay.PlayerLayouts.Migrate(Modcharts) is { } migrated
                && Arcade.Layout is null)
            {
                Arcade = Arcade with { Layout = migrated };
                ArcadeSettings.SaveMenuSettings(config, Arcade);
            }
            ChartHashes = new ChartHashes(Sync.Scores, Assets.LoadChartAsync) { Jobs = Sync.Jobs, JobName = Strings.T("job.hash_library") };
            SongCatalog = new SongSelectCatalogView(snapshot);
            // Server crowns need every chart's hash before song select lists it.
            if (Sync.Online)
                ChartHashes.HashLibraryInBackground(snapshot.Songs.Values);
            // The dojo's series, like the song libraries: TaikOnline's official courses, then the player's own (TJA Dani folder).
            Dan.Load(new Waddamburo.Features.Dan.DanLibrary(snapshot, ChartHashes, Assets.LoadChartAsync),
                new Waddamburo.Features.Dan.OnlineDanCourses(options.ScoresPath is { } scores
                    ? Path.Combine(Path.GetDirectoryName(scores)!, "dan-courses.json") : null, Online.UpdateGate.Server(Arcade), Arcade.ServerInsecure),
                new Waddamburo.Features.Dan.TjaDanCourses(Arcade.TjaFolder ?? options.TjaRoot, Waddamburo.Providers.Tja.TjaCatalogProvider.RelativeChartPath));
            Events = new Waddamburo.Features.Events.EventsModule(Online.UpdateGate.Server(Arcade), Arcade.ServerInsecure);

            _boot.Begin("I/O");
            if (ApplyControls(warn: true) is { Count: > 0 } controls)
                _boot.Warn(controls.Count == 1 ? "Binding not understood" : $"{controls.Count} bindings not understood", controls);
            // Don-chan is Green's and Nijiiro's: Waddamburo's frontend has no mascot (no renderer, no model data read, no boot line).
            if (Frontend.Mascot)
                _boot.Begin("DON-CHAN");
            // Nijiiro's frontend: its own Don-chan (Data/x64's model and animation folders).
            var donRoot = Frontend.ScriptedScreens ? Frontends.NijiiroSceneFlow.DataFolder(Arcade) : options.DonRoot;
            DonRenderer = donRoot is null || !Frontend.Mascot ? null : Application.CreateDonRenderer(donRoot);
            if (DonRenderer is not null && cacheRoot is { } pictures)
                DonRenderer.PortraitCache = Path.Combine(pictures, "costume-pictures");
            Don = DonRenderer is null ? null : new DonPresentationController(DonRenderer);
            GreenSkin.Don = Don;
            if (Skin.Gameplay is Waddamburo.Skins.Nijiiro.NijiiroGameplaySkin nijiiro && Don is { } nijiiroDon)
                nijiiro.Don = (layer, lane, overlays, movie) =>
                {
                    // Both lanes face the notes (menu scripts can leave the second character mirrored); on AI battle's
                    // panel AI-Don faces Don-chan. Under a kusudama Katsu-chan turns to the centre (a balloon turns nobody).
                    var mirrored = movie.Label is null && lane == 1;
                    DonRenderer!.SetReversed(lane, mirrored);
                    // A lone right-drum player is 1P here, drawn with the second model: Don-chan's colours unless they chose some.
                    if (Credit.PlayerSide == 1 && !Credit.TwoPlayers && lane == 0 && TaikoGuest.Profiles[1]?.Look?.Colors is null)
                        DonRenderer.SetColors(1, DonColors);
                    return new Waddamburo.Skins.Green.Gameplay.TaikoDonPresentation(nijiiroDon, layer, lane, stage: movie.Label is null, overlays, movie)
                    {
                        InOverlay = lane == 1 ? inside => DonRenderer.SetReversed(lane, inside != mirrored) : null,
                    };
                };
            if (Frontend.ScriptedScreens && Don is { } luaDon)
                Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.Don = new(luaDon.GetSurface, () =>
                {
                    luaDon.Reset(DonPresentationLayout.Standard);
                    DonRenderer!.SetCameraLayout(Waddamburo.Platform.Sdl.Rendering.DonCameraLayout.Frame);
                    for (var side = 0; side < 2; side++)
                    {
                        DonRenderer.SetPaused(side, false);
                        DonRenderer.SetReversed(side, side == 1);
                    }
                },
                    (player, oneShot, loop) => luaDon.SetMotion(new(player, oneShot, loop)),
                    (player, reversed) => DonRenderer!.SetReversed(player, reversed),
                    (player, paused) => DonRenderer!.SetPaused(player, paused),
                    // Don-chan's colours (face red, body teal) and Katsu-chan's (swapped).
                    (player, kind) => DonRenderer!.SetColors(player, kind == 0 ? DonColors : (0x6CC3C6u, 0xF94C2Cu, 0xF8F0DCu)),
                    luaDon.SetLook);
            // Diagnostic: WADDAMBURO_DON_COSTUME=head,body,paint (or a single whole-costume id) dresses P1 at start.
            if (Don is not null && DiagnosticSwitches.DonCostume is { } costumeSetting)
            {
                var ids = costumeSetting.Split(',').Select(int.Parse).ToArray();
                Don.SetCostume(0, ids.Length == 1 ? DonCostume.FromWhole(ids[0]) : new DonCostume(null, ids[0], ids[1], ids.ElementAtOrDefault(2)));
            }
            // Diagnostic: WADDAMBURO_TITLE=plate:text and/or WADDAMBURO_NAME=name give P1 a guest profile with them.
            var diagnosticName = DiagnosticSwitches.Name;
            if (DiagnosticSwitches.Title is [var plate, ':', .. var titleText])
                TaikoGuest.Profiles[0] = ScoreProfile.LocalGuest with { Title = titleText, TitlePlate = plate - '0', AccountName = diagnosticName };
            else if (diagnosticName is { Length: > 0 })
                TaikoGuest.Profiles[0] = ScoreProfile.LocalGuest with { AccountName = diagnosticName };
            else if (DiagnosticSwitches.SignedIn && Options.Accounts?.Default is { } account)
                TaikoGuest.Profiles[0] = account.Profile;
            // Diagnostic: WADDAMBURO_DON_PUCHI=id puts that puchi chara beside P1 at start.
            if (Don is not null && int.TryParse(DiagnosticSwitches.DonPuchi, out var puchiSetting))
                Don.SetAccessory(0, puchiSetting);
            _boot.Begin("AUDIO DEVICE");
            var needsAudio = !Headless || options.JinglePath is not null || options.SoundRoot is not null;
            var audioDevice = AudioOutput.Start(needsAudio);
            if (DiagnosticSwitches.Profile && audioDevice is not null)
                Console.Error.WriteLine($"Profile audio: {audioDevice.Driver}, "
                    + $"{audioDevice.HardwareFormat.SampleRate} Hz, "
                    + $"{audioDevice.HardwareBufferFrames} hardware frames.");
            Audio = audioDevice is null ? null : new AudioEngine(audioDevice) { TraceContext = () => $"{DescribeScene()} at tick {Tick}" };
            _spectrum = Audio is null ? null : new AudioSpectrum(Audio.Mixer.Format.SampleRate);
            Previews = Audio is null
                ? null
                : new SongPreviewController(Audio, Assets, FindJingle("JINGLE_GENRE.nub") ?? nijiiroTune("bgm_senkyoku_v12a"),
                    FindJingle("JINGLE_WAIGENRE.nub"), FindJingle("JINGLE_AIBTL_GENRE.nub") ?? nijiiroTune("bgm_aisenkyoku_v12g"))
                {
                    // A song's beat comes from its first chart (they share their audio and its tempo).
                    Beats = new MusicBeats(song => FindSong(song)?.Descriptor.Charts.FirstOrDefault() is { } chart
                        ? Assets.LoadChartAsync(chart.Key, chart.ChartAsset).AsTask().GetAwaiter().GetResult() : null),
                };
            Jukebox = Previews is null ? null : new MenuJukebox(Previews, () => Select.ListedFolders());
            _mpris = Jukebox is null ? null : MprisPlayer.Start(Jukebox, jukeboxTitle);
            _boot.Begin("SOUND DATA");
            Sounds = Audio is null ? null : createSounds(Audio, options.SoundRoot, options.ArcadePath);
            _boot.Begin("GRAPHICS");
            Titles = new SongTitleTextureCache(Application, options.FontPath, asynchronous: !Headless, english: Arcade.EnglishTitles,
                squash: () => Arcade.SquashTitles, assetRoot: assetRoot);
            _songBackgrounds = new SongBackgroundService(Application, Assets);
            _pill = new PairingPill(Application, options.FontPath);
            _art = new NativeArt(Application, options.FontPath, dataRoot, asynchronous: !Headless);
            // Costume icons are pixel art: bilinear drawing rounded their corners (reported by the user).
            Waddamburo.Platform.Sdl.Rendering.LumenRenderFrameAdapter.NearestSurfaces = Waddamburo.Skins.Green.Art.CostumeIconTextures.IsIcon;
            AiBattle.Levels = Waddamburo.Game.Gameplay.GhostTuning.Load(dataRoot);
            AiBattle.Ranks = Waddamburo.Game.Gameplay.AiBattleRanks.Load(dataRoot);
            var support = Waddamburo.Game.Gameplay.SupportInfo.Load(dataRoot);
            _performance = new PerformanceOverlay(Application, () => Audio)
            {
                Online = () => Room?.Session?.Link is { State: Waddamburo.Services.Online.PeerLinkState.Direct or Waddamburo.Services.Online.PeerLinkState.Relayed } link
                    ? (link.State == Waddamburo.Services.Online.PeerLinkState.Relayed, link.RoundTrip) : null,
            };
            // A skin's author sees what its scripts cost (F5); WADDAMBURO_SCRIPT_PROFILE=1 for any run (a Switch build).
            if (SkinDevReload.Folder is not null || Environment.GetEnvironmentVariable("WADDAMBURO_SCRIPT_PROFILE") == "1")
                Waddamburo.Lumen.Runtime.LumenScriptProfiler.Enable();
            // ponytail: phones have no F5 yet; development builds start with the performance overlay on there.
            if (PlatformInfo.IsMobile && BuildInfo.Dev)
                _performance.Toggle();
            _timingMarks = new TimingMarkOverlay(Application);
            Painter = new OverlayPainter(Application, options.FontPath, asynchronous: !Headless);
            Book = Bookkeeping.Load(options.ArcadePath is { } settingsPath
                ? Path.Combine(Path.GetDirectoryName(settingsPath)!, Bookkeeping.FileName) : null);
            // Arcade: the service menu (Escape); home: the Escape menu's settings overlay.
            _cabinet = new CabinetControls(this, _input, resetForService, settings => _home!.Apply(settings));
            _service = new ServiceMenu(Application, options.ServiceFontPath ?? options.FontPath, Book)
            {
                PreviewDisplay = previewDisplay,
                StartBake = StartBake,
                LibraryProblems = _libraries.Problems,
                SwitchMode = options.ArcadePath is { } modePath ? settings => _cabinet.SwitchMode(modePath, settings) : null,
                ImportGreen = () =>
                {
                    RestartArguments = [Boot.ImportGreenArgument];
                    RequestRestart();
                },
            };
            _cabinet.Menu = _service;
            if (!Arcade.Home)
            {
                Book.PowerOnCount++;
                Book.Save();
            }
            _reviewBar = new ReviewOverlay(Painter);
            if (Arcade.Home)
                _notices = new NoticeOverlay(Painter, Sync.Notices, Sync.Jobs,
                    baid => Accounts?.Accounts.FirstOrDefault(account => account.Baid == baid)?.Name, Sync.MarkShown)
                    { Sound = don => Sounds?.Menu(don) };
            _boot.Begin("GAMEPLAY DATA");
            Gameplay = new TaikoGameplayPresentation(Skin.Gameplay, (lane, action) =>
            {
                // 音なし (reported on Discord): the hits are silent in songs only, the menus keep their drum.
                if (Arcade.DrumSoundInSongs)
                    Sounds?.Gameplay.PlayDrum(lane, action is TaikoInputAction.LeftDon or TaikoInputAction.RightDon);
                _rumble.Hit(lane, action);
            },
                (lane, sound, combo) =>
                {
                    Sounds?.Gameplay.Play(lane, sound, combo);
                    _rumble.Sound(lane, sound);
                },
                () => TimeSpan.FromMilliseconds(Arcade.DrumDebounceMs));
            // Other releases' installs (home's stock folders) name skins for the songs Green lacks.
            Skins = new GameplaySkinResolver(Path.GetFullPath(assetRoot), GameplaySkinResolver.MusicInfos(
                [dataRoot, .. Arcade.Home ? ArcadeSettings.Folders(Arcade.StockFolders).Select(Waddamburo.Providers.Stock.StockCatalogProvider.FindDataRoot).OfType<string>() : []]));
            EnsoLayout = GameplaySceneComposition.LoadLayout(assetRoot);

            (var diagnosticResult, _diagnosticWaiwai) = diagnosticResults(options.StartScene);
            _diagnosticResult = diagnosticResult;

            // A Green from before the update that added AI battle: the mode select leaves it out.
            AiBattle.Installed = Cli.GreenData.HasAiBattle(Path.GetDirectoryName(dataRoot)!);
            if (!AiBattle.Installed && Frontend.AiBattle)
            {
                _boot.Begin("AI BATTLE");
                _boot.Warn(Strings.T("boot.ai_battle_missing"));
            }

            if (Boot.HasGreenData && Interactive)
                checkGreenData(Path.GetDirectoryName(dataRoot)!);

            _boot.Begin("MOVIES");
            var flow = new GameFlowSession();
            Catalog = createSceneCatalog(options.StartScene);
            Credit.WaiwaiOutcome = () => Gameplay.WaiwaiOutcome ?? _diagnosticWaiwai;
            if (Options.StartScene is StartScene.DaniResultFail or StartScene.DaniResultClear)
                Dan.Result = diagnosticDan(Options.StartScene == StartScene.DaniResultClear);
            // Stock songs as supportinfo.xml lists them; any other song three steps below each course it has.
            // ponytail: three everywhere for custom songs, whether or not simplifying changes their charts.
            Hosts = createHosts(flow, snapshot, diagnosticResult, song => song.Key.Source == SongSourceKind.Stock
                ? support.GetValueOrDefault(song.Key.StableId) ?? [0, 0, 0, 0]
                : [.. Enumerable.Range(0, 4).Select(course => course > 0 && song.Charts.Any(chart => chart.Course == (TaikoCourse)course) ? 3 : 0)]);
            if (!Frontend.Attract)
                _avatars = new Frontends.AvatarCache(Options.Accounts,
                    Path.Combine(Path.GetDirectoryName(options.ScoresPath) ?? ".", "avatars"),
                    Online.UpdateGate.Server(Arcade) is { } avatarServer ? Waddamburo.Services.Scores.ScoreClient.CreateHttp(avatarServer, Arcade.ServerInsecure) : null);
            if (!Frontend.Attract && Arcade.Home && Options.Accounts is { } waddamburoBook)
                Setup = new Frontends.WaddamburoSetup(this, waddamburoBook, options.ScoresPath) { SeatFirst = Frontend.ScriptedScreens };
            else if (Arcade.Home && Options.Accounts is { } setupBook)
                _playerSetup = new PlayerSetupController(this, setupBook, options.FontPath, options.ServiceFontPath ?? options.FontPath, options.ScoresPath);
            (MovieContent, Upscale) = GameMovieContent.Create(Application, Skin, Path.GetFullPath(assetRoot), cacheRoot, () => Arcade);
            // Movie packages (USRDIR/waddamburo/movies/<archive>/<movie>) replace the game's movies one by one.
            var skinHome = options.ArcadePath is { } home ? Path.GetDirectoryName(Path.GetFullPath(home)) : null;
            var chosen = InstalledSkins.Choose(skinHome, Arcade.WaddamburoFrontend ? Arcade.SkinFolder : "", SkinDevReload.Folder, embedded: !Frontend.GameMovies);
            MovieContent.PackageRoot = chosen.Root;
            // Texture translation: the skin folder's, or a project the Translation Studio launched the game on.
            if ((TranslationProject ?? chosen.Root) is { } overrideRoot)
            {
                var overrides = GreenSkin.TextureOverrides = GreenOverrideRenderer.Open(overrideRoot, options.FontPath);
                SettingsCatalog.TextureLanguages = overrides.Strings.Languages;
                // ponytail: the language at load; changing it in settings shows after a restart.
                overrides.Strings.Language = CommandLine("--translation-language=") is { Length: > 0 } language ? language
                    : Arcade.TextureLanguage is "auto" or "" ? Strings.Language : Arcade.TextureLanguage;
            }
            SettingsCatalog.Installed = skinHome is null || !Arcade.WaddamburoFrontend ? [] : InstalledSkins.Choices(skinHome);
            if (chosen.Rejected)
            {
                var message = Strings.T("settings.skin.rejected", SkinDevReload.Folder ?? Arcade.SkinFolder);
                Console.Error.WriteLine(message);
                Sync.Notices.AddLocal(message, NoticeSeverity.Warning);
            }
            MovieContent.DecodeImage = GameMovieContent.DecodeImage;
            MovieContent.DecodeSized = GameMovieContent.DecodeSized;
            MovieContent.PixelsPerUnit = static () => GameMovieContent.PixelsPerUnit;
            GameMovieContent.PixelsPerUnit = GameMovieContent.PixelsPerUnitFor(Application.DrawnHeight);
            MovieContent.BundledRoot = Waddamburo.Game.Scenes.InstalledSkins.Bundled;
            // Nijiiro's frontend shows Green's overlays too: their art comes from the Green install, when there is one.
            if (Frontend.GreenOverlays && Boot.HasGreenData)
                MovieContent.FrontendTextures = LobbyArt.ForPackage;
            MovieContent.FrontendRoot = Frontend.GreenOverlays ? Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays : null;
            MovieContent.OwnRoot = Frontend.ScriptedScreens ? InstalledSkins.NijiiroScripts : null;
            static string? script(string scripts, string scene) => new[] { SkinDevReload.Folder, scripts }.OfType<string>()
                .Select(folder => Path.Combine(folder, scene, "main.as")).FirstOrDefault(File.Exists);
            // Green's player entry and song select run our scripts (the --skin-dev folder's first, so edits need no build).
            GreenSkin.EntryScript = Frontend.GameMovies ? script(InstalledSkins.GreenOverlays, "entry") : null;
            Waddamburo.Skins.Green.GreenSongSelectRewrite.Script = Frontend.GameMovies ? script(InstalledSkins.GreenOverlays, "song_select") : null;
            // Waddamburo's screens: the skin's scenes.json (the user's movies folder before the bundled one) over the built-in ones.
            Frontends.WaddamburoScreens.Instance.Skin = Waddamburo.Game.Scenes.SkinScenes.Find([MovieContent.PackageRoot, MovieContent.BundledRoot],
                static problem => Console.Error.WriteLine($"Skin scenes ignored: {problem}"));
            // Its fonts and text styles, from the same folder.
            Waddamburo.Game.Scenes.SkinTheme.Load([MovieContent.PackageRoot, MovieContent.BundledRoot],
                static problem => Console.Error.WriteLine($"Skin theme ignored: {problem}"));
            // Its own settings (skin.json): their page in the settings, Wd.setting in its scripts.
            var skinSettings = _skinSettings = Waddamburo.Game.Scenes.SkinSettings.Load([MovieContent.PackageRoot, MovieContent.BundledRoot], skinHome,
                static problem => Console.Error.WriteLine($"Skin settings ignored: {problem}"));
            if (_service is not null) _service.Skin = skinSettings;
            Waddamburo.Lumen.Runtime.LumenPlayer.SkinSetting = key => skinSettings.Get(key) switch
            {
                System.Text.Json.Nodes.JsonValue value when value.TryGetValue<bool>(out var flag) => LumenHostValue.FromBoolean(flag),
                System.Text.Json.Nodes.JsonValue value when value.TryGetValue<double>(out var number) => LumenHostValue.FromNumber(number),
                System.Text.Json.Nodes.JsonValue value when value.TryGetValue<string>(out var text) => LumenHostValue.FromString(text),
                _ => LumenHostValue.Undefined,
            };
            // Green's frontend: its overlays' fonts too (skins/green/text.json, names of their own).
            Waddamburo.Game.Scenes.SkinText.Current = Waddamburo.Game.Scenes.SkinText.Find([TranslationProject, MovieContent.PackageRoot, MovieContent.OwnRoot, MovieContent.BundledRoot,
                    Frontend.GreenOverlays ? Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays : null],
                static problem => Console.Error.WriteLine($"Skin text styles ignored: {problem}"));
            Application.SetSkinShaderRoots([MovieContent.PackageRoot ?? "", MovieContent.BundledRoot]);
            MovieContent.PreferBundled = () => Arcade.FreeMovies || !Frontend.GameMovies;
            // Waddamburo's frontend never shows a movie of the game's: a slot without one of ours shows a placeholder.
            MovieContent.PackagesOnly = () => !Frontend.GameMovies;
            if (Frontend.ScriptedScreens)
            {
                Waddamburo.Skins.Nijiiro.NijiiroSongSelectRewrite.Script = script(InstalledSkins.NijiiroScripts, "song_select");
                Waddamburo.Skins.Nijiiro.NijiiroEntryRewrite.Script = script(InstalledSkins.NijiiroScripts, "entry");
                MovieContent.Compose = static (archive, content, load) => Waddamburo.Skins.Nijiiro.NijiiroEntryRewrite.Compose(archive,
                    Waddamburo.Skins.Nijiiro.NijiiroSongSelectRewrite.Compose(archive, content, load), load);
                Frontends.NijiiroSceneFlow.UseEnsoMovies(MovieContent, Arcade);
                // Our own screens' packages wear Nijiiro's art (read again for each load, then let go).
                if (MovieContent.NulmRoot is { } lumen)
                    MovieContent.FrontendTextures = (_, archive, _) => archive.StartsWith("online/", StringComparison.Ordinal)
                        || archive.StartsWith("indicator/", StringComparison.Ordinal) ? new Waddamburo.Skins.Nijiiro.NijiiroArtwork(InstalledSkins.NijiiroScripts, lumen)
                        {
                            Sharpen = Upscale is { } tool ? texture => tool.Enlarged(texture, Application.SupportsBc7) : null,
                        }.Texture : null;
            }
            _presenter = new ScenePresenter(Application, MovieContent, () => Arcade.UpscaleTextures && Application.ShowUpscaled ? Upscale?.Scale ?? 0 : 0);
            Scenes = new SceneSwitcher(this, _presenter, flowOf, blackLoadingFrame);
            MovieContent.Reuse = _presenter.Reuse;
            ApplyDisplay();
            _loader = new LumenGameSceneLoader(MovieContent, Hosts);
            if (Frontend.GreenOverlays)
            {
                _overlayContent = new DirectoryLumenMovieContentSource(Path.Combine(Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays, "none"))
                {
                    PackageRoot = Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays,
                    OwnRoot = MovieContent.OwnRoot,
                    DecodeImage = GameMovieContent.DecodeImage,
                    DecodeSized = GameMovieContent.DecodeSized,
                    PixelsPerUnit = static () => GameMovieContent.PixelsPerUnit,
                    PackagesOnly = static () => true,
                    // The overlays' shared parts use the installed game's art, as the TaikOnline screen does.
                    FrontendTextures = (_, archive, movie) => MovieContent.FrontendTextures?.Invoke(MovieContent.AssetRoot, archive, movie),
                };
                _overlayLoader = new LumenGameSceneLoader(_overlayContent, Hosts);
            }
            else
                (_overlayContent, _overlayLoader) = (MovieContent, _loader);
            Coordinator = new GameFlowCoordinator(Catalog, _loader, flow);
            Overlay = new IntermissionOverlay(Application, _loader, Skin);
            // The intermissions are loaded once, up front: the rainbow must never stall a song's start.
            foreach (var intermission in new[] { Screens.Rainbow, Screens.Shutter, Screens.Fade, Screens.DanCover, Screens.DanExitCover, Screens.DanShutter })
                Overlay.Preload(intermission);
            if (Screens is Frontends.NijiiroScreens nijiiroScreens)
            {
                Overlay.Preload(nijiiroScreens.DanSong);
                Overlay.Preload(nijiiroScreens.AiSong);
            }
            _loader.Prepare = prepareMovie; // after the intermissions: they load before the shell's state exists
            Sounds?.PreloadMusic();

            _gameplay = new GameplayFlow(this);
            _rumble = new Rumble(this, _gameplay);
            _presence = new PresenceReporter(this, _gameplay);
            _attract = new AttractFlow(this, _gameplay, AttractMovie.Discover(Path.Combine(dataRoot, "movie")),
                AttractMovie.Opening(Path.Combine(dataRoot, "movie"), Path.Combine(assetRoot, "attract", "title", "packeddata.ddp")));
            var calibration = new CalibrationFlow(this);
            var benchmarkSong = new BenchmarkFlow(this);
            if (options.Benchmark != BenchmarkMode.Off || options.Play is not null)
            {
                // The same demo songs and scene parts every run.
                Random = new Random(20261105);
                benchmarkSong.Play = options.Play;
                _benchmark = new BenchmarkRun(this, benchmarkSong, options.Benchmark == BenchmarkMode.Restart, options.Play);
            }
            _home = new HomeControls(this, _gameplay, calibration);
            Editor = new EffectsEditorHost(this, _gameplay, () => _home.CloseForEffectsEditor());
            _search = new SongSearch(this, _libraries.Snapshot);
            DonRoom = new DonRoomFlow(this);
            Modal = new ModalDialog(Application, options.ServiceFontPath ?? options.FontPath, don => Sounds?.Menu(don));
            _scores = new ScoreListOverlay(this, Painter, new OptionIcons(Application, options.AssetRoot, () => Frontend.GameMovies));
            Lobby = new OnlineLobby(this);
            Room = new RoomOverlay(this, Painter);
            OnlineMode = Frontend.GameMovies || Frontend.ScriptedScreens ? new SongSelectOnlineFrontend(this) : new OnlineFrontend(this);
            Lobby.Alone += OnlineMode.Alone;
            Match = new OnlineMatch(this);
            CustomUploadPrompt = new CustomUploadPrompt(this, options.ServiceFontPath ?? options.FontPath);
            DeviceTransfer = new DeviceTransfer(this, _libraries.SyncLibraries(dataRoot, Modcharts));
            // TaikOnline's pages draw costume icons from here, never from the website (lives as long as the game).
            _assetBridge = Waddamburo.App.Sync.AssetBridge.Start(dataRoot);
            _inputOverlays = [_search, _scores, OnlineMode.Overlay, CustomUploadPrompt, .. _notices is null ? (IInputOverlay[])[] : [_notices], Modal];
            Reload = new SongSelectReload(this);
            if (Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--attach=", StringComparison.Ordinal)) is { } attach
                && int.TryParse(attach[9..], out var port))
                _editorLink = new SkinEditorLink(this, chosen.Rejected ? MovieContent.BundledRoot : chosen.Root ?? MovieContent.BundledRoot, port, swapMovie);
            Application.MediaKey = key => Jukebox?.Press(key);
            if (!chosen.Rejected && SkinDevReload.Folder is { } developed)
                _skinDev = new SkinDevReload(this, developed, _presenter.ForgetKept, swapMovie);
            // A project the Translation Studio launched the game on: a save there shows at once (its textures swapped).
            else if (TranslationProject is { } translation)
                _skinDev = new SkinDevReload(this, translation, _presenter.ForgetKept, retexture: (index, content) =>
                {
                    _presenter.AddSceneTextures(content);
                    Active.Retexture(index, content);
                });
            if (TranslationProject is not null)
                // The Studio's commands on stdin: "pick" turns the inspect mode on (a click then sends the texture back).
                new Thread(() =>
                {
                    try
                    {
                        using var input = new StreamReader(Console.OpenStandardInput());
                        while (input.ReadLine() is { } line)
                            if (line.Trim() == "pick") Application.SetInspect(true);
                    }
                    catch (IOException) { }
                }) { IsBackground = true, Name = "Translation Studio commands" }.Start();
            var entry = new EntryFlow(this);
            var ending = new CreditEndFlow(this, _gameplay);
            var songSelect = SongSelectFlow = new SongSelectFlow(this, _gameplay, calibration);
            _scenes = Frontend.ScriptedScreens ? nijiiroFlows(entry, songSelect, _gameplay, calibration, benchmarkSong)
                : !Frontend.Attract
                ? waddamburoFlows(entry, songSelect, _gameplay, calibration, benchmarkSong)
                : flowTable(_attract, entry, songSelect, _gameplay, calibration, benchmarkSong, ending, new OnlineFlow(this), DonRoom);
            if (options.FlowSmoke != FlowSmokeMode.Off)
            {
                Random = new Random(20261118); // the same demo songs and scene parts every run
                _flowSmoke = new FlowSmokeRun(this, _gameplay, songSelect, options.FlowSmoke, options.FlowSmokeSong);
            }
        }
        catch (Exception exception) when (exception is not BootClosedException)
        {
            throw _boot.Fail(exception);
        }
    }

    private string? nijiiroTune(string bank) => Frontend.ScriptedScreens && Frontends.NijiiroSceneFlow.DataFolder(Arcade) is { } data
        && Path.Combine(data, "sound", bank + ".nus3bank") is var path && File.Exists(path) ? path : null;

    public string? FindJingle(string fileName)
    {
        // The game's jingles are Green's frontend's; Waddamburo's plays none of the game's sounds.
        if (Options.SoundRoot is null || !Frontend.GameSounds)
            return null;
        var path = Path.Combine(Path.GetFullPath(Options.SoundRoot), "bgm", "nub", fileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// The audio output's settings changed: the game stops everything, goes back to the attract and opens the new output
    /// in place (no restart, no library scan). False when it can't (no audio, or the new output runs at another sample
    /// rate than the mix): the caller restarts.
    /// </summary>
    public bool SwitchAudioOutput()
    {
        if (Audio is null)
            return false;
        resetForService();
        return AudioOutput.Switch(Audio);
    }

    private FlowScene flowOf(SceneId scene) => _scenes[scene];

    /// <summary>
    /// A home account's live fields (Don Medals, locks, rewards to show) from the server, in the background: the stored
    /// account keeps only its name and looks. At the player setup and each time Song Select comes back.
    /// </summary>
    public void RefreshPlayer(int side)
    {
        // A cabinet's cards come with their profile; only an account's token reads /me.
        if (TaikoGuest.Profiles[side] is not { Token: not null } player || Sync.ServerFor(player) is not var (client, baid) || baid is not null)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (await client.MeAsync().ConfigureAwait(false) is { } current && TaikoGuest.Profiles[side] is { } joined && joined.Baid == current.Baid)
                    TaikoGuest.Profiles[side] = joined with { Medals = current.Medals, LastMedalDay = current.LastMedalDay,
                        Locked = current.Locked, PendingRewards = current.PendingRewards,
                        NijiiroRewardsSeen = current.NijiiroRewardsSeen };
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine($"Warning ACCOUNT: player {side + 1}'s profile not refreshed ({exception.Message}).");
            }
        });
    }

    /// <summary>
    /// Song Select's "New rewards": reward_shop's medal screen hands the player's pending rewards over (no medals paid),
    /// then Song Select comes back.
    /// </summary>
    public void ShowRewards()
    {
        if (!Rewards.ShowPending(Players.JoinedSides))
            return;
        SongSelectFlow.AbandonCover(); // asked for just after a pick
        Catalog.Replace(Waddamburo.Skins.Green.GreenScenes.HomeRewards);
        Scenes.FadeTo(FlowScenes.RewardShop);
    }

    /// <summary>
    /// The entry offers the reward shop once its goods are in: a card read (arcade) or an account chosen in the home player
    /// setup, on a server.
    /// </summary>
    public void FetchShop(int side, ScoreProfile player)
    {
        if (Sync.ServerFor(player) is var (client, baid))
            Shop.Fetch(side, client, baid);
    }

    public void Dispose()
    {
        _editorLink?.Dispose();
        if (_framesBuilt > 0)
        {
            var seconds = System.Diagnostics.Stopwatch.GetElapsedTime(_firstFrameAt).TotalSeconds;
            Console.WriteLine(System.FormattableString.Invariant(
                $"Frames: {_framesBuilt} in {seconds:F1} s ({_framesBuilt / seconds:F0} fps), building {System.Diagnostics.Stopwatch.GetElapsedTime(0, _frameBuildTicks).TotalMilliseconds / _framesBuilt:F3} ms a frame."));
        }
        Editor?.Close();
        _playerSetup?.Dispose();
        Setup?.Dispose();
        _art?.Dispose();
        Painter.Dispose();
        Rankings?.Dispose();
        _pill.Dispose();
        _performance.Dispose();
        _notices?.Dispose();
        _timingMarks.Dispose();
        _songBackgrounds.Dispose();
        Titles.Dispose();
        _mpris?.Dispose();
        Previews?.Dispose();
        Audio?.Dispose();
        AudioOutput.Dispose();
        DonRenderer?.Dispose();
        Bake?.Stop(); // it upscales through the tool disposed next
        SceneTextures.Upscaler?.Dispose();
        Modal.Dispose();
        CustomUploadPrompt.Dispose();
        DeviceTransfer.Dispose(); // both own an OverlayMenu, whose textures go through Application
        Room.Dispose();
        Application.Dispose();
        _libraries.Dispose();
        Sync.Dispose();
        _presence?.Dispose();
    }

}

// The input trace's card lines (GameShell.TakeCard, WADDAMBURO_CARD_REPLAY).
[System.Text.Json.Serialization.JsonSerializable(typeof(ScoreProfile))]
internal sealed partial class CardReplayJson : System.Text.Json.Serialization.JsonSerializerContext;
