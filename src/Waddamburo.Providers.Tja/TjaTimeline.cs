using System.Collections.Immutable;
using System.Globalization;

namespace Waddamburo.Providers.Tja;

/// <summary>What an item of a chart is, in the order an editor lists them.</summary>
public enum TjaRow { Tempo, Meter, Notes, Scroll, BarLine, GoGo, Lyric, Comment, ScrollType, JudgeMove, Sudden, Delay, Other }

/// <summary>
/// Something at a place of a chart. <see cref="Value"/>: a note's TJA character, else its command's argument ("160",
/// "3/4"), "ON"/"OFF" for a bar line, "NM"/"HB"/"BM" for a scroll type, a comment's text, a whole line for
/// <see cref="TjaRow.Other"/>. <see cref="Length"/>: rolls, balloons and Go-Go only.
/// </summary>
public sealed record TjaItem(TjaRow Row, TjaBeat Start, string Value, TjaBeat Length = default, int Hits = 0)
{
    public TjaBeat End => Start + Length;

    public bool IsLong => Row == TjaRow.Notes && IsLongSymbol(Value[0]);

    public static bool IsLongSymbol(char symbol) => symbol is '5' or '6' or '7' or '9' or 'D' or 'd';

    /// <summary>Whether the game can read <see cref="Value"/>.</summary>
    public bool IsValid => Row switch
    {
        TjaRow.Tempo => decimal.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm) && bpm != 0,
        TjaRow.Meter => TjaTimeline.TryMeter(Value, out _),
        TjaRow.Delay => decimal.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        TjaRow.Notes => Value.Length == 1,
        TjaRow.Lyric or TjaRow.Comment => Value.AsSpan().IndexOfAny('\r', '\n') < 0,
        TjaRow.Other => Value.StartsWith('#') && Value.AsSpan().IndexOfAny('\r', '\n') < 0 && TjaTimeline.RowOf(new(default, Value)) == TjaRow.Other,
        TjaRow.GoGo => true,
        _ => Value.Trim().Length > 0 && Value.AsSpan().IndexOfAny('\r', '\n') < 0,
    };
}

/// <summary>A measure's place; <see cref="Measure"/> is its index in the chart's file order.</summary>
public readonly record struct TjaBar(int Measure, TjaBeat Start, TjaBeat Length)
{
    public TjaBeat End => Start + Length;
}

/// <summary>
/// One chart of a document along time, as an editor shows it: its items by beat, their times, and one operation that
/// changes them, <see cref="Edit"/>. A chart with branches is seen on one route. Measures an edit does not touch keep
/// their text.
/// </summary>
public sealed class TjaTimeline
{
    private readonly record struct Raw(TjaBeat Beat, int Measure, int Index, TjaRow Row, string Command, string Value);

    private readonly record struct Pace(double Beat, double Time, double SecondsPerBeat);

    private readonly List<Raw> _lines = [];
    private readonly List<(TjaBeat Beat, char Symbol, int Hits)> _notes = [];
    private readonly List<Pace> _paces = [];
    private readonly List<(double Time, double SecondsPerBeat, TjaBeat Meter)> _branchEnds = [];
    private readonly List<(TjaBeat Beat, int Measure)> _branchStarts = [];

