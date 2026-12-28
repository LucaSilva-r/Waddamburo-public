using Waddamburo.Lumen.Rendering;
using Waddamburo.Catalog;
using Waddamburo.Game.Library;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow.SongSelect;

// The catalog as library rows: the tree, opening and closing folders, rebuilding it for a new grouping.
internal sealed partial class SongSelectFlow
{
    // The list of what the session's catalog holds, rows built and crowns hooked up.
    private LibraryRows songRows(SongSelectSession session, List<LibraryNode>? tree = null)
    {
        var loaded = _songRows = new LibraryRows(tree ?? songTree(session.Catalog), oneOpen: true);
        Array.Fill(_bestChartKey, null); // read the bests again: a song may have been played since
        Array.Fill(_bestPlayer, long.MinValue);
        _crowns.Clear();
        var catalog = session.Catalog;
        // Snapshot each player's earned crowns once, including local guest plays in home mode.
        var earned = new[] { Shell.Crowns(0), Shell.Crowns(1) };
        loaded.CourseCrowns = (node, side) =>
        {
            if (node.Tag is not SongTag tag || earned[side] is not { Count: > 0 } crowns
                || !catalog.TryGetSong(tag.Folder, tag.Song, out var song)) return null;
            TaikoCrown[]? levels = null;
            foreach (var chart in song.Descriptor.Charts)
            {
                if (chart.Course is not { } course || (uint)course >= CourseNames.Length
                    || !crowns.TryGetValue(chart.Key.ToString(), out var crown)) continue;
                levels ??= new TaikoCrown[CourseNames.Length];
                if (crown > levels[(int)course]) levels[(int)course] = crown;
            }
            return levels is null ? null : string.Join(",", levels.Select(static crown => crown switch
            {
                TaikoCrown.Clear => "clear",
                TaikoCrown.FullCombo => "fullCombo",
                TaikoCrown.Dondaful => "dondaful",
                _ => "",
            }));
        };
        loaded.CourseScores = (node, side) =>
        {
            if (node.Tag is not SongTag tag || !catalog.TryGetSong(tag.Folder, tag.Song, out var song))
                return null;
            var scores = new long?[CourseNames.Length];
            foreach (var chart in song.Descriptor.Charts)
                if (chart.Course is { } course && (uint)course < CourseNames.Length && Shell.Best(side, chart.Key.ToString()) is { } best)
                    scores[(int)course] = Math.Max(scores[(int)course] ?? 0, best.Score);
            return Array.TrueForAll(scores, static score => score is null) ? null : string.Join(",", scores);
        };
        loaded.ChartCrown = (node, side) => node.Tag is ChartTag tag && earned[side] is { Count: > 0 } crowns
            && catalog.TryGetSong(tag.Folder, tag.Song, out var song) && (uint)tag.Chart < (uint)song.Descriptor.Charts.Length
            && crowns.TryGetValue(song.Descriptor.Charts[tag.Chart].Key.ToString(), out var crown)
                ? crown switch { TaikoCrown.Clear => "clear", TaikoCrown.FullCombo => "fullCombo", TaikoCrown.Dondaful => "dondaful", _ => null }
                : null;
        loaded.ChartSections = node => ChartSections is { } sections && node.Tag is ChartTag tag
            && catalog.TryGetSong(tag.Folder, tag.Song, out var song) && (uint)tag.Chart < (uint)song.Descriptor.Charts.Length
                ? sections(song.Descriptor, song.Descriptor.Charts[tag.Chart]) : null;
        loaded.Crown = node => node.Tag is SongTag tag ? crownOf(catalog, tag) : null;
        loaded.Support = Shell.Credit.AiBattle
            ? node => node.Tag is SongTag tag && catalog.TryGetSong(tag.Folder, tag.Song, out var song)
                ? string.Join(",", supportCountsFor(song.Descriptor).Take(4)) : null
            : null;
        var looks = Shell.Hosts.FolderLooks(session);
        loaded.Look = node => node.Tag is FolderTag folder ? looks?.GetValueOrDefault(folder.Folder) : null;
        string? folderStyle(int folder) => looks?.GetValueOrDefault(folder)?.Style ?? catalog.Categories.ElementAtOrDefault(folder)?.AuthoredLabel;
        loaded.Genre = node => node.Tag is SongTag tag && catalog.TryGetSong(tag.Folder, tag.Song, out var song) ? catalog.HomeLabel(song.Descriptor.Key) : null;
        loaded.Source = node => (node.Tag switch
        {
            SongTag tag when node.Kind == LibraryNodeKind.Song && catalog.TryGetSong(tag.Folder, tag.Song, out var song) => song.Descriptor.Key.Source,
            FolderTag folder => catalog.Categories.ElementAtOrDefault(folder.Folder)?.Link,
            LibraryTag library => library.Library,
            _ => (SongSourceKind?)null,
        }) is { } source ? sourceName(source) : null;
        loaded.Style = node => node.Tag switch
        {
            FolderTag folder => folderStyle(folder.Folder),
            SongTag song when catalog.Categories.ElementAtOrDefault(song.Folder)?.Key == SongSelectCatalogView.SearchKey
                && catalog.TryGetSong(song.Folder, song.Song, out var found) => Shell.Hosts.SourceStyle(found.Descriptor.Key.Source),
            SongTag song => folderStyle(song.Folder),
            _ => null,
        };
        return loaded;
    }

