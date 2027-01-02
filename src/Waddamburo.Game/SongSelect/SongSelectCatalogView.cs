using Waddamburo.Lumen.Rendering;
using System.Collections.Immutable;
using Waddamburo.Catalog;

namespace Waddamburo.Game.SongSelect;

[Flags]
public enum SongCourseBits
{
    None = 0,
    Easy = 1 << 0,
    Normal = 1 << 1,
    Hard = 1 << 2,
    Oni = 1 << 3,
    Ura = 1 << 4,
    All = Easy | Normal | Hard | Oni | Ura,
}

[Flags]
public enum SongCategoryPresentation
{
    None = 0,
    AlwaysVisible = 1 << 0,
    HideSongCount = 1 << 1,
    /// <summary>GenreResource.FLAG_FOLDER_END: a folder without songs that decides at once (the mode switch).</summary>
    FolderEnd = 1 << 2,
    /// <summary>GenreResource.FLAG_ROLL_MUSIC: one board that shuffles titles and ★ while the cursor is on it (a random pick).</summary>
    Roll = 1 << 4,
    /// <summary>GenreResource.FLAG_COURSESTAR_SELECT: deciding the folder opens the course and ★ panel first.</summary>
    CourseStar = 1 << 5,
}

/// <summary>Which authored song select the view feeds.</summary>
public enum SongSelectMode { Normal, Waiwai }

public sealed record SongSelectSong(
    SongDescriptor Descriptor,
    SongCourseBits AvailableCourses,
    ImmutableArray<int?> Levels)
{
    /// <summary>Optional song badges, in display order.</summary>
    public ImmutableArray<string> Icons { get; init; } = [];

    /// <summary>Song's place in a top-ten list, independent of player scores.</summary>
    public int? SongRank { get; init; }

    /// <summary>In this folder its title and subtitle trade places while its board is closed (Nijiiro's themed folders).</summary>
    public bool SubtitleFirst { get; init; }

    public bool HasCourse(TaikoCourse course) => (AvailableCourses & bit(course)) != 0;

    public int? Level(TaikoCourse course) => Levels[(int)course];

    private static SongCourseBits bit(TaikoCourse course) => (SongCourseBits)(1 << (int)course);
}

public sealed record SongSelectCategory(
    CategoryKey Key,
    string Name,
    string AuthoredLabel,
    SongCategoryPresentation Presentation,
    SongBoardTextureStyle BoardStyle,
    ImmutableArray<SongSelectSong> Songs,
    SongSourceKind? Link = null,
    SongBrowseControl? Control = null)
{
    /// <summary>
    /// A named folder's colour (see <see cref="FolderLook"/>); null keeps the
    /// white art.
    /// </summary>
    public (byte R, byte G, byte B)? Tint { get; init; }

    /// <summary>A named folder's spine name outline as 0xRRGGBB; null derives a dark shade of <see cref="Tint"/>.</summary>
    public uint? Outline { get; init; }

    /// <summary>Pictures in place of the drawn names (spine 56x400, header 256x56) and on the open folder (192x360).</summary>
    public (string? Spine, string? Header, string? Box) Images { get; init; }

    /// <summary>Drawn spine and open-folder art (built-in folders); file <see cref="Images"/> come first.</summary>
    public FolderArt? Art { get; init; }

    /// <summary>The open folder's description lines ('\n'); null takes <see cref="Art"/>'s lines.</summary>
    public string? Description { get; init; }

    /// <summary>The library this folder belongs to (its genres, groups and Group/Sort folders); null for the folders
    /// across libraries (search, favourites, history, the dojo...).</summary>
    public SongSourceKind? Library { get; init; }

    /// <summary>Green's own feature folder art (see <see cref="SongSelectEvent.Art"/>): the folder is one of the movie's feature folders.</summary>
    public string? FeatureArt { get; init; }
}

/// <summary>
/// A game's own Song Select folder: its art's label (a genre's, or one of the built-in folders'), its songs in its order, and
/// for a themed folder (no such genre) its name and text. SubtitleFirst: the songs that show their subtitle while closed.
/// </summary>
public sealed record SongSelectFolder(string Label, string Name, string? Description, IReadOnlyList<SongKey> Songs)
{
    public IReadOnlySet<SongKey> SubtitleFirst { get; init; } = new HashSet<SongKey>();
}

/// <summary>A search's query and matching songs, in order (any library).</summary>
public sealed record SongSearchResults(string Query, IReadOnlyList<SongKey> Songs);

/// <summary>The host-drawn look of a built-in folder (a library or the search results).</summary>
public enum FolderArtStyle { Original, Osu, Nijiiro, Tja, Search, OsuStable }

/// <summary>A drawn part of a built-in folder: its open-folder emblem, or its front's pattern.</summary>
public enum FolderArtPart { Box, Pattern }

/// <summary>
/// A built-in folder's drawn front pattern, open-folder emblem and description
/// <paramref name="Lines"/> (one column per '\n').
/// </summary>
public sealed record FolderArt(FolderArtStyle Style, string Name, string Lines);

/// <summary>
/// A folder drawn in a colour of its own (row.style says it) and the pictures row.art gives for it: its name down the
/// spine and along the header (<paramref name="BannerShift"/>: how far left of its place), its picture, its text and
/// its front's pattern.
/// </summary>
public sealed record FolderLook(uint Rgb, LumenNativeSurfaceKey Spine, LumenNativeSurfaceKey Banner, float BannerShift = 0,
    LumenNativeSurfaceKey? Image = null, LumenNativeSurfaceKey? Description = null, LumenNativeSurfaceKey? Pattern = null)
{
    public string Style => StyleOf(Rgb);

    /// <summary>row.style of colour <paramref name="rgb"/>.</summary>
    public static string StyleOf(uint rgb) => $"#{rgb:x6}";
}