    /// <summary>The chart on <paramref name="route"/>, "#N", "#E" or "#M"; a branch without it is seen on its #N, or its first route.</summary>
    public TjaTimeline(TjaDocument document, int chart, string route = "#N")
    {
        (Document, Chart, Route) = (document, chart, route);
        var measures = document.Charts[chart].Measures.Add(document.Charts[chart].Closing);
        var bars = ImmutableArray.CreateBuilder<TjaBar>();
        var header = document.Header(chart, "BPM") ?? "";
        _paces.Add(new(0, 0, secondsPerBeat(header) ?? 0.5));
        TjaBeat cursor = 0, meter = 4;
        string? followed = null, here = null; // in a branch: the route followed and the one the lines are of
        // After a branch the player goes on from where its main route ended, the one seen on "#N", whatever route was played.
        var main = route == "#N" ? null : new TjaTimeline(document, chart);

        for (var index = 0; index < measures.Length; index++)
        {
            var measure = measures[index];
            var line = 0;
            for (; line < measure.Lines.Length && measure.Lines[line].Position.Index == 0; line++)
                read(measure.Lines[line], cursor);
            if (followed is not null && here is not null && here != followed) continue;
            var length = meter;
            if (index < measures.Length - 1) bars.Add(new(index, cursor, length));
            for (; line < measure.Lines.Length; line++)
                read(measure.Lines[line], cursor + length * at(measure.Lines[line].Position));
            foreach (var note in measure.Notes) _notes.Add((cursor + length * at(note.Position), note.Symbol, note.Hits));
            if (index < measures.Length - 1) cursor += length;

            void read(TjaLine text, TjaBeat beat)
            {
                switch (text.Command)
                {
                    case "#BRANCHSTART":
                        HasBranches = true;
                        // Straight after another branch, what is before it is that one's last route's.
                        if (followed is null) _branchStarts.Add((beat, index));
                        endBranch();
                        (followed, here) = (follow(index, line), null);
                        return;
                    case "#BRANCHEND":
                        endBranch();
                        return;
                    case "#N" or "#E" or "#M":
                        if (followed is not null) here = text.Command;
                        return;
                }
                if (followed is not null && here is not null && here != followed) return;
                var row = RowOf(text);
                if (row is null) return;
                var value = valueOf(text, row.Value);
                _lines.Add(new(beat, index, line, row.Value, text.Command, value));
                // ponytail: one inside a measure counts from the next; the player stretches the rest of the measure (3 of 12,800 real charts).
                if (row == TjaRow.Meter && TryMeter(value, out var beats)) meter = beats;
                if (row == TjaRow.Tempo && secondsPerBeat(value) is { } pace) _paces.Add(new(beat.Value, TimeAt(beat.Value), pace));
                if (row == TjaRow.Delay && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var delay) && double.IsFinite(delay))
                    _paces.Add(new(beat.Value, TimeAt(beat.Value) + delay, _paces[^1].SecondsPerBeat));
            }
        }
        (Bars, End) = (bars.ToImmutable(), cursor);
        Items = items(header);

        void endBranch()
        {
            if (followed is null) return;
            (followed, here) = (null, null);
            var pace = _paces[^1] with { Beat = cursor.Value, Time = TimeAt(cursor.Value) };
            _branchEnds.Add((pace.Time, pace.SecondsPerBeat, meter));
            if (main is null) return;
            (var time, var secondsPerBeat, meter) = main._branchEnds[_branchEnds.Count - 1];
            _paces.Add(new(cursor.Value, time, secondsPerBeat));
        }

