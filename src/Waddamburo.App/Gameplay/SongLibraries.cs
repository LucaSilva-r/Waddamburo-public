using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.OsuLazer;
using Waddamburo.Providers.Stock;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Gameplay;

/// <summary>
/// The song sources this run lists, scanned once at start: the game's own songs beside the Lumen data (in home mode
/// joined by other releases' set in the settings), and Nijiiro when selected, and extra libraries in home mode. Either
/// may be absent: a stock install without custom songs, or custom songs alone. Several official installs of a kind are
/// one library (<see cref="MergedCatalogProvider"/>): a song more of them have comes from the newest release.
/// </summary>
internal sealed class SongLibraries : IDisposable
{
    private readonly GlobalSongCatalog _catalog;

    private SongLibraries(ISongCatalogProvider[] providers, Action<int>? percent)
    {
        Providers = providers;
        _catalog = new GlobalSongCatalog(providers);
        Snapshot = _catalog.RefreshAsync(percent is null ? null : new ScanPercent(providers.Length, percent)).AsTask().GetAwaiter().GetResult();
        percent?.Invoke(100);
    }

    // Average each provider's share, reserving 100% until the final snapshot has been published.
    // ponytail: equal weight per provider, not per song (totals arrive late); weight by Total if it reads jumpy.
    private sealed class ScanPercent(int providers, Action<int> percent) : IProgress<CatalogScanProgress>
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<CatalogProviderId, double> _done = new();
        private int _shown = -1;