/// <summary>
/// A choice in the by-difficulty folder: the course (0 easy..4 ura), its ★, the order (<see cref="DifficultyChoices"/>)
/// and the drum that chose (1 or 2; 0: unknown).
/// </summary>
public readonly record struct CourseStarChoice(int Course, int Stars, int Order, int Drum);

/// <summary>A spine that cycles the library's folder grouping or song order (decides at once).</summary>
public enum SongBrowseControl { Group, Sort }

/// <summary>Source-neutral, revision-pinned data consumed by the authored Song Select host.</summary>
public sealed class SongSelectCatalogView
{
    /// <summary>The label of the folder that moves between normal and Waiwai song select (GenreResource id 20).</summary>
    public const string ModeSwitchLabel = "通常とワイワイ移動";

    /// <summary>The spine art of library folders (its name goes in the movie's feature_board_* slots).</summary>
    public const string FeatureLabel = "イベント";

    /// <summary>The how-to-play folder (GenreResource id 0): deciding it plays the tutorial movie.</summary>
    public const string TutorialLabel = "あそびかた説明";

    public const string WaiwaiTutorialLabel = "ワイワイあそびかた";

    /// <summary>The dan dojo folder (GenreResource id 13): deciding it opens the course list.</summary>
    public const string DanLabel = "段位道場";

    /// <summary>The favourites folder's art (GenreResource.FAVORITE).</summary>
    public const string FavouritesLabel = "お気に入り";

    /// <summary>The by-difficulty folder (GenreResource.COURSE_STAR, id 18).</summary>
    public const string CourseStarLabel = "むずかしさから曲をえらぶ";

    /// <summary>The running event's folder (see <see cref="SongSelectEvent"/>).</summary>
    public static readonly CategoryKey EventKey = new(SongSourceKind.Stock, "event");
    public const string AiChallengeArt = "ai:0";
    public static readonly CategoryKey AiChallengeKey = new(SongSourceKind.Stock, "ai-challenge");

    /// <summary>The by-difficulty folder's key.</summary>
    public static readonly CategoryKey CourseStarKey = new(SongSourceKind.Stock, "course-star");

    /// <summary>The recommended folder (GenreResource.RECOMMEND, id 9): random songs, as TaikOnline answers a cabinet's recommend.</summary>
    public const string RecommendLabel = "おすすめ";

    /// <summary>The recommended folder's key.</summary>
    public static readonly CategoryKey RecommendKey = new(SongSourceKind.Stock, "recommend");

    /// <summary>How many songs the recommended folder lists (the recommend reply's best songs).</summary>
    public const int RecommendSongs = 10;

    /// <summary>The random-pick folder's key (a spine with FLAG_ROLL_MUSIC, as in the movie's developer setup).</summary>
    public static readonly CategoryKey RollKey = new(SongSourceKind.Stock, "roll");

    /// <summary>The recently played folder (GenreResource.HISTORY, id 11).</summary>
    public const string HistoryLabel = "最近あそんだ曲";

    /// <summary>The recently played folder's key.</summary>
    public static readonly CategoryKey HistoryKey = new(SongSourceKind.Stock, "history");

    /// <summary>How many songs the recently played folder lists (traced AssignMusic_GenreID(11, 20, 0) for a card).</summary>
    public const int HistorySongs = 20;