    private static string sourceName(SongSourceKind source) => char.ToLowerInvariant(source.ToString()[0]) + source.ToString()[1..];

    // row.art: a row's title drawn as Green's boards draw it (spine: vertical, banner: the detail's) into a fill slot.
    private static string? drawRowArt(LibraryRows rows, SongSelectSession session, LumenPlayer movie, int row, string fill, string form)
    {
        if ((uint)row >= (uint)rows.Rows.Count)
            return $"no row {row}";
        var node = rows.Rows[row].Node;
        var category = node.Tag is FolderTag folder ? session.Catalog.Categories.ElementAtOrDefault(folder.Folder) : null;
        if (form is "rollingSpine" or "rollingBanner")
        {
            // ponytail: the first 64 of the shuffled songs; their titles stay cached, and nobody can read more at this speed.
            var pool = session.Catalog.RollPool;
            if (pool.IsEmpty)
                return "there are no songs to roll";
            movie.SetNativeFill(fill, session.GetRollingTitle(pool[Random.Shared.Next(Math.Min(pool.Length, 64))],
                form == "rollingSpine" ? SongBoardTextureKind.Compact : SongBoardTextureKind.Expanded));
            return null;
        }
        if (rows.Look?.Invoke(node) is { } look)
        {
            (LumenNativeSurfaceKey? Key, float Width, float Height)? picture = form switch
            {
                "spine" => (look.Spine, 56, 400),
                "banner" => (look.Banner, 256, 56),
                "image" => (look.Image, 192, 360),
                "description" => (look.Description, 160, 400),
                "pattern" => (look.Pattern, 460, 448),
                _ => null,
            };
            if (picture is not var (key, width, height))
                return $"a folder of a colour of its own has no {form}";
            if (key is { } surface)
                movie.SetNativeFill(fill, surface, new(-width / 2 - (form == "banner" ? look.BannerShift : 0), -height / 2, width, height));
            else
                movie.RemoveNativeFill(fill);
            return null;
        }
        var part = form switch { "spine" => "v", "banner" => "h", "icon" or "image" => form, _ => null };
        if (part is null)
            return "row.art draws a spine, banner, icon, image, description, pattern, rollingSpine or rollingBanner";
        if (category?.FeatureArt is { } art)
            movie.SetNativeFill(fill, SongSelectEvent.FeatureBoard(part, art));
        else if (form == "image" && category is { Songs.Length: > 0 })
            // The game has no art for this event: its songs instead of an empty board.
            movie.SetNativeFill(fill, session.GetFolderSongList(category.Songs));
        else if (form is "icon" or "image")
            // Recycled event slots must not retain the last folder's picture.
            movie.RemoveNativeFill(fill);
        else
        {
            var kind = form == "spine" ? SongBoardTextureKind.Compact : SongBoardTextureKind.Expanded;
            movie.SetNativeFill(fill, node.Tag is SongTag song && session.Catalog.TryGetSong(song.Folder, song.Song, out _)
                ? session.GetBoardTexture(song.Folder, song.Song, kind) : session.GetFolderName(node.Title, kind));
        }
        return null;
    }

