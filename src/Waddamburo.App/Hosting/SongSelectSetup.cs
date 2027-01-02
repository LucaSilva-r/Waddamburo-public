using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.SongSelect;

namespace Waddamburo.App.Hosting;

/// <summary>
/// What the next Song Select lists (the library, the osu! grouping and order, a search, an online song, the folders the
/// credit is offered) and where its cursor starts. Engine side: every skin's song select is built from it.
/// </summary>
internal sealed class SongSelectSetup(
    CreditState credit,
    SongCatalogSnapshot catalog,
    ISongBoardTextureService textures,
    ISongPreviewController previews,
    IPlayRequestSink playRequests,
    Func<ArcadeSettings> arcadeSettings)
{
    private CreditState Credit => credit;
    private ArcadeSettings arcade => arcadeSettings();

    /// <summary>A drum's play history as chart keys, newest first (this PC's plays and the server's); null: none.</summary>
    public Func<int, IReadOnlyList<string>?>? RecentCharts { get; init; }

    /// <summary>The settings' random-song spine (the movie's roll folder) is on.</summary>
    public Func<bool>? RandomSongFolder { get; init; }

    /// <summary>Home: the tutorial was watched once (kept in config.cfg); song select no longer offers it.</summary>
    public Func<bool>? HomeTutorialSeen { get; init; }

    /// <summary>
    /// Our skin's song select: every library in one tree (no library folders that reload) and no by-difficulty folder.
    /// </summary>
    public Func<bool>? LibraryTree { get; init; }

    /// <summary>The folders that are Green's own are offered: to Waiwai (two players), How to Play, the recommended songs, the dan dojo.</summary>
    public bool GreenFolders { get; init; } = true;

    /// <summary>The home library's folders as its game orders them (null: genres in the catalog's order).</summary>
    public Func<IReadOnlyList<SongSelectFolder>>? Folders { get; set; }

    /// <summary>The player is in an online room: songs are played together, so no dan dojo.</summary>
    public Func<bool>? InOnlineRoom { get; init; }

    /// <summary>A song another player sent this session (Song Select lists it while it's the online song).</summary>
    public Func<SongKey, SongDescriptor?>? Received { get; init; }

    /// <summary>The songs marked favourite (a folder per library, a red coin icon on their boards).</summary>
    public SongFavourites? Favourites { get; init; }

    /// <summary>Each account's last course and ★ in the by-difficulty folder.</summary>
    public DifficultyChoices DifficultyChoices { get; init; } = new(null);

    /// <summary>Each account's last play options and drum sound.</summary>
    public Waddamburo.Game.Gameplay.PlayChoices PlayChoices { get; init; } = new(null);

    /// <summary>The dan dojo's courses (null: no such folder in this run).</summary>
    public Waddamburo.Features.Dan.DanModule? Dan { get; set; }

    /// <summary>TaikOnline's running event, for Song Select's event folder (null: none).</summary>
    public Func<SongSelectEvent?>? Event { get; init; }
    public Func<bool>? HasAiChallengeArt { get; init; }
    public Func<IReadOnlyList<string>?>? AiChallenge { get; init; }

    /// <summary>The library Song Select first opens on; null (or not there): the first.</summary>
    public SongSourceKind? HomeLibrary { init => Memory.Home = value; }

    /// <summary>What the next Song Select starts on (the library, the osu! grouping, a search, an online song).</summary>
    public SongSelectMemory Memory { get; } = new(catalog, arcadeSettings);

    /// <summary>A new cabinet credit: Song Select no longer starts on the previous credit's song.</summary>
    public void ForgetLastSong()
    {
        Memory.ForgetLastSong();
        _current?.ForgetPicked();
    }

    // "Only what I earned": the stock songs locked for every joined player (a guest, or a player who unlocks everything, has
    // none locked, so a song shows when anyone at the drums may play it).
    private HashSet<SongKey> lockedSongs()
    {
        int[] sides = Credit.TwoPlayers ? [0, 1] : [Credit.PlayerSide];
        var locked = sides.Select(side => TaikoGuest.Profiles[side]?.Locked?.Songs ?? []).Aggregate(
            static (shared, songs) => [.. shared.Intersect(songs)]);
        return [.. locked.Select(static musicId => new SongKey(SongSourceKind.Stock, musicId))];
    }

    private SongSelectSession? _current;

    /// <summary>
    /// The next Song Select's session: its catalog view for the credit (mode, libraries, folders offered) and where
    /// its cursor starts (the online song, the search, the spine or library left, else the last song played).
    /// </summary>
    public SongSelectSession CreateSession(bool counting)
    {
        var memory = Memory;
        var view = CreateView();
        var (start, startSong) = memory.Start(view, _current?.Picked, _current?.PickedStars);
        return _current = new SongSelectSession(view, textures, previews, playRequests)
        {
            Counting = counting,
            StartCategory = start,
            StartSong = startSong,
            ForcePick = memory.OnlineSong is not null,
            HelpingHands = !Credit.AiBattle,
        };
    }

    /// <summary>
    /// The menu's music player's songs: every library's folders as Song Select lists them (the Wii discs, the locks),
    /// the osu! libraries ungrouped (<see cref="FocusSong"/> switches to that when the grouping hides the song).
    /// </summary>
    public IEnumerable<SongSelectCategory> ListedFolders()
    {
        var tree = LibraryTree?.Invoke() == true;
        return new SongSelectCatalogView(catalog.Without(lockedSongs()), browse: Memory.OsuBrowse with { Group = SongGroupMode.All },
                byGame: Memory.WiiByGame, everyLibrary: true,
                folderLimit: tree ? null : SongSelectLimits.MaxFolderSongs)
            .Categories.Where(static category => category.Library is not null);
    }

    /// <summary>
    /// The next Song Select opens on this song, in its own library. An osu! song the grouping leaves out (a collection
    /// grouping, the song in none) switches that library to ungrouped (All Songs) so it is listed.
    /// </summary>
    public void FocusSong(SongKey song)
    {
        if (!catalog.Songs.ContainsKey(song))
            return;
        Memory.FocusSong(song, null);
        var folder = folderOf(CreateView(), song);
        if (folder is null && song.Source.IsOsu() && Memory.OsuBrowse.Group != SongGroupMode.All)
        {
            Memory.OsuBrowse = Memory.OsuBrowse with { Group = SongGroupMode.All };
            folder = folderOf(CreateView(), song);
        }
        if (folder is not null)
            Memory.FocusSong(song, folder);
    }

    private static CategoryKey? folderOf(SongSelectCatalogView view, SongKey song) => view.Categories
        .FirstOrDefault(category => category.Library is not null && category.Songs.Any(entry => entry.Descriptor.Key == song))?.Key;

    /// <summary>What Song Select lists now (the credit's mode, the libraries, the grouping, the folders offered).</summary>
    public SongSelectCatalogView CreateView()
    {
        var memory = Memory;
        var tree = LibraryTree?.Invoke() == true;
        var linked = Credit.Waiwai || tree ? Array.Empty<SongSourceKind>() : memory.Libraries();
        return new SongSelectCatalogView(catalog.Without(lockedSongs()), Credit.Waiwai ? SongSelectMode.Waiwai : SongSelectMode.Normal,
            modeSwitch: Credit.TwoPlayers && GreenFolders, library: linked.Length > 0 && memory.OnlineSong is null ? memory.Library : null,
            everyLibrary: tree && memory.OnlineSong is null,
            // Green's movie lists up to 999 songs a folder; ours has no limit.
            folderLimit: tree ? null : SongSelectLimits.MaxFolderSongs,
            // AI battle too: its song select takes the custom folders, the other libraries' among them.
            links: linked.Where(library => library != memory.Library), favourites: Favourites?.Songs,
            // ponytail: no How to Play in our tree (Waddamburo's frontend) until it has a tutorial of its own (user, 2026-12-05).
            // Nor in an online room (it plays alone; the room's Song Select lays itself out again, as for the dan dojo).
            recommend: GreenFolders, tutorial: !tree && GreenFolders && HomeTutorialSeen?.Invoke() != true && InOnlineRoom?.Invoke() != true
                && !(Credit.AiBattle ? Credit.AiTutorialSeen : Credit.Waiwai ? Credit.WaiwaiTutorialSeen : Credit.TutorialSeen),
            browse: memory.OsuBrowse, search: memory.Search, // As on the game: no dan dojo for two players, or without an account (it works offline once its list is saved); Waddamburo's frontend enters Dan Dojo from the entry screen instead.
            danDojo: !tree && GreenFolders && !Credit.AiBattle && Dan?.Available == true && !Credit.TwoPlayers && TaikoGuest.Profiles[Credit.PlayerSide] is not null
                && InOnlineRoom?.Invoke() != true,
            danSeries: arcade.Home ? Dan?.AllSeries : null,
            onlySong: memory.OnlineSong, received: Received,
            courseStar: !tree && memory.OnlineSong is null, rollFolder: RandomSongFolder?.Invoke() == true,
            hasAiChallengeArt: Credit.AiBattle && HasAiChallengeArt?.Invoke() == true,
            aiChallenge: Credit.AiBattle && memory.OnlineSong is null ? AiChallenge?.Invoke() : null,
            eventFolder: memory.OnlineSong is null ? Event?.Invoke() : null, byGame: memory.WiiByGame,
            folders: linked.Length == 0 || memory.Library == memory.Home ? Folders?.Invoke() : null,
            recentCharts: Credit.TwoPlayers || memory.OnlineSong is not null ? null : RecentCharts?.Invoke(Credit.PlayerSide));
    }
}