    /// <summary>
    /// <paramref name="library"/> lists only that source's categories (null: every source);
    /// <paramref name="links"/> appends a folder per other library that switches Song Select to it.
    /// <paramref name="mode"/> Waiwai lists only the songs with a Waiwai layout (empty genres dropped).
    /// <paramref name="modeSwitch"/> appends the folder to the other song select, which the game shows
    /// with two players (traced last in both selects).
    /// <paramref name="favourites"/> lists the marked songs of the shown library in a folder after the
    /// genres and the dan dojo (where the game assigns お気に入り); see <see cref="RefreshFavourites"/>.
    /// <paramref name="tutorial"/> puts the how-to-play folder first (traced: normal select, until watched).
    /// <paramref name="search"/> lists a search's songs (any library) in a folder before the others.
    /// <paramref name="browse"/> (the osu!lazer library only) groups its songs into folders and sorts
    /// them, with a Group and a Sort spine after the folders to change either.
    /// <paramref name="onlySong"/> lists that song alone.
    /// <paramref name="folders"/> puts the folders and their songs in a game's own order, with its themed folders.
    /// <paramref name="recommend"/> lists the recommended folder (Green's).
    /// <paramref name="eventFolder"/> lists the running event's stock songs in a folder of its name (none listed: no folder).
    /// <paramref name="byGame"/> (the Wii and Wii U libraries) lists one folder per disc instead of the genres; a Group spine switches.
    /// </summary>
    public SongSelectCatalogView(SongCatalogSnapshot snapshot, SongSelectMode mode = SongSelectMode.Normal,
        bool modeSwitch = false, SongSourceKind? library = null, IEnumerable<SongSourceKind>? links = null,
        IEnumerable<SongKey>? favourites = null, bool tutorial = false, SongBrowse? browse = null,
        SongSearchResults? search = null, bool danDojo = false,
        IReadOnlyList<(string Id, string Name)>? danSeries = null, SongKey? onlySong = null,
        Func<SongKey, SongDescriptor?>? received = null, bool courseStar = false, IReadOnlyList<string>? recentCharts = null, Random? random = null, bool rollFolder = false,
        SongSelectEvent? eventFolder = null, bool byGame = false, bool everyLibrary = false, int? folderLimit = null,
        IReadOnlyList<string>? aiChallenge = null,
        bool hasAiChallengeArt = false, IReadOnlyList<SongSelectFolder>? folders = null,
        bool recommend = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Revision = snapshot.Revision;
        Mode = mode;
        _snapshot = snapshot;
        _library = library;
        var favouriteFolder = favourites is null ? [] : new[]
        {
            new SongSelectCategory(new CategoryKey(library ?? SongSourceKind.Stock, "favourites"), "Favourites",
                FavouritesLabel, SongCategoryPresentation.AlwaysVisible, boardStyle(""), marked(favourites)),
        };
        var tutorialFolder = !tutorial || mode == SongSelectMode.Waiwai ? [] : new[]
        {
            new SongSelectCategory(new CategoryKey(SongSourceKind.Stock, "tutorial"), "How to Play", TutorialLabel,
                SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.FolderEnd, boardStyle(""), []),
        };
        // everyLibrary (our skin's one tree): each library listed as if it were the one shown (its osu! grouping, its
        // Wii discs), one after another.
        SongSourceKind?[] sources = everyLibrary && library is null
            ? [.. snapshot.Categories.Select(static category => (SongSourceKind?)category.Key.Source).Distinct()]
            : [library];
        var listed = sources.SelectMany(source => source is { } osu && osu.IsOsu() && browse is not null
            ? browsed(snapshot, browse, osu, folderLimit)
            : snapshot.Categories
                .Where(category => source is null || category.Key.Source == source)
                // The Wii libraries' per-disc folders (WiiLibraryProvider), listed instead of the genres when grouped by game.
                .Where(category => category.Key.StableId.StartsWith("release:", StringComparison.Ordinal) == (byGame && wii(source)))
                .Select(category => (category.Key, category.Name, Songs: filed(category.Key.Source, category.Songs.Select(key => snapshot.Songs[key])),
                    Descriptor: (SongCategoryDescriptor?)category)));
        // The search's songs this mode lists (Waiwai: those with a composition); a search with none (nothing matched,
        // or a single player's search Waiwai can't play, kept when a second drum joins) is not listed at all.
        var found = search is null ? [] : search.Songs.Where(snapshot.Songs.ContainsKey).Select(key => snapshot.Songs[key])
            .Where(song => mode == SongSelectMode.Normal || song.WaiwaiComposition is not null).ToArray();
        var searchFolder = search is null || found.Length == 0 ? [] : new[]
        {
            new SongSelectCategory(SearchKey, $"Search: {search.Query}", FeatureLabel, SongCategoryPresentation.AlwaysVisible,
                boardStyle(""), [.. found.Select(CreateSong)])
            {
                Tint = (255, 200, 40),
                Art = new FolderArt(FolderArtStyle.Search, $"Search: {search.Query}", $"Results for\n{search.Query}\n{songs(found.Length)}"),
            },
        };
        var genres = listed
            .Select(category =>
            {
                // A declared genre (box.def #GENRE) picks the game's own art first, then the folder's name.
                var label = genreLabel(category.Descriptor?.Genre) ?? JapaneseGenre(category.Name) ?? FeatureLabel;
                return new SongSelectCategory(
                    category.Key,
                    category.Name,
                    label,
                    SongCategoryPresentation.AlwaysVisible,
                    category.Descriptor?.OutlineColour is { } outline ? new SongBoardTextureStyle(outline) : boardStyle(label == FeatureLabel ? category.Name : label),
                    [.. category.Songs
                        .Where(song => mode == SongSelectMode.Normal || song.WaiwaiComposition is not null)
                        .Select(CreateSong)])
                {
                    Library = category.Key.Source,
                    Tint = category.Key.Source is var tinted && tinted.IsOsu() && browse is not null && sources.Contains(tinted) ? LibraryTint(tinted)
                        : category.Descriptor?.Colour is { } rgb ? ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null,
                    Outline = category.Descriptor?.OutlineColour,
                    Images = (category.Descriptor?.SpineImage, category.Descriptor?.HeaderImage, category.Descriptor?.BoxImage),
                    Description = category.Descriptor is { Description.IsEmpty: false } descriptor
                        ? string.Join('\n', descriptor.Description) : null,
                };
            })
            .Where(category => mode == SongSelectMode.Normal || !category.Songs.IsEmpty)
            .ToArray();
        // Every listed song once, for the by-difficulty folder (traced: assigned empty, flags 35, after the tutorial).
        // ponytail: normal Song Select only; Waiwai's movie has the folder too, untraced there.
        _courseStarPool = courseStar && mode == SongSelectMode.Normal
            ? [.. genres.SelectMany(static category => category.Songs).DistinctBy(static song => song.Descriptor.Key)]
            : [];
        // Its boards keep the title outline of the folder each song comes from (user-observed on the game).
        foreach (var genre in genres)
            foreach (var song in genre.Songs)
            {
                _homeStyles.TryAdd(song.Descriptor.Key, genre.BoardStyle);
                _homeLabels.TryAdd(song.Descriptor.Key, genre.AuthoredLabel);
            }
        var courseStarFolder = _courseStarPool.IsEmpty ? [] : new[]
        {
            new SongSelectCategory(CourseStarKey, "Difficulty", CourseStarLabel,
                SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.HideSongCount | SongCategoryPresentation.CourseStar,
                boardStyle(""), []),
        };
        // The play history: the newest plays' songs once each, as charts (the course decides 前回's ★).
        var charts = genres.SelectMany(static category => category.Songs)
            .SelectMany(static song => song.Descriptor.Charts.Select(chart => (Key: chart.Key.ToString(), song, chart.Course)))
            .DistinctBy(static entry => entry.Key).ToDictionary(static entry => entry.Key);
        var played = (recentCharts ?? []).Where(charts.ContainsKey).Select(key => charts[key]).ToArray();
        LastCourseStar = played.Where(static entry => entry.Course is >= TaikoCourse.Easy and <= TaikoCourse.Oni)
            .Select(static entry => star(entry.song, (int)entry.Course!.Value) is { } stars ? ((int)entry.Course!.Value, stars) : ((int, int)?)null)
            .FirstOrDefault(static entry => entry is not null);
        // Flags 0 as traced: the movie drops an empty one, so it is only listed with songs.
        var historyFolder = played.Length == 0 || mode != SongSelectMode.Normal ? [] : new[]
        {
            new SongSelectCategory(HistoryKey, "Recently Played", HistoryLabel, SongCategoryPresentation.None, boardStyle(""),
                [.. played.Select(static entry => entry.song).DistinctBy(static song => song.Descriptor.Key).Take(HistorySongs)]),
        };
        // おすすめ and the random pick: shuffled anew each time Song Select loads (same library pool).
        // ponytail: the game's recommend asked the server (player age/gender); random here, as TaikOnline answers it.
        random ??= Random.Shared;
        var shuffled = _courseStarPool.OrderBy(_ => random.Next()).ToArray();
        SongSelectCategory[] extraFolders = [];
        var recommendFolder = shuffled.Length == 0 ? [] : new[]
        {
            new SongSelectCategory(RecommendKey, "Recommended", RecommendLabel, SongCategoryPresentation.None, boardStyle(""),
                [.. shuffled.Take(RecommendSongs)]),
        };
        // The roll folder is an option (random_song_folder): Green never showed it.
        if (rollFolder && shuffled.Length > 0)
            // The developer setup's イベント art; the roll board is framed in any genre's (user-checked with バラエティ).
            extraFolders = [.. extraFolders, new SongSelectCategory(RollKey, "Random", FeatureLabel,
                SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.HideSongCount | SongCategoryPresentation.Roll,
                boardStyle(""), [shuffled[^1]])];
        RollPool = [.. shuffled];
        // The event's songs, as the other folders list them (locked ones are already gone), under the event's name.
        var eventMusic = eventFolder is null || mode != SongSelectMode.Normal ? [] : eventFolder.MusicIds.ToHashSet(StringComparer.Ordinal);
        var eventSongs = genres.SelectMany(static category => category.Songs)
            .Where(song => song.Descriptor.Key.Source == SongSourceKind.Stock && eventMusic.Contains(song.Descriptor.Key.StableId))
            .DistinctBy(static song => song.Descriptor.Key).ToArray();
        extraFolders = eventSongs.Length == 0 ? extraFolders : [new SongSelectCategory(EventKey, eventFolder!.Name, FeatureLabel,
            SongCategoryPresentation.AlwaysVisible, boardStyle(eventFolder.Name), [.. eventSongs])
            {
                FeatureArt = eventFolder.Art,
            }, .. extraFolders];
        if (aiChallenge is { Count: > 0 } && mode == SongSelectMode.Normal)
        {
            var ids = aiChallenge.ToHashSet(StringComparer.Ordinal);
            var songs = genres.SelectMany(static category => category.Songs)
                .Where(song => song.Descriptor.Key.Source == SongSourceKind.Stock && ids.Contains(song.Descriptor.Key.StableId))
                .DistinctBy(static song => song.Descriptor.Key).ToArray();
            if (songs.Length > 0)
                extraFolders = [new SongSelectCategory(AiChallengeKey, "課題曲", FeatureLabel,
                    SongCategoryPresentation.AlwaysVisible, boardStyle("課題曲"), [.. songs])
                {
                    FeatureArt = hasAiChallengeArt ? AiChallengeArt : null,
                    Tint = hasAiChallengeArt ? null : (178, 69, 220),
                }, .. extraFolders];
        }
        // The player's own folders come last, as the game assigns them (traced with a card: genres, dan dojo, お気に入り,
        // 最近あそんだ曲; おすすめ, which it never lists, before them as in the movie's developer set). Our tree has them first.
        var own = (recommend ? recommendFolder : []).Concat(favouriteFolder).Concat(historyFolder).ToArray();
        var categories = searchFolder.Concat(tutorialFolder).Concat(courseStarFolder).Concat(extraFolders).Concat(everyLibrary ? own : []).Concat(genres)
            .Concat(danDojo && mode == SongSelectMode.Normal && library is null or SongSourceKind.Stock ? new[]
            {
                // At home a folder of series, one spine each; a cabinet's one series opens straight away.
                new SongSelectCategory(new CategoryKey(SongSourceKind.Stock, "dan"), "Dan Dojo", DanLabel,
                    danSeries is { Count: > 0 } ? SongCategoryPresentation.AlwaysVisible : SongCategoryPresentation.FolderEnd,
                    boardStyle(""), [.. (danSeries ?? []).Select(static series => danSeriesSong(series.Id, series.Name))]),
            } : [])
            .Concat(everyLibrary ? [] : own)
            .Concat(sources.OfType<SongSourceKind>().Where(static source => source.IsOsu()).SelectMany(browsing => browse is null ? [] : new[]
            {
                control(browsing, SongBrowseControl.Group, $"Group: {SongBrowse.Name(browse.Group)}",
                    Enum.GetValues<SongGroupMode>().Select(static group => (group.ToString(), SongBrowse.Name(group)))),
                control(browsing, SongBrowseControl.Sort, $"Sort: {SongBrowse.Name(browse.Sort)}",
                    Enum.GetValues<SongSortMode>().Select(static sort => (sort.ToString(), SongBrowse.Name(sort)))),
            }))
            .Concat(sources.Where(wii).Select(source => control(source!.Value, SongBrowseControl.Group, $"Group: {(byGame ? "Game" : "Genre")}",
                [("Genre", "Genre"), ("Game", "Game")])))
            .Concat((links ?? []).Select(link => new SongSelectCategory(new CategoryKey(link, "library"),
                LibraryName(link), FeatureLabel, SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.FolderEnd,
                boardStyle(""), [], link)
            {
                Tint = LibraryTint(link),
                Art = libraryArt(link),
            }));
        if (tutorial && mode == SongSelectMode.Waiwai)
            categories = categories.Append(new SongSelectCategory(new CategoryKey(SongSourceKind.Stock, "waiwai-tutorial"),
                "Waiwai Tutorial", WaiwaiTutorialLabel, SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.FolderEnd,
                boardStyle(""), []));
        if (modeSwitch)
            categories = categories.Append(new SongSelectCategory(new CategoryKey(SongSourceKind.Stock, "mode-switch"),
                mode == SongSelectMode.Waiwai ? "To Normal" : "To Waiwai", ModeSwitchLabel,
                SongCategoryPresentation.FolderEnd, boardStyle(""), []));
        Categories = folders?.SelectMany(static folder => folder.Songs).FirstOrDefault()?.Source is { } home
            ? arranged([.. categories], folders, home) : [.. categories];
        // An online guest picks a course on the host's song: it alone, in a folder of its own.
        if (onlySong is not null && (Categories.SelectMany(static category => category.Songs)
                .FirstOrDefault(entry => entry.Descriptor.Key == onlySong)
                ?? (received?.Invoke(onlySong) is { } sent ? CreateSong(sent) : null)) is { } only)
            Categories = [new SongSelectCategory(new CategoryKey(onlySong.Source, "online-song"), "Online", FeatureLabel,
                SongCategoryPresentation.AlwaysVisible, boardStyle(""), [only])];
    }