    // The cursor on a folder of the catalog (its library opened), or on a song in it (the folder opened too); false
    // when the folder is not listed.
    private bool placeCursor(LibraryRows rows, SongSelectSession session, int category, int song)
    {
        if (category < 0)
            return false;
        LibraryNode? library = null, folder = null;
        foreach (var node in rows.Top)
        {
            if (node.Rolls && node.Tag is SongTag rolling && rolling.Folder == category)
            {
                selectSongRow(rows, session, rows.IndexOf(node));
                return true;
            }
            if (node.Tag is FolderTag top && top.Folder == category)
                folder = node;
            else if (node.Group && node.Children.FirstOrDefault(child => child.Tag is FolderTag inner && inner.Folder == category) is { } found)
                (library, folder) = (node, found);
        }
        if (folder is null)
            return false;
        if (library is not null)
            openSongRow(rows, session, rows.IndexOf(library));
        var at = rows.IndexOf(folder);
        if (song >= 0 && openSongRow(rows, session, at) is null
            && folder.Children.FirstOrDefault(child => child.Tag is SongTag tag && tag.Song == song) is { } songNode)
            selectSongRow(rows, session, rows.IndexOf(songNode));
        else
            selectSongRow(rows, session, at);
        return true;
    }

    // Our tree: the folders across libraries (search, favourites, history, the dojo) at the top, each library a folder
    // of its genres (or osu! groups) when there are more than one. Inside a folder, a back row every BackEvery songs
    // (drums close the folder without the trill), never first or last: opening another folder closes this one
    // (LibraryRows.OneOpen), and the back key closes it.
    // rollBoard: the random folder is one rolling song board at the top, as Green's movie has it, not a folder.
    private List<LibraryNode> songTree(SongSelectCatalogView catalog)
    {
        var top = new List<LibraryNode>();
        var libraries = new Dictionary<SongSourceKind, LibraryNode>();
        var grouped = catalog.Categories.Select(static category => category.Library).OfType<SongSourceKind>().Distinct().Skip(1).Any();
        foreach (var folder in songFolders(catalog, descriptions: !Shell.Frontend.LibraryTree))
        {
            var category = catalog.Categories[((FolderTag)folder.Tag!).Folder];
            if (Shell.Frontend.RollBoard && (category.Presentation & SongCategoryPresentation.Roll) != 0)
            {
                top.AddRange(folder.Children);
                continue;
            }
            if (grouped && category.Library is { } source)
            {
                if (!libraries.TryGetValue(source, out var library))
                {
                    top.Add(libraries[source] = library = new LibraryNode(LibraryNodeKind.Folder, SongSelectCatalogView.LibraryName(source))
                    {
                        Tag = new LibraryTag(source),
                        Group = true,
                    });
                }
                // Its Group and Sort folders first, before its genres or groups.
                if (category.Control is not null)
                    library.Children.Insert(library.Children.Count(child => child.Tag is FolderTag { } tag
                        && catalog.Categories[tag.Folder].Control is not null), folder);
                else
                    library.Children.Add(folder);
            }
            else
                top.Add(folder);
        }
        return top;
    }

    private static readonly TaikoCourse[] AllCourses = Enum.GetValues<TaikoCourse>();

    private List<LibraryNode> songFolders(SongSelectCatalogView catalog, bool descriptions)
    {
        var folders = new List<LibraryNode>(catalog.Categories.Length);
        for (var index = 0; index < catalog.Categories.Length; index++)
        {
            var categoryIndex = index;
            var category = catalog.Categories[index];
            var choice = (category.Presentation & SongCategoryPresentation.FolderEnd) != 0;
            var folder = new LibraryNode(LibraryNodeKind.Folder, category.Name)
            {
                Tag = new FolderTag(categoryIndex, choice),
                Subtitle = descriptions ? category.Description ?? category.Art?.Lines : null,
                ReplacesList = category.Link is not null,
                ExitsList = choice && category.Link is null,
                InitialCount = choice ? 0 : category.Songs.Length,
                Populate = choice ? null : children => populateFolder(category, categoryIndex, children),
            };
            folders.Add(folder);
        }
        return folders;
    }

