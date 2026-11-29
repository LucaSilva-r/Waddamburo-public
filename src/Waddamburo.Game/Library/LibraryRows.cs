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
    public string? Artist { get; init; }
    /// <summary>A chart's stars (a course's: its songs' are its charts).</summary>
    public int? Stars { get; init; }
    /// <summary>A chart's course: easy, normal, hard, oni, ura; none for a chart that has no course.</summary>
    public string? Course { get; init; }
    /// <summary>A song's stars for each course, easy to ura (null: no chart of that course); published as row.levels.</summary>
    public int?[]? Levels { get; init; }
    /// <summary>A song's (or its chart's) tempo, for selected.bpm.</summary>
    public double? Bpm { get; init; }
    /// <summary>A course whose songs are all in the library, a chart that can be played.</summary>
    public bool Playable { get; init; } = true;
    /// <summary>What the engine knows it by (a course's status, a chart's key).</summary>
    public object? Tag { get; init; }
    /// <summary>A folder of folders (a library): row.folder names the folder under it, not it.</summary>
    public bool Group { get; init; }
    public List<LibraryNode> Children { get; } = [];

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

    public LibraryRows(IEnumerable<LibraryNode> top, bool single = false)
    {
        _top = [.. top];
        Single = single;
        rebuild();
    }

    /// <summary>One folder open at a time: opening one closes every open row that is not above it.</summary>
    public bool Single { get; }

    /// <summary>The last open closed other rows (Single): rows above it may have moved. Reading it clears it.</summary>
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
        _window = (first, count);
        return null;
    }

    public string? Select(int index)
    {
        if ((uint)index >= (uint)_rows.Count)
            return $"there is no row {index} ({_rows.Count} rows)";
        if (index != Cursor) SelectionChanged = true;
        Cursor = index;
        return null;
    }

    public string? Open(int index)
    {
        if ((uint)index >= (uint)_rows.Count)
            return $"there is no row {index} ({_rows.Count} rows)";
        var node = _rows[index].Node;
        if (node.Children.Count == 0)
            return $"row {index} ({node.Title}) has nothing to open";
        if (Single)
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
    }

    /// <summary>
    /// A row's crown for row.crown / row.crownCourse: the player's best crown (none, clear, fullCombo, dondaful) and the
    /// course it is on; null for a row never played (the host's score store answers, Library knows no scores).
    /// </summary>
    public Func<LibraryNode, (string Crown, string Course)?>? Crown { get; set; }

    /// <summary>Tells the movie where the rows stand (each value only when it changed: the provider drops repeats).</summary>
    public void Publish(LumenPlayer movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        movie.Publish("rows.count", LumenHostValue.FromNumber(_rows.Count));
        movie.Publish("rows.depth", LumenHostValue.FromNumber(Depth));
        movie.Publish("selected.row", LumenHostValue.FromNumber(Cursor));
        movie.Publish("selected.kind", Selected is { } chosen ? LumenHostValue.FromString(chosen.Kind.ToString().ToLowerInvariant()) : LumenHostValue.Undefined);
        movie.Publish("selected.title", Selected is { } titled ? LumenHostValue.FromString(titled.Title) : LumenHostValue.Undefined);
        movie.Publish("selected.bpm", Selected?.Bpm is { } bpm ? LumenHostValue.FromNumber(Math.Round(bpm, 2)) : LumenHostValue.Undefined);
        publishCharts(movie);
        movie.Publish("selected.path", Path(Cursor) is { Length: > 0 } path ? LumenHostValue.FromString(path) : LumenHostValue.Undefined);
        movie.Publish("selected.parent", (uint)Cursor < (uint)_parents.Count && _parents[Cursor] >= 0
            ? LumenHostValue.FromNumber(_parents[Cursor]) : LumenHostValue.Undefined);
        var end = Math.Min(_rows.Count, _window.First + _window.Count);
        foreach (var index in _published.Where(index => index < _window.First || index >= end).ToArray())
        {
            foreach (var name in Names) movie.PublishItem(name, index, LumenHostValue.Undefined);
            _published.Remove(index);
        }
        for (var index = _window.First; index < end; index++)
        {
            var (node, depth) = _rows[index];
            static LumenHostValue text(string? value) => value is null ? LumenHostValue.Undefined : LumenHostValue.FromString(value);
            movie.PublishItem("row.kind", index, LumenHostValue.FromString(node.Kind.ToString().ToLowerInvariant()));
            movie.PublishItem("row.depth", index, LumenHostValue.FromNumber(depth));
            movie.PublishItem("row.opened", index, LumenHostValue.FromBoolean(_open.Contains(node)));
            movie.PublishItem("row.title", index, LumenHostValue.FromString(node.Title));
            movie.PublishItem("row.subtitle", index, text(node.Subtitle));
            movie.PublishItem("row.count", index, node.Count > 0 ? LumenHostValue.FromNumber(node.Count) : LumenHostValue.Undefined);
            movie.PublishItem("row.stars", index, node.Stars is { } stars ? LumenHostValue.FromNumber(stars) : LumenHostValue.Undefined);
            movie.PublishItem("row.course", index, text(node.Course));
            movie.PublishItem("row.playable", index, LumenHostValue.FromBoolean(node.Playable));
            movie.PublishItem("row.levels", index, node.Levels is { } levels ? LumenHostValue.FromString(Levels(levels)) : LumenHostValue.Undefined);
            movie.PublishItem("row.folder", index, LumenHostValue.FromString(_rows[_tops[index]].Node.Title));
            var crown = Crown?.Invoke(node);
            movie.PublishItem("row.crown", index, text(crown?.Crown));
            movie.PublishItem("row.crownCourse", index, text(crown?.Course));
            _published.Add(index);
        }
        SelectionChanged = false;
    }

    // The charts of the node under the cursor (chart.*), for a movie's course or chart picker.
    private int _chartsShown;

    private void publishCharts(LumenPlayer movie)
    {
        var charts = Selected?.Children.Where(static child => child.Kind == LibraryNodeKind.Chart).ToList() ?? [];
        movie.Publish("chart.count", LumenHostValue.FromNumber(charts.Count));
        for (var index = 0; index < Math.Max(charts.Count, _chartsShown); index++)
        {
            var chart = index < charts.Count ? charts[index] : null;
            movie.PublishItem("chart.name", index, chart is null ? LumenHostValue.Undefined : LumenHostValue.FromString(chart.Title));
            movie.PublishItem("chart.course", index, chart?.Course is { } course ? LumenHostValue.FromString(course) : LumenHostValue.Undefined);
            movie.PublishItem("chart.stars", index, chart?.Stars is { } stars ? LumenHostValue.FromNumber(stars) : LumenHostValue.Undefined);
        }
        _chartsShown = charts.Count;
    }

    /// <summary>
    /// Takes back every row value told to the movie (another list replaces this one: its rows must not show these
    /// values before they are told their own).
    /// </summary>
    public void Forget(LumenPlayer movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        foreach (var index in _published)
            foreach (var name in Names)
                movie.PublishItem(name, index, LumenHostValue.Undefined);
        _published.Clear();
    }

    private static readonly string[] Names = ["row.kind", "row.depth", "row.opened", "row.title", "row.subtitle", "row.count",
        "row.stars", "row.course", "row.playable", "row.levels", "row.crown", "row.crownCourse", "row.folder"];

    /// <summary>row.levels' text: each course's stars, easy to ura, comma separated, empty where there is none ("3,5,6,7,").</summary>
    public static string Levels(IReadOnlyList<int?> levels) => string.Join(",", levels.Select(static level => level?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""));
}