    // A game's folders in its order; those it does not know after them (the other libraries), the search before.
    private static ImmutableArray<SongSelectCategory> arranged(SongSelectCategory[] categories, IReadOnlyList<SongSelectFolder> folders, SongSourceKind library)
    {
        var songs = categories.Where(category => category.Library == library).SelectMany(static category => category.Songs)
            .DistinctBy(static song => song.Descriptor.Key).ToDictionary(static song => song.Descriptor.Key);
        var result = categories.Where(static category => category.Key == SearchKey).ToList();
        foreach (var folder in folders)
        {
            SongSelectSong[] listed = [.. folder.Songs.Distinct().Where(songs.ContainsKey).Select(key =>
                folder.SubtitleFirst.Contains(key) ? songs[key] with { SubtitleFirst = true } : songs[key])];
            if (Array.Find(categories, category => category.AuthoredLabel == folder.Label
                && (category.Library is null || category.Library == library)) is { } known)
                result.Add(listed.Length == 0 ? known : known with { Songs = [.. listed.Concat(known.Songs).DistinctBy(static song => song.Descriptor.Key)] });
            else if (listed.Length > 0)
                result.Add(new SongSelectCategory(new CategoryKey(library, "folder:" + folder.Label), folder.Name, folder.Label,
                    SongCategoryPresentation.AlwaysVisible, boardStyle(""), [.. listed]) { Library = library, Description = folder.Description });
        }
        var placed = result.Select(static category => category.Key).ToHashSet();
        return [.. result, .. categories.Where(category => !placed.Contains(category.Key))];
    }

