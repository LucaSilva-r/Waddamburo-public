using Waddamburo.App.Cli;
using Waddamburo.App.Hosting;
using Waddamburo.App.Tools;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App;

/// <summary>The game's start, shared by the desktop executable (Program.cs) and the mobile apps' activities.</summary>
public static class Boot
{
    /// <summary>Returned by <see cref="Run"/> when the game asked to restart: the caller runs it again, in the same
    /// process, with <see cref="RestartArguments"/> (a new process cannot start on a phone or the Switch, and need not
    /// elsewhere).</summary>
    public const int RestartExitCode = 75;

    /// <summary>The arguments for the run after a <see cref="RestartExitCode"/>.</summary>
    public static string[] RestartArguments { get; private set; } = [];

    /// <summary>Where Waddamburo keeps its own files (settings, scores, caches) when they cannot live beside the game
    /// data: the app's private storage on a phone. Null on desktop (<see cref="Cli.GameDataLayout.OwnFolder"/>).</summary>
    public static string? AppHome { get; set; }

    /// <summary>Where the files a player opens themselves go (config.cfg, crash logs, screenshots) when
    /// <see cref="AppHome"/> is out of their reach: a phone's own folder beside Green. Null: AppHome's (or USRDIR/waddamburo).</summary>
    public static string? UserHome { get; set; }

    /// <summary>Opens the app's files in the system's file screen (a phone: its document provider); null where there is none.</summary>
    public static Action? OpenGameFiles { get; set; }

    /// <summary>The custom TJA folder when the app keeps its own (the phone's Custom Songs); null: custom_songs beside the waddamburo folder.</summary>
    public static string? TjaFolder { get; set; }

    /// <summary>Other releases' folders the app keeps (the phone's Arcade, Wii and Wii U subfolders), listed with
    /// config.cfg's stock_folders.</summary>
    public static IReadOnlyList<string> StockFolders { get; set; } = [];

    /// <summary>This device's name as others list it (a phone sets its model).</summary>
    public static string DeviceName { get; set; } = Environment.MachineName;


    // The normal boot's start (the game folder, its settings, the update check), before the game opens its window: a
    // failure there shows the error screen in a window of its own (people launch the game without a console).
    private static bool s_startingUp;