    private void populateFolder(SongSelectCategory category, int categoryIndex, List<LibraryNode> children)
    {
        for (var position = 0; position < category.Songs.Length; position++)
        {
            var songIndex = position;
            var entry = category.Songs[position];
            var title = entry.Descriptor.Title;
            // A Group/Sort choice or Dan Dojo series spine decides like a folder (row.open applies it), not like a song.
            var option = SongSelectCatalogView.BrowseOptionOf(entry.Descriptor.Key) is not null;
            var danSeries = SongSelectCatalogView.DanSeriesOf(entry.Descriptor.Key) is not null;
            var spine = option || danSeries;
            var levels = new int?[AllCourses.Length];
            for (var c = 0; c < AllCourses.Length; c++)
                levels[c] = entry.HasCourse(AllCourses[c]) ? entry.Level(AllCourses[c]) ?? 1 : null;
            var chartCount = 0;
            var branches = 0;
            foreach (var chart in entry.Descriptor.Charts)
            {
                if (chart.Course is not { } course) continue;
                chartCount++;
                if (chart.HasBranches) branches |= 1 << (int)course;
            }
            var song = new LibraryNode(spine ? LibraryNodeKind.Folder : LibraryNodeKind.Song, Shell.TitleOf(title))
            {
                ReplacesList = option,
                ExitsList = danSeries,
                Subtitle = Shell.SubtitleOf(entry.Descriptor),
                SubtitleFirst = entry.SubtitleFirst,
                Artist = entry.Descriptor.Artist,
                Tag = new SongTag(categoryIndex, songIndex),
                Levels = levels,
                BranchCourses = branches,
                Rolls = (category.Presentation & SongCategoryPresentation.Roll) != 0,
                SongRank = spine ? null : DiagnosticSwitches.GalleryRank(position) ?? entry.SongRank,
                SongIcons = spine ? null : DiagnosticSwitches.GalleryIcon(position)
                    ?? (entry.Icons.IsDefaultOrEmpty ? null : string.Join(",", entry.Icons)),
                Bpm = entry.Descriptor.Bpm,
                InitialCount = chartCount,
                Populate = chartCount == 0 ? null : list => populateCharts(entry, categoryIndex, songIndex, list),
            };
            children.Add(song);
            if ((position + 1) % BackEvery == 0 && position + 1 < category.Songs.Length)
                children.Add(new LibraryNode(LibraryNodeKind.Back, "Back"));
        }
    }

    private static void populateCharts(SongSelectSong entry, int categoryIndex, int songIndex, List<LibraryNode> children)
    {
        var osu = entry.Descriptor.Key.Source.IsOsu();
        // Its charts in course order (an osu! set's, all Oni, in star order), named by course or difficulty.
        var charts = entry.Descriptor.Charts.Select(static (chart, at) => (chart, at)).Where(static pair => pair.chart.Course is not null)
            .OrderBy(static pair => pair.chart.Course).ThenBy(static pair => pair.chart.Level).ThenBy(static pair => pair.at);
        foreach (var (chart, at) in charts)
            children.Add(new LibraryNode(LibraryNodeKind.Chart, osu ? chart.DifficultyName : chart.Course!.Value.ToString())
            {
                Stars = chart.Level ?? 1,
                Course = CourseNames[(int)chart.Course!.Value],
                Tag = new ChartTag(categoryIndex, songIndex, at, (int)chart.Course!.Value),
                Bpm = entry.Descriptor.Bpm,
            });
    }