    public SongSelectMode Mode { get; }

    /// <summary>A library's folder colour: stock sky blue, custom TJA green, osu! pink, Nijiiro violet, Wii and Wii U white.</summary>
    public static (byte R, byte G, byte B) LibraryTint(SongSourceKind library) => library switch
    {
        SongSourceKind.Tja => (130, 210, 60),
        SongSourceKind.OsuLazer or SongSourceKind.OsuStable => (255, 102, 171),
        SongSourceKind.Nijiiro => (170, 110, 255),
        SongSourceKind.Wii or SongSourceKind.WiiU => (255, 255, 255),
        _ => (60, 170, 240),
    };

    /// <summary>The search results folder's key (see the constructor's search).</summary>
    public static readonly CategoryKey SearchKey = new(SongSourceKind.Stock, "search");

    // An osu! library's folders (lazer or stable) by the browse's grouping; its collections come from the provider's
    // collection categories. A grouping with no folder (no collections) lists every song.
    // The player's own TJA songs in alphabetical order, by their romaji title where they have one (ESE's TITLE); a game's in its own.
    private static IEnumerable<SongDescriptor> filed(SongSourceKind source, IEnumerable<SongDescriptor> songs) => source != SongSourceKind.Tja ? songs
        : songs.OrderBy(static song => Romaji.SortKey(song.Title.English ?? song.Title.Primary), StringComparer.Ordinal);

    private static IEnumerable<(CategoryKey Key, string Name, IEnumerable<SongDescriptor> Songs, SongCategoryDescriptor? Descriptor)> browsed(
        SongCatalogSnapshot snapshot, SongBrowse browse, SongSourceKind library, int? folderLimit)
    {
        var songs = snapshot.Songs.Values.Where(song => song.Key.Source == library).ToArray();
        var collections = snapshot.Categories
            .Where(category => category.Key.Source == library
                && category.Key.StableId.StartsWith("collection:", StringComparison.Ordinal))
            .Select(category => (category.Name, (IReadOnlyList<SongDescriptor>)[.. category.Songs.Select(key => snapshot.Songs[key])]));
        var folders = browse.Folders(songs, collections, DateTimeOffset.UtcNow);
        if (folders.Count == 0)
            folders = (browse with { Group = SongGroupMode.All }).Folders(songs, [], DateTimeOffset.UtcNow);
        return SplitFolders(folders, folderLimit).Select(folder => (new CategoryKey(library, $"{browse.Group}:{folder.Name}"),
            folder.Name, folder.Songs.AsEnumerable(), (SongCategoryDescriptor?)null));
    }

