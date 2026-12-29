using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Library;

/// <summary>A node's kind; Back is a row that closes the folder it is in (drums need no wiggle to go up).</summary>
public enum LibraryNodeKind { Folder, Song, Chart, Course, Back }

/// <summary>One node of the library tree (free-movies.md, Song select: one library tree).</summary>
public sealed class LibraryNode(LibraryNodeKind kind, string title)
{
    public LibraryNodeKind Kind => kind;
    public string Title => title;
    public string? Subtitle { get; init; }
    /// <summary>Title and subtitle trade places while the row's board is closed.</summary>
    public bool SubtitleFirst { get; init; }
    public string? Artist { get; init; }
    /// <summary>A chart's stars (a course's: its songs' are its charts).</summary>
    public int? Stars { get; init; }
    /// <summary>A chart's course: easy, normal, hard, oni, ura; none for a chart that has no course.</summary>
    public string? Course { get; init; }
    /// <summary>A song's stars for each course, easy to ura (null: no chart of that course); published as row.levels.</summary>
    public int?[]? Levels { get; init; }
    public string? SongIcons { get; init; }
    public int? SongRank { get; init; }
    public int BranchCourses { get; init; }
    /// <summary>A song's (or its chart's) tempo, for selected.bpm.</summary>
    public double? Bpm { get; init; }
    /// <summary>A course whose songs are all in the library, a chart that can be played.</summary>
    public bool Playable { get; init; } = true;
    /// <summary>What the engine knows it by (a course's status, a chart's key).</summary>
    public object? Tag { get; init; }
    public bool ReplacesList { get; init; }
    /// <summary>Deciding this row leaves Song Select for another screen (tutorial, mode switch, dan dojo).</summary>
    public bool ExitsList { get; init; }
    /// <summary>A song nobody is told before it is decided: its board rolls through other songs' titles.</summary>
    public bool Rolls { get; init; }

    /// <summary>A folder of folders (a library): row.folder names the folder under it, not it.</summary>
    public bool Group { get; init; }
    private readonly List<LibraryNode> _children = [];
    private Action<List<LibraryNode>>? _populate;

    /// <summary>Optional lazy populator for <see cref="Children"/>, invoked once on first access.</summary>
    public Action<List<LibraryNode>>? Populate { init => _populate = value; }

    /// <summary>Known child count (excluding back rows) so <see cref="Count"/> does not force <see cref="Populate"/>.</summary>
    public int? InitialCount { init => _count = value; }

    public List<LibraryNode> Children
    {
        get
        {
            if (_populate is { } populate)
            {
                _populate = null;
                populate(_children);
            }
            return _children;
        }
    }

    /// <summary>Other children than before (the by-difficulty folder, per pick), filled in when it opens.</summary>
    internal void Refill(int count, Action<List<LibraryNode>> populate)
    {
        _children.Clear();
        (_count, _populate) = (count, populate);
    }

    internal string? LevelsText => Levels is null ? null : _levelsText ??= LibraryRows.Levels(Levels);
    private string? _levelsText;

    /// <summary>How many nodes it holds, its back rows not counted; a group, the songs of its folders (read once the tree is built).</summary>
    public int Count => _count ??= Group ? Children.Sum(static child => child.Count) : Children.Count(static child => child.Kind != LibraryNodeKind.Back);
    private int? _count;
}

/// <summary>
/// The visible rows of a library tree, as a movie lists them: a folder (or song, or course) opens in place, its nodes
/// under it one level deeper; one cursor. Published to a movie as rows.count, selected.row and, for the window the
/// movie asked for (rows.window), the row.* lists.
/// </summary>
public sealed class LibraryRows
{
    private readonly List<LibraryNode> _top;
    private readonly HashSet<LibraryNode> _open = [];
    private List<(LibraryNode Node, int Depth)> _rows = [];
    // Each row's parent row (-1 at the top) and the top row it is under (itself at the top).
    private List<int> _parents = [];
    private List<int> _tops = [];
    private (int First, int Count) _window = (0, 0);
    private readonly HashSet<int> _published = [];
    private readonly List<int> _stale = [];
    private LumenPlayer? _lastMovie;
    private bool _dirty = true;
    // The rows' own values changed (rebuilt, crowns or medals hooked up, forgotten): every shown row is told again.
    // Otherwise (the cursor or window moved) only rows new to the window are.
    private bool _rowsStale = true;

