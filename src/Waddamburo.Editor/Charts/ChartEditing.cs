using System.Diagnostics;
using System.Globalization;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>
/// A TJA being charted: the open difficulty's timeline, the cursor and its grid, what is selected, undo. The keys and
/// the drawing are <see cref="ChartEditorSession"/>'s. It behaves the way PeepoDrumKit's users expect.
/// </summary>
public sealed partial class ChartEditing
{
    private sealed record Step(TjaDocument Document, int Chart, string Route, TjaItem[] Selected, TjaBeat Cursor, string Name, TimeSpan At);

    private readonly long _opened = Stopwatch.GetTimestamp();

    /// <summary>The grids stepped through: notes in a 4/4 bar.</summary>
    public static readonly int[] Divisions = [1, 2, 4, 8, 12, 16, 24, 32, 48, 64, 96, 192],
        RoughDivisions = [1, 2, 4, 8, 16, 32, 64, 192],
        FineDivisions = [1, 2, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 40, 48, 64, 96, 192];

    private readonly List<Step> _undo = [], _redo = [];
    private HashSet<TjaItem> _selected = [];
    private TjaDocument _saved;
    private string? _merging;
    private (TjaTimeline Timeline, TjaItem[] Items, TjaBeat By)? _drag;

    public ChartEditing(TjaDocument document) => (_saved, Timeline) = (document, new(document, 0));

    public TjaTimeline Timeline { get; private set; }
    public TjaDocument Document => Timeline.Document;
    public int Chart => Timeline.Chart;
    public string Route => Timeline.Route;

    public TjaBeat Cursor { get; set => field = TjaBeat.Max(value, 0); }

    /// <summary>Grid steps in four beats.</summary>
    public int Division { get; set => field = Math.Clamp(value, 1, 960); } = 16;
    public TjaBeat GridStep => new(4, Division);
    public bool GridFromBar { get; set; } = true;
    /// <summary>The cursor goes one step on after a note.</summary>
    public bool StepAfterNote { get; set; }

    /// <summary>The range marked with Tab; only its start while it is being marked.</summary>
    public (TjaBeat Start, TjaBeat? End)? Range { get; private set; }
    public (TjaBeat Start, TjaBeat End)? FullRange => Range is { Start: var start, End: { } end } && start != end
        ? start < end ? (start, end) : (end, start) : null;

    public IReadOnlySet<TjaItem> Selected => _selected;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool IsChanged => !ReferenceEquals(Document, _saved);

    /// <summary>Why the last change was refused.</summary>
    public string? Problem { get; private set; }

    public void MarkSaved() => _saved = Document;

    /// <summary>Shows another difficulty or route; an undo returns to the one it changes.</summary>
    public void Open(int chart, string route = "#N")
    {
        if ((chart, route) == (Chart, Route)) return;
        Timeline = new(Document, chart, route);
        (_selected, _merging, Range) = ([], null, null);
    }

    // Changes

    /// <summary>One undo step. Changes in a row with the same <paramref name="merge"/> (a dragged value) are one.</summary>
    public bool Edit(IEnumerable<TjaItem> remove, IEnumerable<TjaItem> add, IEnumerable<TjaItem>? select = null, string? merge = null, string? name = null)
    {
        var (old, added) = (remove.ToArray(), add.ToArray());
        return change(() => Timeline.Edit(old, added), select, merge, name ?? describe(old, added));
    }

    private static string describe(TjaItem[] old, TjaItem[] added)
    {
        var items = added.Length > 0 ? added : old;
        if (items.Length == 0) return "Edit";
        var what = items.All(item => item.Row == items[0].Row) ? RowName(items[0].Row) : "Items";
        return $"{(old.Length == 0 ? "Add" : added.Length == 0 ? "Remove" : "Change")} {what}{(items.Length > 1 ? $" ({items.Length})" : "")}";
    }

    public static string RowName(TjaRow row) => row switch
    {
        TjaRow.Meter => "Time Signature",
        TjaRow.Scroll => "Scroll Speed",
        TjaRow.BarLine => "Bar Line Visibility",
        TjaRow.GoGo => "Go-Go Time",
        TjaRow.ScrollType => "Scroll Type",
        TjaRow.JudgeMove => "JPOS Scroll",
        TjaRow.Other => "Other Commands",
        TjaRow.Lyric => "Lyrics",
        TjaRow.Comment => "Comments",
        _ => row.ToString(),
    };

