

namespace Waddamburo.App.Cli;

/// <summary>
/// Resolves the stable paths used by a normal game boot from one USRDIR root. Waddamburo's own files
/// (settings, accounts, scores, avatars, caches) live together in <see cref="Home"/>, the waddamburo folder;
/// custom_songs beside it is the user's own song folder. Both are beside Waddamburo itself: in a game's USRDIR, or
/// next to the Green it imports (<see cref="OwnFolder"/>). A nightly keeps its own (waddamburo-nightly, first a copy
/// of the stable one) so it never writes the stable build's settings or scores; the cache stays shared.
/// </summary>
internal sealed partial record GameDataLayout(
    string Root,
    string Home,
    string LumenRoot,
    string? DonRoot,
    string TjaRoot,
    string? SoundRoot,
    string FontPath,
    IReadOnlyList<string> FallbackFonts,
    string ServiceFontPath)
{
    /// <summary>The stable build's home (the cache's default place, shared with a nightly).</summary>
    public string CacheHome { get; init; } = Home;

    /// <summary>The title font is the game data's own (Green's), not the bundled one or the user's.</summary>
    public bool GameFont { get; init; }

    /// <summary>The bundled title font and its fallbacks (Waddamburo's own text).</summary>
    public (string Font, IReadOnlyList<string> Fallbacks) Bundled { get; init; } = (FontPath, FallbackFonts);

    /// <summary>
    /// The fonts a frontend draws its text with: Green's frontend the game data's font when it has one, Waddamburo's
    /// always the bundled one (nothing of the game's).
    /// </summary>
    public GameDataLayout ForFrontend(bool waddamburo) =>
        waddamburo && GameFont ? this with { FontPath = Bundled.Font, FallbackFonts = Bundled.Fallbacks, GameFont = false } : this;

    /// <summary>Where config.cfg, the crash logs and screenshots go: <see cref="Boot.UserHome"/> (a phone's folder the
    /// player can open), else <see cref="Home"/>.</summary>
    public string Shared { get; init; } = Home;

    public static GameDataLayout Resolve(string root, string? fontOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = Path.GetFullPath(root);
        var top = above(fullRoot);
        if (top is null) // Green beside Waddamburo is there only once imported.
            requireDirectory(fullRoot, "game data root");
        requireGreen(fullRoot);

        var lumen = Path.Combine(fullRoot, "data", "lumendata", "packed");
        var don = Path.Combine(fullRoot, "data", "don3d");
        var tja = Boot.TjaFolder ?? OwnFolder(fullRoot, "custom_songs");
        var sound = Path.Combine(fullRoot, "data", "sound");
        // None of the game data has to be there (docs/development/free-movies.md): without Don-chan's data
        // he is not drawn, without the sound data the game is silent, and a movie the data lacks is the engine's
        // own or reported by name when a scene needs it.
        string? donRoot = File.Exists(Path.Combine(don, "ani", "don_bind.bin")) ? don : null;
        string? soundRoot = Directory.Exists(Path.Combine(sound, "config")) ? sound : null;
        foreach (var (missing, what) in new[] { (donRoot is null, "Don-chan's data (data/don3d): he is not drawn"),
            (soundRoot is null, "the sound data (data/sound): no sounds"), (!Directory.Exists(lumen), "the movies (data/lumendata/packed)") })
            if (missing)
                Console.WriteLine($"Game data: without {what}.");

        // On a phone the game folder is one the player fills (from a PC): Waddamburo's own files go to the app's
        // private storage instead.
        var stableHome = Boot.AppHome ?? OwnFolder(fullRoot, "waddamburo");
        if (Boot.AppHome is null)
            moveIntoHome(fullRoot, stableHome);
        var home = BuildInfo.Nightly && Boot.AppHome is null ? OwnFolder(fullRoot, "waddamburo-nightly") : stableHome;
        if (home != stableHome && !Directory.Exists(home))
            seedNightly(stableHome, home);
        Directory.CreateDirectory(home);
        if (top is not null)
        {
            var settings = Path.Combine(home, Waddamburo.Game.Flow.ArcadeSettings.FileName);
            if (File.Exists(settings) && File.ReadAllText(settings) is var text && movedUp(text, fullRoot, top) is var moved && moved != text)
                File.WriteAllText(settings, moved);
            if (Directory.Exists(fullRoot) && !Directory.EnumerateFileSystemEntries(fullRoot).Any())
                Directory.Delete(fullRoot);
        }
        // The user's font when they supplied one, else the bundled one; the bundled fonts draw what it lacks.
        var bundled = BundledFonts.Extract(Path.Combine(home, "fonts"));
        var gameFont = fontOverride is null ? findTitleFont(fullRoot) : null;
        var font = fontOverride is null ? gameFont ?? bundled.Title : Path.GetFullPath(fontOverride);
        if (!File.Exists(font))
            throw new FileNotFoundException($"The title font does not exist: {font}", font);
        // The title font among them whichever font titles use: a skin's Latin font takes its Japanese from there.
        string[] fallbacks = [bundled.Title, bundled.Hangul, bundled.Fallback];
        // A phone's settings move once from the private home to the player's folder (logs start there afresh).
        var shared = Boot.UserHome ?? home;
        if (shared != home)
        {
            Directory.CreateDirectory(shared);
            // Phones have no layout editor to create these folders. Expose both beside config.cfg.
            Gameplay.PlayerLayouts.EnsureFolders(Path.Combine(shared, "modcharts"));
            var settings = Path.Combine(home, Waddamburo.Game.Flow.ArcadeSettings.FileName);
            if (File.Exists(settings) && !File.Exists(Path.Combine(shared, Waddamburo.Game.Flow.ArcadeSettings.FileName)))
                File.Move(settings, Path.Combine(shared, Waddamburo.Game.Flow.ArcadeSettings.FileName));
            settings = Path.Combine(shared, Waddamburo.Game.Flow.ArcadeSettings.FileName);
            if (File.Exists(settings) && File.ReadAllText(settings) is var text && inContainer(text, shared) is var moved && moved != text)
                File.WriteAllText(settings, moved);
        }
        return new GameDataLayout(fullRoot, home, lumen, donRoot, tja, soundRoot, font, fallbacks, bundled.Service)
        {
            CacheHome = stableHome, Shared = shared, GameFont = gameFont is not null,
            Bundled = (bundled.Title, fallbacks),
        };
    }

    /// <summary>
    /// One of Waddamburo's own folders (waddamburo, custom_songs) for the game folder <paramref name="root"/>: inside a
    /// game's USRDIR, beside the Green Waddamburo imports itself. Until v0.39.0 they were inside that Green too: moved up
    /// at the first start.
    /// </summary>
    public static string OwnFolder(string root, string name)
    {
        if (above(root) is not { } top)
            return Path.Combine(root, name);
        // A nightly moves only its own: the stable build beside it may be older and still look in Green.
        return moveUp(Path.GetFullPath(root), top, name, move: BuildInfo.Nightly == name.EndsWith("-nightly", StringComparison.Ordinal));
    }

    // The folder Waddamburo's own folders are in when it is not the game folder: the one its Green is in, unless that is
    // a game's USRDIR itself (another release's, with a Green imported into it), whose folders are its own.
    private static string? above(string root) =>
        Boot.AppHome is null && !Waddamburo.Platform.Sdl.PlatformInfo.IsSwitch
        && Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) == ImportRoot
        && Path.GetDirectoryName(ImportRoot) is { } top && !Directory.Exists(Path.Combine(top, "data", "lumendata", "packed"))
            ? top : null;

    /// <summary>Where <paramref name="name"/> is, moved from <paramref name="from"/> to <paramref name="to"/> when it can be:
    /// never over anything, and one that can't move stays in use where it is.</summary>
    internal static string moveUp(string from, string to, string name, bool move = true)
    {
        string before = Path.Combine(from, name), now = Path.Combine(to, name);
        if (!Directory.Exists(before))
            return now;
        if (!Directory.Exists(now))
            return move && moved(before, now) ? now : before;
        // Songs in both folders: the older one's join the others. Two homes don't mix, the one beside Waddamburo is used.
        if (move && name == "custom_songs")
            foreach (var entry in Directory.GetFileSystemEntries(before))
                if (Path.Combine(now, Path.GetFileName(entry)) is var target && !Path.Exists(target))
                    moved(entry, target);
        return now;
    }

    private static bool moved(string from, string to)
    {
        // A relative link would point elsewhere from the new place.
        if (new FileInfo(from).LinkTarget is { } link && !Path.IsPathFullyQualified(link))
            return false;
        try
        {
            Directory.Move(from, to); // a file too
            Console.WriteLine($"Moved {from} to {to}.");
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"{from} stays: {exception.Message}");
            return false;
        }
    }

    /// <summary>The settings with the folders moved out of <paramref name="from"/> named where they are now.</summary>
    internal static string movedUp(string settings, string from, string to)
    {
        foreach (var name in new[] { "custom_songs", "waddamburo", "waddamburo-nightly" })
        {
            string before = Path.Combine(from, name), now = Path.Combine(to, name);
            if (!Directory.Exists(before) && Directory.Exists(now))
                settings = System.Text.RegularExpressions.Regex.Replace(settings,
                    System.Text.RegularExpressions.Regex.Escape(before) + @"(?=[\\/|\s]|$)", _ => now);
        }
        return settings;
    }

    // iOS moves the app's files to a folder of a new name with every update: the paths kept in the settings (the
    // libraries' folders) follow to the one the app is in now. Nothing changes where paths have no such folder.
    internal static string inContainer(string settings, string home) =>
        IosContainer().Match(home) is { Success: true } now ? IosContainer().Replace(settings, now.Value) : settings;

    [System.Text.RegularExpressions.GeneratedRegex("(/private)?/var/mobile/Containers/Data/Application/[0-9A-Fa-f-]{36}(?=/)")]
    private static partial System.Text.RegularExpressions.Regex IosContainer();

    // Not copied into a nightly's home: what it makes for itself, and the shared cache.
    private static readonly string[] NotSeeded = ["cache", "logs", "screenshots", "fonts"];

    // A nightly's first start: a copy of the stable home (settings, accounts, scores, favourites, avatars...), the
    // scores through SQLite's backup (consistent even while the stable build has the database open).
    private static void seedNightly(string stable, string nightly)
    {
        var partial = nightly + ".part";
        if (Directory.Exists(partial))
            Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        if (Directory.Exists(stable))
        {
            foreach (var file in Directory.EnumerateFiles(stable, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(stable, file);
                var top = relative.Split(Path.DirectorySeparatorChar)[0];
                if (NotSeeded.Contains(top) || top.StartsWith("backup-", StringComparison.Ordinal)
                    || top.StartsWith(Waddamburo.Services.Scores.ScoreStore.FileName, StringComparison.Ordinal))
                    continue;
                var target = Path.Combine(partial, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var scores = Path.Combine(stable, Waddamburo.Services.Scores.ScoreStore.FileName);
            if (File.Exists(scores))
            {
                using var source = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={scores};Mode=ReadOnly;Pooling=False");
                using var copy = new Microsoft.Data.Sqlite.SqliteConnection(
                    $"Data Source={Path.Combine(partial, Waddamburo.Services.Scores.ScoreStore.FileName)};Pooling=False");
                source.Open();
                copy.Open();
                source.BackupDatabase(copy);
            }
        }
        Directory.Move(partial, nightly);
        Console.WriteLine($"Nightly: its own settings and scores in {nightly} (copied from {stable}).");
    }

    /// <summary>
    /// The cache folder: <paramref name="chosen"/> (config cache_folder, e.g. an internal disk when the
    /// game runs from a USB stick) or waddamburo/cache. Upscaled textures and decoded audio go inside it.
    /// </summary>
    public string Cache(string? chosen) => Waddamburo.Game.Flow.ArcadeSettings.CacheRoot(CacheHome, chosen);

    /// <summary>
    /// Moves a cache left in waddamburo/cache (where every cache lived before cache_folder) into
    /// <paramref name="root"/>, file by file (across drives too), keeping files already there. Runs at
    /// start, before anything opens the caches; a file that cannot move stays and is reported.
    /// </summary>
    public void MoveGameCacheTo(string root)
    {
        var from = Path.Combine(CacheHome, "cache");
        if (!Directory.Exists(from) || Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar)
            .Equals(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
        if (files.Length > 0)
            Console.WriteLine($"Moving the cache from {from} to {root} ({files.Length} files)...");
        var failed = 0;
        foreach (var file in files)
        {
            var target = Path.Combine(root, Path.GetRelativePath(from, file));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                    File.Delete(file);
                else
                    File.Move(file, target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failed++;
                Console.Error.WriteLine($"Cache file {file} stays: {exception.Message}");
            }
        }
        if (failed == 0)
        {
            try
            {
                Directory.Delete(from, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Old cache folder {from} stays: {exception.Message}");
            }
        }
    }

    public string UpscaleCache(string? chosen) => Path.Combine(Cache(chosen), "upscaled");

    public string AudioCache(string? chosen) => Path.Combine(Cache(chosen), "vgmstream");

    // Files from before the waddamburo folder move in once (never over newer ones).
    private static readonly string[] HomeFiles =
        ["config.cfg", "accounts.json", "account.json", "scores.db", "scores.db-wal", "scores.db-shm", "scores.db-journal"];

    private static void moveIntoHome(string root, string home)
    {
        Directory.CreateDirectory(home);
        foreach (var name in HomeFiles)
            if (File.Exists(Path.Combine(root, name)) && !File.Exists(Path.Combine(home, name)))
                File.Move(Path.Combine(root, name), Path.Combine(home, name));
        foreach (var (from, to) in new[] { ("avatars", "avatars"), ("upscaled", Path.Combine("cache", "upscaled")) })
        {
            var source = Path.Combine(root, from);
            var target = Path.Combine(home, to);
            if (!Directory.Exists(source) || Directory.Exists(target))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(source, target);
        }
    }

    /// <summary>
    /// The USRDIR a release was dropped into: the executable's directory (the AppImage's for
    /// Linux releases) when it holds the game, otherwise the working directory.
    /// </summary>
    public static string DefaultRoot()
    {
        if (Chosen is { } chosen)
            return chosen;
        var directory = ExecutableFolder;
        if (directory is not null && Directory.Exists(Path.Combine(directory, "data", "lumendata", "packed")) && IsGreen(directory))
            return directory;
        // A dump imported by the first start's setup (or one dropped next to a Katsu-Don USRDIR).
        if (HasGreen(ImportRoot))
            return ImportRoot;
        // No Green anywhere: the folder an import will fill (it makes it), so the home (settings, scores) stays the same
        // one after Settings › Games & Songs › Taiko Green.
        return directory is not null && Directory.Exists(Path.Combine(directory, "data", "lumendata", "packed"))
            ? directory
            : ImportRoot;
    }

    /// <summary>The Green the first start's setup filled (started even when not whole: START ANYWAY).</summary>
    public static string? Chosen { get; set; }

    /// <summary>The folder Waddamburo runs from (the AppImage's on Linux).</summary>
    public static string? ExecutableFolder =>
        Path.GetDirectoryName(Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath);

    /// <summary>Where a PC's first start imports the player's own dump: Green beside Waddamburo (else this user's data
    /// folder, when Waddamburo's own can't be written: Program Files). A Mac's is always there: inside Waddamburo.app an
    /// update would delete it, and beside the app is Applications.</summary>
    public static string ImportRoot { get; } = importRoot();

    private static string importRoot()
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Waddamburo");
        if (OperatingSystem.IsMacOS() && ExecutableFolder is { } bundle && bundle.EndsWith(".app/Contents/MacOS", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(own);
            return moveUp(bundle, own, "Green"); // where v0.39.0 and before had it
        }
        if (ExecutableFolder is { } folder)
            try
            {
                var green = Path.Combine(folder, "Green");
                if (Directory.Exists(green) || Directory.Exists(Path.Combine(folder, BuildInfo.Nightly ? "waddamburo-nightly" : "waddamburo")))
                    return green;
                // Not made here (every start asks): only whether Waddamburo's folder takes a file.
                var probe = Path.Combine(folder, ".waddamburo-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return green;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        return Path.Combine(own, "Green");
    }

    /// <summary>Whether <paramref name="root"/> holds a Green the game can start on: Green's (not another release's,
    /// <see cref="requireGreen"/>), with nothing but songs missing.</summary>
    public static bool HasGreen(string root) =>
        Directory.Exists(Path.Combine(root, "data", "lumendata", "packed")) && IsGreen(root) && GreenData.MissingRequired(root) is [];

    /// <summary>Whether the release in <paramref name="root"/> is Green (its PARAM.SFO, when it has one, says S111).</summary>
    public static bool IsGreen(string root)
    {
        try
        {
            requireGreen(Path.GetFullPath(root));
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static string? findTitleFont(string root)
    {
        var fontDirectory = Path.Combine(root, "data", "font");
        if (Directory.Exists(fontDirectory))
        {
            var preferredNames = new[] { "font.ttf", "font.otf", "font.ttc" };
            foreach (var name in preferredNames)
            {
                var candidate = Path.Combine(fontDirectory, name);
                if (File.Exists(candidate))
                    return candidate;
            }

            var suppliedFont = Directory.EnumerateFiles(fontDirectory)
                .Where(path => isSupportedFontExtension(Path.GetExtension(path)))
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (suppliedFont is not null)
                return suppliedFont;
        }

        return null;
    }

    private static bool isSupportedFontExtension(string extension)
        => extension.Equals(".ttf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".otf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ttc", StringComparison.OrdinalIgnoreCase);

    // The AC15 releases by the code in their PARAM.SFO title, "Taiko no Tatsujin(S111)" (TITLE_01 always has it), oldest first.
    private static readonly (string Code, string Name)[] Releases =
    [
        ("ST1-A07", "Taiko no Tatsujin (2011)"),
        ("ST21", "Katsu-Don Ver."),
        ("ST31", "Sorairo Ver."),
        ("ST41", "Momoiro Ver."),
        ("ST48", "Wadaiko Ver."),
        ("ST51", "Kimidori Ver."),
        ("ST61", "Murasaki Ver."),
        ("ST71", "White Ver."),
        ("ST87", "Red Ver."),
        ("ST91", "Yellow Ver."),
        ("S101", "Blue Ver."),
        ("S111", "Green Ver."),
    ];

    /// <summary>
    /// The release a game data folder (<c>USRDIR/data</c>) comes from, by its game folder's PARAM.SFO: its name and its
    /// place among the releases (higher is newer). Unknown (no PARAM.SFO, or another title): -1 and null.
    /// </summary>
    public static (int Order, string? Name) ReleaseOf(string dataRoot)
    {
        var sfo = new[] { Path.Combine(dataRoot, "..", "..", "PARAM.SFO"), Path.Combine(dataRoot, "..", "meta", "PARAM.SFO") }
            .FirstOrDefault(File.Exists);
        return sfo is not null ? ReleaseOfSfo(File.ReadAllBytes(sfo)) : (-1, null);
    }

    /// <summary>The release a PARAM.SFO's contents name (see <see cref="ReleaseOf"/>); Green is the last one.</summary>
    public static (int Order, string? Name) ReleaseOfSfo(byte[] sfo)
    {
        if (sfoTitle(sfo) is not { } title
            || System.Text.RegularExpressions.Regex.Match(title, @"\(([A-Z0-9-]+)\)\s*$") is not { Success: true } code
            || Array.FindIndex(Releases, release => release.Code == code.Groups[1].Value) is not (>= 0 and var order))
            return (-1, null);
        return (order, Releases[order].Name);
    }

    /// <summary>The number of releases <see cref="ReleaseOfSfo"/> knows (Green's order is one less).</summary>
    public static int ReleaseCount => Releases.Length;

    // Waddamburo runs Green (S111) only. The game folder (USRDIR's parent) names its release in PARAM.SFO;
    // without one (USRDIR copied on its own) nothing is checked. Downloads often hold an older release
    // that only becomes Green once its update package is installed (#14).
    private static void requireGreen(string root)
    {
        var sfo = Path.Combine(root, "..", "PARAM.SFO");
        if (!File.Exists(sfo) || sfoTitle(File.ReadAllBytes(sfo)) is not { } title
            || System.Text.RegularExpressions.Regex.Match(title, @"\(([A-Z0-9-]+)\)\s*$") is not { Success: true } code
            || code.Groups[1].Value == "S111")
            return;
        var release = Releases.FirstOrDefault(release => release.Code == code.Groups[1].Value).Name ?? $"\"{title}\"";
        throw new InvalidDataException(
            $"{release} is not supported: Waddamburo runs Taiko no Tatsujin Green Ver. (S111) only. "
            + "If this download came with an update package (dev_usb000/VERSIONUP), install it in RPCS3 first: "
            + "the updated game is Green.");
    }

    // PARAM.SFO's TITLE_01 (else TITLE): little-endian key and data tables, 16-byte index entries.
    private static string? sfoTitle(byte[] data)
    {
        if (data.Length < 20 || data[0] != 0 || data[1] != (byte)'P' || data[2] != (byte)'S' || data[3] != (byte)'F')
            return null;
        var span = data.AsSpan();
        int keys = BitConverter.ToInt32(span[8..]), values = BitConverter.ToInt32(span[12..]), count = BitConverter.ToInt32(span[16..]);
        string? title = null;
        for (var index = 0; index < count && 20 + 16 * index + 16 <= data.Length; index++)
        {
            var entry = span.Slice(20 + 16 * index, 16);
            var keyStart = keys + BitConverter.ToUInt16(entry);
            var keyEnd = Array.IndexOf(data, (byte)0, keyStart);
            int length = BitConverter.ToInt32(entry[4..]), start = values + BitConverter.ToInt32(entry[12..]);
            if (keyEnd < 0 || start < 0 || start + length > data.Length)
                return null;
            var key = System.Text.Encoding.ASCII.GetString(data, keyStart, keyEnd - keyStart);
            if (key is "TITLE_01" or "TITLE")
            {
                var value = System.Text.Encoding.UTF8.GetString(data, start, length).TrimEnd('\0');
                if (key == "TITLE_01")
                    return value;
                title = value;
            }
        }
        return title;
    }

    private static void requireDirectory(string path, string description)
    {
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"The {description} does not exist: {path}");
    }
}