    public LibraryRows(IEnumerable<LibraryNode> top, bool oneOpen = false)
    {
        _top = [.. top];
        OneOpen = oneOpen;
        rebuild();
    }

    /// <summary>One folder open at a time: opening one closes every open row that is not above it.</summary>
    public bool OneOpen { get; }

    /// <summary>The last open closed other rows (OneOpen): rows above it may have moved. Reading it clears it.</summary>
    public bool TakeClosedOthers()
    {
        var closed = _closedOthers;
        _closedOthers = false;
        return closed;
    }
    private bool _closedOthers;

    /// <summary>How deep the deepest row shown is (rows.depth): 0 with nothing open.</summary>
    public int Depth { get; private set; }

    public IReadOnlyList<(LibraryNode Node, int Depth)> Rows => _rows;

    /// <summary>The row under the cursor.</summary>
    public int Cursor { get; private set; }

    public LibraryNode? Selected => (uint)Cursor < (uint)_rows.Count ? _rows[Cursor].Node : null;

    /// <summary>The row a row is in (the open row above it); -1 at the top.</summary>
    public int Parent(int index) => (uint)index < (uint)_parents.Count ? _parents[index] : -1;

    /// <summary>The row showing a node; -1 when it is not shown (its folder is closed).</summary>
    public int IndexOf(LibraryNode node) => _rows.FindIndex(row => row.Node == node);

    /// <summary>The top nodes (closed or not).</summary>
    public IReadOnlyList<LibraryNode> Top => _top;

    /// <summary>The selection changed since the last publish (a movie's details follow it).</summary>
    public bool SelectionChanged { get; private set; } = true;

    // Request answers: null taken, else why not.
    /// <summary>The titles of the open rows a row is in, outermost first, joined with " › " (selected.path); "" at the top.</summary>
    public string Path(int index)
    {
        var titles = new List<string>();
        for (var at = (uint)index < (uint)_parents.Count ? _parents[index] : -1; at >= 0; at = _parents[at])
            titles.Insert(0, _rows[at].Node.Title);
        return string.Join(" › ", titles);
    }

    /// <summary>The rows the movie asked for last (rows.window).</summary>
    public (int First, int Count) Shown => _window;

    public string? Window(int first, int count)
    {
        if (first < 0 || count < 0 || count > 200)
            return "rows.window takes a first row of 0 or more and up to 200 rows";
        if (_window != (first, count))
        {
            _window = (first, count);
            _dirty = true;
        }
        return null;
    }

    public string? Select(int index)
    {
        if ((uint)index >= (uint)_rows.Count)
            return $"there is no row {index} ({_rows.Count} rows)";
        if (index != Cursor)
        {
            SelectionChanged = true;
            _dirty = true;
        }
        Cursor = index;
        return null;
    }

    /// <summary>
    /// The open row beside the cursor's (same depth, same parent; with one folder open at a time, the one opening the
    /// cursor's row closes): -1 when none is open, or it is the cursor's own.
    /// </summary>
    public int OpenSibling()
    {
        if ((uint)Cursor >= (uint)_rows.Count)
            return -1;
        var depth = _rows[Cursor].Depth;
        var parent = Parent(Cursor);
        for (var index = parent + 1; index < _rows.Count && (index == parent + 1 || _rows[index].Depth >= depth); index++)
            if (index != Cursor && _rows[index].Depth == depth && _open.Contains(_rows[index].Node))
                return index;
        return -1;
    }

    public string? Open(int index)
    {
        if ((uint)index >= (uint)_rows.Count)
            return $"there is no row {index} ({_rows.Count} rows)";
        var node = _rows[index].Node;
        if (node.Children.Count == 0)
            return $"row {index} ({node.Title}) has nothing to open";
        if (OneOpen)
        {
            // Every open row not above this one closes.
            var above = new HashSet<LibraryNode>();
            for (var at = _parents[index]; at >= 0; at = _parents[at])
                above.Add(_rows[at].Node);
            _closedOthers |= _open.RemoveWhere(open => !above.Contains(open)) > 0;
        }
        if (_open.Add(node) || _closedOthers) rebuild();
        return null;
    }

