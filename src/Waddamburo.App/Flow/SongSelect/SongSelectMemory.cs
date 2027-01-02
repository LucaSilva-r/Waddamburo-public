using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;

namespace Waddamburo.App.Flow.SongSelect;

/// <summary>
/// What the next Song Select starts on: the library listed, the osu! grouping, the last song picked, a search's
/// results, an online song, and the spine or library just left. Home keeps it across credits; a cabinet's new
/// credit forgets the last song (<see cref="ForgetLastSong"/>).
/// </summary>
internal sealed class SongSelectMemory(SongCatalogSnapshot catalog, Func<ArcadeSettings> arcadeSettings)
{
    /// <summary>The song library normal Song Select lists (home mode switches between them).</summary>
    public SongSourceKind Library
    {
        get => _library ??= Home is { } home && Libraries().Contains(home) ? home : Libraries().FirstOrDefault();
        set => (_libraryLeft, _library) = (Library, value);
    }
    private SongSourceKind? _library, _libraryLeft;

    /// <summary>The library to start on (null: the first).</summary>
    public SongSourceKind? Home { get; set; }

    /// <summary>The osu!lazer library's grouping and order (from the settings; its spines cycle them).</summary>
    public SongBrowse OsuBrowse { get; set; } = arcadeSettings().OsuBrowse;

    /// <summary>Applies a Group or Sort folder's choice; the reloaded Song Select starts on that folder.</summary>
    public SongBrowse PickBrowse(SongBrowseControl control, string value)
    {
        _browseLeft = control;
        // ponytail: the Wii libraries' Group (genre or game) lasts the session, not saved in config.cfg.
        if (Library is SongSourceKind.Wii or SongSourceKind.WiiU)
            WiiByGame = value == "Game";
        else if (control == SongBrowseControl.Group && Enum.TryParse<SongGroupMode>(value, out var group))
            OsuBrowse = OsuBrowse with { Group = group };
        else if (control == SongBrowseControl.Sort && Enum.TryParse<SongSortMode>(value, out var sort))
            OsuBrowse = OsuBrowse with { Sort = sort };
        return OsuBrowse;
    }
    private SongBrowseControl? _browseLeft;

    /// <summary>The Wii and Wii U libraries list one folder per disc instead of the genres.</summary>
    public bool WiiByGame { get; private set; }

    /// <summary>The next Song Select opens in the song's own library, on it in <paramref name="folder"/> (null: library only).</summary>
    public void FocusSong(SongKey song, CategoryKey? folder)
    {
        if (Libraries().Contains(song.Source))
            _library = song.Source;
        _focus = folder is null ? null : (folder, song);
        (_browseLeft, _searchShown) = (null, false);
    }
    private (CategoryKey Category, SongKey Song)? _focus;

    /// <summary>Song Select lists only this song (the online host's pick, for the guest's course), from any library; null: as usual.</summary>
    public SongKey? OnlineSong { get; private set; }

    public void ShowOnlineSong(SongKey? song)
    {
        OnlineSong = song;
        if (song is not null)
            (_browseLeft, _searchShown) = (null, false);
    }


    /// <summary>The last search's results, listed first in Song Select (null: no search folder).</summary>
    public SongSearchResults? Search
    {
        get => _search;
        set => (_search, _searchShown) = (value, value is not null);
    }
    private SongSearchResults? _search;

    /// <summary>
    /// A scene shows: the search stays through a song and back (its screens up to the next Song Select), and goes
    /// anywhere else (the entry, the lobby, the credit's end).
    /// </summary>
    public void Entered(SceneId scene)
    {
        if (!SongScenes.Contains(scene))
            Search = null;
    }
    private static readonly HashSet<SceneId> SongScenes = [FlowScenes.SongSelect, FlowScenes.Gameplay, FlowScenes.Result,
        FlowScenes.AiRankUp, FlowScenes.AiReward, FlowScenes.Retry];

    private bool _searchShown;
    private (CategoryKey Category, SongKey Song)? _lastPick;
    private CourseStarChoice? _lastStars; // the by-difficulty folder's choice _lastPick was made in

    /// <summary>A new cabinet credit: Song Select no longer starts on the previous credit's song.</summary>
    public void ForgetLastSong() => (_lastPick, _lastStars) = (null, null);

    /// <summary>
    /// Where a Song Select listing <paramref name="view"/> starts (category, song; -1: its first), after the one
    /// that closed picked <paramref name="picked"/>: back from a library, on the folder that leads to it; otherwise on
    /// the last song played, when the view lists it; one picked by difficulty (<paramref name="stars"/>) in that folder,
    /// filled again as it was. The one-shot starts (a spine, a library, a search) are used up.
    /// </summary>
    public (int Category, int Song) Start(SongSelectCatalogView view, (CategoryKey Category, SongKey Song)? picked,
        CourseStarChoice? stars = null)
    {
        if (picked is not null)
            (_lastPick, _lastStars) = (picked, stars);
        if (_focus is { } focus)
            (_lastPick, _lastStars, _focus) = (focus, null, null);
        var (start, startSong) = (0, -1);
        if (OnlineSong is not null)
            (start, startSong) = (0, 0);
        else if (_searchShown)
            start = Math.Max(view.Categories.ToList().FindIndex(category => category.Key == SongSelectCatalogView.SearchKey), 0);
        else if (_browseLeft is { } control)
            start = Math.Max(view.Categories.ToList().FindIndex(category => category.Control == control), 0);
        else if (_libraryLeft is { } left)
            start = Math.Max(view.LinkCategory(left), 0);
        else if (_lastStars is { } choice && _lastPick is { } sorted && inStars(view, choice, sorted.Song) is { } there)
            (start, startSong) = there;
        else if (_lastPick is { } pick && (view.Find(pick.Category, pick.Song) ?? view.FindAnywhere(pick.Song)) is { } found)
            (start, startSong) = found;
        _libraryLeft = null;
        _browseLeft = null;
        _searchShown = false;
        return (start, startSong);
    }

    private static (int Category, int Song)? inStars(SongSelectCatalogView view, CourseStarChoice choice, SongKey song)
    {
        if (!view.CourseStarSongs(choice.Course, choice.Stars).Any(entry => entry.Descriptor.Key == song))
            return null; // another library's, or locked now
        view.SelectCourseStar(choice.Course, choice.Stars, choice.Order, choice.Drum);
        return view.Find(SongSelectCatalogView.CourseStarKey, song);
    }

    /// <summary>
    /// Each source in its own library (a cabinet without arcade_libraries lists the game's songs as the game does); one source
    /// needs no switching (empty).
    /// </summary>
    public SongSourceKind[] Libraries()
    {
        var sources = catalog.Categories.Select(static category => category.Key.Source).Distinct().Order().ToArray();
        return arcadeSettings().EveryLibrary && sources.Length > 1 ? sources : [];
    }
}