    public static int Run(string[] args)
    {
        s_startingUp = false;
        // A restart runs again in this process (RestartExitCode): the last run's process-wide state goes first.
        Waddamburo.Game.Gameplay.TaikoGuest.Clear();
        Waddamburo.Platform.Sdl.TouchDrum.Reset();
        // Hooks into the last game: each held all of it (200 MB and more) until the new one had loaded as much again.
        Waddamburo.Lumen.Runtime.LumenPlayer.SkinSetting = null;
        Waddamburo.Lumen.Provider.WdRequests.App = null;
        Waddamburo.Platform.Sdl.Rendering.LumenRenderFrameAdapter.NearestSurfaces = null;
        Waddamburo.App.Presentation.SceneTextures.Upscaler = null;
        Waddamburo.App.Presentation.FolderArtPainter.Upscaled = null;
        Waddamburo.App.Home.SettingsCatalog.OutputInUse = null;
        Waddamburo.App.Home.HomeMenu.Forget();
        Waddamburo.App.Presentation.GameGlyphs.Forget();
        Waddamburo.App.Flow.SceneSwitcher.Collect();
        // The Switch: HTTPS through the console's own TLS (.NET's needs OpenSSL).
        if (Waddamburo.Platform.Sdl.PlatformInfo.IsSwitch)
        {
            Waddamburo.Services.Online.SwitchTls.Wrap = Waddamburo.Platform.Sdl.Net.SwitchSystemTls.Wrap;
            // The bundled skins: the shim (platforms/switch/shim/main.c) extracts them from the NRO's RomFS.
            if (Directory.Exists("/switch/taiko/content"))
                Waddamburo.Game.Scenes.InstalledSkins.ContentOverride = "/switch/taiko/content";
            // Extra command-line arguments (the launcher passes only the game folder): a headless run on the console,
            // e.g. "--start-scene=song-select --ticks=1200 --press=K@300". NAME=value words set environment variables.
            if (File.Exists("/switch/taiko/args"))
            {
                var extra = new List<string>();
                foreach (var word in File.ReadAllText("/switch/taiko/args").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    if (!word.StartsWith('-') && word.IndexOf('=') is > 0 and var equals)
                        Environment.SetEnvironmentVariable(word[..equals], word[(equals + 1)..]);
                    else
                        extra.Add(word);
                args = [.. args, .. extra];
            }
        }
        try
        {
            // TaikOnline's scorer: stdin to stdout, before anything that touches the console, updates or game data.
            if (args is ["--rescore-dan"])
                return Rescore.RunCourses(Console.OpenStandardInput(), Console.OpenStandardOutput());
            if (args is ["--rescore"])
                return Rescore.Run(Console.OpenStandardInput(), Console.OpenStandardOutput());
            if (args is ["--read-tja"])
                return TjaRead.Run(Console.OpenStandardInput(), Console.OpenStandardOutput());
            // A skin's MCP server (an assistant working on the skin): stdin/stdout are its protocol.
            if (args is [var mcp] && (mcp == "--mcp" || mcp.StartsWith("--mcp=", StringComparison.Ordinal)))
                return SkinMcp.Run(mcp == "--mcp" ? "" : mcp["--mcp=".Length..]);
            if (args is ["--export-translation", var usrdir, var skin, var tar]
                || args is ["--export-translation", var usrdir2, var skin2, var tar2, "--with-song-titles"])
            {
                bool withTitles = args.Length == 5;
                string u = withTitles ? args[1] : args[1], s = withTitles ? args[2] : args[2], t = withTitles ? args[3] : args[3];
                var fonts = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-export-fonts"));
                Waddamburo.Game.Scenes.SkinText.Current = Waddamburo.Game.Scenes.SkinText.Find(
                    [s, Waddamburo.Game.Scenes.InstalledSkins.Bundled], Console.Error.WriteLine);
                Console.WriteLine(Presentation.TranslationPack.Export(u, Path.Combine(s, "texture-overrides"), fonts.Title, t, includeSongTitles: withTitles));
                return 0;
            }
            ReleaseConsole.Begin();
            if (SelfUpdate.HandOff(ref args))
                return 0;
            CrashScreen.Off = args.Contains("--no-crash-screen", StringComparer.Ordinal);
            // --import-green GREEN SOURCE...: the phone setup's import, on a PC (testing, or a player's own dump there).
            if (args is ["--import-green", var green, .. var sources] && sources.Length > 0)
            {
                var import = new DumpImport(green, GreenData.Match);
                foreach (var source in sources.Where(static source => !source.StartsWith("--", StringComparison.Ordinal)))
                {
                    using var stream = File.OpenRead(source);
                    import.Import(stream);
                    Console.WriteLine($"{source}: {import.Files} files so far");
                }
                Console.WriteLine($"{GreenData.Missing(green).Count} of {GreenData.FileCount} release files missing");
                return 0;
            }
            if (args.Contains("--setup-preview", StringComparer.Ordinal) || args.Any(static arg => arg.StartsWith("--setup-preview=", StringComparison.Ordinal)))
                return Sync.SetupPreview.Run(new BootArguments(args).Option("--setup-preview="));
            var a = BootArguments.Parse(args);
            if (a.PreviewPath is not null)
            {
                if (a.GameDataRoot is not null || a.ArchivePath is not null || a.MovieName is not null || a.ScenePath is not null
                    || a.AssetRoot is not null || a.TjaRoot is not null || a.AudioPath is not null || a.JinglePath is not null
                    || a.SoundRoot is not null || a.DonRoot is not null || a.SoundBankProbe is not null || a.EntrySongSelect
                    || a.StartSceneOption is not null || a.SeekFrame is not null || !a.Callbacks.IsEmpty)
                    throw new ArgumentException("--preview cannot be combined with game or other content options.");
                ReleaseConsole.Show(true);
                FilePreview.Run(a.PreviewPath, a.WindowSize.Width, a.WindowSize.Height, a.FrameLimit, a.TickLimit, a.ScreenshotPath, a.InputTimeline);
                return 0;
            }
            return a.NormalBoot ? startGame(a) : runDiagnostic(a);
        }
        catch (Exception exception)
        {
            if (s_startingUp)
            {
                Console.Error.WriteLine(exception.Message);
                if (CrashScreen.ShowAlone(exception, ReleaseConsole.WriteCrashFile(exception)))
                    return 1;
            }
            ReleaseConsole.Fail(exception);
            return 1;
        }
    }

    // The game: its folder and settings (and the update), the console tools that need them, then the game itself.
    private static int startGame(BootArguments a)
    {
        if (a.ArchivePath is not null || a.MovieName is not null || a.ScenePath is not null
            || a.AssetRoot is not null || a.TjaRoot is not null || a.AudioPath is not null
            || a.SoundRoot is not null || a.DonRoot is not null || a.EntrySongSelect)
        {
            throw new ArgumentException("--game-data cannot be combined with diagnostic content options.");
        }
        if (a.SeekFrame is not null || !a.Callbacks.IsEmpty)
            throw new ArgumentException("--seek-frame and --invoke are unavailable during normal boot.");

        var consoleTool = a.Login || a.Logout || a.ExportCharts is not null || a.SyncCommand is not null
            || a.HasPrefix("--online-test") || a.HasPrefix("--upscale-textures");
        s_startingUp = !consoleTool && a.ScreenshotPath is null && a.FrameLimit is null && a.TickLimit is null;
        // The update comes first, before anything that could fail (a release that can't start must still be replaced
        // by the next): the settings are read for it if they can be, and read again below to report what's wrong.
        // No Green is no setup: the game starts on Waddamburo's own skin (its frontend, below) with no songs yet. Green is
        // imported from the settings when the player wants its frontend or songs.
        // The Switch's launcher names its folder (/switch/taiko/USRDIR): made when it is not there yet.
        if (PlatformInfo.IsSwitch && a.GameDataRoot is not null)
            Directory.CreateDirectory(a.GameDataRoot);
        // Settings › Games & Songs › Taiko Green: the game started again into the setup (a phone's own, else the PC's file picker,
        // the Switch's pairing too), before the window; then on as usual, on the Green it filled when it did.
        string? imported = null;
        var again = a.Raw.Contains(ImportGreenAgainArgument);
        if (s_startingUp && (again || a.Raw.Contains(ImportGreenArgument)))
            imported = ImportGreen is { } platform ? platform(again) : desktopImport(a, again);
        GameDataLayout? early = null;
        Waddamburo.Game.Flow.ArcadeSettings? earlyArcade = null;
        try
        {
            early = GameDataLayout.Resolve(imported ?? a.GameDataRoot ?? GameDataLayout.DefaultRoot(), a.FontPath);
            earlyArcade = Waddamburo.Game.Flow.ArcadeSettings.LoadOrCreate(
                Path.Combine(early.Shared, Waddamburo.Game.Flow.ArcadeSettings.FileName));
            Strings.Use(earlyArcade.Language);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
        }
        if (s_startingUp && !a.HasPrefix("--attach=") && (earlyArcade?.AutoUpdate ?? true)
            && SelfUpdate.UpdateNow(a.Raw, a.WindowSize.Width, a.WindowSize.Height, earlyArcade?.Fullscreen ?? false, earlyArcade?.Home ?? true))
        {
            return 0;
        }
        var layout = early ?? GameDataLayout.Resolve(imported ?? a.GameDataRoot ?? GameDataLayout.DefaultRoot(), a.FontPath);
        ReleaseConsole.CrashFolder = Path.Combine(layout.Shared, "logs");
        ReleaseConsole.LogToFile();
        Console.WriteLine($"Game data: {layout.Root}");
        // An import cut while it moved its files in (SongSyncStaging.PublishAll): the rest is moved in now.
        try { Sync.SongSyncStaging.Recover(layout.Root); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Taiko Green's import was not finished: {exception.Message}");
        }
        // Cabinet settings (free play, credits, songs per session) beside the game data.
        var arcadePath = Path.Combine(layout.Shared, Waddamburo.Game.Flow.ArcadeSettings.FileName);
        var arcade = earlyArcade ?? Waddamburo.Game.Flow.ArcadeSettings.LoadOrCreate(arcadePath);
        if (a.HasPrefix("--attach="))
            arcade = arcade with { WaddamburoFrontend = true, Fullscreen = false };
        // Started by the Translation Studio: the game's own movies (Green's frontend), the ones being translated.
        else if (a.HasPrefix("--translation="))
            arcade = arcade with { WaddamburoFrontend = false, FreeMovies = false };
        // Song sync: pairs and toggles in the home; libraries mirrored from other devices beside them (a phone
        // sets its own, with its Green folder). Before the imports: one can come from a paired PC.
        Sync.SyncWire.Folder = Path.Combine(layout.CacheHome, "sync"); // stable home: a nightly shares the pairs
        Sync.ReceivedLibraries.Root ??= Path.Combine(layout.CacheHome, "received");
        // Settings › Games & Songs: the import of a game with a module of its own: started again into that import, then on with what it set.
        if (s_startingUp && Frontends.FrontendModules.All.FirstOrDefault(module => a.Raw.Contains(ImportGameArgument + module.Kind)) is { Import: { } import })
        {
            Waddamburo.Platform.Sdl.Media.OpusCache.CacheDirectory = layout.AudioCache(arcade.CacheFolder);
            if (import(new Frontends.ImportPlace(arcade, ImportFolder, ImportFolder ?? layout.CacheHome,
                a.Raw.FirstOrDefault(static argument => argument.StartsWith(ImportLibraryArgument, StringComparison.Ordinal))?[ImportLibraryArgument.Length..])) is { } filled)
                Waddamburo.Game.Flow.ArcadeSettings.SaveMenuSettings(arcadePath, arcade = filled, mode: true);
        }
        // Green requires its own movies. Nijiiro loads its movies separately.
        (HasGreenData, GreenRoot) = (Directory.Exists(layout.LumenRoot), layout.Root);
        if (!HasGreenData && Frontends.Frontend.For(arcade).GameMovies)
        {
            Console.WriteLine("No Taiko Green data: Waddamburo's frontend.");
            arcade = arcade with { WaddamburoFrontend = true };
        }
        // A game's frontend this app was built without, or whose data (or vgmstream) is not there.
        FrontendProblem = null;
        var module = Frontends.FrontendModules.For(arcade.Frontend);
        if (arcade.Frontend is not Waddamburo.Game.Flow.FrontendKind.Waddamburo && (module is null || module.Problem(arcade, full: false) is not null))
        {
            Strings.Use(arcade.Language); // the notice says it in the player's language
            FrontendProblem = module is { Import: not null } && module.Problem(arcade, full: false) is { } why ? Strings.T("notices.frontend_left_out", Home.ServiceMenu.FrontendName(arcade.Frontend), why) : null;
            Console.Error.WriteLine($"{arcade.Frontend} frontend unavailable. Using Waddamburo for this launch. {FrontendProblem}");
            arcade = arcade with { WaddamburoFrontend = true };
        }
        // The game's own font is Green's frontend's; Waddamburo's draws with the bundled one.
        layout = layout.ForFrontend(!Frontends.Frontend.For(arcade).GameMovies);
        Console.WriteLine($"Title font: {layout.FontPath}");
        Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.FallbackFonts = layout.FallbackFonts;
        // The cache defaults to this PC's user cache (a game on a USB stick must not decode onto it).
        layout.MoveGameCacheTo(layout.Cache(arcade.CacheFolder));
        Console.WriteLine($"Cache: {layout.Cache(arcade.CacheFolder)}");
        Waddamburo.Platform.Sdl.Media.OpusCache.CacheDirectory = layout.AudioCache(arcade.CacheFolder);
        Waddamburo.App.Audio.SongLoudness.CacheFile = Path.Combine(layout.Cache(arcade.CacheFolder), "loudness.tsv");
        // The online test reports on the console, whatever the settings say.
        if (a.HasPrefix("--online-test"))
            ReleaseConsole.OpenForTool();
        else
            ReleaseConsole.Show(arcade.ShowConsole);
        Strings.Use(arcade.Language);
        Waddamburo.Game.SongSelect.SongSelectCatalogView.Japanese = Strings.Language.StartsWith("ja", StringComparison.Ordinal);
        Console.WriteLine($"Language: {Strings.Language}");
        // ponytail: the config reaches BgfxSupport through its env var; the env var itself still wins.
        if (arcade.Renderer is not null && DiagnosticSwitches.Renderer is null)
            Environment.SetEnvironmentVariable("WADDAMBURO_RENDERER", arcade.Renderer);
        Console.WriteLine(arcade.Home ? $"Settings: {arcadePath} (home mode: free play, endless songs)."
            : $"Cabinet settings: {arcadePath} (arcade, {(arcade.FreePlay ? "free play" : "coin mode")}, "
                + $"{arcade.SongsPerSession} songs per session).");
        // Keep the startup screen available through account loading and window creation. Once the game's
        // handlers take over, BootChecks and GameShell.Run handle failures before they reach the outer catch.
        // Fills the texture upscale cache ahead of play, with no game window (see TextureCacheBuilder).
        if (a.Raw.FirstOrDefault(static arg => arg.StartsWith("--upscale-textures", StringComparison.Ordinal)) is { } upscale)
            return TextureCacheBuilder.Run(layout.UpscaleCache(arcade.CacheFolder), layout.LumenRoot,
                Frontends.FrontendModules.For(arcade.Frontend)?.MovieRoot(arcade), upscale.Split('=') is [_, var count]
                ? int.Parse(count, System.Globalization.CultureInfo.InvariantCulture)
                : Math.Max(1, Environment.ProcessorCount - 2));
        // One-off: every stock and Nijiiro chart, hashed, for the server to import as ranked (see ChartExport).
        if (a.ExportCharts is not null)
            return ChartExport.Run(Path.GetFullPath(Path.Combine(layout.LumenRoot, "..", "..")), arcade, a.ExportCharts);
        if (a.SyncCommand is not null)
            return Sync.SyncCommands.Run(a.Raw, Path.Combine(layout.Root, "data"), Path.Combine(layout.Shared, "modcharts"), arcade,
                () => Gameplay.SongLibraries.Load(Path.Combine(layout.Root, "data"), arcade, layout.TjaRoot));
        var accounts = Waddamburo.Services.Scores.AccountBook.Load(layout.Home);
        // Phones: a newer release keeps this build off TaikOnline until it is installed (no self-update there).
        Waddamburo.App.Online.UpdateGate.Check();
        if (a.Login || a.Logout)
            return AccountCommands.Run(arcade, accounts, a.Login);
        if (a.Option("--online-test=") is { } onlineRoom)
            return OnlineTest.Run(arcade, accounts, onlineRoom, Path.Combine(layout.Shared, "logs"));
        if (a.Has("--online-test"))
            return OnlineTest.Run(arcade, accounts, null, Path.Combine(layout.Shared, "logs"));
        Console.WriteLine(!arcade.Home
            ? arcade is { Server: not null, CabinetToken: not null }
                ? $"Scores: cabinet mode, players log in with a code from {arcade.Server} (cabinet {Waddamburo.App.Online.CabinetPairing.CabinetId})."
                : "Scores: arcade without a cabinet token (not saved)."
            : $"Scores: kept on this PC; {accounts.Accounts.Count} account(s)"
                + (accounts.Default is { } first ? $", {first.Name} joins by default" : "")
                + (arcade.Server is null ? ", offline." : $", uploaded to {arcade.Server}."));
        var exitCode = GameShell.Run(new GameOptions(
            layout.LumenRoot,
            layout.DonRoot,
            a.WindowSize.Width,
            a.WindowSize.Height,
            a.FrameLimit,
            a.TickLimit,
            a.ScreenshotPath,
            a.InputTimeline,
            layout.TjaRoot,
            layout.FontPath,
            a.JinglePath,
            layout.SoundRoot,
            a.Countdown,
            a.StartScene,
            arcade,
            arcadePath,
            accounts,
            Path.Combine(layout.Home, Waddamburo.Services.Scores.ScoreStore.FileName),
            a.Autoplay,
            arcade.Fullscreen && !a.Raw.Contains("--windowed"),
            layout.ServiceFontPath,
            a.RecordPerformance,
            a.Benchmark,
            a.FlowSmoke,
            a.FlowSmokeSong,
            a.Play));
        if (GameShell.RestartRequested)
        {
            // Again on the same game data (an import may have filled another folder: a phone's Green/USRDIR).
            RestartArguments = [.. a.Raw.Where(argument => !argument.StartsWith("--benchmark", StringComparison.Ordinal)
                && argument != ImportGreenArgument && argument != ImportGreenAgainArgument && !argument.StartsWith(ImportGameArgument, StringComparison.Ordinal)
                && !argument.StartsWith(ImportLibraryArgument, StringComparison.Ordinal) && (imported is null || !argument.StartsWith("--game-data=", StringComparison.Ordinal))),
                .. imported is null ? (string[])[] : [$"--game-data={imported}"], .. GameShell.RestartArguments];
            return RestartExitCode;
        }
        return exitCode; // 1 after the boot's error screen
    }

    // The diagnostic tools: the sound bank probe, Entry/Song Select from loose content, the scene and movie viewers, and
    // the synthetic window smoke.
    /// <summary>Whether this start found Taiko Green's movies (without them: Waddamburo's frontend, and Settings offers
    /// the import).</summary>
    public static bool HasGreenData { get; private set; } = true;

    /// <summary>Why the frontend the settings ask for did not start, for the player; null when it did.</summary>
    public static string? FrontendProblem { get; private set; }

    /// <summary>Whether Green's data lacks files (<see cref="GreenData.MissingPlayed"/>, known a moment after the start):
    /// Settings offers the import again.</summary>
    public static bool GreenIncomplete { get => s_greenIncomplete; internal set => s_greenIncomplete = value; }
    private static volatile bool s_greenIncomplete;

    /// <summary>The restart argument that opens Green's import before the game (<see cref="ImportGreen"/>).</summary>
    public const string ImportGreenArgument = "--import-green";

    /// <summary>The same with a whole Green there already: it stays as it is until the new one is whole.</summary>
    public const string ImportGreenAgainArgument = "--import-green-again";

    /// <summary>The folder Green's data is in (or would be).</summary>
    public static string? GreenRoot { get; private set; }

    /// <summary>A phone's Green import (its setup screen): the game data folder it filled, or null when closed.
    /// Null on a PC and the Switch (the file picker's import, <see cref="Sync.DesktopSetup"/>).</summary>
    /// <remarks>Given true: <see cref="ImportGreenAgainArgument"/>.</remarks>
    public static Func<bool, string?>? ImportGreen { get; set; }

    /// <summary>The restart argument that opens a frontend module's import before the game, followed by the module's kind.</summary>
    public const string ImportGameArgument = "--import-game=";

    /// <summary>With it: the folder the player picked to add as a library of songs.</summary>
    public const string ImportLibraryArgument = "--import-library=";

    /// <summary>A phone's folder for the games imported on it; null: this device uses a dump where it is (a PC).</summary>
    public static string? ImportFolder { get; set; }

    /// <summary>A phone's file picker for one zip, 7z or rar; null: the system's, by <see cref="SdlApplication"/>.</summary>
    public static Action<Action<IReadOnlyList<Sync.ImportSource>>>? PickArchive { get; set; }

    private static string? desktopImport(BootArguments a, bool again)
    {
        // Into the folder the game runs on (named on the command line, the Switch launcher's; else the one beside it).
        var into = Path.GetFullPath(a.GameDataRoot ?? GameDataLayout.DefaultRoot());
        Directory.CreateDirectory(into);
        if (!Sync.DesktopSetup.Run(into, pairing: PlatformInfo.IsSwitch, again))
            return null;
        GameDataLayout.Chosen = into;
        return into;
    }

    private static int runDiagnostic(BootArguments a)
    {
        // Diagnostic runs always show their output.
        ReleaseConsole.Show(true);
        if (a.SoundBankProbe is not null)
        {
            if (a.ArchivePath is not null || a.MovieName is not null || a.ScenePath is not null
                || a.AssetRoot is not null || a.TjaRoot is not null || a.AudioPath is not null
                || a.JinglePath is not null || a.SoundRoot is not null || a.DonRoot is not null || a.EntrySongSelect
                || a.PositionalRoots.Length != 0 || a.StartSceneOption is not null)
            {
                throw new ArgumentException("--probe-sound-bank cannot be combined with game or content options.");
            }
            SoundBankProbe.Run(a.SoundBankProbe, a.WindowSize.Width, a.WindowSize.Height, a.FrameLimit, a.TickLimit, a.ScreenshotPath, a.InputTimeline);
            return 0;
        }
        if (a.EntrySongSelect)
        {
            if (a.AudioPath is not null)
                throw new ArgumentException("--play-audio cannot be combined with --entry-song-select.");
            if (a.AssetRoot is null)
                throw new ArgumentException("--entry-song-select requires --asset-root.");
            if (a.TjaRoot is null || a.FontPath is null)
                throw new ArgumentException("--entry-song-select requires --tja-root and --font.");
            if (a.ArchivePath is not null || a.MovieName is not null || a.ScenePath is not null)
                throw new ArgumentException("--entry-song-select cannot be combined with movie or scene inputs.");
            if (a.SeekFrame is not null || !a.Callbacks.IsEmpty)
                throw new ArgumentException("--seek-frame and --invoke are unavailable for --entry-song-select.");
            GameShell.Run(new GameOptions(
                a.AssetRoot,
                a.DonRoot,
                a.WindowSize.Width,
                a.WindowSize.Height,
                a.FrameLimit,
                a.TickLimit,
                a.ScreenshotPath,
                a.InputTimeline,
                a.TjaRoot,
                a.FontPath,
                a.JinglePath,
                a.SoundRoot,
                a.Countdown,
                a.StartScene,
                Autoplay: a.Autoplay));
            return 0;
        }
        if (a.StartSceneOption is not null)
            throw new ArgumentException("--start-scene requires normal boot or --entry-song-select.");
        if (a.SoundRoot is not null)
            throw new ArgumentException("--sound-root currently requires --entry-song-select.");
        if (a.DonRoot is not null)
            throw new ArgumentException("--don-root currently requires --entry-song-select.");
        if (a.ScenePath is not null || a.AssetRoot is not null)
        {
            if (a.AudioPath is not null || a.JinglePath is not null)
                throw new ArgumentException("Audio diagnostics cannot be combined with --scene.");
            if (a.ScenePath is null || a.AssetRoot is null)
                throw new ArgumentException("--scene and --asset-root must be supplied together.");
            if (a.ArchivePath is not null || a.MovieName is not null)
                throw new ArgumentException("Scene options cannot be combined with --archive or --movie.");
            if (a.SeekFrame is not null)
                throw new ArgumentException("--seek-frame currently requires a single --archive/--movie input.");
            if (!a.Callbacks.IsEmpty)
                throw new ArgumentException("--invoke currently requires a single --archive/--movie input.");
            SceneViewer.Run(
                a.ScenePath,
                a.AssetRoot,
                a.WindowSize.Width,
                a.WindowSize.Height,
                a.FrameLimit,
                a.TickLimit,
                a.ScreenshotPath,
                a.InputTimeline);
            return 0;
        }
        if (a.DumpWdPath is not null)
        {
            var json = Waddamburo.Editor.WdDump.Json();
            if (a.DumpWdPath.Length == 0) Console.WriteLine(json);
            else File.WriteAllText(a.DumpWdPath, json);
            return 0;
        }
        if (a.LintSkinPath is not null)
        {
            var root = Path.GetFullPath(a.LintSkinPath.Length == 0 ? Waddamburo.Editor.SkinStage.FindRoot() : a.LintSkinPath);
            var problems = Waddamburo.Editor.SkinLint.Check(root);
            if (a.LintJson)
            {
                Console.WriteLine(new System.Text.Json.Nodes.JsonArray([.. problems.Select(static problem => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                {
                    ["level"] = problem.Level.ToString().ToLowerInvariant(), ["file"] = problem.File, ["line"] = problem.Line,
                    ["column"] = problem.Column, ["text"] = problem.Text,
                })]).ToJsonString());
                return problems.Any(static problem => problem.Level == Waddamburo.Editor.SkinLint.Level.Error) ? 1 : 0;
            }
            foreach (var problem in problems)
                Console.WriteLine($"{problem.File}{(problem.Line > 0 ? $":{problem.Line}:{problem.Column}" : "")}: "
                    + $"{problem.Level.ToString().ToLowerInvariant()}: {problem.Text}");
            var errors = problems.Count(static problem => problem.Level == Waddamburo.Editor.SkinLint.Level.Error);
            Console.WriteLine($"{root}: {errors} error(s), {problems.Count - errors} warning(s).");
            return errors > 0 ? 1 : 0;
        }
        if (a.CompileShadersPath is not null)
        {
            var root = string.IsNullOrWhiteSpace(a.CompileShadersPath)
                ? Waddamburo.Editor.SkinStage.FindRoot()
                : Path.GetFullPath(a.CompileShadersPath);
            var results = Waddamburo.Platform.Sdl.Shaders.SkinShaderCompiler.CompileSkinDirectory(root);
            if (results.Count == 0)
            {
                Console.WriteLine($"{root}: no shaders/*.slang files found.");
                return 0;
            }
            var failed = 0;
            foreach (var (name, compiled) in results)
            {
                if (compiled.Succeeded)
                    Console.WriteLine($"Compiled shader '{name}' ({string.Join(", ", compiled.Binaries.Keys)}).");
                else
                {
                    failed++;
                    Console.Error.WriteLine($"Shader '{name}' failed:\n{compiled.Error}");
                }
            }
            Console.WriteLine($"{root}: {results.Count - failed} compiled, {failed} failed.");
            return failed > 0 ? 1 : 0;
        }
        if (a.TranslatePath is not null)
        {
            MovieViewer.RunTranslation(a.TranslatePath, a.WindowSize.Width, a.WindowSize.Height, a.FrameLimit, a.TickLimit, a.ScreenshotPath, a.InputTimeline);
            return 0;
        }
        if (a.SkinPath is not null)
        {
            MovieViewer.RunSkin(a.SkinPath, a.WindowSize.Width, a.WindowSize.Height, a.FrameLimit, a.TickLimit, a.ScreenshotPath, a.InputTimeline);
            return 0;
        }
        if (a.PackagePath is not null)
        {
            if (a.ArchivePath is not null || a.MovieName is not null)
                throw new ArgumentException("--package cannot be combined with --archive/--movie.");
            MovieViewer.RunPackage(a.PackagePath, a.WindowSize.Width, a.WindowSize.Height, a.SeekFrame, a.FrameLimit, a.TickLimit,
                a.ScreenshotPath, a.Callbacks, a.InputTimeline);
            return 0;
        }
        if (a.NulmPath is not null)
        {
            if (a.ArchivePath is not null || a.MovieName is not null)
                throw new ArgumentException("--nulm cannot be combined with --archive/--movie.");
            MovieViewer.RunNulm(a.NulmPath, a.WindowSize.Width, a.WindowSize.Height, a.SeekFrame, a.FrameLimit, a.TickLimit,
                a.ScreenshotPath, a.Callbacks, a.InputTimeline);
            return 0;
        }
        if (a.ArchivePath is not null || a.MovieName is not null)
        {
            if (a.AudioPath is not null || a.JinglePath is not null)
                throw new ArgumentException("Audio diagnostics cannot be combined with --archive/--movie.");
            if (a.ArchivePath is null || a.MovieName is null)
                throw new ArgumentException("--archive and --movie must be supplied together.");
            MovieViewer.Run(
                a.ArchivePath,
                a.MovieName,
                a.WindowSize.Width,
                a.WindowSize.Height,
                a.SeekFrame,
                a.FrameLimit,
                a.TickLimit,
                a.ScreenshotPath,
                a.Callbacks,
                a.InputTimeline,
                a.RescriptPath);
            return 0;
        }
        if (a.SeekFrame is not null)
            throw new ArgumentException("--seek-frame requires --archive and --movie.");
        if (!a.Callbacks.IsEmpty)
            throw new ArgumentException("--invoke requires --archive and --movie.");
        if (!a.InputTimeline.IsEmpty)
            throw new ArgumentException("--press requires --archive/--movie or --scene/--asset-root.");
        using var application = new SdlApplication(
            "Waddamburo",
            a.WindowSize.Width,
            a.WindowSize.Height,
            debugGpu: false,
            resizable: a.ScreenshotPath is null,
            highPixelDensity: a.ScreenshotPath is null);
        Console.WriteLine($"Renderer: {application.GpuDriver}");
        using var audioDevice = a.AudioPath is null && a.JinglePath is null ? null : new SdlAudioDevice();
        using var music = a.AudioPath is null ? null : new StreamingMusicPlayer(audioDevice!, a.AudioPath);
        using var audioEngine = a.JinglePath is null ? null : new AudioEngine(audioDevice!);
        if (music is not null)
        {
            music.Play();
            Console.WriteLine(
                $"Audio: {Path.GetFileName(a.AudioPath)}, {music.Info.SampleRate} Hz, {music.Info.Channels} channels");
            Console.WriteLine(
                $"SDL audio: {audioDevice!.Driver}, " +
                $"{audioDevice.HardwareFormat.SampleRate} Hz, " +
                $"{audioDevice.HardwareFormat.Channels} channels, " +
                $"{audioDevice.HardwareBufferFrames} buffer frames");
        }
        if (audioEngine is not null)
        {
            var handle = audioEngine.PlayOneShot(a.JinglePath!, AudioBus.MenuSound);
            Console.WriteLine($"Menu jingle: {Path.GetFileName(a.JinglePath)}, playback {handle.Value}");
            Console.WriteLine(
                $"SDL audio: {audioDevice!.Driver}, " +
                $"{audioDevice.HardwareFormat.SampleRate} Hz, " +
                $"{audioDevice.HardwareFormat.Channels} channels, " +
                $"{audioDevice.HardwareBufferFrames} buffer frames");
        }
        var checkerboard = createCheckerboard();
        var texture = application.UploadRgba8(8, 8, checkerboard);
        var frame = new RenderFrame(
            RenderColor.Black,
            [RenderQuad.FromRectangles(
                texture,
                new RenderRectangle(0.25f, 0.18f, 0.5f, 0.64f),
                RenderRectangle.Full,
                RenderColor.White,
                RenderColor.Transparent,
                RenderSampling.Nearest)]);
        var result = application.Run(
            _ => frame,
            static () => { },
            a.FrameLimit,
            a.TickLimit,
            a.ScreenshotPath is null ? null : capture => ScreenshotWriter.Write(a.ScreenshotPath, capture));
        reportTiming(result);
        return 0;
    }

    private static byte[] createCheckerboard()
    {
        var pixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var bright = ((x / 2) + (y / 2)) % 2 == 0;
                var offset = (y * 8 + x) * 4;
                pixels[offset] = bright ? (byte)246 : (byte)32;
                pixels[offset + 1] = bright ? (byte)156 : (byte)92;
                pixels[offset + 2] = bright ? (byte)58 : (byte)154;
                pixels[offset + 3] = 255;
            }
        }
        return pixels;
    }

    private static void reportTiming(SdlRunResult result)
    {
        if (result.DroppedTicks > 0)
            Console.Error.WriteLine($"Warning PLT_DROPPED_TICKS: dropped {result.DroppedTicks} simulation ticks.");
    }
}