    /// <summary>
    /// Folders cut into numbered parts of at most <paramref name="limit"/> songs ("A 1/2", "A 2/2"), for a song select
    /// that cannot list more in one (null: as they are).
    /// </summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<SongDescriptor> Songs)> SplitFolders(
        IReadOnlyList<(string Name, IReadOnlyList<SongDescriptor> Songs)> folders, int? limit)
    {
        if (limit is not { } most || folders.All(folder => folder.Songs.Count <= most))
            return folders;
        var split = new List<(string, IReadOnlyList<SongDescriptor>)>();
        foreach (var (name, songs) in folders)
        {
            var parts = (songs.Count + most - 1) / most;
            for (var part = 0; part < parts; part++)
                split.Add((parts == 1 ? name : $"{name} {part + 1}/{parts}",
                    [.. songs.Skip(part * most).Take(most)]));
        }
        return split;
    }

    /// <summary>
    /// A library's genre art for boards in a folder of mixed songs (search results): stock J-POP blue,
    /// custom TJA Variety green, osu!lazer Kids pink, Nijiiro おすすめ, Wii and Wii U Vocaloid white.
    /// </summary>
    public static string SourceLabel(SongSourceKind source) => source switch
    {
        SongSourceKind.Tja => "バラエティ",
        SongSourceKind.Wii or SongSourceKind.WiiU => "ボーカロイド",
        SongSourceKind.OsuLazer or SongSourceKind.OsuStable => "童謡",
        SongSourceKind.Nijiiro => "おすすめ",
        _ => "J-POP",
    };

    /// <summary>The title outline a song's board gets: its folder's, or in the search folder its library's.</summary>
    public SongBoardTextureStyle BoardStyle(int category, SongSelectSong song) =>
        isListing(Categories[category].Key) && _homeStyles.TryGetValue(song.Descriptor.Key, out var home) ? home
        : Categories[category].Key == SearchKey ? boardStyle(song.Descriptor.Key.Source switch
        {
            SongSourceKind.Tja => "Variety",
            SongSourceKind.OsuLazer or SongSourceKind.OsuStable => "Kids",
            SongSourceKind.Nijiiro => "",
            SongSourceKind.Wii or SongSourceKind.WiiU => "Vocaloid",
            _ => "J-POP",
        }) : Categories[category].BoardStyle;

    private static bool wii(SongSourceKind? library) => library is SongSourceKind.Wii or SongSourceKind.WiiU;

    // A Group or Sort folder: its spines are the choices (as the dan dojo folder's series); deciding one applies it.
    private static SongSelectCategory control(SongSourceKind library, SongBrowseControl control, string name,
        IEnumerable<(string Value, string Title)> options) =>
        new(new CategoryKey(library, $"control:{control}"), name, FeatureLabel,
            SongCategoryPresentation.AlwaysVisible | SongCategoryPresentation.HideSongCount, boardStyle(""),
            [.. options.Select(option => optionSong(control, option.Value, option.Title))], Control: control) { Library = library };

    private const string BrowseOptionPrefix = "browse-option:";

    // A spine, not a song (no notes or music), as danSeriesSong.
    private static SongSelectSong optionSong(SongBrowseControl control, string value, string title)
    {
        var key = new SongKey(SongSourceKind.Stock, $"{BrowseOptionPrefix}{control}:{value}");
        return new SongSelectSong(new SongDescriptor(key, new SongTitle(title), null,
            [new SongChartDescriptor(new ChartKey(key, "option"), "option", new CatalogAssetKey(new CatalogProviderId("option"), key.StableId))]), default, [.. new int?[5]]);
    }

    /// <summary>A spine that is no song (a dan series, a Group or Sort choice): no music to miss.</summary>
    public static bool IsSpine(SongKey song) => DanSeriesOf(song) is not null || BrowseOptionOf(song) is not null;

    /// <summary>The Group or Sort choice a spine in such a folder stands for; null: a real song.</summary>
    public static (SongBrowseControl Control, string Value)? BrowseOptionOf(SongKey song) =>
        song.StableId.StartsWith(BrowseOptionPrefix, StringComparison.Ordinal)
        && song.StableId[BrowseOptionPrefix.Length..].Split(':', 2) is [var control, var value]
        && Enum.TryParse<SongBrowseControl>(control, out var parsed) ? (parsed, value) : null;

    private readonly SongCatalogSnapshot _snapshot;
    private readonly ImmutableArray<SongSelectSong> _courseStarPool;
    private readonly Dictionary<SongKey, SongBoardTextureStyle> _homeStyles = [];
    private readonly Dictionary<SongKey, string> _homeLabels = [];

    /// <summary>The art label of the genre folder a song is from, whichever folder lists it.</summary>
    public string? HomeLabel(SongKey song) => _homeLabels.GetValueOrDefault(song);

    /// <summary>The songs the random-pick folder's shuffling titles come from (its pool, shuffled).</summary>
    public ImmutableArray<SongSelectSong> RollPool { get; }

    /// <summary>Index of the random-pick folder, or -1.</summary>
    public int RollCategory => Categories.ToList().FindIndex(static category => category.Key == RollKey);

    /// <summary>The newest play's course (0 easy..3 oni) and ★ among the listed songs (the panel's 前回); null: none.</summary>
    public (int Course, int Star)? LastCourseStar { get; }

    /// <summary>Index of the by-difficulty folder, or -1.</summary>
    public int CourseStarCategory => Categories.ToList().FindIndex(static category => category.Key == CourseStarKey);

    // A course's ★ as the panel counts it (1-10). ponytail: Oni only on the おに board; Ura charts are left out.
    private static int? star(SongSelectSong song, int course) =>
        (uint)course < 5 && song.Level((TaikoCourse)course) is { } level ? Math.Clamp(level, 1, MostStars[course]) : null;

    // The screen's ★ scale ends here for each course: a custom chart above it counts as the last ★.
    private static readonly int[] MostStars = [5, 7, 8, 10, 10];

    /// <summary>
    /// How many listed songs each course has at each ★ (index course * 10 + ★ - 1), or only those
    /// <paramref name="counts"/> picks for a course.
    /// </summary>
    public int[] CourseStarCounts(Func<SongSelectSong, int, bool>? counts = null)
    {
        var totals = new int[50];
        foreach (var song in _courseStarPool)
            for (var course = 0; course < 5; course++)
                if (star(song, course) is { } stars && counts?.Invoke(song, course) != false)
                    totals[course * 10 + stars - 1]++;
        return totals;
    }

    /// <summary>How many listed songs have <paramref name="course"/> (0 easy..4 ura) at <paramref name="stars"/>.</summary>
    public int CourseStarCount(int course, int stars) => _courseStarPool.Count(song => star(song, course) == stars);

    /// <summary>The listed songs whose <paramref name="course"/> is at <paramref name="stars"/>.</summary>
    public IEnumerable<SongSelectSong> CourseStarSongs(int course, int stars) => _courseStarPool.Where(song => star(song, course) == stars);

    /// <summary>A song's ★ on a course (0 easy..4 ura) as the panel counts it; null without that course.</summary>
    public static int? CourseStar(SongSelectSong song, int course) => star(song, course);

    /// <summary>
    /// Fills the by-difficulty folder with the songs of that course and ★ (library order). <paramref name="order"/>
    /// (<see cref="DifficultyChoices"/>) and the <paramref name="drum"/> that chose (1 or 2; 0: unknown) are the movie's.
    /// </summary>
    public void SelectCourseStar(int course, int stars, int order = 0, int drum = 0)
    {
        if (CourseStarCategory is not (var index and >= 0))
            return;
        Categories = Categories.SetItem(index, Categories[index] with
        {
            Songs = [.. _courseStarPool.Where(song => star(song, course) == stars)],
        });
        CourseStarShown = new CourseStarChoice(course, stars, order, drum);
    }

    /// <summary>What the by-difficulty folder lists; null before a choice (it is empty).</summary>
    public CourseStarChoice? CourseStarShown { get; private set; }

    /// <summary>The choice a song was picked under; null outside the by-difficulty folder.</summary>
    public CourseStarChoice? CourseStarOf(int category) => category == CourseStarCategory ? CourseStarShown : null;

    /// <summary>The folder a song is remembered in: its own genre's when picked in the by-difficulty folder.</summary>
    public CategoryKey HomeOf(int category, SongKey song) =>
        isListing(Categories[category].Key)
        && Categories.FirstOrDefault(entry => !isListing(entry.Key) && entry.Songs.Any(item => item.Descriptor.Key == song)) is { } home
            ? home.Key : Categories[category].Key;

    // Folders that list other folders' songs (by difficulty, recently played): their boards look like the song's own folder.
    private static bool isListing(CategoryKey key) => key == CourseStarKey || key == HistoryKey || key == RecommendKey || key == RollKey;
    private readonly SongSourceKind? _library;

    /// <summary>Index of the favourites folder, or -1.</summary>
    public int FavouritesCategory => Categories.ToList().FindIndex(static category => category.AuthoredLabel == FavouritesLabel);

    /// <summary>Relists the favourites folder (the movie's song count must follow); its song count, or null without one.</summary>
    public int? RefreshFavourites(IEnumerable<SongKey> favourites)
    {
        var index = FavouritesCategory;
        if (index < 0)
            return null;
        Categories = Categories.SetItem(index, Categories[index] with { Songs = marked(favourites) });
        return Categories[index].Songs.Length;
    }

    // The marked songs of the listed library.
    private ImmutableArray<SongSelectSong> marked(IEnumerable<SongKey> favourites) => [.. favourites
        .Where(key => (_library is null || key.Source == _library) && _snapshot.Songs.ContainsKey(key))
        .Select(key => _snapshot.Songs[key])
        .Where(song => Mode == SongSelectMode.Normal || song.WaiwaiComposition is not null)
        .Select(CreateSong)];

    /// <summary>Index of the folder that switches to <paramref name="library"/>, or -1.</summary>
    public int LinkCategory(SongSourceKind library) => Categories.ToList().FindIndex(category => category.Link == library);

    /// <summary>A song's folder and position (null: not listed).</summary>
    public (int Category, int Song)? Find(CategoryKey category, SongKey song)
    {
        var index = Categories.ToList().FindIndex(entry => entry.Key == category);
        var position = index < 0 ? -1 : Categories[index].Songs.ToList().FindIndex(entry => entry.Descriptor.Key == song);
        return position < 0 ? null : (index, position);
    }

    /// <summary>The first folder listing <paramref name="song"/> (a song picked from a search folder that is gone).</summary>
    public (int Category, int Song)? FindAnywhere(SongKey song)
    {
        for (var index = 0; index < Categories.Length; index++)
            if (Categories[index].Songs.ToList().FindIndex(entry => entry.Descriptor.Key == song) is var position and >= 0)
                return (index, position);
        return null;
    }

    private static string songs(int count) => count == 1 ? "1 song" : $"{count} songs";

    // The library folders' slogans: one column per line, short enough for a column (about 9 characters).
    private static FolderArt? libraryArt(SongSourceKind library) => library switch
    {
        SongSourceKind.Stock => new FolderArt(FolderArtStyle.Original, LibraryName(library),
            Japanese ? "オリジナル\n曲で\nあそぼう!!" : "Play the\noriginal\nsongs!!"),
        SongSourceKind.OsuLazer or SongSourceKind.OsuStable => new FolderArt(
            library == SongSourceKind.OsuStable ? FolderArtStyle.OsuStable : FolderArtStyle.Osu, LibraryName(library),
            Japanese ? "osu!taiko\nの譜面で\nあそぼう!!" : "Play your\nosu!taiko\nmaps!!"),
        SongSourceKind.Nijiiro => new FolderArt(FolderArtStyle.Nijiiro, LibraryName(library),
            Japanese ? "ニジイロの\n譜面で\nあそぼう!!" : "Play Taiko\nNijiiro\ncharts!!"),
        SongSourceKind.Tja => new FolderArt(FolderArtStyle.Tja, LibraryName(library),
            Japanese ? "じぶんの\n譜面で\nあそぼう!!" : "Play your\ncustom\ncharts!!"),
        SongSourceKind.Wii => new FolderArt(FolderArtStyle.Original, LibraryName(library),
            Japanese ? "Wiiの\n曲で\nあそぼう!!" : "Play the\nWii\nsongs!!"),
        SongSourceKind.WiiU => new FolderArt(FolderArtStyle.Original, LibraryName(library),
            Japanese ? "Wii Uの\n曲で\nあそぼう!!" : "Play the\nWii U\nsongs!!"),
        _ => null,
    };

    /// <summary>The root folders (libraries) in Japanese; the app sets it from the language setting.</summary>
    // ponytail: a static flag, set once at start like the app's Strings; the Game layer has no string table.
    public static bool Japanese { get; set; }

    public static string LibraryName(SongSourceKind library) => library switch
    {
        SongSourceKind.Stock => Japanese ? "オリジナル" : "ORIGINAL",
        SongSourceKind.Nijiiro => Japanese ? "ニジイロ" : "NIJIIRO",
        SongSourceKind.Tja => Japanese ? "創作譜面" : "CUSTOM TJA",
        SongSourceKind.OsuLazer => "osu!lazer",
        SongSourceKind.OsuStable => "osu!stable",
        SongSourceKind.Wii => "WII",
        SongSourceKind.WiiU => "WII U",
        _ => library.ToString(),
    };

    /// <summary>Index of the mode-switch folder, or -1.</summary>
    public int ModeSwitchCategory => Categories.ToList().FindIndex(static category => category.AuthoredLabel == ModeSwitchLabel && category.Control is null);

    /// <summary>Index of the how-to-play folder, or -1.</summary>
    public int TutorialCategory => Categories.ToList().FindIndex(static category => category.AuthoredLabel is TutorialLabel or WaiwaiTutorialLabel);

    private const string DanSeriesPrefix = "dan-series:";

    // A spine, not a song: it has no notes or music, and deciding it opens the series' courses.
    private static SongSelectSong danSeriesSong(string id, string name)
    {
        var key = new SongKey(SongSourceKind.Stock, DanSeriesPrefix + id);
        return new SongSelectSong(new SongDescriptor(key, new SongTitle(name), null,
            [new SongChartDescriptor(new ChartKey(key, "dan"), "dan", new CatalogAssetKey(new CatalogProviderId("dan"), key.StableId))]), default, [.. new int?[5]]);
    }

    /// <summary>The series a song in the dan dojo folder stands for; null: a real song.</summary>
    public static string? DanSeriesOf(SongKey song) => song.StableId.Contains(DanSeriesPrefix, StringComparison.Ordinal)
        ? song.StableId[(song.StableId.IndexOf(DanSeriesPrefix, StringComparison.Ordinal) + DanSeriesPrefix.Length)..] : null;

    /// <summary>Index of the dan dojo folder, or -1.</summary>
    public int DanCategory => Categories.ToList().FindIndex(static category => category.AuthoredLabel == DanLabel);

    public long Revision { get; }

    public ImmutableArray<SongSelectCategory> Categories { get; private set; }

    public bool TryGetSong(int category, int song, out SongSelectSong result)
    {
        if ((uint)category < (uint)Categories.Length
            && (uint)song < (uint)Categories[category].Songs.Length)
        {
            result = Categories[category].Songs[song];
            return true;
        }
        result = null!;
        return false;
    }

    /// <summary>A song as Song Select lists it: its courses and their levels.</summary>
    public static SongSelectSong CreateSong(SongDescriptor descriptor)
    {
        var bits = SongCourseBits.None;
        var levels = new int?[5];
        foreach (var chart in descriptor.Charts)
        {
            if (chart.Course is not { } course)
                continue;
            bits |= (SongCourseBits)(1 << (int)course);
            if (chart.Level is { } level && (levels[(int)course] is null || level > levels[(int)course]))
                levels[(int)course] = level;
        }
        return new SongSelectSong(descriptor, bits, [.. levels])
        {
            Icons = [.. descriptor.IsNew ? ["new"] : Array.Empty<string>(), .. descriptor.HelpingHand ? ["helping_hand"] : Array.Empty<string>()],
        };
    }

    // TJA box.def #GENRE values (TJAPlayer3/OpenTaiko spellings) and the game's own labels.
    private static string? genreLabel(string? genre) => genre?.Trim().ToUpperInvariant() switch
    {
        null or "" => null,
        "J-POP" or "POP" or "JPOP" => "J-POP",
        "アニメ" or "ANIME" => "アニメ",
        "どうよう" or "童謡" or "キッズ" or "KIDS" or "CHILDREN" => "童謡",
        "バラエティ" or "バラエティー" or "VARIETY" => "バラエティ",
        "クラシック" or "CLASSIC" or "CLASSICAL" => "クラシック",
        "ゲームミュージック" or "GAME MUSIC" or "GAME" => "ゲームミュージック",
        "ナムコオリジナル" or "NAMCO ORIGINAL" or "NAMCO" => "ナムコオリジナル",
        "ボーカロイド" or "ボーカロイド曲" or "VOCALOID" => "ボーカロイド",
        _ => null,
    };

    public static string? JapaneseGenre(string category) => category switch
    {
        "Pop" or "J-POP" => "J-POP",
        "Anime" => "アニメ",
        "Vocaloid" => "ボーカロイド",
        "Children and Folk" or "Kids" => "童謡",
        "Variety" => "バラエティ",
        "Classical" => "クラシック",
        "Game Music" => "ゲームミュージック",
        "Namco Original" => "ナムコオリジナル",
        _ => null,
    };

    private static SongBoardTextureStyle boardStyle(string category) => new(category switch
    {
        "Pop" or "J-POP" => 0x015059U,
        "アニメ" => 0x9e4309U,
        "童謡" => 0xbb015dU,
        "バラエティ" => 0x374702U,
        "クラシック" => 0x734f02U,
        "ゲームミュージック" => 0x4b1a70U,
        "ナムコオリジナル" => 0xa22302U,
        "ボーカロイド" => 0x596585U,
        "Children and Folk" or "Kids" => 0xbb015dU,
        "Variety" => 0x374702U,
        "Anime" => 0x9e4309U,
        "Classical" => 0x734f02U,
        "Game Music" => 0x4b1a70U,
        "Namco Original" => 0xa22302U,
        "Vocaloid" => 0x596585U,
        _ => 0x141428U,
    });
}