        public void Report(CatalogScanProgress value)
        {
            _done[value.Provider] = value.Total is > 0 and var total ? Math.Clamp((double)value.Completed / total, 0, 1) : 0;
            var now = Math.Min(99, (int)(_done.Values.Sum() * 100 / Math.Max(providers, _done.Count)));
            lock (_done) // the scans report from several threads
                if (now > _shown)
                    percent(_shown = now);
        }
    }

    public ISongCatalogProvider[] Providers { get; }

    /// <summary>
    /// The libraries another device can mirror from this one (song sync): each install's folders as its provider reads
    /// them. Received libraries are left out (a device serves its own). Nijiiro music is converted when a paired
    /// receiver that cannot play it asks to sync its library. The whole Nijiiro is among them, for another device's import.
    /// </summary>
    public List<Sync.SyncLibrary> SyncLibraries(string greenData, string? modcharts, ArcadeSettings arcade)
    {
        var received = Sync.ReceivedLibraries.Root is { } root ? Path.GetFullPath(root) + Path.DirectorySeparatorChar : null;
        bool own(string folder) => received is null || !Path.GetFullPath(folder).StartsWith(received, StringComparison.Ordinal);
        var green = Path.TrimEndingDirectorySeparator(Path.GetFullPath(greenData));
        List<Sync.SyncLibrary> libraries = [];
        foreach (var provider in Providers.SelectMany(static provider => provider switch
        {
            MergedCatalogProvider merged => merged.Sources,
            WiiLibraryProvider wii => wii.Discs,
            _ => [provider],
        }))
        {
            switch (provider)
            {
                case StockCatalogProvider stock when stock.Root == green:
                    libraries.Add(Sync.SyncLibrary.Of("green", "Green", ("data", stock.Root)) with { OpenCatalog = () => new StockCatalogProvider(stock.Root) });
                    break;
                case StockCatalogProvider stock when own(stock.Root):
                    var sfoFolder = Path.GetFullPath(Path.Combine(stock.Root, "..", ".."));
                    libraries.Add(Sync.SyncLibrary.Of("stock", Cli.GameDataLayout.ReleaseOf(stock.Root).Name ?? Path.GetFileName(Path.GetDirectoryName(stock.Root)) ?? "Arcade",
                        ("data", stock.Root)) with
                    {
                        Parts = File.Exists(Path.Combine(sfoFolder, "PARAM.SFO")) ? [("data", stock.Root), ("meta", sfoFolder)] : [("data", stock.Root)],
                        OpenCatalog = () => new StockCatalogProvider(stock.Root),
                    });
                    break;
                case WiiCatalogProvider wii when own(wii.Root):
                    var sys = Path.Combine(Path.GetDirectoryName(wii.Root) ?? wii.Root, "sys");
                    libraries.Add(Sync.SyncLibrary.Of("wii", wii.Release, ("files", wii.Root)) with
                    {
                        Parts = Directory.Exists(sys) ? [("files", wii.Root), ("sys", sys)] : [("files", wii.Root)],
                        OpenCatalog = () => new WiiCatalogProvider(wii.Root),
                    });
                    break;
                case WiiUCatalogProvider wiiU when own(wiiU.Folders.Content):
                    // Title folders (content's parent) side by side: the receiver's provider finds the update and DLC there.
                    var (content, update, dlc) = wiiU.Folders;
                    libraries.Add(Sync.SyncLibrary.Of("wiiu", wiiU.Release, [("game", Path.GetDirectoryName(content)!),
                        .. update is null ? [] : new[] { ("update", Path.GetDirectoryName(update)!) },
                        .. dlc is null ? [] : new[] { ("dlc", Path.GetDirectoryName(dlc)!) }]) with { OpenCatalog = () => new WiiUCatalogProvider(content) });
                    break;
                case NijiiroCatalogProvider nijiiro when !nijiiro.ConvertedAudio && own(nijiiro.Root):
                    libraries.Add(Sync.SyncLibrary.Of(Sync.NijiiroSync.Kind, $"Nijiiro songs ({nijiiro.NewestSong})", (Sync.NijiiroSync.Part, nijiiro.Root)) with
                    {
                        OpenCatalog = () => new NijiiroCatalogProvider(nijiiro.Root, keys: nijiiro.Keys),
                        Nijiiro = new Sync.NijiiroSync(nijiiro.Keys),
                    });
                    break;
                case TjaCatalogProvider tja when own(tja.Root):
                    libraries.Add(Sync.SyncLibrary.Of("tja", "TJA: " + Path.GetFileName(tja.Root), ("tja", tja.Root)) with { OpenCatalog = () => new TjaCatalogProvider(tja.Root) });
                    break;
                case OsuLazerCatalogProvider osu when own(osu.Root):
                    // ponytail: the whole folder (lazer's every beatmap and skin, stable's Songs of every mode); a
                    // taiko-only file list if the size bothers anyone.
                    libraries.Add(osu.Source == SongSourceKind.OsuStable
                        ? Sync.SyncLibrary.Of("osu-stable", "osu!stable", ("osu", osu.Root)) with
                        {
                            Parts = [("osu/Songs", OsuStableReader.SongsFolder(osu.Root)), ("osu", osu.Root)],
                            OpenCatalog = () => new OsuLazerCatalogProvider(osu.Root),
                        }
                        : Sync.SyncLibrary.Of("osu-lazer", "osu!lazer", ("osu", osu.Root)) with { OpenCatalog = () => new OsuLazerCatalogProvider(osu.Root) });
                    break;
            }
        }
        // Not listed here (green_songs off): another device's import can still take it.
        if (!arcade.GreenSongs && libraries.All(static library => library.Kind != "green") && StockCatalogProvider.IsStockData(green))
            libraries.Add(Sync.SyncLibrary.Of("green", "Green", ("data", green)) with { OpenCatalog = () => new StockCatalogProvider(green) });
        if (modcharts is not null)
            libraries.Add(Sync.SyncLibrary.ForLayouts(modcharts));
        if (Sync.NijiiroSync.WholeGame(arcade) is { } game)
            libraries.Add(game);
        return libraries;
    }

    /// <summary>The metadata cache the scan used: its background checks of the installations report through it.</summary>
    public CatalogMetadataCache? MetadataCache { get; private set; }

    public SongCatalogSnapshot Snapshot { get; }

    /// <summary>
    /// The libraries left out (a folder set that has no songs, a Nijiiro installation that can't play) and why: the
    /// boot's NG, and the settings' SONG LIBRARIES show them.
    /// </summary>
    public List<(string Folder, string Why)> Problems { get; } = [];

    /// <summary>Scans the libraries; throws when none lists a song. <paramref name="dataRoot"/>: the game's data folder.</summary>
    /// <paramref name="percent"/>: how far the scan is, 0-100, from the scanning threads.
    /// <paramref name="building"/>: runs once when this start parses many song files again (the cache is being built).
    public static SongLibraries Load(string dataRoot, ArcadeSettings arcade, string defaultTjaFolder, Action<int>? percent = null,
        Action? building = null)
    {
        try
        {
            return load(dataRoot, arcade, defaultTjaFolder, percent, building);
        }
        catch (EmptyCatalogException)
        {
            // The cache's inventories can be from before the songs were there (a phone's copy still running when the
            // game first started): they are walked again only after a start succeeds. Once, from scratch.
            var cacheFolder = Path.GetDirectoryName(OpusCache.CacheDirectory)!;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var file in Directory.EnumerateFiles(cacheFolder, "catalog-metadata-v2.db*"))
            {
                try { File.Delete(file); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
            Console.WriteLine("No songs found with the catalog cache: scanning again without it.");
            return load(dataRoot, arcade, defaultTjaFolder, percent, building);
        }
    }

    private sealed class EmptyCatalogException(string message) : InvalidOperationException(message);

    private static SongLibraries load(string dataRoot, ArcadeSettings arcade, string defaultTjaFolder, Action<int>? percent,
        Action? building)
    {
        var tja = arcade.TjaFolders(defaultTjaFolder);
        var cacheFolder = Path.GetDirectoryName(OpusCache.CacheDirectory)!;
        Directory.CreateDirectory(cacheFolder); // a first start's cache folder (the catalog cache opens a file in it)
        // v1's rowid tables were read with a seek per row; v2 starts clean (the cache is disposable).
        try { File.Delete(Path.Combine(cacheFolder, "catalog-metadata.db")); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        var metadataCache = new CatalogMetadataCache(Path.Combine(cacheFolder, "catalog-metadata-v2.db"))
        {
            // The installations' folders are walked again once the start is over, not against its own reads.
            // ponytail: a fixed minute after the scan; signal the end of the boot instead if a slow disk still collides.
            RevalidateAfter = Task.Delay(TimeSpan.FromMinutes(1)),
            Building = building,
            // A sync wrote into them since the last start (its Restart is in this process): their new files show now.
            WalkInstallations = Interlocked.Exchange(ref Sync.ReceivedLibraries.Changed, false),
        };
        List<(string, string)> problems = [];
        if (arcade.EveryLibrary && arcade.TjaFolder is not null)
            problems.AddRange(tja.Where(static folder => !Directory.Exists(folder)).Select(static folder => (folder, "Folder not found")));
        if (arcade.EveryLibrary && !string.IsNullOrEmpty(arcade.OsuFolder) && OsuLazerCatalogProvider.FindDataFolder(arcade.OsuFolder) is null)
            problems.Add((arcade.OsuFolder, "No osu!lazer data in this folder"));
        if (arcade.EveryLibrary && !string.IsNullOrEmpty(arcade.OsuStableFolder) && OsuLazerCatalogProvider.FindStableFolder(arcade.OsuStableFolder) is null)
            problems.Add((arcade.OsuStableFolder, "No osu!stable install (osu!.db) in this folder"));
        // Custom TJA is a library of its own; a cabinet has the game's songs only, as the game, unless arcade_libraries
        // is on. TJA libraries mirrored from other devices join it (the local copy of a song wins).
        List<ISongCatalogProvider> tjas = arcade.EveryLibrary
            ? [.. tja.Concat(Sync.ReceivedLibraries.Folders("tja").Select(static folder => Path.Combine(folder, "tja")))
                .Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Select(root => new TjaCatalogProvider(root) { MetadataCache = metadataCache })]
            : [];
        // osu!: the folder set in the settings (none: off; the startup offers the installs found), else one
        // mirrored from another device.
        var osu = (string.IsNullOrEmpty(arcade.OsuFolder) ? null : OsuLazerCatalogProvider.FindDataFolder(arcade.OsuFolder))
            ?? Sync.ReceivedLibraries.Folders("osu-lazer").Select(static folder => Path.Combine(folder, "osu"))
                .FirstOrDefault(static folder => File.Exists(Path.Combine(folder, "client.realm")) && Directory.Exists(Path.Combine(folder, "files")));
        var localStable = string.IsNullOrEmpty(arcade.OsuStableFolder) ? null : OsuLazerCatalogProvider.FindStableFolder(arcade.OsuStableFolder);
        var stable = localStable ?? Sync.ReceivedLibraries.Folders("osu-stable").Select(static folder => Path.Combine(folder, "osu"))
            .FirstOrDefault(OsuStableReader.IsInstall);
        // A Nijiiro cabinet lists its own songs, not Green's beside them.
        var nijiiros = arcade.EveryLibrary || arcade.NijiiroFrontend ? nijiiro(arcade, problems, metadataCache) : [];
        var libraries = new SongLibraries([
            .. arcade.EveryLibrary || nijiiros.Length == 0 ? stock(dataRoot, arcade, problems, metadataCache) : [],
            .. tjas.Count switch { 0 => [], 1 => tjas, _ => [new MergedCatalogProvider(tjas) { Content = TjaCatalogProvider.Content }] },
            .. nijiiros,
            // osu!lazer's native taiko beatmaps and osu!stable's, each a library of its own.
            .. arcade.EveryLibrary && osu is not null ? [new OsuLazerCatalogProvider(osu)] : Array.Empty<ISongCatalogProvider>(),
            .. arcade.EveryLibrary && stable is not null ? [new OsuLazerCatalogProvider(stable) { StableSongsFolder = localStable is null ? Path.Combine(stable, "Songs") : null }] : Array.Empty<ISongCatalogProvider>(),
        ], percent);
        metadataCache.ForgetUnopenedInventories();
        libraries.MetadataCache = metadataCache;
        libraries.Problems.AddRange(problems);
        var snapshot = libraries.Snapshot;
        foreach (var status in snapshot.Providers)
            Console.WriteLine(status.Succeeded
                ? $"Catalog provider {status.Provider}: {status.SongCount} songs in {status.CategoryCount} categories."
                : $"Catalog provider {status.Provider} failed.");
        // Home mode starts without songs (no game data, nothing added yet): Song Select says how to add some.
        if (snapshot.Categories.IsEmpty && !arcade.Home)
        {
            libraries.Dispose();
            // A cabinet can't run without songs: the games' own are listed after all, rather than no start.
            if (!arcade.GreenSongs || !arcade.NijiiroSongs)
                return load(dataRoot, arcade with { GreenSongs = true, NijiiroSongs = true }, defaultTjaFolder, percent, building);
            throw new EmptyCatalogException(snapshot.Diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == CatalogDiagnosticSeverity.Error)?.Message
                // Such as a Nijiiro folder left out for want of vgmstream.
                ?? problems.Select(static problem => $"{problem.Item1}: {problem.Item2}").FirstOrDefault()
                ?? "No song provider discovered any browsable categories.");
        }
        Console.WriteLine($"Catalog revision {snapshot.Revision}: {snapshot.Categories.Length} categories.");
        foreach (var diagnostic in snapshot.Diagnostics)
            Console.Error.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
        return libraries;
    }

    // The game's own songs, then (every library) other releases' that it lacks, newest release first.
    private static ISongCatalogProvider[] stock(string dataRoot, ArcadeSettings arcade, List<(string, string)> problems, CatalogMetadataCache metadataCache)
    {
        // Other releases mirrored from another device join those set here.
        IEnumerable<string> received = [.. Sync.ReceivedLibraries.Folders("stock"), .. Sync.ReceivedLibraries.Folders("wii"), .. Sync.ReceivedLibraries.Folders("wiiu")];
        var others = arcade.EveryLibrary ? ArcadeSettings.Folders(arcade.StockFolders).Concat(Boot.StockFolders).Concat(received)
            .Where(static folder => WiiCatalogProvider.FindRoot(folder) is null && WiiUCatalogProvider.FindRoot(folder) is null)
            .Select(folder => StockCatalogProvider.FindDataRoot(folder) is { } root ? root : warnMissing(folder, problems))
            .OfType<string>()
            .Where(root => !string.Equals(root, Path.GetFullPath(dataRoot), StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(static root => Cli.GameDataLayout.ReleaseOf(root).Order)
            .ToList() : [];
        // The running game's data is Green, the newest release: it comes first whatever the others are.
        List<string> roots = [.. (arcade.GreenSongs || !arcade.EveryLibrary) && StockCatalogProvider.IsStockData(dataRoot) ? [dataRoot] : Array.Empty<string>(), .. others];
        // Wii and Wii U discs set among them: the WII and WII U libraries.
        var folders = arcade.EveryLibrary ? [.. ArcadeSettings.Folders(arcade.StockFolders), .. Boot.StockFolders, .. received] : Array.Empty<string>();
        List<WiiUCatalogProvider> wiiU = [.. folders.Select(WiiUCatalogProvider.FindRoot).OfType<string>()
            .Distinct(StringComparer.Ordinal).Select(static root => new WiiUCatalogProvider(root))];
        List<WiiCatalogProvider> wii = [.. folders.Select(WiiCatalogProvider.FindRoot).OfType<string>()
            .Distinct(StringComparer.Ordinal).Select(static root => new WiiCatalogProvider(root))];
        ISongCatalogProvider[] wiiLibrary = [.. wii.Count > 0 ? [new WiiLibraryProvider(wii)] : Array.Empty<ISongCatalogProvider>(),
            .. wiiU.Count > 0 ? [new WiiLibraryProvider(wiiU)] : Array.Empty<ISongCatalogProvider>()];
        return [.. roots.Count switch
        {
            0 => [],
            1 => [new StockCatalogProvider(roots[0]) { MetadataCache = metadataCache }],
            _ => new ISongCatalogProvider[] { new MergedCatalogProvider([.. roots.Select(root => new StockCatalogProvider(root) { MetadataCache = metadataCache })]) },
        }, .. wiiLibrary];
    }

    // Nijiiro installations that can play, the newest (highest song number) first.
    private static ISongCatalogProvider[] nijiiro(ArcadeSettings arcade, List<(string, string)> problems, CatalogMetadataCache metadataCache)
    {
        var configured = (arcade.NijiiroSongs ? ArcadeSettings.Folders(arcade.NijiiroFolder) : []).Select(folder =>
            (Folder: folder, Installation: new NijiiroCatalogProvider(folder,
                keys: NijiiroKeys.Parse(arcade.NijiiroDatatableKey, arcade.NijiiroFumenKey)) { MetadataCache = metadataCache }));
        var received = Sync.ReceivedLibraries.Folders(Sync.NijiiroSync.Kind).Select(folder =>
        {
            var root = Path.Combine(folder, Sync.NijiiroSync.Part);
            var keys = Sync.NijiiroSync.ReadConfig(folder);
            return (Folder: root, Installation: new NijiiroCatalogProvider(root, keys: keys.FirstOrDefault())
            {
                MetadataCache = metadataCache,
                ConvertedAudio = Sync.NijiiroSync.Converted(root),
                AlternateKeys = [.. keys.Skip(1)],
            });
        });
        var installs = (arcade.EveryLibrary ? configured.Concat(received) : configured)
            .Where(install =>
            {
                if (Sync.ImportMark.Finished(install.Folder, songs: true))
                    return usable(install.Folder, install.Installation, problems);
                Console.WriteLine($"Nijiiro songs left out: their import was not finished: {install.Folder}.");
                problems.Add((install.Folder, Strings.T("library.import_unfinished")));
                return false;
            })
            .Select(static install => install.Installation)
            .OrderByDescending(static installation => installation.NewestSong)
            .ToList();
        foreach (var installation in installs)
            Console.WriteLine($"Nijiiro installation {installation.Root}: newest song #{installation.NewestSong}.");
        return installs.Count switch
        {
            0 => [],
            1 => [installs[0]],
            _ => [new MergedCatalogProvider(installs)],
        };
    }

    private static string? warnMissing(string folder, List<(string, string)> problems)
    {
        // A missing folder (removed, or a drive not plugged in) says so: its songs are left out until it is back.
        var why = Directory.Exists(folder) ? "No game songs in this folder" : "Folder not found";
        Console.Error.WriteLine($"Game data left out: {why}: {folder}.");
        problems.Add((folder, why));
        return null;
    }

    private static bool usable(string folder, NijiiroCatalogProvider installation, List<(string, string)> problems)
    {
        // Its banks play with the Nijiiro module's decoder, which a build can be without.
        if ((!Directory.Exists(folder) ? "Folder not found" : Home.HomeMenu.NijiiroProblemText(installation) ?? (installation.ConvertedAudio || NativeAudioDecoder.GameSounds is not null
                ? null : Strings.T("library.no_nijiiro_sound"))) is not { } problem)
            return true;
        Console.Error.WriteLine($"Nijiiro library left out: {problem}");
        problems.Add((folder, problem));
        return false;
    }

    public void Dispose()
    {
        MetadataCache?.Stop();
        _catalog.Dispose();
    }
}