        string follow(int measure, int line)
        {
            string? first = null;
            for (; measure < measures.Length; measure++, line = -1)
                for (line++; line < measures[measure].Lines.Length; line++)
                    switch (measures[measure].Lines[line].Command)
                    {
                        case "#BRANCHSTART" or "#BRANCHEND":
                            return first ?? route;
                        case "#N" or "#E" or "#M" when measures[measure].Lines[line].Command is var marker:
                            if (marker == route) return route;
                            if (first is null || marker == "#N") first = marker;
                            break;
                    }
            return first ?? route;
        }
    }

    public TjaDocument Document { get; }

    public int Chart { get; }

    public string Route { get; }

    public bool HasBranches { get; private set; }

    /// <summary>The measures of the route, in time order.</summary>
    public ImmutableArray<TjaBar> Bars { get; }

    /// <summary>Where the last measure ends.</summary>
    public TjaBeat End { get; }

    /// <summary>By place, then row. There is always a tempo and a meter at 0, whether the file writes them there or not.</summary>
    public ImmutableArray<TjaItem> Items { get; }

    /// <summary>Seconds from the chart's start, #DELAY included: what is at the beat of one comes after it.</summary>
    public double TimeAt(double beat)
    {
        var pace = _paces[Math.Max(0, search(static (pace, value) => pace.Beat <= value, beat))];
        return pace.Time + (beat - pace.Beat) * pace.SecondsPerBeat;
    }

    /// <summary>The beat at a time from the chart's start; it stands still during a #DELAY.</summary>
    public double BeatAt(double seconds)
    {
        var index = Math.Max(0, search(static (pace, value) => pace.Time <= value, seconds));
        var beat = _paces[index].Beat + (seconds - _paces[index].Time) / _paces[index].SecondsPerBeat;
        return index + 1 < _paces.Count && _paces[index + 1].Beat >= _paces[index].Beat ? Math.Min(beat, _paces[index + 1].Beat) : beat;
    }

    /// <summary>The value a row has at a place: its last item's, or null before the first.</summary>
    public string? ValueAt(TjaRow row, TjaBeat beat) => Items.LastOrDefault(item => item.Row == row && item.Start <= beat)?.Value;

    /// <summary>The measure a place is in; places after the end count on in measures like the last.</summary>
    public TjaBar BarAt(TjaBeat beat)
    {
        if (beat >= End)
        {
            var length = Bars.IsEmpty ? (TjaBeat)4 : Bars[^1].Length;
            return new(-1, End + (beat - End).Floor(length), length);
        }
        var (low, high) = (0, Bars.Length - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (Bars[middle].Start <= beat) low = middle;
            else high = middle - 1;
        }
        return Bars[low];
    }

    /// <summary>
    /// The timeline without some items and with others, the chart made longer when they need it. An added note replaces
    /// the notes it overlaps, another added item the one of its row at its place. A tempo at 0 is the BPM header's
    /// unless the file has a command there, and other charts of the file then change with it. A changed meter moves the
    /// bar lines, not the notes.
    /// </summary>
    /// <exception cref="InvalidOperationException">A meter change that a branch cannot follow.</exception>
    /// <exception cref="ArgumentException">An item the game could not read.</exception>
    public TjaTimeline Edit(IEnumerable<TjaItem> remove, IEnumerable<TjaItem> add)
    {
        var removed = remove.ToHashSet();
        var added = new List<TjaItem>();
        var noteEnd = new TjaBeat(-1);
        foreach (var item in add.OrderBy(static item => item.Start))
        {
            if (!item.IsValid || item.Start < 0 || item.Length < 0) throw new ArgumentException($"\"{item.Value}\" does not fit there.", nameof(add));
            if (item.Row == TjaRow.Notes)
            {
                if (item.Start <= noteEnd) continue; // two at one place: the first stays
                noteEnd = item.End;
            }
            if (!removed.Remove(item)) added.Add(item);
        }
        if (removed.Count == 0 && added.Count == 0) return this;

        var notes = added.Where(static item => item.Row == TjaRow.Notes).ToList();
        var places = added.Where(static item => item.Row is not (TjaRow.Notes or TjaRow.GoGo or TjaRow.Other)).Select(static item => (item.Row, item.Start)).ToHashSet();
        var next = 0;
        foreach (var item in Items)
            if (item.Row == TjaRow.Notes)
            {
                while (next < notes.Count && notes[next].End < item.Start) next++;
                if (next < notes.Count && notes[next].Start <= item.End) removed.Add(item);
            }
            else if (places.Contains((item.Row, item.Start))
                || (item.Row == TjaRow.GoGo && added.Exists(other => other.Row == TjaRow.GoGo && other.Start < item.End && item.Start < other.End)))
                removed.Add(item);

        var needed = added.Aggregate(TjaBeat.Zero, static (most, item) => TjaBeat.Max(most, item.End));
        if (needed > End || (needed == End && (Bars.IsEmpty || notes.Exists(item => item.End == needed))))
        {
            var bar = BarAt(needed);
            var count = ((bar.End - End) / bar.Length).Numerator;
            return new TjaTimeline(Document.Extended(Chart, checked((int)count)), Chart, Route).Edit(removed, added);
        }

        var document = Document;
        var edits = new Dictionary<int, MeasureEdit>();
        foreach (var item in removed.Where(static item => item.Row == TjaRow.Notes))
        {
            dropNote(item.Start, static symbol => symbol != '8');
            if (item.Length > 0) dropNote(item.End, item.Value == "9" ? static symbol => symbol is '8' or '9' : static symbol => symbol == '8');
        }
        foreach (var item in notes)
        {
            putNote(item.Start, item.Value[0], item.Hits);
            if (item.IsLong && item.Length > 0) putNote(item.End, '8', 0);
        }
        var meters = false;
        foreach (var item in removed.Where(static item => item.Row != TjaRow.Notes))
            if (item.Row == TjaRow.Meter) meters = true;
            else if (item.Row == TjaRow.GoGo)
            {
                // A repeated one inside the range changes nothing, until the first is gone.
                foreach (var start in _lines.Where(raw => raw.Command == "#GOGOSTART" && raw.Beat >= item.Start && (raw.Beat < item.End || raw.Beat == item.Start)).ToList())
                    changeLine(start.Beat, item.Row, start.Command, null);
                changeLine(item.End, item.Row, "#GOGOEND", null);
            }
            // Changed in place when another takes it: its comment and its order stay.
            else if (!places.Contains((item.Row, item.Start)))
                changeLine(item.Start, item.Row, null, null, item.Value);
        foreach (var item in added.Where(static item => item.Row != TjaRow.Notes))
            if (item.Row == TjaRow.Meter) meters = true;
            else if (item.Row == TjaRow.GoGo)
            {
                addLine(item.Start, item.Row, "#GOGOSTART");
                addLine(item.End, item.Row, "#GOGOEND");
            }
            else if (item.Row == TjaRow.Other || !changeLine(item.Start, item.Row, null, write(item)))
            {
                if (item is { Row: TjaRow.Tempo, Start.Numerator: 0 }) document = document.WithHeader(Chart, "BPM", item.Value);
                else addLine(item.Start, item.Row, write(item));
            }
        if (edits.Count > 0)
        {
            var measures = document.Charts[Chart].Measures.ToBuilder();
            foreach (var (index, changed) in edits)
            {
                var before = new TjaMeasure([], changed.Lines.TakeWhile(static line => line?.Command != "#BRANCHSTART").OfType<TjaLine>());
                measures[index] = changed.Added.Aggregate(new TjaMeasure(changed.Notes.Values, [.. changed.Common.Aggregate(before, static (lines, line) => lines.WithCommand(line)).Lines,
                    .. changed.Lines.SkipWhile(static line => line?.Command != "#BRANCHSTART").OfType<TjaLine>()], measures[index].Tail), static (measure, line) => measure.WithCommand(line));
            }
            document = document.WithMeasures(Chart, measures);
        }
        var edited = new TjaTimeline(document, Chart, Route);
        return !meters ? edited : edited.withMeters([.. Items.Where(item => item.Row == TjaRow.Meter && !removed.Contains(item))
            .Concat(added.Where(static item => item.Row == TjaRow.Meter)).OrderBy(static item => item.Start)]);

        MeasureEdit edit(int measure)
        {
            if (edits.TryGetValue(measure, out var open)) return open;
            var source = Document.Charts[Chart].Measures[measure];
            return edits[measure] = new(source.Notes.ToDictionary(static note => note.Position), [.. source.Lines.Select(static line => (TjaLine?)line)], [], []);
        }

        void dropNote(TjaBeat beat, Func<char, bool> which)
        {
            if (beat >= End) return;
            var (measure, position) = place(beat);
            var open = edit(measure).Notes;
            if (open.TryGetValue(position, out var note) && which(note.Symbol)) open.Remove(position);
        }

        void putNote(TjaBeat beat, char symbol, int hits)
        {
            var (measure, position) = place(beat);
            edit(measure).Notes[position] = new(position, symbol, hits);
        }

        void addLine(TjaBeat beat, TjaRow row, string text)
        {
            // Where routes part, these are a route's own; the others are for all of them, in front of the branch.
            if (row is not (TjaRow.Scroll or TjaRow.Delay or TjaRow.GoGo) && !text.StartsWith("#LEVELHOLD", StringComparison.OrdinalIgnoreCase) && _branchStarts.FindIndex(branch => branch.Beat == beat) is >= 0 and var at)
            {
                edit(_branchStarts[at].Measure).Common.Add(new(default, text));
                return;
            }
            var (measure, position) = place(beat);
            edit(measure).Added.Add(new(position, text));
        }

        // The row's lines at a place, or the one command's: gone, or the last of them changed to a text and the others gone.
        bool changeLine(TjaBeat beat, TjaRow row, string? command, string? text, string? value = null)
        {
            var found = false;
            foreach (var raw in _lines.Where(raw => raw.Beat == beat && raw.Row == row && (command is null || raw.Command == command)
                && (value is null || raw.Value == value)).Reverse())
            {
                // ponytail: what is written after the last comma, before #END, stays; nothing plays there.
                if (raw.Measure >= Document.Charts[Chart].Measures.Length || edit(raw.Measure).Lines[raw.Index] is not { } old) continue;
                var comment = row == TjaRow.Comment ? -1 : old.Text.IndexOf("//", StringComparison.Ordinal);
                edit(raw.Measure).Lines[raw.Index] = found || text is null ? null : old with { Text = comment < 0 ? text : $"{text} {old.Text[comment..]}" };
                found = true;
            }
            return found;
        }
    }

    private sealed record MeasureEdit(Dictionary<TjaPosition, TjaNote> Notes, List<TjaLine?> Lines, List<TjaLine> Added, List<TjaLine> Common);

    private (int Measure, TjaPosition Position) place(TjaBeat beat)
    {
        // The chart's end is its last measure's: a command there needs no measure more.
        var bar = beat == End ? Bars[^1] : BarAt(beat);
        var at = (beat - bar.Start) / bar.Length;
        return (bar.Measure, new(at.Numerator, at.Denominator));
    }

    // Everything where it is in time, in measures of other lengths. A meter that no longer falls on a bar line starts at the next.
    private TjaTimeline withMeters(ImmutableArray<TjaItem> meters)
    {
        if (HasBranches) return withBranchedMeters(meters);
        var old = Document.Charts[Chart].Measures;
        var measures = new List<TjaMeasure>();
        TjaBeat start = 0, length = 4;
        var (next, note, line, value) = (0, 0, 0, "4/4");
        while (start < End)
        {
            var before = length;
            for (; next < meters.Length && meters[next].Start <= start; next++)
                if (TryMeter(meters[next].Value, out var beats)) (length, value) = (beats, meters[next].Value);
            var end = start + length;
            var notes = new List<TjaNote>();
            for (; note < _notes.Count && _notes[note].Beat < end; note++) notes.Add(new(position(_notes[note].Beat), _notes[note].Symbol, _notes[note].Hits));
            var lines = new List<TjaLine>();
            string? meter = null; // as it was written, comment included
            for (; line < _lines.Count && (_lines[line].Beat < end || end >= End); line++)
            {
                var raw = _lines[line];
                if (raw.Measure >= old.Length) continue;
                var text = old[raw.Measure].Lines[raw.Index].Text;
                if (raw.Row != TjaRow.Meter) lines.Add(new(position(raw.Beat), text));
                else if (raw.Value == value) meter = text;
            }
            var measure = new TjaMeasure(notes, lines, measures.Count < old.Length ? old[measures.Count].Tail : "");
            if (length != before || ((start > 0 || meter is not null) && meters.Any(item => item.Start == start)))
                measure = measure.WithCommand(new(default, meter ?? "#MEASURE " + value));
            // The same as before: its text stays.
            measures.Add(measures.Count < old.Length && old[measures.Count] is var same && same.Notes.SequenceEqual(measure.Notes)
                && same.Lines.Where(static each => each.Text.Trim().Length > 0).SequenceEqual(measure.Lines) ? same : measure);
            start = end;

            TjaPosition position(TjaBeat beat)
            {
                var at = (beat - start) / length;
                return new(at.Numerator, at.Denominator);
            }
        }
        return new(Document.WithMeasures(Chart, measures), Chart, Route);
    }

    // Each route's bars between the same lines; a branch has to start and end on one of them.
    private TjaTimeline withBranchedMeters(ImmutableArray<TjaItem> meters)
    {
        var branches = TjaBranches.Read(Document, Chart);
        var normal = Route == "#N" ? this : new(Document, Chart);
        if (branches is null || branches.Bars.Length != normal.Bars.Length
            || ((string[])["#E", "#M"]).Any(route => !new TjaTimeline(Document, Chart, route).Bars.Select(static bar => bar.Length).SequenceEqual(normal.Bars.Select(static bar => bar.Length))))
            throw new InvalidOperationException("The routes of a branch have measures of their own: their time signatures cannot be changed here.");
        TjaBeat beatOf(int bar) => bar < normal.Bars.Length ? normal.Bars[bar].Start : normal.End;
        var bars = ImmutableArray.CreateBuilder<TjaBranches.Bar>();
        var made = new List<TjaBranch>();
        var (at, length, next, value) = (0, (TjaBeat)4, 0, "4/4");
        foreach (var branch in branches.Items)
        {
            section(branch.Start, false);
            var start = bars.Count;
            section(branch.End, true);
            made.Add(branch with { Start = start, End = bars.Count });
        }
        section(branches.Bars.Length, false);
        return new(branches.Write(bars.ToImmutable(), made), Chart, Route);

        void section(int until, bool branched)
        {
            var first = at;
            for (var start = beatOf(at); start < beatOf(until);)
            {
                var before = length;
                for (; next < meters.Length && meters[next].Start <= start; next++)
                    if (TryMeter(meters[next].Value, out var beats)) (length, value) = (beats, meters[next].Value);
                var (from, end) = (start, start + length);
                if (end > beatOf(until) && until < branches.Bars.Length)
                    throw new InvalidOperationException("With this time signature a branch would not start or end on a measure line.");
                var stated = length != before || meters.Any(item => item.Start == from && from > 0) || (from == 0 && branches.Bars[0].Normal.Lines.Any(static line => line.Command == "#MEASURE"));
                // Where routes part, each starts from the measures before the branch.
                bars.Add(new(measure(static bar => bar.Normal)!, branched ? measure(static bar => bar.Expert) : null, branched ? measure(static bar => bar.Master) : null,
                    at < branches.Bars.Length && beatOf(at) == from ? [.. branches.Bars[at].Before.Where(static line => line.Command != "#MEASURE")] : []));
                while (at < until && beatOf(at + 1) <= end) at++;
                if (at > 0 && beatOf(at) == end && branches.Bars[at - 1].After is { } after) bars[^1] = bars[^1] with { After = after };
                start = end;

                TjaMeasure? measure(Func<TjaBranches.Bar, TjaMeasure?> route)
                {
                    var notes = new List<TjaNote>();
                    var lines = new List<TjaLine>();
                    TjaMeasure? same = null;
                    for (var index = Math.Max(first, at - 1); index < until && beatOf(index) < end; index++)
                    {
                        var source = route(branches.Bars[index])!;
                        if (beatOf(index) == from && beatOf(index + 1) == end) same = source;
                        foreach (var note in source.Notes)
                            if (beatOf(index) + normal.Bars[index].Length * TjaTimeline.at(note.Position) is var beat && beat >= from && beat < end) notes.Add(note with { Position = position(beat) });
                        foreach (var line in source.Lines)
                            if (beatOf(index) + normal.Bars[index].Length * TjaTimeline.at(line.Position) is var beat && beat >= from && beat < end && line.Command != "#MEASURE") lines.Add(line with { Position = position(beat) });
                    }
                    var split = new TjaMeasure(notes, lines, same?.Tail ?? "");
                    if (stated) split = split.WithCommand(new(default, "#MEASURE " + value));
                    return same is not null && same.Notes.SequenceEqual(split.Notes) && same.Lines.SequenceEqual(split.Lines) ? same : split;

                    TjaPosition position(TjaBeat beat)
                    {
                        var place = (beat - from) / (end - from);
                        return new(place.Numerator, place.Denominator);
                    }
                }
            }
            at = until;
        }
    }

    private ImmutableArray<TjaItem> items(string bpm)
    {
        var all = new List<TjaItem>();
        TjaItem? open = null;
        foreach (var (beat, symbol, hits) in _notes)
        {
            // As the player reads them: another long note, or a '9' in a kusudama, ends one as an '8' does.
            var closes = symbol == '8' || (symbol == '9' && open?.Value == "9");
            if (open is not null && (closes || TjaItem.IsLongSymbol(symbol)))
            {
                all.Add(open with { Length = beat - open.Start });
                open = null;
            }
            if (closes) continue;
            var item = new TjaItem(TjaRow.Notes, beat, symbol.ToString(), default, hits);
            if (TjaItem.IsLongSymbol(symbol)) open = item;
            else all.Add(item);
        }
        if (open is not null) all.Add(open with { Length = End - open.Start });

        TjaBeat? goGo = null;
        foreach (var raw in _lines)
            if (raw.Command == "#GOGOSTART") goGo ??= raw.Beat;
            else if (raw.Command != "#GOGOEND")
            {
                // Before #END nothing plays, and Edit leaves it alone.
                if (raw.Measure < Document.Charts[Chart].Measures.Length) all.Add(new(raw.Row, raw.Beat, raw.Value));
            }
            else if (goGo is { } start)
            {
                all.Add(new(TjaRow.GoGo, start, "", raw.Beat - start));
                goGo = null;
            }
        if (goGo is { } unended) all.Add(new(TjaRow.GoGo, unended, "", End - unended));

        if (!all.Exists(static item => item is { Row: TjaRow.Tempo, Start.Numerator: 0 })) all.Add(new(TjaRow.Tempo, 0, bpm));
        if (!all.Exists(static item => item is { Row: TjaRow.Meter, Start.Numerator: 0 })) all.Add(new(TjaRow.Meter, 0, "4/4"));
        return [.. all.OrderBy(static item => item.Start).ThenBy(static item => item.Row)];
    }

    private int search(Func<Pace, double, bool> before, double value)
    {
        var (low, high) = (-1, _paces.Count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (before(_paces[middle], value)) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    private static TjaBeat at(TjaPosition position) => new(position.Index, position.Count);

    // A negative tempo runs forward all the same: it turns the scroll, not the time.
    private static double? secondsPerBeat(string bpm) =>
        double.TryParse(bpm, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value != 0 ? 60 / Math.Abs(value) : null;

    internal static bool TryMeter(string value, out TjaBeat beats)
    {
        beats = 4;
        var parts = value.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var count)
            || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var unit)
            || count is 0 or int.MinValue || unit is 0 or int.MinValue)
            return false;
        beats = new(4L * Math.Abs(count), Math.Abs(unit));
        return true;
    }

    // Null: nothing an editor shows (an empty line, the branches' own markers).
    internal static TjaRow? RowOf(TjaLine line) => line.Command switch
    {
        "" => line.Text.AsSpan().TrimStart().StartsWith("//") ? TjaRow.Comment : null,
        "#BPMCHANGE" => TjaRow.Tempo,
        "#MEASURE" => TjaRow.Meter,
        "#SCROLL" => TjaRow.Scroll,
        "#BARLINEON" or "#BARLINEOFF" => TjaRow.BarLine,
        "#GOGOSTART" or "#GOGOEND" => TjaRow.GoGo,
        "#LYRIC" => TjaRow.Lyric,
        "#NMSCROLL" or "#HBSCROLL" or "#BMSCROLL" => TjaRow.ScrollType,
        "#JPOSSCROLL" => TjaRow.JudgeMove,
        "#SUDDEN" => TjaRow.Sudden,
        "#DELAY" => TjaRow.Delay,
        "#BRANCHSTART" or "#BRANCHEND" or "#N" or "#E" or "#M" => null,
        _ => TjaRow.Other,
    };

    private static string valueOf(TjaLine line, TjaRow row)
    {
        if (row == TjaRow.Comment) return line.Text.TrimStart()[2..];
        var text = TjaMetadataReader.StripComment(line.Text).Trim();
        return row switch
        {
            TjaRow.BarLine => line.Command[8..],
            TjaRow.ScrollType => line.Command[1..3],
            TjaRow.Other => text,
            _ => text[line.Command.Length..].Trim(),
        };
    }

    private static string write(TjaItem item) => item.Row switch
    {
        TjaRow.Tempo => "#BPMCHANGE " + item.Value,
        TjaRow.Scroll => "#SCROLL " + item.Value,
        TjaRow.BarLine => "#BARLINE" + item.Value,
        TjaRow.Lyric => "#LYRIC " + item.Value,
        TjaRow.Comment => "//" + item.Value,
        TjaRow.ScrollType => $"#{item.Value}SCROLL",
        TjaRow.JudgeMove => "#JPOSSCROLL " + item.Value,
        TjaRow.Sudden => "#SUDDEN " + item.Value,
        TjaRow.Delay => "#DELAY " + item.Value,
        TjaRow.Other => item.Value,
        _ => throw new ArgumentException($"{item.Row} is not one command.", nameof(item)),
    };
}