    /// <summary>A change to the file around the notes: headers, difficulties.</summary>
    public bool Change(TjaDocument document, int? chart = null, string? merge = null, string? name = null) =>
        change(() => new(document, chart ?? Math.Min(Chart, document.Charts.Length - 1), Route), null, merge, name ?? (merge is null ? "Change Chart" : $"Change {merge}"));

    /// <summary>The next change is a step of its own.</summary>
    public void EndMerge() => _merging = null;

    private bool change(Func<TjaTimeline> make, IEnumerable<TjaItem>? select, string? merge, string name)
    {
        TjaTimeline changed;
        try { changed = make(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
        {
            Problem = error.Message;
            return false;
        }
        Problem = null;
        if (ReferenceEquals(changed.Document, Document)) return true;
        if (merge is null || merge != _merging) _undo.Add(step(name));
        _merging = merge;
        _redo.Clear();
        Timeline = changed;
        keepSelected(select ?? _selected);
        return true;
    }

    public void Undo() => restore(_undo, _redo);
    public void Redo() => restore(_redo, _undo);

    private void restore(List<Step> from, List<Step> to)
    {
        if (from.Count == 0) return;
        to.Add(step(from[^1].Name) with { At = from[^1].At });
        var (document, chart, route, selected, cursor, _, _) = from[^1];
        from.RemoveAt(from.Count - 1);
        (Timeline, Cursor, _merging, _drag, Problem) = (new(document, chart, route), cursor, null, null, null);
        keepSelected(selected);
    }

    private Step step(string name) => new(Document, Chart, Route, [.. _selected], Cursor, name, Stopwatch.GetElapsedTime(_opened));

    /// <summary>Every change since the chart was opened, those undone last; <see cref="Position"/> of them count.</summary>
    public IEnumerable<(string Name, TimeSpan At)> History => _undo.Concat(Enumerable.Reverse(_redo)).Select(static step => (step.Name, step.At));

    public int Position => _undo.Count;

    public void GoTo(int position)
    {
        while (Position > position && CanUndo) Undo();
        while (Position < position && CanRedo) Redo();
    }

    private void keepSelected(IEnumerable<TjaItem> items)
    {
        var there = Timeline.Items.ToHashSet();
        _selected = [.. items.Where(there.Contains)];
    }

    // Cursor

    public TjaBeat Floor(TjaBeat beat)
    {
        var start = GridFromBar ? Timeline.BarAt(beat).Start : 0;
        return start + (beat - start).Floor(GridStep);
    }

    public TjaBeat Round(TjaBeat beat)
    {
        var bar = Timeline.BarAt(beat);
        if (!GridFromBar) return beat.Round(GridStep);
        var near = bar.Start + (beat - bar.Start).Round(GridStep);
        return near > bar.End ? bar.End : near;
    }

    public void StepCursor(int direction, TjaBeat? step = null)
    {
        var size = step ?? GridStep;
        if (direction > 0)
        {
            var bar = Timeline.BarAt(Cursor);
            var next = step is null ? Floor(Cursor) + size : Cursor + size;
            Cursor = step is null && GridFromBar && next > bar.End ? bar.End : next;
        }
        else if (step is not null) Cursor -= size;
        else
        {
            var floor = Floor(Cursor);
            // From a bar line the grid of the bar before counts.
            Cursor = floor < Cursor ? floor : Floor(Cursor - new TjaBeat(1, 100_000));
        }
    }

    /// <summary>The next grid of a list, finer or coarser; past the list's end by <paramref name="beyond"/>.</summary>
    public void StepDivision(int direction, IReadOnlyList<int> divisions, int beyond) => Division = direction > 0
        ? Division >= divisions[^1] ? Division + beyond : divisions.First(division => division > Division)
        : Division > divisions[^1] ? Math.Max(divisions[^1], Division - beyond) : divisions.LastOrDefault(division => division < Division, 1);

    public void MarkRange()
    {
        var at = Floor(Cursor);
        Range = Range is { End: null, Start: var start } ? start == at ? null : (start, at) : (at, null);
    }

    public void ClearRange() => Range = null;

    // Notes

    /// <summary>
    /// A don or ka at the cursor. Stopped, the same kind there is taken away and another is changed to it; playing, a
    /// note that is there stays. Nothing goes into a roll.
    /// </summary>
    public void PlaceNote(char symbol, bool playing)
    {
        var at = playing ? Round(Cursor) : Floor(Cursor);
        var there = noteAt(at);
        if (there is null) Edit([], [note(symbol, at)]);
        else if (playing || there.Start != at) return;
        else if (there.IsLong || isKa(there.Value[0]) == isKa(symbol)) Edit([there], []);
        else Edit([there], [there with { Value = symbol.ToString() }]);
    }

    /// <summary>A note on every grid step of the range that is free.</summary>
    public void FillRange(char symbol)
    {
        if (FullRange is not var (start, end)) return;
        var added = new List<TjaItem>();
        for (var at = Floor(start); at <= end;)
        {
            if (at >= start && noteAt(at) is null) added.Add(note(symbol, at));
            var next = at + GridStep;
            var bar = Timeline.BarAt(at).End;
            at = GridFromBar && at < bar && next > bar ? bar : next;
        }
        Edit([], added);
    }

    /// <summary>A roll or balloon between two places, over whatever is there.</summary>
    public void PlaceLong(char symbol, TjaBeat from, TjaBeat to, double hitsPerSecond = 16)
    {
        var (start, end) = from < to ? (from, to) : (to, from);
        if (start == end) return;
        var hits = symbol is '7' or '9' ? Math.Max(1, (int)Math.Round((Timeline.TimeAt(end.Value) - Timeline.TimeAt(start.Value)) * hitsPerSecond)) : 0;
        Edit([], [note(symbol, start, end - start, hits)]);
    }

    public void FlipSelected() => replace("Flip Note Types", static item => item with { Value = item.Value switch { "1" => "2", "2" => "1", "3" => "4", "4" => "3", var other => other } });

    public void ResizeSelected() => replace("Toggle Note Sizes", static item => item with
    {
        Value = item.Value switch { "1" => "3", "3" => "1", "2" => "4", "4" => "2", "5" => "6", "6" => "5", "7" => "9", "9" => "7", var other => other },
    });

    public void SetSelectedNotes(char symbol) => replace("Change Note Types", item => item.IsLong == TjaItem.IsLongSymbol(symbol) ? item with { Value = symbol.ToString() } : item);

    /// <summary>The selected notes changed, as one step; other selected items stay.</summary>
    private void replace(string name, Func<TjaItem, TjaItem> change)
    {
        var old = _selected.Where(static item => item.Row == TjaRow.Notes).ToArray();
        var changed = old.Select(change).ToArray();
        Edit(old, changed, _selected.Except(old).Concat(changed), name: name);
    }

    public void QuantizeSelected() => ScaleSelected(1, 1, new(false, false, false, false, ToGrid: true));

    public void DeleteSelected() => Edit(_selected, [], [], name: "Remove Items");

    private static TjaItem note(char symbol, TjaBeat at, TjaBeat length = default, int hits = 0) => new(TjaRow.Notes, at, symbol.ToString(), length, hits);

    private static bool isKa(char symbol) => symbol is '2' or '4' or 'B' or 'b';

    private TjaItem? noteAt(TjaBeat at) => Timeline.Items.FirstOrDefault(item => item.Row == TjaRow.Notes && item.Start <= at && at <= item.End);

    // The tempo and meter a chart starts with are always there.
    private static bool movable(TjaItem item) => item.Row is not (TjaRow.Tempo or TjaRow.Meter) || item.Start > 0;

    // Dragging

    public void BeginDrag() => (_drag, _merging) = ((Timeline, [.. _selected.Where(movable)], 0), null);

    /// <summary>
    /// The selected items moved (or, <paramref name="tail"/>, made longer) by grid steps from where the drag began; it
    /// stays where it was while they would go over others or before the start.
    /// </summary>
    public void Drag(TjaBeat by, bool tail = false)
    {
        if (_drag is not var (timeline, items, before) || by == before) return;
        var moved = items.Select(item => !tail ? item with { Start = item.Start + by } : item.Length > 0 ? item with { Length = item.Length + by } : item).ToArray();
        if (moved.Zip(items).Any(static pair => pair.First.Start < 0 || (pair.First.Length <= 0 && pair.Second.Length > 0))) return;
        var others = timeline.Items.Except(items).ToLookup(static item => item.Row);
        if (moved.Any(item => others[item.Row].Any(other => item.Row == TjaRow.Other ? other == item : item.Start <= other.End && other.Start <= item.End
            // One Go-Go may end where the next starts.
            && (item.Row != TjaRow.GoGo || (item.Start != other.End && other.Start != item.End))))) return;
        _drag = (timeline, items, by);
        change(() => timeline.Edit(items, moved), moved, "drag", tail ? "Change Length" : "Move Items");
    }

    public void EndDrag() => (_drag, _merging) = (null, null);

    // Selection

    public void Select(IEnumerable<TjaItem> items, bool add = false, bool toggle = false, bool remove = false)
    {
        if (remove) _selected.ExceptWith(items);
        else if (toggle) _selected.SymmetricExceptWith(items);
        else if (add) _selected.UnionWith(items);
        else _selected = [.. items];
    }

    public void SelectAll() => Select(Timeline.Items);

    /// <summary>Each selected item's neighbour in its row instead.</summary>
    public void ShiftSelected(int direction)
    {
        var shifted = new HashSet<TjaItem>();
        foreach (var row in Timeline.Items.GroupBy(static item => item.Row))
        {
            var items = row.ToArray();
            for (var index = 0; index < items.Length; index++)
                if (_selected.Contains(items[index])) shifted.Add(items[Math.Clamp(index + direction, 0, items.Length - 1)]);
        }
        _selected = shifted;
    }

    /// <summary>In each row, of the selected items only those an x is over, the pattern ("xoo") repeating.</summary>
    public void SelectPattern(string pattern)
    {
        if (pattern.Length == 0) return;
        _selected = [.. _selected.GroupBy(static item => item.Row)
            .SelectMany(row => row.OrderBy(static item => item.Start).Where((_, index) => pattern[index % pattern.Length] == 'x'))];
    }

    public void InvertSelection() => Select(Timeline.Items, toggle: true);

    public void SelectToEnd() => Select(Timeline.Items.Where(item => item.Start >= Cursor), add: true);

    public void SelectInRange()
    {
        if (FullRange is var (start, end)) Select(within(start, end), add: true);
    }

    /// <summary>Adds what <paramref name="which"/> says to the selection, in the range when there is one.</summary>
    public void SelectWhere(Func<TjaItem, bool> which) =>
        Select((FullRange is var (start, end) ? within(start, end) : Timeline.Items).Where(which), add: true);

    private IEnumerable<TjaItem> within(TjaBeat start, TjaBeat end) => Timeline.Items.Where(item => item.Start <= end && item.End >= start);

    /// <summary>A place to come back to.</summary>
    public TjaBeat? Marker { get; private set; }

    public void ToggleMarker() => Marker = Marker == Floor(Cursor) ? null : Floor(Cursor);

    public void RangeToMarker()
    {
        if (Marker is { } marker && marker != Floor(Cursor)) Range = (marker, Floor(Cursor));
    }

    // Events

    /// <summary>A tempo, scroll speed... at the cursor.</summary>
    public bool SetEvent(TjaRow row, string value, string? merge = null) => Edit([], [new(row, Floor(Cursor), value)], merge: merge is null ? null : $"{merge} {Floor(Cursor)}");

    /// <summary>What is in force at the cursor written there, to change it next.</summary>
    public bool AddEvent(TjaRow row) => SetEvent(row, valueAt(row, Cursor));

    /// <summary>The chart up to the measure a place is in: longer, or without the empty measures after it.</summary>
    public void SetEnd(TjaBeat beat)
    {
        if (beat > Timeline.End)
        {
            var bar = Timeline.BarAt(beat);
            var end = bar.Start == beat ? beat : bar.End;
            Change(Document.Extended(Chart, checked((int)((end - Timeline.End) / bar.Length).Numerator)), name: "Change Chart Duration");
            return;
        }
        change(() => shortened(Timeline, beat), null, null, "Change Chart Duration");
    }

    private static TjaTimeline shortened(TjaTimeline timeline, TjaBeat beat)
    {
        var measures = timeline.Document.Charts[timeline.Chart].Measures;
        var keep = measures.Length;
        while (keep > 1 && measures[keep - 1].Notes.IsEmpty && measures[keep - 1].Lines.All(static line => line.Text.Trim().Length == 0)
            && timeline.Bars.LastOrDefault(bar => bar.Measure == keep - 1) is { Length.Numerator: > 0 } last && last.Start >= beat) keep--;
        return keep == measures.Length ? timeline : new(timeline.Document.WithMeasures(timeline.Chart, measures.Take(keep)), timeline.Chart, timeline.Route);
    }

    public TjaItem? EventAt(TjaRow row) => Floor(Cursor) is var at ? Timeline.Items.FirstOrDefault(item => item.Row == row && item.Start == at) : null;

    /// <summary>The range is Go-Go.</summary>
    public void SetGoGo()
    {
        if (FullRange is var (start, end)) Edit([], [new(TjaRow.GoGo, start, "", end - start)]);
    }

    /// <summary>
    /// An event of a row at each selected item's place, with the value it has there: to change them next. Go-Go is a grid
    /// step long, or up to the next.
    /// </summary>
    public void InsertAtSelected(TjaRow row, bool keepOld = true, bool selectNew = true)
    {
        var places = _selected.Where(item => item.Row != row).Select(static item => item.Start).Distinct().Order().ToArray();
        if (places.Length == 0) return;
        var there = Timeline.Items.Where(item => item.Row == row).ToArray();
        TjaItem[] old = [], added;
        if (row == TjaRow.GoGo)
        {
            places = [.. places.Where(at => !there.Any(item => item.Start == at))];
            old = [.. there.Where(item => places.Any(at => at > item.Start && at < item.End))];
            var kept = there.Except(old).Concat(old.Select(item => item with { Length = places.First(at => at > item.Start) - item.Start })).ToArray();
            added = [.. kept.Where(item => !there.Contains(item)), .. places.Select(at => new TjaItem(row, at, "",
                TjaBeat.Min(GridStep, kept.Select(static item => item.Start).Concat(places).Where(next => next > at).Select(next => next - at).Append(GridStep).Min())))];
        }
        else added = [.. places.Where(at => !there.Any(item => item.Start == at)).Select(at => new TjaItem(row, at, valueAt(row, at)))];
        var chosen = there.Where(item => places.Contains(item.Start)).Concat(added.Where(item => places.Contains(item.Start)));
        Edit(old, added, (keepOld ? _selected.AsEnumerable() : []).Concat(selectNew ? chosen : []), name: $"Insert {RowName(row)}");
        if (added.Length == 0) Select(chosen, add: true);
    }

    /// <summary>A row's value at a place, or what a chart starts with.</summary>
    private string valueAt(TjaRow row, TjaBeat beat) => Timeline.ValueAt(row, beat)
        ?? row switch { TjaRow.Scroll => "1", TjaRow.BarLine => "ON", TjaRow.ScrollType => "NM", TjaRow.JudgeMove => "0 0", TjaRow.Sudden => "0 0", TjaRow.Delay => "0", _ => "" };

    /// <summary>A time signature takes a bar: at the line of the cursor's.</summary>
    public bool SetMeter(string value) => Edit([], [new(TjaRow.Meter, Timeline.BarAt(Cursor).Start, value)]);

    /// <summary>A time signature as long as the range.</summary>
    public void SetMeterFromRange()
    {
        if (FullRange is not var (start, end)) return;
        var bar = (end - start) / 4;
        var by = Math.Max(1, 4 / gcd(4, bar.Denominator));
        SetMeter($"{bar.Numerator * by}/{bar.Denominator * by}");

        static long gcd(long a, long b) => b == 0 ? a : gcd(b, a % b);
    }

    // Clipboard

    public string Copy() => ChartClipboard.Write(_selected);

    public string Cut()
    {
        var text = Copy();
        DeleteSelected();
        return text;
    }

    /// <summary>Puts copied items at the cursor and selects them; false: the text is not a copy.</summary>
    public bool Paste(string text)
    {
        if (ChartClipboard.Read(text) is not { Count: > 0 } items) return false;
        var at = Floor(Cursor);
        // What is there stays; what would lie over it is left out.
        var there = Timeline.Items.Where(static item => item.Row != TjaRow.Other).ToLookup(static item => item.Row);
        var pasted = items.Select(item => item with { Start = item.Start + at })
            .Where(item => !there[item.Row].Any(other => item.Start <= other.End && other.Start <= item.End
                && (item.Row != TjaRow.GoGo || (item.Start != other.End && other.Start != item.End)))).ToArray();
        return Edit([], pasted, pasted, name: "Paste Items");
    }

    /// <summary>A number the way this program writes them, or null.</summary>
    public static decimal? Number(string? text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
}