    private string? selectSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        var before = rows.Selected;
        if (rows.Select(row) is { } refused)
            return refused;
        if (rows.Selected == before && !_previewStopped)
            return null;
        _previewStopped = false;
        // Off the songs (a folder, a close or option board) Song Select's own music comes back.
        if (rows.Selected?.Tag is not SongTag)
            session.StopPreview();
        switch (rows.Selected?.Tag)
        {
            case FolderTag folder:
                if (Shell.Hosts.SongSelect is ProviderSongSelect providerOnFolder)
                    providerOnFolder.ListSong = null;
                session.MoveFolderCursor(folder.Folder); // the folder's voice
                break;
            case SongTag song:
                if (Shell.Hosts.SongSelect is ProviderSongSelect providerOnSong)
                    providerOnSong.ListSong = (song.Folder, song.Song);
                // The song's score windows are fetched now, its preview starts.
                if (session.Catalog.TryGetSong(song.Folder, song.Song, out var selected))
                    Shell.Rankings?.Want(selected);
                if (rows.Selected.Rolls)
                    session.StopPreview(); // it would tell the song: the movie asks for it once decided (song.preview)
                else
                    session.Preview(song.Folder, song.Song);
                break;
        }
        return null;
    }

    private static string? previewSong(LibraryRows rows, SongSelectSession session)
    {
        if (rows.Selected?.Tag is not SongTag song)
            return "the cursor is not on a song";
        session.Preview(song.Folder, song.Song);
        return null;
    }

    // A row opened by the movie: when that closed other folders (one open at a time) the rows above it moved too, so the
    // movie lays them out anew (rows.rebuilt).
    private string? opened(LibraryRows rows, string? refused)
    {
        // The rows it shows are told first: it dresses its spokes as soon as it hears rows.rebuilt.
        if (rows.TakeClosedOthers() && _songMovie is { } movie)
        {
            rows.Publish(movie);
            movie.Emit("rows.rebuilt");
        }
        return refused;
    }

    private string? openSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        if ((uint)row >= (uint)rows.Rows.Count)
            return $"there is no row {row} ({rows.Rows.Count} rows)";
        var node = rows.Rows[row].Node;
        // A back row closes the folder it is in.
        if (node.Kind == LibraryNodeKind.Back)
            return rows.Parent(row) is var parent and >= 0 ? closeSongRow(rows, session, parent) : "the back row is in no folder";
        switch (node.Tag)
        {
            case LibraryTag library when rows.Open(row) is null:
                _openLibrary = library.Library;
                return null;
            // A Group or Sort choice: applied in place, the list regrouped (no reload), the cursor on that folder.
            case SongTag song when session.Catalog.TryGetSong(song.Folder, song.Song, out var option)
                && SongSelectCatalogView.BrowseOptionOf(option.Descriptor.Key) is (var control, var value):
                rebuild(() => pickBrowse(control, value), control);
                return null;
            case FolderTag link when session.Catalog.Categories[link.Folder].Link is { } source:
                enterLibrary(source, () => rebuild(() => Shell.SelectMemory.Library = source));
                return null;
            // A Dan Dojo series spine inside the dojo folder: enters Dan Select for that series.
            case SongTag song when session.Catalog.TryGetSong(song.Folder, song.Song, out var dan)
                && SongSelectCatalogView.DanSeriesOf(dan.Descriptor.Key) is not null:
                session.BeginCourses(song.Folder, song.Song);
                return null;
            // The dojo, the tutorial: the flow takes over (a reload, another screen).
            case FolderTag { Choice: true } choice:
                session.Choose(choice.Folder);
                return null;
            case FolderTag folder when rows.Open(row) is null:
                session.Open(folder.Folder);
                return null;
            case SongTag song when rows.Open(row) is null:
                if (Shell.Hosts.SongSelect is ProviderSongSelect provider)
                {
                    provider.SupportLevel = 0;
                    provider.ShownSupportCounts = Shell.Credit.AiBattle && session.Catalog.TryGetSong(song.Folder, song.Song, out var openedSong)
                        ? supportCountsFor(openedSong.Descriptor) : [0, 0, 0, 0];
                }
                session.BeginCourses(song.Folder, song.Song);
                return null;
        }
        return rows.Open(row);
    }

    // Keep the current boards on screen while the next catalog and its rows are built.
    private Task<(SongSelectCatalogView View, List<LibraryNode> Tree)>? _rebuilding;
    private (SongBrowseControl? Control, SongSourceKind? Library, bool OpenSearch) _rebuildAt;

    private void rebuild(Action change, SongBrowseControl? control = null, bool openSearch = false)
    {
        if (_rebuilding is not null)
            return;
        change();
        _rebuildAt = (control, _openLibrary, openSearch);
        _rebuilding = Task.Run(() =>
        {
            var view = Shell.Select.CreateView();
            return (view, songTree(view));
        });
    }

    // Publish the replacement before the movie reads its cursor and requests its first window.
    private void finishRebuild(LumenPlayer movie, SongSelectSession session)
    {
        if (_rebuilding is not { IsCompleted: true } done)
            return;
        _rebuilding = null;
        if (!done.IsCompletedSuccessfully)
        {
            Console.Error.WriteLine($"Song Select rebuild failed: {done.Exception?.GetBaseException().Message}");
            movie.Emit("rows.rebuilt", LumenHostValue.FromBoolean(true));
            return;
        }
        var (view, tree) = done.Result;
        var shown = _songRows?.Shown ?? (0, 0);
        _songRows?.Forget(movie);
        session.LeaveCourses();
        session.Close();
        session.Catalog = view;
        var rows = songRows(session, tree);
        publishStars(movie, view);
        var (control, library, openSearch) = _rebuildAt;
        var folder = Shell.SelectMemory.Start(view, null).Category;
        if (control is not null && library is not null)
            folder = view.Categories.ToList().FindIndex(category => category.Control == control && category.Library == library);
        if (!placeCursor(rows, session, folder, -1))
            selectSongRow(rows, session, 0);
        rows.TakeClosedOthers();
        rows.Window(shown.First, shown.Count);
        rows.Publish(movie);
        movie.Emit("rows.rebuilt", LumenHostValue.FromBoolean(!openSearch), LumenHostValue.FromBoolean(openSearch));
    }

    private static string? closeSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        var node = (uint)row < (uint)rows.Rows.Count ? rows.Rows[row].Node : null;
        if (rows.Close(row) is { } refused)
            return refused;
        if (node?.Tag is FolderTag)
        {
            session.Close();
            session.StopPreview();
        }
        if (node?.Tag is SongTag) session.LeaveCourses();
        return null;
    }
}