    /// <summary>Gives a closed folder other children (<see cref="LibraryNode.Count"/> of them, populated when it opens).</summary>
    public string? Refill(LibraryNode node, int count, Action<List<LibraryNode>> populate)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_open.Contains(node))
            return $"{node.Title} is open";
        node.Refill(count, populate);
        _dirty = _rowsStale = true;
        return null;
    }

    public string? Close(int index)
    {
        if ((uint)index >= (uint)_rows.Count)
            return $"there is no row {index} ({_rows.Count} rows)";
        var node = _rows[index].Node;
        if (!_open.Remove(node))
            return $"row {index} ({node.Title}) is not open";
        // The cursor stays on what it was on, or on the closed row when that is now hidden.
        var selected = Selected;
        rebuild();
        var at = selected is null ? -1 : _rows.FindIndex(row => row.Node == selected);
        Select(at >= 0 ? at : Math.Min(index, _rows.Count - 1));
        return null;
    }

    private void rebuild()
    {
        var rows = new List<(LibraryNode, int)>();
        void add(IEnumerable<LibraryNode> nodes, int depth)
        {
            foreach (var node in nodes)
            {
                rows.Add((node, depth));
                if (_open.Contains(node)) add(node.Children, depth + 1);
            }
        }
        add(_top, 0);
        var selected = Selected;
        _rows = rows;
        _parents = new List<int>(rows.Count);
        _tops = new List<int>(rows.Count);
        var path = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            var depth = rows[index].Item2;
            if (path.Count > depth) path.RemoveRange(depth, path.Count - depth);
            _parents.Add(path.Count > 0 ? path[^1] : -1);
            // The outermost row under it that is no group (a library's genre, not the library).
            var top = path.FindIndex(row => !rows[row].Item1.Group);
            _tops.Add(top >= 0 ? path[top] : index);
            path.Add(index);
        }
        Cursor = selected is null ? 0 : Math.Max(0, _rows.FindIndex(row => row.Node == selected));
        Depth = rows.Count == 0 ? 0 : rows.Max(static row => row.Item2);
        _dirty = _rowsStale = true;
    }

    /// <summary>The look of a folder in a colour of its own (its pictures for row.art); null for any other row.</summary>
    public Func<LibraryNode, FolderLook?>? Look { get; set; }

    /// <summary>Optional AI battle support level counts ("e,n,h,m") published as row.support.</summary>
    public Func<LibraryNode, string?>? Support
    {
        get;
        set
        {
            field = value;
            _dirty = _rowsStale = true;
        }
    }

    /// <summary>A row's art style for row.style (Green's genre art label, or a colour); null for none.</summary>
    public Func<LibraryNode, string?>? Style { get; set; }

    /// <summary>
    /// A row's crown for row.crown / row.crownCourse: the player's best crown (none, clear, fullCombo, dondaful) and the
    /// course it is on; null for a row never played (the host's score store answers, Library knows no scores).
    /// </summary>
    public Func<LibraryNode, (string Crown, string Course)?>? Crown
    {
        get;
        set
        {
            field = value;
            _dirty = _rowsStale = true;
        }
    }

    /// <summary>A chart node's earned crown (clear, fullCombo, dondaful) for a zero-based player side.</summary>
    public Func<LibraryNode, int, string?>? ChartCrown { get; set; }

    /// <summary>Earned crowns by course for a row and zero-based player side.</summary>
    public Func<LibraryNode, int, string?>? CourseCrowns
    {
        get;
        set
        {
            field = value;
            _dirty = _rowsStale = true;
        }
    }

    /// <summary>A song's own genre's art label, in a folder that lists several (row.genre).</summary>
    public Func<LibraryNode, string?>? Genre { get; set; }

    /// <summary>The library a song, or a folder of a whole library, comes from (row.source).</summary>
    public Func<LibraryNode, string?>? Source { get; set; }

    /// <summary>Best scores by course for a row and zero-based player side (row.scores).</summary>
    public Func<LibraryNode, int, string?>? CourseScores { get; set; }

    /// <summary>AI battle: the player's best on a chart's sections (chart.sections).</summary>
    public Func<LibraryNode, string?>? ChartSections { get; set; }

    /// <summary>A dan course's best pass for row.medal: red or gold; null for none (the host's score store answers).</summary>
    public Func<LibraryNode, string?>? Medal
    {
        get;
        set
        {
            field = value;
            _dirty = _rowsStale = true;
        }
    }

    private static string kindName(LibraryNodeKind kind) => kind switch
    {
        LibraryNodeKind.Folder => "folder",
        LibraryNodeKind.Song => "song",
        LibraryNodeKind.Chart => "chart",
        LibraryNodeKind.Course => "course",
        LibraryNodeKind.Back => "back",
        _ => "folder",
    };

    /// <summary>Tells the movie where the rows stand (each value only when it changed: the provider drops repeats).</summary>
    public void Publish(LumenPlayer movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        if (!_dirty && ReferenceEquals(movie, _lastMovie))
            return;
        var all = _rowsStale || !ReferenceEquals(movie, _lastMovie);
        _lastMovie = movie;
        _dirty = _rowsStale = false;
        movie.Publish("rows.count", LumenHostValue.FromNumber(_rows.Count));
        movie.Publish("rows.depth", LumenHostValue.FromNumber(Depth));
        movie.Publish("selected.row", LumenHostValue.FromNumber(Cursor));
        movie.Publish("selected.kind", Selected is { } chosen ? LumenHostValue.FromString(kindName(chosen.Kind)) : LumenHostValue.Undefined);
        movie.Publish("selected.title", Selected is { } titled ? LumenHostValue.FromString(titled.Title) : LumenHostValue.Undefined);
        movie.Publish("selected.bpm", Selected?.Bpm is { } bpm ? LumenHostValue.FromNumber(Math.Round(bpm, 2)) : LumenHostValue.Undefined);
        publishCharts(movie);
        movie.Publish("selected.path", Path(Cursor) is { Length: > 0 } path ? LumenHostValue.FromString(path) : LumenHostValue.Undefined);
        movie.Publish("selected.parent", (uint)Cursor < (uint)_parents.Count && _parents[Cursor] >= 0
            ? LumenHostValue.FromNumber(_parents[Cursor]) : LumenHostValue.Undefined);
        movie.Publish("selected.openSibling", OpenSibling() is >= 0 and var sibling ? LumenHostValue.FromNumber(sibling) : LumenHostValue.Undefined);
        var end = Math.Min(_rows.Count, _window.First + _window.Count);
        _stale.Clear();
        foreach (var index in _published)
            if (index < _window.First || index >= end)
                _stale.Add(index);
        foreach (var index in _stale)
        {
            clearRow(movie, index);
            _published.Remove(index);
        }
        for (var index = _window.First; index < end; index++)
        {
            if (!all && _published.Contains(index))
                continue;
            var (node, depth) = _rows[index];
            static LumenHostValue text(string? value) => value is null ? LumenHostValue.Undefined : LumenHostValue.FromString(value);
            movie.PublishItem("row.kind", index, LumenHostValue.FromString(kindName(node.Kind)));
            movie.PublishItem("row.depth", index, LumenHostValue.FromNumber(depth));
            movie.PublishItem("row.opened", index, LumenHostValue.FromBoolean(_open.Contains(node)));
            movie.PublishItem("row.title", index, LumenHostValue.FromString(node.Title));
            movie.PublishItem("row.subtitle", index, text(node.Subtitle));
            movie.PublishItem("row.subtitleFirst", index, LumenHostValue.FromBoolean(node.SubtitleFirst));
            movie.PublishItem("row.replacesList", index, LumenHostValue.FromBoolean(node.ReplacesList));
            movie.PublishItem("row.exitsList", index, LumenHostValue.FromBoolean(node.ExitsList));
            movie.PublishItem("row.rolls", index, LumenHostValue.FromBoolean(node.Rolls));
            movie.PublishItem("row.count", index, node.Count > 0 ? LumenHostValue.FromNumber(node.Count) : LumenHostValue.Undefined);
            movie.PublishItem("row.stars", index, node.Stars is { } stars ? LumenHostValue.FromNumber(stars) : LumenHostValue.Undefined);
            movie.PublishItem("row.course", index, text(node.Course));
            movie.PublishItem("row.playable", index, LumenHostValue.FromBoolean(node.Playable));
            movie.PublishItem("row.levels", index, text(node.LevelsText));
            movie.PublishItem("row.icons", index, text(node.SongIcons));
            movie.PublishItem("row.songRank", index, node.SongRank is >= 1 and <= 10
                ? LumenHostValue.FromNumber(node.SongRank.Value) : LumenHostValue.Undefined);
            movie.PublishItem("row.branches", index, node.BranchCourses == 0
                ? LumenHostValue.Undefined : LumenHostValue.FromNumber(node.BranchCourses));
            movie.PublishItem("row.support", index, text(Support?.Invoke(node)));
            movie.PublishItem("row.folder", index, LumenHostValue.FromString(_rows[_tops[index]].Node.Title));
            for (var side = 0; side < 2; side++)
            {
                movie.PublishItem("row.crowns", index, text(CourseCrowns?.Invoke(node, side)), side + 1);
                movie.PublishItem("row.scores", index, text(CourseScores?.Invoke(node, side)), side + 1);
            }
            var crown = Crown?.Invoke(node);
            movie.PublishItem("row.crown", index, text(crown?.Crown));
            movie.PublishItem("row.crownCourse", index, text(crown?.Course));
            movie.PublishItem("row.rank", index, node.Tag is Waddamburo.Game.Dan.DanCourseStatus course
                ? LumenHostValue.FromNumber(course.Course.Rank) : LumenHostValue.Undefined);
            movie.PublishItem("row.medal", index, text(Medal?.Invoke(node)));
            movie.PublishItem("row.style", index, text(Style?.Invoke(node)));
            movie.PublishItem("row.pattern", index, LumenHostValue.FromBoolean(Look?.Invoke(node)?.Pattern is not null));
            movie.PublishItem("row.genre", index, text(Genre?.Invoke(node)));
            movie.PublishItem("row.source", index, text(Source?.Invoke(node)));
            _published.Add(index);
        }
        SelectionChanged = false;
    }

    // The charts of the node under the cursor (chart.*), for a movie's course or chart picker.
    private int _chartsShown;

    private void publishCharts(LumenPlayer movie)
    {
        var count = 0;
        if (Selected is { } selected && (selected.Kind == LibraryNodeKind.Song || selected.Kind == LibraryNodeKind.Course))
        {
            var children = selected.Children;
            for (var i = 0; i < children.Count; i++)
            {
                var chart = children[i];
                if (chart.Kind != LibraryNodeKind.Chart)
                    continue;
                movie.PublishItem("chart.name", count, LumenHostValue.FromString(chart.Title));
                movie.PublishItem("chart.course", count, chart.Course is { } course ? LumenHostValue.FromString(course) : LumenHostValue.Undefined);
                movie.PublishItem("chart.stars", count, chart.Stars is { } stars ? LumenHostValue.FromNumber(stars) : LumenHostValue.Undefined);
                movie.PublishItem("chart.sections", count, ChartSections?.Invoke(chart) is { } sections ? LumenHostValue.FromString(sections) : LumenHostValue.Undefined);
                for (var side = 0; side < 2; side++)
                    movie.PublishItem("chart.crown", count, ChartCrown?.Invoke(chart, side) is { } crown
                        ? LumenHostValue.FromString(crown) : LumenHostValue.Undefined, side + 1);
                count++;
            }
        }
        movie.Publish("chart.count", LumenHostValue.FromNumber(count));
        for (var index = count; index < _chartsShown; index++)
        {
            movie.PublishItem("chart.name", index, LumenHostValue.Undefined);
            movie.PublishItem("chart.course", index, LumenHostValue.Undefined);
            movie.PublishItem("chart.stars", index, LumenHostValue.Undefined);
            movie.PublishItem("chart.sections", index, LumenHostValue.Undefined);
            for (var drum = 1; drum <= 2; drum++)
                movie.PublishItem("chart.crown", index, LumenHostValue.Undefined, drum);
        }
        _chartsShown = count;
    }

    /// <summary>
    /// Takes back every row value told to the movie (another list replaces this one: its rows must not show these
    /// values before they are told their own).
    /// </summary>
    public void Forget(LumenPlayer movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        foreach (var index in _published)
            clearRow(movie, index);
        _published.Clear();
        _dirty = _rowsStale = true;
    }

    private static void clearRow(LumenPlayer movie, int index)
    {
        foreach (var name in Names) movie.PublishItem(name, index, LumenHostValue.Undefined);
        for (var drum = 1; drum <= 2; drum++)
        {
            movie.PublishItem("row.crowns", index, LumenHostValue.Undefined, drum);
            movie.PublishItem("row.scores", index, LumenHostValue.Undefined, drum);
        }
    }

    private static readonly string[] Names = ["row.kind", "row.genre", "row.source", "row.depth", "row.opened", "row.title", "row.subtitle", "row.subtitleFirst", "row.count", "row.replacesList", "row.exitsList", "row.rolls",
        "row.stars", "row.course", "row.playable", "row.levels", "row.icons", "row.songRank", "row.branches", "row.support",
        "row.crown", "row.crownCourse", "row.folder", "row.rank", "row.medal"];

    /// <summary>row.levels' text: each course's stars, easy to ura, comma separated, empty where there is none ("3,5,6,7,").</summary>
    public static string Levels(IReadOnlyList<int?> levels) => string.Join(",", levels.Select(static level => level?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""));
}
