using Waddamburo.Features;
using System.Collections.Concurrent;
using System.Globalization;
using System.Diagnostics;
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
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.App.Home;
using Waddamburo.Skins.Green.Screens;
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
internal sealed record DirectPlay(string Chart, TaikoCourse Course, int Players, string? Layout = null, string? Enso = null);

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
    public Waddamburo.Game.ISkin Skin => Frontend.GameMovies ? GreenSkin : _ownSkin ??= new Frontends.WaddamburoSkin();
    private Frontends.WaddamburoSkin? _ownSkin;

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
    private string? jukeboxTitle() => Jukebox?.Song?.Descriptor.Title is { } title
        ? (Arcade.EnglishTitles ? title.English : title.Japanese) ?? title.Primary : null;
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

    // Waddamburo's frontend: who plays (Guest or a stored account), as a session starts.
    private readonly Frontends.AccountPicker? _accountPicker;

    /// <summary>Waddamburo's "who's playing?" (none on Green's frontend).</summary>
    internal Frontends.AccountPicker? AccountPicker => _accountPicker;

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
    public TextureBake? Bake { get; set; }

    public EnsoLayout EnsoLayout { get; }
    public PlayRequestState PlayRequests { get; } = new();
    public SceneCatalog Catalog { get; }

    /// <summary>The frontend's screens: Green's traced compositions, or Waddamburo's own movies only.</summary>
    public IScreenCompositions Screens => Frontend.GameMovies ? Waddamburo.Skins.Green.GreenScreens.Instance : Frontends.WaddamburoScreens.Instance;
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
    public Waddamburo.Features.Rewards.RewardsModule Rewards => _rewards ??= new(Credit, Sync.ServerFor, () => Sync.Scores);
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
    // The app's and the session's state, told every tick to each movie of ours on stage (free-movies.md, Scopes): the
    // screen, the credits, the network, who plays and their names. Publish tells a movie only what changed.
    // ponytail: rebuilt every tick (a few small values); events from the coin bank and the link if it ever shows.
    /// <summary>A side's player's account picture as a surface (Waddamburo's accounts); null for a guest.</summary>
    internal Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey? AvatarOf(int side) => AvatarOf(TaikoGuest.Profiles[side]);

    /// <summary>A profile's account picture as a surface, once downloaded; null for none (a guest, a picture not yet here).</summary>
    internal Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey? AvatarOf(Waddamburo.Game.Scores.ScoreProfile? profile) =>
        _accountPicker?.AvatarFile(profile) is { } avatar ? Titles.GetImage(avatar) : null;

    private string? _screenName, _screenFrom; // screen.name now and the one before it (screen.from)

    private readonly List<Waddamburo.Lumen.Runtime.LumenPlayer> _providerMovies = [];
    private readonly LumenHostValue[] _playerNames = new LumenHostValue[2];
    private readonly string?[] _boardAvatarPath = new string?[2];
    private readonly Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey[] _boardAvatarKey = new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey[2];

    private void publishAppState(FlowScene scene)
    {
        _providerMovies.Clear();
        foreach (var layer in Active.Player.Layers)
            if (layer.Player.UsesProvider)
                _providerMovies.Add(layer.Player);
        if (_indicators is { } indicators)
            foreach (var layer in indicators.Scene.Player.Layers)
                if (layer.Player.UsesProvider)
                    _providerMovies.Add(layer.Player);
        if (Overlay.Player is { UsesProvider: true } shown)
            _providerMovies.Add(shown);
        if (_providerMovies.Count == 0)
            return;
        var screenName = screenNameOf(scene, Active.Id);
        if (screenName != _screenName)
            (_screenFrom, _screenName) = (_screenName, screenName);
        publishAppState(_providerMovies, Active.Id, screenName, _screenFrom, boards: true);
    }

    private static string screenNameOf(FlowScene flow, SceneId scene) => flow.ScreenFor(scene) switch
    {
        ScreenKind.Boot => "boot",
        ScreenKind.Attract => "attract",
        ScreenKind.Title => "title",
        ScreenKind.Demo => "demo",
        ScreenKind.Entry => "entry",
        ScreenKind.Select => "select",
        ScreenKind.Tutorial => "tutorial",
        ScreenKind.DanSelect => "danSelect",
        ScreenKind.Play => "play",
        ScreenKind.Result => "result",
        ScreenKind.Retry => "retry",
        ScreenKind.GameOver => "gameover",
        var kind => kind.ToString().ToLowerInvariant(),
    };

    private static string linkStateName(Online.LinkState state) => state switch
    {
        Online.LinkState.Checking => "checking",
        Online.LinkState.Online => "online",
        Online.LinkState.NoInternet => "noInternet",
        Online.LinkState.Unreachable => "unreachable",
        Online.LinkState.Timeout => "timeout",
        Online.LinkState.ServerError => "serverError",
        Online.LinkState.NoToken => "noToken",
        Online.LinkState.Unauthorized => "unauthorized",
        _ => "none",
    };

    // A screen's movie being loaded, before its first frame: the app's state as the screen will have it, then what its
    // flow tells its movies (FlowScene.Prepare), so a script reads them from its first line.
    private void prepareMovie(SceneId scene, Waddamburo.Lumen.Runtime.LumenPlayer movie)
    {
        if (!movie.UsesProvider || !_scenes.TryGetValue(scene, out var flow))
            return;
        var name = screenNameOf(flow, scene);
        _providerMovies.Clear();
        _providerMovies.Add(movie);
        publishAppState(_providerMovies, scene, name, name != _screenName ? _screenName : _screenFrom, boards: false);
        flow.Prepare(scene, movie);
    }

    private void publishAppState(List<Waddamburo.Lumen.Runtime.LumenPlayer> movies, SceneId shown, string screenName, string? screenFrom, bool boards)
    {
        var screen = LumenHostValue.FromString(screenName);
        var network = LumenHostValue.FromString(Sync.Health is { } health ? linkStateName(health.State) : "none");
        static LumenHostValue number(int? value) => value is { } some ? LumenHostValue.FromNumber(some) : LumenHostValue.Undefined;
        static LumenHostValue text(string? value) => value is { } some ? LumenHostValue.FromString(some) : LumenHostValue.Undefined;
        var joined = Players.JoinedSides;
        // The screen's countdown, as its host runs it (the game's screens and ours alike).
        var timer = number(shown == FlowScenes.Entry ? Hosts.Entry?.Session?.TimeLeft
            : shown == FlowScenes.SongSelect ? Hosts.SongSelect?.Session.TimeLeft : null);
        // Song select's tab: which song of the credit comes next (the game has art for 1 to 4; home shows none).
        var stage = shown == FlowScenes.SongSelect && !Arcade.Home ? Credit.SongsPlayed + 1 : (int?)null;
        var card = Sync.Pairing?.Shown();
        // The beat of the song previewing now, for movies that move with it.
        var nowPlaying = Previews?.NowPlaying();
        var beat = nowPlaying is { } playing ? Previews!.Beats?.At(playing.Song, playing.Position) : null;
        // Audio spectrum (FFT) for visualizers: updated once per tick from the mixer's current music output.
        if (_spectrum is not null && Audio is not null && _spectrumTick != Tick)
        {
            _spectrumTick = Tick;
            // Skin shader audio only while one draws; the tick it stops sends silence once (HighResolution clears it).
            var feed = _spectrum.HighResolution || Application.SkinShadersDrawn;
            _spectrum.HighResolution = Application.SkinShadersDrawn;
            _spectrum.Update(Audio.Mixer);
            if (feed)
            {
                _spectrum.CopyAudioTextureR8(_audioTextureBytes);
                Application.UpdateAudio(_audioTextureBytes, _spectrum.HighResolution ? _spectrum.Levels : default);
            }
        }
        // Blurred song background for Entry and Song Select: keeps the previous backdrop during hover debounce so
        // switching songs crossfades smoothly, and clears when hovering a folder or leaving the menus.
        if (shown == FlowScenes.Entry)
        {
            var entrySong = Jukebox?.Song?.Descriptor ?? (nowPlaying is { } np ? FindSong(np.Song)?.Descriptor : null);
            _songBackgrounds.Select(entrySong?.BackgroundAsset);
        }
        else if (shown == FlowScenes.SongSelect)
        {
            if (nowPlaying is { } np)
                _songBackgrounds.Select(FindSong(np.Song)?.Descriptor.BackgroundAsset);
            else if (Previews?.RequestedSong is null)
            {
                var cursor = Hosts.SongSelect?.SongUnderCursor?.Descriptor;
                _songBackgrounds.Select(cursor is { AudioAsset: null } ? cursor.BackgroundAsset : null);
            }
        }
        else
        {
            _songBackgrounds.Select(null);
        }
        // The menu's music player's song (its title as the song list shows it).
        var song = Jukebox is { Active: true, Song.Descriptor: { } playingSong }
            ? (Title: jukeboxTitle(), playingSong.Artist, Jukebox.Category) : default((string? Title, string? Artist, string? Category)?);
        var hasBackground = LumenHostValue.FromBoolean(_songBackgrounds.HasBackground);
        var backgroundSlot = _songBackgrounds.ActiveSlot is { } bgSlot
            ? LumenHostValue.FromNumber(bgSlot) : LumenHostValue.Undefined;
        var fftCount = LumenHostValue.FromNumber(AudioSpectrum.BandCount);
        var noticeCount = LumenHostValue.FromNumber(Sync.Notices.Current.Count);
        var energy = LumenHostValue.FromNumber(_spectrum is not null ? Math.Round(_spectrum.Energy, 3) : 0);
        var bass = LumenHostValue.FromNumber(_spectrum is not null ? Math.Round(_spectrum.Bass, 3) : 0);
        for (var side = 0; side < 2; side++)
            _playerNames[side] = joined.Contains(side) ? LumenHostValue.FromString(TaikoGuest.Profiles[side]?.DisplayName ?? Strings.T("setup.guest"))
                : LumenHostValue.Undefined;
        for (var m = 0; m < movies.Count; m++)
        {
            var movie = movies[m];
            movie.Publish("screen.name", screen);
            movie.Publish("app.platform", s_platform);
            movie.Publish("app.arcade", LumenHostValue.FromBoolean(!Arcade.Home));
            movie.Publish("allow.scores", LumenHostValue.FromBoolean(ScoresAllowed));
            movie.Publish("screen.from", text(screenFrom));
            movie.Publish("seat.open", LumenHostValue.FromBoolean(Setup?.IsOpen == true || _playerSetup?.IsOpen == true && movie == Hosts.Entry?.Movie));
            if (movie == Hosts.Entry?.Movie && providerEntry())
                publishEntryTools(movie);
            movie.Publish("stage.width", LumenHostValue.FromNumber(Waddamburo.Lumen.Rendering.LumenStage.Width));
            movie.Publish("ui.scale", LumenHostValue.FromNumber(Math.Round(Waddamburo.Lumen.Rendering.LumenStage.UiScale, 3)));
            movie.Publish("notices.count", noticeCount);
            movie.Publish("music.beat", beat is { } now ? LumenHostValue.FromNumber(now.Beat) : LumenHostValue.Undefined);
            movie.Publish("music.bpm", beat is { } tempo ? LumenHostValue.FromNumber(tempo.Bpm) : LumenHostValue.Undefined);
            movie.Publish("music.title", text(song?.Title));
            movie.Publish("music.artist", text(song?.Artist));
            movie.Publish("music.category", text(song?.Category));
            movie.Publish("music.paused", LumenHostValue.FromBoolean(Jukebox?.Paused == true));
            movie.Publish("music.fft.count", fftCount);
            movie.Publish("music.energy", energy);
            movie.Publish("music.bass", bass);
            if (_spectrum is not null)
            {
                var bands = _spectrum.Bands;
                for (var b = 0; b < bands.Length; b++)
                    movie.PublishItem("music.fft", b, LumenHostValue.FromNumber(Math.Round(bands[b], 3)));
            }
            else
            {
                for (var b = 0; b < AudioSpectrum.BandCount; b++)
                    movie.PublishItem("music.fft", b, LumenHostValue.FromNumber(0));
            }
            movie.Publish("music.background", hasBackground);
            movie.Publish("music.background.slot", backgroundSlot);
            if (shown == FlowScenes.Entry || shown == FlowScenes.SongSelect)
            {
                movie.SetNativeFill("songBg", SongBackgroundService.CurrentSurface);
                movie.SetNativeFill("songBg0", SongBackgroundService.Slot0Surface);
                movie.SetNativeFill("songBg1", SongBackgroundService.Slot1Surface);
            }
            movie.Publish("credits.freePlay", LumenHostValue.FromBoolean(Coins is null));
            movie.Publish("credits.count", number(Coins?.Credits));
            movie.Publish("credits.service", Coins is { } bank ? LumenHostValue.FromBoolean(bank.Service) : LumenHostValue.Undefined);
            movie.Publish("credits.toJoin", number(Coins?.Missing(joined.Count)));
            movie.Publish("credits.shown", LumenHostValue.FromBoolean(!HideArcadeHud));
            movie.Publish("network.state", network);
            movie.Publish("timer.left", timer);
            movie.Publish("timer.shown", LumenHostValue.FromBoolean(!HideArcadeHud));
            movie.Publish("card.accepting", card is { } pairing ? LumenHostValue.FromBoolean(pairing.Accepting) : LumenHostValue.Undefined);
            movie.Publish("card.code", text(card?.Code));
            movie.Publish("card.codeSeconds", card?.Code is null ? LumenHostValue.Undefined : number(card.Value.Seconds));
            movie.Publish("card.linking", text(card?.Linking));
            movie.Publish("card.linkSeconds", card?.Linking is null ? LumenHostValue.Undefined : number(card.Value.Seconds));
            movie.Publish("card.player", text(card?.Player ?? (shown == FlowScenes.Entry ? Hosts.Entry?.Session?.Card?.DisplayName : null)));
            for (var side = 0; side < 2; side++)
            {
                movie.Publish("player.joined", LumenHostValue.FromBoolean(joined.Contains(side)), side + 1);
                movie.Publish("player.name", _playerNames[side], side + 1);
                movie.Publish("player.guest", LumenHostValue.FromBoolean(TaikoGuest.Profiles[side]?.Token is null), side + 1);
            }
        }
        // ponytail: the boards are told on the screen's first tick, not before its first frame.
        if (!boards || shown != FlowScenes.Entry && shown != FlowScenes.SongSelect)
            return;
        // The front-end screens' parts: the timer's song tab, and each name board told its own drum's player (the
        // engine laid the boards out; the entry's centre board shows a paired card's player).
        var layers = Active.Layers;
        for (var index = 0; index < layers.Length; index++)
        {
            var movie = Active.Player.Layers[index].Player;
            if (!movie.UsesProvider)
                continue;
            var definition = layers[index].Definition;
            var name = Path.GetFileNameWithoutExtension(definition.MovieId.AsSpan());
            if (name.SequenceEqual("time_counter"))
            {
                movie.Publish("song.stage", number(stage is > 4 ? 4 : stage));
                movie.Publish("song.finalStage", LumenHostValue.FromBoolean(stage >= Arcade.SongsPerSession));
            }
            else if (name.SequenceEqual("player_name"))
            {
                var side = FlowScenes.BoardSide(definition);
                var cardBoard = side is null && shown == FlowScenes.Entry && definition.Transform.Y == 185;
                movie.Publish("player.joined", LumenHostValue.FromBoolean(side is { } drum ? joined.Contains(drum)
                    : cardBoard && (card?.Player ?? Hosts.Entry?.Session?.Card?.DisplayName) is not null));
                var waiting = card?.Player ?? Hosts.Entry?.Session?.Card?.DisplayName;
                movie.Publish("player.name", side is { } own ? _playerNames[own] : cardBoard ? text(waiting) : LumenHostValue.Undefined);
                movie.Publish("player.side", side is { } boardSide ? LumenHostValue.FromNumber(boardSide) : LumenHostValue.Undefined);
                // The player's play options (they carry over from song to song): our board shows them as symbols.
                if (side is { } optionSide)
                {
                    // Online, the other player's board: their options (live as they choose them), not this game's for that drum.
                    if (optionSide == Credit.PartnerSide && Match.PartnerOptions is { } theirs)
                        SongSelect.SongSelectFlow.publishOptions(movie, theirs, 0);
                    else
                        SongSelect.SongSelectFlow.publishOptions(movie, optionSide, 0);
                }
                // Our boards show the player's avatar in their "avatar" slot (Waddamburo's accounts; a guest has none).
                if (side is { } player && joined.Contains(player) && _accountPicker?.AvatarFile(TaikoGuest.Profiles[player]) is { } avatar)
                {
                    if (_boardAvatarPath[player] != avatar)
                    {
                        _boardAvatarPath[player] = avatar;
                        _boardAvatarKey[player] = Titles.GetImage(avatar);
                    }
                    movie.SetNativeFill("avatar", _boardAvatarKey[player]);
                }
            }
        }
    }

    // A menu screen of ours hears every drum's hits (drum.hit, per drum: a cursor per player), and the engine plays
    // their feedback (ui.don, ui.ka), as it plays the drums in a song. The game's menus play their own.
    // OwnDrumSounds: a movie that plays them itself (drum.sounds); a drum nobody joined on is silent, as on the game.
    public LumenPlayer? OwnDrumSounds { get; set; }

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
            exclusive && mode.Fullscreen || uncapped ? 0 : Arcade.FpsCap, Arcade.RenderHeight, Arcade.FrameLatency);
        Application.ApplyDisplay(display);
        // The stage is 720 lines: 1080p loads textures at 1.5x, 1440p at 2x, 4K at the model's 3x.
        if (Upscale is not null)
            Upscale.Scale = Math.Clamp(Math.Ceiling(Application.StageHeight(display) / 720d * 2) / 2, 1, 3);
    }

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
            var own = !Frontend.GameMovies && SkinDevReload.Folder is null && Arcade.SkinFolder.Length > 0;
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
        Console.WriteLine($"Renderer: {Application.GpuDriver}");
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
            // Don-chan is Green's: Waddamburo's frontend has no mascot (no renderer, no model data read, no boot line).
            if (Frontend.Mascot)
                _boot.Begin("DON-CHAN");
            DonRenderer = options.DonRoot is null || !Frontend.Mascot ? null : Application.CreateDonRenderer(options.DonRoot);
            Don = DonRenderer is null ? null : new DonPresentationController(DonRenderer);
            GreenSkin.Don = Don;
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
                : new SongPreviewController(Audio, Assets, FindJingle("JINGLE_GENRE.nub"), FindJingle("JINGLE_WAIGENRE.nub"),
                    FindJingle("JINGLE_AIBTL_GENRE.nub"))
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
            _art = new NativeArt(Application, options.FontPath, dataRoot);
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
                    baid => Accounts?.Accounts.FirstOrDefault(account => account.Baid == baid)?.Name, Sync.MarkShown);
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

            // A Green from before the update that added AI battle (the web archive's): the mode select leaves it out.
            AiBattle.Installed = Cli.GreenData.HasAiBattle(Path.GetDirectoryName(dataRoot)!);
            if (!AiBattle.Installed && Frontend.AiBattle)
            {
                _boot.Begin("AI BATTLE");
                _boot.Warn(Strings.T("boot.ai_battle_missing"));
            }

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
                _accountPicker = new Frontends.AccountPicker(Application, options.FontPath, Options.Accounts,
                    Path.Combine(Path.GetDirectoryName(options.ScoresPath) ?? ".", "avatars"),
                    Online.UpdateGate.Server(Arcade) is { } avatarServer ? Waddamburo.Services.Scores.ScoreClient.CreateHttp(avatarServer, Arcade.ServerInsecure) : null);
            if (!Frontend.Attract && Arcade.Home && Options.Accounts is { } waddamburoBook)
                Setup = new Frontends.WaddamburoSetup(this, waddamburoBook, options.ScoresPath);
            else if (Arcade.Home && Options.Accounts is { } setupBook)
                _playerSetup = new PlayerSetupController(this, setupBook, options.FontPath, options.ServiceFontPath ?? options.FontPath, options.ScoresPath);
            // The settings file sits in USRDIR/waddamburo, the caches under it unless cache_folder moves them.
            var cacheRoot = options.ArcadePath is { } settings
                ? ArcadeSettings.CacheRoot(Path.GetDirectoryName(Path.GetFullPath(settings))!, Arcade.CacheFolder) : null;
            (MovieContent, Upscale) = GameMovieContent.Create(Application, Skin, Path.GetFullPath(assetRoot), cacheRoot, () => Arcade);
            // Movie packages (USRDIR/waddamburo/movies/<archive>/<movie>) replace the game's movies one by one.
            var skinHome = options.ArcadePath is { } home ? Path.GetDirectoryName(Path.GetFullPath(home)) : null;
            var chosen = InstalledSkins.Choose(skinHome, Frontend.GameMovies ? "" : Arcade.SkinFolder, SkinDevReload.Folder, embedded: !Frontend.GameMovies);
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
            SettingsCatalog.Installed = skinHome is null || Frontend.GameMovies ? [] : InstalledSkins.Choices(skinHome);
            if (chosen.Rejected)
            {
                var message = Strings.T("settings.skin.rejected", SkinDevReload.Folder ?? Arcade.SkinFolder);
                Console.Error.WriteLine(message);
                Sync.Notices.AddLocal(message, NoticeSeverity.Warning);
            }
            MovieContent.DecodeImage = GameMovieContent.DecodeImage;
            MovieContent.DecodeSized = GameMovieContent.DecodeSized;
            MovieContent.PixelsPerUnit = static () => GameMovieContent.PixelsPerUnit;
            GameMovieContent.PixelsPerUnit = GameMovieContent.PixelsPerUnitFor(Application.GetPixelSize().Height);
            MovieContent.BundledRoot = Waddamburo.Game.Scenes.InstalledSkins.Bundled;
            if (Frontend.GameMovies)
                MovieContent.FrontendTextures = LobbyArt.ForPackage;
            MovieContent.FrontendRoot = Frontend.GameMovies ? Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays : null;
            static string? greenScript(string scene) =>
                new[] { SkinDevReload.Folder, InstalledSkins.GreenOverlays }.OfType<string>()
                    .Select(folder => Path.Combine(folder, scene, "main.as")).FirstOrDefault(File.Exists);
            // Green's player entry and song select run our scripts (the --skin-dev folder's first, so edits need no build).
            // ponytail: WADDAMBURO_GREEN_ENTRY=0 and WADDAMBURO_GREEN_SONG_SELECT=0 go back to the movies' own code
            // until their hosts are removed.
            GreenSkin.EntryScript = Frontend.GameMovies
                && Environment.GetEnvironmentVariable("WADDAMBURO_GREEN_ENTRY") != "0" ? greenScript("entry") : null;
            Waddamburo.Skins.Green.GreenSongSelectRewrite.Script = Frontend.GameMovies
                && Environment.GetEnvironmentVariable("WADDAMBURO_GREEN_SONG_SELECT") != "0"
                ? greenScript("song_select") : null;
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
            Waddamburo.Game.Scenes.SkinText.Current = Waddamburo.Game.Scenes.SkinText.Find([TranslationProject, MovieContent.PackageRoot, MovieContent.BundledRoot,
                    Frontend.GameMovies ? Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays : null],
                static problem => Console.Error.WriteLine($"Skin text styles ignored: {problem}"));
            Application.SetSkinShaderRoots([MovieContent.PackageRoot ?? "", MovieContent.BundledRoot]);
            MovieContent.PreferBundled = () => Arcade.FreeMovies || !Frontend.GameMovies;
            // Waddamburo's frontend never shows a movie of the game's: a slot without one of ours shows a placeholder.
            MovieContent.PackagesOnly = () => !Frontend.GameMovies;
            _presenter = new ScenePresenter(Application, MovieContent, () => Arcade.UpscaleTextures && Application.ShowUpscaled);
            Scenes = new SceneSwitcher(this, _presenter, flowOf, blackLoadingFrame);
            MovieContent.Reuse = _presenter.Reuse;
            ApplyDisplay();
            _loader = new LumenGameSceneLoader(MovieContent, Hosts);
            if (Frontend.GameMovies)
            {
                _overlayContent = new DirectoryLumenMovieContentSource(Path.Combine(Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays, "none"))
                {
                    PackageRoot = Waddamburo.Game.Scenes.InstalledSkins.GreenOverlays,
                    DecodeImage = GameMovieContent.DecodeImage,
                    DecodeSized = GameMovieContent.DecodeSized,
                    PixelsPerUnit = static () => GameMovieContent.PixelsPerUnit,
                    PackagesOnly = static () => true,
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
            _home = new HomeControls(this, _gameplay, calibration, assetRoot);
            Editor = new EffectsEditorHost(this, _gameplay, () => _home.CloseForEffectsEditor());
            _search = new SongSearch(this, _libraries.Snapshot);
            DonRoom = new DonRoomFlow(this);
            Modal = new ModalDialog(Application, options.ServiceFontPath ?? options.FontPath, don => Sounds?.Menu(don));
            _scores = new ScoreListOverlay(this, Painter, new OptionIcons(Application, options.AssetRoot, () => Frontend.GameMovies));
            Lobby = new OnlineLobby(this);
            Room = new RoomOverlay(this, Painter);
            OnlineMode = Frontend.GameMovies ? new GreenOnlineFrontend(this) : new OnlineFrontend(this);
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
            _scenes = !Frontend.Attract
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

    // --start-scene=result-fail/-almost/-clear show these results; --start-scene=waiwai-result shows Waiwai's
    // (WADDAMBURO_WAIWAI_RESULT=segments,duet%,rare hits, e.g. 30,70,10).
    private static (TaikoPlayResult? Result, WaiwaiOutcome? Waiwai) diagnosticResults(StartScene start)
    {
        TaikoPlayResult? result = start switch
        {
            StartScene.ResultFail => new TaikoPlayResult(TaikoCourse.Normal, 0, 0, 0, 100, 0, 0, 0, false),
            StartScene.ResultAlmost => new TaikoPlayResult(TaikoCourse.Normal, 250_000, 60, 20, 40, 30, 0, 20, false),
            StartScene.ResultClear => new TaikoPlayResult(TaikoCourse.Normal, 500_000, 90, 7, 3, 80, 0, 45, true),
            _ => null,
        };
        WaiwaiOutcome? waiwai = start == StartScene.WaiwaiResult
            ? DiagnosticSwitches.WaiwaiResult?.Split(',') is [var segments, var duet, .. var rest]
                ? new(int.Parse(segments, CultureInfo.InvariantCulture), int.Parse(duet, CultureInfo.InvariantCulture), [.. string.Concat(rest).Select(static hit => hit == '1')])
                : new(50, 90, [true])
            : null;
        return (result, waiwai);
    }

    // The scenes the flows show, and the routes the movies' own scene requests take.
    private SceneCatalog createSceneCatalog(StartScene start) =>
        new(
            Screens.Initial([
                Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, EnsoLayout),
                // Placeholder: the audio calibration replaces it with a fresh lane each time.
                Screens.Gameplay(FlowScenes.Calibration, Random.Shared, EnsoLayout),
                // Placeholder too: the benchmark puts its lane here.
                Screens.Gameplay(FlowScenes.Benchmark, Random.Shared, EnsoLayout),
                start is StartScene.DaniResultFail or StartScene.DaniResultClear ? Screens.DaniResults
                    : _diagnosticWaiwai is null ? Screens.Results : Waddamburo.Skins.Green.GreenScenes.WaiwaiResults,
            ]),
            // The entry's start (ours asks the same): Song Select. Waddamburo's frontend has no other way out of it.
            !Frontend.GameMovies ? [new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(1, 0, 0), FlowScenes.SongSelect)] : [
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(1, 0, 0), FlowScenes.SongSelect),
                // Mode select's AI battle (traced SetNextScene(10, 0, 0)): its own song select (Players.ChooseMode).
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(10, 0, 0), FlowScenes.SongSelect),
                // Mode select's ごほうびショップ (traced SetNextScene(3, 0, 0)): the reward shop, then Song Select.
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(3, 0, 0), FlowScenes.RewardShop),
                // The entry gives up (a card declined, or its dialog timed out, with nobody joined and no
                // credits: TerminateEntry -> SetNextScene(0)): back to the attract loop.
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(0, 0, 0), FlowScenes.Logo),
            ]);

    private SongSelectSetup createSelect(SongCatalogSnapshot snapshot) =>
        new(Credit, snapshot, Titles, Previews is null ? TracePreviewController.Instance : Previews, PlayRequests, () => Arcade)
        {
            // Next to the settings file (USRDIR/waddamburo); memory only without one. Home only: the list is
            // the machine's, not a player's, so a cabinet's guests and card players get no folder (#6).
            Favourites = !Arcade.Home ? null : new SongFavourites(Options.ArcadePath is { } arcade
                ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcade))!, "favourites.txt") : null),
            RecentCharts = side => Sync.Scores is not { } scores ? null
                : TaikoGuest.Profiles[side] is { } profile ? scores.RecentCharts(profile.Baid)
                : Arcade.Home ? scores.RecentCharts(ScoreProfile.LocalGuestBaid) : null,
            Dan = Dan,
            // Art this Green lacks: the folder's name is drawn instead (a missing art's fill would be unresolvable).
            HasAiChallengeArt = () => _art.HasFeatureBoard(SongSelectCatalogView.AiChallengeArt),
            AiChallenge = () => AiBattle.Ranks.RankOf(AiBattle.Standing().Points) == 10 ? Events.AiChallenge : null,
            Event = () => Events.Current is { Art: { } art } running && !_art.HasFeatureBoard(art) ? running with { Art = null } : Events.Current,
            InOnlineRoom = () => Room.Session is not null,
            Received = ReceivedSongs.Find,
            RandomSongFolder = () => Arcade.RandomSongFolder,
            LibraryTree = () => !Frontend.GameMovies,
            HomeTutorialSeen = () => Arcade.Home && Arcade.TutorialSeen,
        };

    // The movies' hosts (the game side of every Lumen movie): what they ask the game and what it answers.
    private TaikoPlayResult? _diagnosticResult;

    /// <summary>The last song's plays for its results (an online partner's beside this player's; a diagnostic start's).</summary>
    public IReadOnlyList<TaikoPlayResult> PlayResults() => Gameplay.Results is { Count: > 0 } results ? Match.WithPartnerResult(results)
        // ponytail: WADDAMBURO_RESULT_PLAYERS=2 shows the diagnostic result for both players.
        : _diagnosticResult is { } diagnostic
            ? DiagnosticSwitches.ResultPlayers == "2" ? [diagnostic, diagnostic] : [diagnostic]
            : [];

    // The frontend's screen hosts: Green's (the game's movies, traced) or Waddamburo's (ours, on the provider).
    private IScreenHosts createHosts(GameFlowSession flow, SongCatalogSnapshot snapshot, TaikoPlayResult? diagnosticResult,
        Func<SongDescriptor, int[]> supportCounts)
    {
        var select = Select = createSelect(snapshot);
        var rankings = Rankings = Sync.Online ? new Waddamburo.Features.Rankings.RankingsModule(Sync.RankingClient, ChartHashes) : null;
        if (!Frontend.GameMovies)
            return new Frontends.WaddamburoScreenHosts(Credit, select.CreateSession, Players.Join, () => Options.Countdown && !Arcade.TimerFreeze);
        return new Waddamburo.Skins.Green.GreenScreenHosts(
            Credit,
            Shop,
            Rewards,
            AiBattle,
            Dan,
            select.CreateSession,
            flow,
            snapshot,
            Titles,
            GreenSounds,
            Don,
            Previews is null ? TracePreviewController.Instance : Previews,
            Options.Countdown,
            PlayResults,
            () => Arcade,
            Coins)
        {
            Favourites = select.Favourites,
            RankingWanted = rankings is null ? null : rankings.Want,
            Rankings = rankings is null ? null : rankings.For,
            SupportCounts = supportCounts,
            ShowOni = () => Arcade.ShowOni,
            HideArcadeHud = () => HideArcadeHud,
            TimerFreeze = () => Arcade.TimerFreeze,
            CopyrightPages = _art.CopyrightPages,
            Crowns = Crowns,
            CardClaimed = (side, card) =>
            {
                TaikoGuest.Profiles[side] = card;
                Sync.RefreshBests(card);
                FetchShop(side, card);
            },
            // A card given to the drum, or the account chosen for it in the home player setup.
            PlayerLook = side => TaikoGuest.Profiles[side]?.Look,
            // An account owns every costume but what "Only what I earned" still locks.
            OwnedCostumes = (side, set) => TaikoGuest.Profiles[side] is not { } profile ? null
                : Enumerable.Range(0, _art.CostumeCount(set)).Except(set switch
                {
                    0 => profile.Locked?.Kigurumi ?? [],
                    1 => profile.Locked?.Head ?? [],
                    _ => profile.Locked?.Body ?? [],
                }).ToArray(),
            ServerOnline = () => Sync.Health?.State == Waddamburo.App.Online.LinkState.Online,
            OnlineAvailable = () => Lobby.Available,
            StartOnline = () => StartOnline() is not { } refused || refusedOnline(refused),
            // Home boards show the account's public name (or Guest), drawn by the entry overlay.
            PlayerName = side => Arcade.Home ? TaikoGuest.Profiles[side]?.DisplayName ?? Strings.T("setup.guest") : TaikoGuest.Profiles[side]?.DisplayName,
            LayerLoading = host =>
            {
                // Online songs and ghost battles return to the original solo drum.
                if (host is "song-select" && Players.OnlineTwoPlayers)
                    Players.PlayOnlineAsTwoPlayers(false);
                if (Don is null) return;
                if (host is "result" or "retry" or GameplaySceneComposition.StaticHostId)
                    Don.MapPlayerZero = Credit.PlayerSide == 1 && !Credit.TwoPlayers;
                else if (host is "player-entry" or "song-select" or "gameover" or "tutorial" or "dani-select")
                    Don.MapPlayerZero = false;
            },
            CardDialog = open => _indicators?.CardDialog(open),
            ReturnToAttract = () => _returnToAttract = true,
            PaidDrums = Players.JoinedSides,
            EntryJoined = side =>
            {
                Players.Join(side);
                // Home: the player setup drives the panels itself (SetupPanels).
                if (Coins is not null || _indicators?.Rejoin == true || !Arcade.Home)
                    _indicators?.EntryJoined();
            },
        };
    }

    // The sounds the engine's names play, the first that has one: the user's pack (USRDIR/waddamburo/sounds), the skin's
    // (movies/sounds beside the executable, or the user's / in-development skin) when free_movies is on or there is no game sound data, then the game's (never on
    // Waddamburo's frontend).
    // ponytail: free_movies is read once, at start.
    // sound.play requests so far: a drum press a movie answers with its own sound plays no ui.don / ui.ka.
    private int _skinSounds;

    private GameSounds createSounds(AudioEngine audio, string? soundRoot, string? arcadePath)
    {
        var green = new GreenSoundSet(soundRoot ?? Path.Combine(AppContext.BaseDirectory, "sounds"));
        // Waddamburo's frontend never plays the game's sounds: a name no pack has is silent.
        ISoundSet set = soundRoot is null || !Frontend.GameSounds ? new SilentSoundSet() : green;
        if (soundRoot is null || Arcade.FreeMovies || !Frontend.GameSounds)
        {
            // The skin's sounds (drums, coins, its menus' cues; an empty list silences a name): the bundled skin, then the
            // user's movies folder or the skin in development.
            // Waddamburo's frontend: the user's movies folder does not override the bundled skin (InstalledSkins.Choose).
            string?[] packs = [Path.Combine(InstalledSkins.Bundled, "sounds"),
                arcadePath is null || !Frontend.GameMovies ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcadePath))!, "movies", "sounds"),
                InstalledSkins.Choose(arcadePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(arcadePath)),
                    Frontend.GameMovies ? "" : Arcade.SkinFolder, SkinDevReload.Folder, embedded: !Frontend.GameMovies).Root is { } packRoot ? Path.Combine(packRoot, "sounds") : null];
            foreach (var pack in packs)
                if (pack is not null && SoundPack.Load(pack, set) is { } loaded)
                    set = loaded;
        }
        if (arcadePath is not null && SoundPack.Load(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcadePath))!, "sounds"), set) is { } own)
            set = own;
        var sounds = new GameSounds(audio, set);
        GreenSounds = !Frontend.GameSounds ? null
            : new GreenScreenSounds(new Waddamburo.Skins.Green.Sound.GreenSounds(green, sounds.Bank), sounds.StopAll);
        // Any movie of ours may ask for a sound by name, for a drum's side and tone or centred.
        WdRequests.App = new WdRequests("app").Handle("sound.play", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } name, ..])
                return "sound.play takes a sound's name";
            int? drum = arguments.Length > 1 && arguments[1].Kind == LumenHostValueKind.Number && arguments[1].AsNumber() is 1 or 2
                ? (int)arguments[1].AsNumber() - 1 : null;
            sounds.Play(new SoundRequest(name.AsString(), drum, drum is { } side ? TaikoGuest.Tones[side] : 0,
                Mode: Credit.AiBattle ? "ai" : Credit.Waiwai ? "waiwai" : null));
            _skinSounds++;
            return null;
        }).Handle("notices.open", _ =>
        {
            // The skin's bell: the notices panel opens (or closes), as E / F8.
            if (_notices is null)
                return "no notices here";
            _notices.Toggle();
            return null;
        }).Handle("app.back", _ =>
        {
            // The skin's pause / back button: Escape, as the touch back button was.
            Application.InjectPress(SdlKeyboardKey.Escape);
            return null;
        });
        return sounds;
    }

    // Waddamburo's frontend: its own boot and results; the entry, Song Select and gameplay are the engine's.
    private Dictionary<SceneId, FlowScene> waddamburoFlows(EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay,
        CalibrationFlow calibration, BenchmarkFlow benchmark) => new()
    {
        [FlowScenes.Boot] = new Frontends.WaddamburoBootFlow(this),
        [FlowScenes.Entry] = entry,
        [FlowScenes.SongSelect] = songSelect,
        [FlowScenes.Tutorial] = songSelect,
        [FlowScenes.DaniSelect] = songSelect,
        [FlowScenes.Gameplay] = gameplay,
        [FlowScenes.Calibration] = calibration,
        [FlowScenes.Benchmark] = benchmark,
        [FlowScenes.Result] = new Frontends.WaddamburoResultFlow(this, gameplay),
        [FlowScenes.Online] = new OnlineFlow(this),
    };

    // Which flow runs each scene.
    private static Dictionary<SceneId, FlowScene> flowTable(AttractFlow attract, EntryFlow entry, SongSelectFlow songSelect,
        GameplayFlow gameplay, CalibrationFlow calibration, BenchmarkFlow benchmark, CreditEndFlow ending, OnlineFlow online, DonRoomFlow donRoom) => new()
    {
        [FlowScenes.Boot] = attract,
        [FlowScenes.Logo] = attract,
        [FlowScenes.Title] = attract,
        [FlowScenes.Caution] = attract,
        [FlowScenes.Movie] = attract,
        [FlowScenes.Entry] = entry,
        [FlowScenes.SongSelect] = songSelect,
        [FlowScenes.Tutorial] = songSelect,
        [FlowScenes.WaiwaiTutorial] = songSelect,
        [FlowScenes.AiTutorial] = songSelect,
        [FlowScenes.AiStory] = songSelect,
        [FlowScenes.DaniSelect] = songSelect,
        [FlowScenes.Gameplay] = gameplay,
        [FlowScenes.Calibration] = calibration,
        [FlowScenes.Benchmark] = benchmark,
        [FlowScenes.Result] = ending,
        [FlowScenes.Retry] = ending,
        [FlowScenes.GameOver] = ending,
        [FlowScenes.AiRemind] = ending,
        [FlowScenes.AiRankUp] = ending,
        [FlowScenes.AiReward] = ending,
        [FlowScenes.RewardShop] = ending,
        [FlowScenes.Online] = online,
        [FlowScenes.DonRoom] = donRoom,
    };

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
                        Locked = current.Locked, PendingRewards = current.PendingRewards };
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

    private int run()
    {
        var initialScene = Options.StartScene switch
        {
            StartScene.Boot => FlowScenes.Boot,
            StartScene.Attract => FlowScenes.Logo,
            StartScene.Entry => FlowScenes.Entry,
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
            StartScene.WaiwaiTutorial => FlowScenes.WaiwaiTutorial,
            StartScene.AiTutorial => FlowScenes.AiTutorial,
            StartScene.AiStory => FlowScenes.AiStory,
            StartScene.Online => FlowScenes.Online,
            _ => throw new ArgumentOutOfRangeException(nameof(Options.StartScene)),
        };
        if (Options.StartScene == StartScene.DaniGameOver)
            Catalog.Replace(Waddamburo.Skins.Green.GreenScenes.DaniGameOver);
        if (Options.StartScene == StartScene.RewardGameOver)
        {
            // A first credit ever: 900 medals before it, every bonus.
            // Traced session-rewards-6's two kigurumi (43, 44), plus a head and a song.
            Rewards.Show(new(0, 900, Waddamburo.Game.Scores.DonMedals.ForCredit(null, DateOnly.FromDateTime(DateTime.Now)),
                [new(3, 43, null), new(3, 44, null), new(5, 119, null), new(1, 819, "csmclr")]));
            Catalog.Replace(Waddamburo.Skins.Green.GreenScenes.RewardGameOver);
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
            Coordinator.StartAsync(initialScene).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception exception) when (_boot is not null)
        {
            throw _boot.Fail(exception);
        }
        try
        {
            Scenes.Activate();
            Console.WriteLine($"Showing {Active.Id} at launch.");
            var indicators = (LumenGameSceneInstance)_loader.LoadAsync((!Frontend.GameMovies
                ? Frontends.WaddamburoIndicators.Definition(new SceneId("system-indicators"))
                : SystemIndicators.Definition(new SceneId("system-indicators"))), CancellationToken.None).AsTask().GetAwaiter().GetResult();
            _indicators = !Frontend.GameMovies ? new Frontends.WaddamburoIndicators(indicators)
                : new SystemIndicators(indicators) { Coins = Coins, HideCoinType = () => HideArcadeHud, HideCard = () => Arcade.Home, AiBattle = Credit.AiBattle };
            _home.LoadResume(_loader);
            loadNoticeMovie();
            loadCardMovie();
            loadSettingsMovie();
            Modal.Settings = SettingsMovie;
            loadScoreMovie();
            if (Arcade.Home && SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "modal") is { } modal)
            {
                var textures = SceneTextures.Upload(Application, modal);
                Modal.Override = new ModalMovie(modal, snapshot => SceneTextures.Compose(snapshot, textures, "Modal", ResolveSurface).Quads);
            }
            loadSearchMovie();
            foreach (var (text, index) in (DiagnosticSwitches.Notice ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(static (text, index) => (text, index)))
                Sync.Notices.AddLocal(text, (NoticeSeverity)(index % 3));
            if (DiagnosticSwitches.NoticeOpen)
                _notices?.Toggle();
            _indicators.NetworkIcon = Sync.Health is { } health ? () => health.IconType : null;
            _indicatorTextures = SceneTextures.Upload(Application, _indicators.Scene);
            // Everything is up: the check screen goes, the first scene takes the window.
            _boot?.Done();
            _boot?.Dispose();
            _boot = null;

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
                    if (s_shots is { } shots && Tick >= Math.Max(shots.First, _nextShot) && Tick <= shots.Last)
                    {
                        var at = Tick;
                        _nextShot = Tick + shots.Every;
                        Application.CaptureNextFrame = capture => ScreenshotWriter.Write(Path.Combine(shots.Folder, $"t{at:00000}.png"), capture);
                    }
                    if (_gameplay.Reviewing && !keyboard.Presses.IsEmpty && !GameActions.Pressed(keyboard, GameAction.Screenshot))
                        _reviewBar.Poke();
                    if (GameActions.Pressed(keyboard, GameAction.Screenshot))
                        Application.CaptureNextFrame = saveScreenshot;
                    if (!keyboard.Presses.IsEmpty)
                        _presence.Pressed();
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
                profileFrame: () => Active.Id == FlowScenes.Gameplay && !Overlay.IsShown,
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
            _attract.Dispose();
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

    /// <summary>Songs another player sent this session, in memory only.</summary>
    public ReceivedSongs ReceivedSongs { get; } = new();

    /// <summary>A song by its key: one of the libraries', else one received this session; null when neither has it.</summary>
    public SongSelectSong? FindSong(SongKey song)
    {
        // The menus ask for the playing song every frame: a walk of the whole library each time (~1 ms on the Switch).
        // The last answer holds while the catalog's categories are the same array (they are replaced when they change).
        var categories = SongCatalog.Categories;
        if (_foundSong is { } last && last.Key == song && last.Categories.Equals(categories))
            return last.Song;
        var found = categories.SelectMany(static category => category.Songs).FirstOrDefault(entry => entry.Descriptor.Key == song);
        // Embedded dojo charts have no standalone song-select category.
        if (found is null && _libraries.Snapshot.Songs.TryGetValue(song, out var embedded) && embedded.Dan is not null)
            found = SongSelectCatalogView.CreateSong(embedded);
        if (found is not null)
            _foundSong = (song, categories, found);
        return found ?? (ReceivedSongs.Find(song) is { } received ? SongSelectCatalogView.CreateSong(received) : null);
    }

    private (SongKey Key, System.Collections.Immutable.ImmutableArray<SongSelectCategory> Categories, SongSelectSong Song)? _foundSong;


    /// <summary>The system indicators (panels, coins, network), once loaded.</summary>
    public ISystemIndicators? Indicators => _indicators;

    /// <summary>The indicators restart with the next scene (it reloads under the same id).</summary>
    public void ResetIndicatorScene() => _indicatorScene = null;

    /// <summary>The active scene's uploaded textures, by the scene's texture index.</summary>
    public RenderTextureId[] SceneTextureIds => _presenter.Textures;

    /// <summary>Back to the attract loop on the next tick (outside the callbacks asking for it).</summary>
    public void ReturnToAttract() => _returnToAttract = true;

    /// <summary>Fades picture and sound out, runs <paramref name="action"/> under the black, fades the new scene in.</summary>
    public void FadeThen(Action action) => _home.FadeThen(action);

    /// <summary>The attract (or its demo play) is leaving for the entry: its movies and music start nothing more to hear.</summary>
    public void MuteAttract(bool muted) => _home.MuteAttract(muted);

    /// <summary>Back to the attract loop now (false when a song or boot is on: nothing happens).</summary>
    public bool GoToAttract() => backToAttract(true);

    /// <summary>Song Select's way back (the top of its list, its pause menu): the player entry, the players still in.</summary>
    public string? BackToEntry()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        Reload.Start(static () => { }, FlowScenes.Entry, Screens.Fade);
        return null;
    }

    /// <summary>
    /// Where a session starts and ends: Green's attract loop, or on Waddamburo's frontend (no attract) the entry with
    /// nobody joined yet.
    /// </summary>
    public SceneId Home()
    {
        if (Frontend.Attract)
            return FlowScenes.Logo;
        Credit.EntryTrigger = 3; // nobody joined: the entry waits for the picker's player
        _accountPicker?.Preload();
        if (Setup is { } setup)
            setup.Open(0);
        else
            _accountPicker?.Open(seat);
        return FlowScenes.Entry;
    }

    // The picker's player takes the left drum; they join (its mode select next).
    private void seat(Waddamburo.Game.Scores.ScoreProfile? profile)
    {
        Players.Reset();
        Credit.SongsPlayed = 0;
        TaikoGuest.Profiles[0] = profile;
        if (profile is not null)
        {
            Sync.RefreshBests(profile);
            RefreshPlayer(0);
        }
        Console.WriteLine($"Account picker: {(profile is null ? "guest" : $"{profile.Name} (baid {profile.Baid})")}.");
        // A movie that showed the choice joins the player itself (player.join), on the screen as it is; the engine's list
        // starts the entry again with them in (reloading the screen: a stutter ours avoids).
        if (_accountPicker?.Delegated == true)
            return;
        Credit.EntryTrigger = 0;
        Scenes.Show(FlowScenes.Entry);
    }

    /// <summary>
    /// The dan dojo straight from the entry (its session.start "dan"): the course select opens under the dan cover, as
    /// from song select's dojo. Null when it starts, else why not.
    /// </summary>
    public string? StartDanDojo()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        // Single player only (Song Select drops its Dan folder for two the same way).
        if (Hosts.Entry?.Session.JoinedCount > 1 || Credit.TwoPlayers)
            return "the dan dojo is one player only";
        Players.ChooseMode(aiBattle: false);
        Dan.Series = Arcade.DanSeries;
        Catalog.Replace(Screens.DaniSelect(Credit.PlayerSide));
        Reload.Start(static () => { }, FlowScenes.DaniSelect, Screens.DanCover);
        return null;
    }

    /// <summary>
    /// Online play from the entry (its session.start "online"): the lobby screen opens under the fade. Null when it starts,
    /// else why not.
    /// </summary>
    public string? StartOnline()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        if (!Lobby.Available)
            return "online needs one player with a TaikOnline account and a server";
        Players.ChooseMode(aiBattle: false);
        Reload.Start(static () => { }, FlowScenes.Online, Screens.Fade);
        return null;
    }

    private static bool refusedOnline(string why)
    {
        Console.WriteLine($"Online: {why}.");
        return false;
    }

    /// <summary>Back to the title from the menu: an open player setup closes.</summary>
    public void ClosePlayerSetup() => _playerSetup?.Close();

    /// <summary>Home: the entry about to show opens on the player setup, the other drum joining (false: no setup here).</summary>
    public bool RejoinPlayerSetup(int joining)
    {
        _playerSetup?.Rejoin(joining);
        return _playerSetup is not null;
    }

    public void ReportDiagnostics()
    {
        foreach (var layer in Active.Layers.Select((loaded, index) => (loaded, index)))
            foreach (var diagnostic in Active.Player.Layers[layer.index].Player.Diagnostics)
                Console.WriteLine(
                    $"{layer.loaded.Definition.MovieId}: {diagnostic.Severity} {diagnostic.Code} "
                    + $"at character {diagnostic.CharacterId} frame {diagnostic.Frame}: {diagnostic.Message}");
    }

    /// <summary>Home: a drum hit in the attract loop opens the player setup (that drum starts on the default account).</summary>
    public bool OpenPlayerSetup(int side)
    {
        _playerSetup?.Open(side);
        return _playerSetup is not null;
    }

    /// <summary>A paired card was rejected by the server (shown once).</summary>
    public bool TakeCardFailure()
    {
        var failed = _cardReplay is not null ? replayCard(failure: true) is not null : Sync.Pairing?.TakeCardFailure() == true;
        if (failed && _traceInput)
            Console.WriteLine($"[card] {Tick} reject");
        return failed;
    }

    /// <summary>A card was paired during the attract loop: it starts the credit (SCENE_TRIGGER_CARD).</summary>
    public ScoreProfile? TakeCard()
    {
        var card = _cardReplay is not null ? replayCard(failure: false) : Sync.Pairing?.TakeCard();
        if (card is not null && _traceInput)
            Console.WriteLine($"[card] {Tick} {System.Text.Json.JsonSerializer.Serialize(card, CardReplayJson.Default.ScoreProfile)}");
        return card;
    }

    // Recorded pairings stand in for the server (a replay of a session recorded with WADDAMBURO_INPUT_TRACE=1):
    // WADDAMBURO_CARD_REPLAY=<file> holds its "[card] <tick> <profile json | reject>" lines. Each is taken at the
    // first ask on or after its tick.
    // ponytail: test tool; a failure is returned as a placeholder profile, null means none due.
    private readonly Queue<(long Tick, ScoreProfile? Card)>? _cardReplay =
        Environment.GetEnvironmentVariable("WADDAMBURO_CARD_REPLAY") is { Length: > 0 } path
            ? new(File.ReadLines(path).Where(static line => line.StartsWith("[card] ", StringComparison.Ordinal))
                .Select(static line => line[7..].Split(' ', 2))
                .Select(static parts => (long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                    parts[1] == "reject" ? null : System.Text.Json.JsonSerializer.Deserialize(parts[1], CardReplayJson.Default.ScoreProfile))))
            : null;

    private ScoreProfile? replayCard(bool failure)
    {
        if (_cardReplay is not { Count: > 0 } replay || replay.Peek().Tick > Tick || (replay.Peek().Card is null) != failure)
            return null;
        return replay.Dequeue().Card ?? ScoreProfile.LocalGuest;
    }

    // Frames built and the time spent building them (scene snapshots, quads; not the GPU): one line at exit, the
    // number to compare when optimizing.
    private long _framesBuilt, _frameBuildTicks, _firstFrameAt;

    // The interface size the window asks for: the 720-line stage drawn at least ~0.83 points a line (600 points tall),
    // so a phone (~390 points tall in landscape) gets ~1.5; a desktop window, 1.
    private static float autoUiScale(float heightInPoints) => Math.Clamp(600 / heightInPoints, 1, MaxUiScale);

    // Past 150% the menus stop making sense (too little fits), so the interface size stops there.
    private const float MaxUiScale = 1.5f;

    // The active skin's settings (skin.json): its "screen" shape is read each frame.
    private Waddamburo.Game.Scenes.SkinSettings _skinSettings = Waddamburo.Game.Scenes.SkinSettings.None;

    private RenderFrame countFrame(double interpolation)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_firstFrameAt == 0)
            _firstFrameAt = start;
        // The stage as wide as the window's shape asks (Waddamburo's frontend; Green's movies are 16:9 art, and a player's
        // squeezed 4:3 layout is made for the 1280 stage): everything made on the 1280 stage, centred in it.
        var (pixelWidth, pixelHeight) = Application.GetPixelSize();
        // A skin's "screen" setting: "4:3 everywhere", or "4:3 in songs" (menus stay as wide as the window), the narrowest
        // stage with bars at the sides.
        Waddamburo.Lumen.Rendering.LumenStage.Width = Frontend.GameMovies || Application.Squeeze43 || pixelHeight <= 0
            ? Waddamburo.Lumen.Rendering.LumenStage.BaseWidth
            : _skinSettings.Get("screen") is System.Text.Json.Nodes.JsonValue shape && shape.TryGetValue<string>(out var screen)
                && (screen == "4:3 everywhere" || screen == "4:3 in songs" && Active?.Id == Waddamburo.Game.Scenes.FlowScenes.Gameplay)
            ? Waddamburo.Lumen.Rendering.LumenStage.MinWidth : Waddamburo.Lumen.Rendering.LumenStage.Fit((double)pixelWidth / pixelHeight);
        // A phone's notch: what holds the left or right edge keeps clear of it (Waddamburo's frontend).
        var (safeLeft, safeRight) = Frontend.GameMovies ? (0f, 0f) : Application.SafeSides;
        Waddamburo.Lumen.Rendering.LumenStage.SafeLeft = safeLeft * Waddamburo.Lumen.Rendering.LumenStage.Width;
        Waddamburo.Lumen.Rendering.LumenStage.SafeRight = safeRight * Waddamburo.Lumen.Rendering.LumenStage.Width;
        Waddamburo.App.Home.OverlayMenu.Scale = pixelHeight <= 0 ? 1
            : Arcade.UiSize >= 100 ? Math.Min(Arcade.UiSize / 100f, MaxUiScale) : autoUiScale(pixelHeight / Application.DisplayScale);
        Waddamburo.Lumen.Rendering.LumenStage.UiScale = Waddamburo.App.Home.OverlayMenu.Scale; // only skin layers ("fit" ui) grow: Green's own movies have none
        var frame = widen(onTop(createFrame(interpolation)));
        _frameBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        _framesBuilt++;
        return frame;
    }

    // The frame made on the 1280 stage, centred on the real one (its anchored layers already moved to its edges), in a
    // list reused every frame (as the window's frame is: a frame kept longer is Detached).
    private readonly List<RenderQuad> _widened = [];

    private RenderFrame widen(RenderFrame frame)
    {
        var width = Waddamburo.Lumen.Rendering.LumenStage.Width;
        if (width == Waddamburo.Lumen.Rendering.LumenStage.BaseWidth || frame.ContentAspectRatio is not { } aspect || Math.Abs(aspect - 16d / 9) > .01)
            return frame;
        static RenderVertex at(RenderVertex vertex) => vertex with { X = Waddamburo.Lumen.Rendering.LumenStage.ToStage(vertex.X * Waddamburo.Lumen.Rendering.LumenStage.BaseWidth) };
        _widened.Clear();
        foreach (var quad in frame.QuadSpan)
            _widened.Add(quad with { TopLeft = at(quad.TopLeft), TopRight = at(quad.TopRight), BottomRight = at(quad.BottomRight), BottomLeft = at(quad.BottomLeft) });
        return RenderFrame.Shared(frame.ClearColor, _widened, width / Waddamburo.Lumen.Rendering.LumenStage.Height, frame.BlurredQuads, frame.BackdropBrightness);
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
        _accountPicker?.Dispose();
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

    /// <summary>The skin's settings movie (Waddamburo's frontend, home), null without one.</summary>
    public Presentation.SettingsMovie? SettingsMovie { get; private set; }

    // The skin's settings movie: none, or one that does not load, leaves the built-in settings.
    private void loadSettingsMovie()
    {
        if (!Arcade.Home || Service is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "settings") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        SettingsMovie = new Presentation.SettingsMovie(scene, snapshot => SceneTextures.Compose(snapshot, textures, "Settings", ResolveSurface).Quads)
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_settings_failed"), NoticeSeverity.Warning),
        };
    }

    // The skin's leaderboard movie (Waddamburo's frontend, home): none, or one that does not load, leaves the built-in board.
    private void loadScoreMovie()
    {
        if (!Arcade.Home || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "scores") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        _scores.Movie = new Presentation.ScoreMovie(scene, Arcade.Server, snapshot => SceneTextures.Compose(snapshot, textures, "Scores", ResolveSurface).Quads)
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_scores_failed"), NoticeSeverity.Warning),
        };
    }

    /// <summary>Opens the song search (the song select's search button); false when it can't.</summary>
    public bool OpenSearch() => _search.OpenByPointer();

    /// <summary>The Don-chan room (the online lobby's TaikOnline button): Green's costume editor screen.</summary>
    internal DonRoomFlow DonRoom { get; }

    // The skin's search movie (Waddamburo's frontend): none, or one that does not load, leaves the built-in search.
    private void loadSearchMovie()
    {
        if (Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "search") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        _search.Movie = new Presentation.SearchMovie(scene, snapshot => SceneTextures.Compose(snapshot, textures, "Search", ResolveSurface).Quads)
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_search_failed"), NoticeSeverity.Warning),
        };
    }

    /// <summary>Opens the leaderboard on the song under the cursor (the song select's crest); false when it can't.</summary>
    public bool OpenScores() => _scores.Open();

    /// <summary>
    /// The scores and replays may open (allow.scores): at home, one player, not in Waiwai or an online room (a replay
    /// there would leave the partner waiting). Their button, shortcut and requests all ask this.
    /// </summary>
    public bool ScoresAllowed => Arcade.Home && !Credit.TwoPlayers && !Credit.Waiwai && Room.Session is null;

    /// <summary>The leaderboard's song: our song select's cursor row (and its shown chart), else the host's song.</summary>
    internal (SongSelectSong Song, int Chart)? ScoreCursor() => greenListActive() && !SongSelectFlow.GreenSongFocused
        ? null : flowOf(Active.Id) is SongSelect.SongSelectFlow select && select.Cursor() is { } cursor
        ? cursor : Hosts.SongSelect?.SongUnderCursor is { } song ? (song, -1) : null;

    // The skin's card prompt (a cabinet's): none, or one that does not load, leaves the built-in pairing pill.
    private Presentation.CardMovie? _cardMovie;

    private void loadCardMovie()
    {
        if (Sync.Pairing is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "card") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        _cardMovie = new Presentation.CardMovie(scene, snapshot => SceneTextures.Compose(snapshot, textures, "Card", ResolveSurface).Quads);
    }

    // The skin's notices movie (Waddamburo's frontend): none, or one that does not load, leaves the built-in notices.
    private void loadNoticeMovie()
    {
        if (_notices is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "notices") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        _notices.Movie = new Presentation.NoticeMovie(scene, snapshot => SceneTextures.Compose(snapshot, textures, "Notices", ResolveSurface).Quads)
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_failed"), NoticeSeverity.Warning),
        };
    }

    // Green's entry draws the top-right buttons in its movie, as its song select does (the same songTool_ surfaces).
    private LumenPlayer? _entryTools;

    private void publishEntryTools(LumenPlayer movie)
    {
        if (movie != _entryTools)
        {
            _entryTools = movie;
            foreach (var action in new[] { "notices.open", "app.back" })
                movie.SetInstanceOverlay("songTool_" + action, new("songTool_" + action), new(-33, -33, 70, 70));
        }
        var shown = Arcade.Home && (PlatformInfo.IsMobile || Application.TouchActive || Arcade.GreenMouseButtons);
        movie.Publish("entry.toolbar", LumenHostValue.FromNumber(shown ? (_performance.Visible ? 1152 : 1280) : 0));
    }
}


// The input trace's card lines (GameShell.TakeCard, WADDAMBURO_CARD_REPLAY).
[System.Text.Json.Serialization.JsonSerializable(typeof(ScoreProfile))]
internal sealed partial class CardReplayJson : System.Text.Json.Serialization.JsonSerializerContext;
