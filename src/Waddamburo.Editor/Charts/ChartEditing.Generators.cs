using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

public enum JudgeMotionKind { OneWay, RoundTrip, Shake, Ellipse, Bounce, Zigzag, Polygon, Waypoints }

public enum JudgeEasing { Linear, EaseIn, EaseOut, EaseInOut, EaseOutIn }

/// <summary>A path of the judgement circle over a range, from where it is: pixels to the right and down.</summary>
public sealed record JudgeMotion(JudgeMotionKind Kind)
{
    public double X { get; init; } = 100;
    public double Y { get; init; }
    public JudgeEasing Easing { get; init; } = JudgeEasing.EaseOut;
    public double Strength { get; init; } = 1;
    /// <summary>Round trips, shakes, orbits or jumps.</summary>
    public int Cycles { get; init; } = 1;
    /// <summary>A round trip's way back.</summary>
    public JudgeEasing BackEasing { get; init; } = JudgeEasing.EaseOut;
    public double BackStrength { get; init; } = 1;
    /// <summary>How much of a round trip is its way out.</summary>
    public double Outbound { get; init; } = .5;
    /// <summary>A jump's height, or a zigzag's distance to each side.</summary>
    public double Height { get; init; } = 100;
    /// <summary>0: every cycle as large; more: they get smaller towards the end.</summary>
    public double Damping { get; init; }
    /// <summary>Where on an ellipse it starts, or how a polygon is turned, in degrees.</summary>
    public double Angle { get; init; }
    public bool Clockwise { get; init; } = true;
    public bool Triangle { get; init; }
    public bool Smooth { get; init; }
    public bool EachCycle { get; init; }
    public bool WholePixels { get; init; }
    public IReadOnlyList<(double Percent, double X, double Y)> Points { get; init; } = [(0, 0, 0), (100, 100, 0)];

    /// <summary>The place at a share of the range's beats.</summary>
    public (double X, double Y) At(double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (Kind == JudgeMotionKind.RoundTrip)
        {
            var (trip, outbound) = (t * Cycles % 1, Math.Clamp(Outbound, .001, .999));
            if (t >= 1) return (0, 0);
            var way = trip < outbound ? Ease(Easing, trip / outbound, Strength) : 1 - Ease(BackEasing, (trip - outbound) / (1 - outbound), BackStrength);
            return (X * way, Y * way);
        }
        if (Kind == JudgeMotionKind.Waypoints)
        {
            for (var index = 1; index < Points.Count; index++)
            {
                var (before, after) = (Points[index - 1], Points[index]);
                if (t * 100 > after.Percent && index + 1 < Points.Count) continue;
                var way = Ease(Easing, (t * 100 - before.Percent) / Math.Max(1e-9, after.Percent - before.Percent), Strength);
                return (before.X + (after.X - before.X) * way, before.Y + (after.Y - before.Y) * way);
            }
            return (0, 0);
        }
        if (EachCycle && t < 1) t = (Math.Floor(t * Cycles) + Ease(Easing, t * Cycles % 1, Strength)) / Cycles;
        else t = Ease(Easing, t, Strength);
        var fading = Math.Pow(1 - t, Damping);
        var wave = Smooth || Kind != JudgeMotionKind.Zigzag ? Math.Sin(2 * Math.PI * Cycles * t) : 2 / Math.PI * Math.Asin(Math.Sin(2 * Math.PI * Cycles * t));
        switch (Kind)
        {
            case JudgeMotionKind.Shake:
                return (X * wave * fading, Y * wave * fading);
            case JudgeMotionKind.Bounce:
                return (X * t, Y * t - Math.Abs(Math.Sin(Math.PI * Cycles * t)) * Height * fading);
            case JudgeMotionKind.Zigzag:
                var length = Math.Sqrt(X * X + Y * Y);
                var (across, down) = length > 0 ? (X / length, Y / length) : (1, 0);
                var side = wave * Height * fading * (Clockwise ? 1 : -1);
                return (X * t - down * side, Y * t + across * side);
            case JudgeMotionKind.Ellipse:
                var start = Angle * Math.PI / 180;
                var angle = start + 2 * Math.PI * Cycles * t * (Clockwise ? 1 : -1);
                return (X * (Math.Cos(angle) - Math.Cos(start)), Y * (Math.Sin(angle) - Math.Sin(start)));
            case JudgeMotionKind.Polygon:
                var corners = this.corners();
                var (distance, index) = (t >= 1 ? 0 : t * Cycles % 1, 0);
                while (index < corners.Length - 2 && distance > corners[index + 1].At) index++;
                var part = Math.Clamp((distance - corners[index].At) / Math.Max(1e-9, corners[index + 1].At - corners[index].At), 0, 1);
                return (corners[index].X + (corners[index + 1].X - corners[index].X) * part, corners[index].Y + (corners[index + 1].Y - corners[index].Y) * part);
            default:
                return (X * t, Y * t);
        }
    }

    /// <summary>Places it has to pass exactly, whatever the grid: turning points and corners.</summary>
    public IEnumerable<double> Turns()
    {
        IEnumerable<double> turns = Kind switch
        {
            JudgeMotionKind.RoundTrip => Enumerable.Range(0, Cycles).SelectMany(cycle => new[] { (double)cycle, cycle + Outbound }),
            JudgeMotionKind.Shake or JudgeMotionKind.Zigzag => Enumerable.Range(0, Cycles * 4).Select(static quarter => quarter / 4d),
            JudgeMotionKind.Bounce => Enumerable.Range(0, Cycles).Select(static jump => (double)jump),
            JudgeMotionKind.Polygon => Enumerable.Range(0, Cycles).SelectMany(cycle => corners().Select(corner => cycle + corner.At)),
            JudgeMotionKind.Waypoints => Points.Select(static point => point.Percent / 100),
            _ => [],
        };
        if (Kind == JudgeMotionKind.Waypoints) return turns;
        return Kind == JudgeMotionKind.RoundTrip ? turns.Select(at => at / Cycles)
            : EachCycle ? turns.Select(at => (Math.Floor(at) + Back(Easing, at % 1, Strength)) / Cycles) : turns.Select(at => Back(Easing, at / Cycles, Strength));
    }

    // In the order they are passed, with the share of the way there.
    private (double X, double Y, double At)[] corners()
    {
        List<(double X, double Y)> places = Triangle ? [(0, 0), (X, 0), (X / 2, Y), (0, 0)] : [(0, 0), (X, 0), (X, Y), (0, Y), (0, 0)];
        if (!Clockwise) places.Reverse();
        var (sine, cosine) = Math.SinCos(Angle * Math.PI / 180);
        places = [.. places.Select(place => (place.X * cosine - place.Y * sine, place.X * sine + place.Y * cosine))];
        var lengths = places.Skip(1).Zip(places, static (to, from) => Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y))).ToArray();
        var (all, sum) = (Math.Max(1e-9, lengths.Sum()), 0d);
        return [.. places.Select((place, index) => (place.X, place.Y, (sum += index == 0 ? 0 : lengths[index - 1]) / all))];
    }

    public static double Ease(JudgeEasing easing, double t, double strength)
    {
        t = Math.Clamp(t, 0, 1);
        var power = 1 + strength;
        return easing switch
        {
            JudgeEasing.EaseIn => Math.Pow(t, power),
            JudgeEasing.EaseOut => 1 - Math.Pow(1 - t, power),
            JudgeEasing.EaseInOut => t < .5 ? .5 * Math.Pow(2 * t, power) : 1 - .5 * Math.Pow(2 * (1 - t), power),
            JudgeEasing.EaseOutIn => t < .5 ? .5 * (1 - Math.Pow(1 - 2 * t, power)) : .5 + .5 * Math.Pow(2 * t - 1, power),
            _ => t,
        };
    }

    // When an eased way is that far.
    private static double Back(JudgeEasing easing, double way, double strength) => Ease(easing, way, 1 / (1 + strength) - 1);
}

/// <summary>Bar lines as an effect. The speeds: null leaves the scroll speed alone.</summary>
public sealed record BarLineEffect(double PerSecond, (double From, double To)? Scroll, bool HideAtNotes);

// Tools that write many items at once. Each gives the reason when it cannot, else null.
public sealed partial class ChartEditing
{
    /// <summary>The range's time becomes a #DELAY: notes after it are hit when they were, without the beats in between.</summary>
    public string? RangeToDelay(bool mergeBars, bool apply)
    {
        if (FullRange is not var (start, end) || start < 0) return "Select a range first.";
        if (Timeline.HasBranches) return "Charts with branches cannot be converted.";
        var delays = Timeline.Items.Where(item => item.Row == TjaRow.Delay && item.Start >= start && item.Start <= end).ToArray();
        if (delays.Any(static item => (Number(item.Value) ?? 0) < 0)) return "There is a negative DELAY in the range.";
        foreach (var item in Timeline.Items)
        {
            if (item.Row == TjaRow.Notes && item.Start >= start && item.Start < end) return "There is a note in the range, or at its left edge.";
            if (item.Row == TjaRow.Notes && item.Length > 0 && item.End >= start && item.End < end) return "A drumroll or balloon ends in the range.";
            if (item.Row is not (TjaRow.Notes or TjaRow.Tempo or TjaRow.Meter or TjaRow.Delay)
                && ((item.Start >= start && item.Start <= end) || (item.Row == TjaRow.GoGo && item.Start < start && item.End >= start && item.End <= end)))
                return $"An event in the range or at its edges would lose its time: {RowName(item.Row)}.";
        }
        var gone = end - start;
        // What is at the start comes after its own delay already.
        var seconds = Timeline.TimeAt(end.Value) - Timeline.TimeAt(start.Value) + (double)(delays.Where(item => item.Start == start).Sum(static item => Number(item.Value)) ?? 0);
        if (!apply) return null;
        TjaBeat moved(TjaBeat beat) => beat < start ? beat : beat < end ? start : beat - gone;

        var (first, last) = (Timeline.BarAt(start), Timeline.BarAt(end));
        var after = last.Start == end ? end : last.End;
        var remove = new List<TjaItem>();
        var add = new List<TjaItem>();
        foreach (var item in Timeline.Items)
            if (item.Row == TjaRow.Meter ? item.Start >= first.Start && item.Start > 0 : item.Start >= start || item.End >= end)
            {
                remove.Add(item);
                if ((item.Row == TjaRow.Meter && item.Start < after) || (item.Row is TjaRow.Tempo or TjaRow.Delay && item.Start <= end)) continue;
                add.Add(item with { Start = moved(item.Start), Length = item.Length > 0 ? moved(item.End) - moved(item.Start) : default });
            }
        // What is left of each bar the range touches, as a bar of its own or all in one.
        var parts = Timeline.Bars.Where(bar => bar.Start >= first.Start && bar.Start < after)
            .Select(bar => (At: moved(bar.Start), Length: bar.Length - TjaBeat.Max(0, TjaBeat.Min(bar.End, end) - TjaBeat.Max(bar.Start, start)))).Where(static part => part.Length > 0).ToList();
        if (mergeBars && parts.Count > 1) parts = [(parts[0].At, parts.Aggregate(TjaBeat.Zero, static (sum, part) => sum + part.Length))];
        parts.Add((after - gone, Timeline.BarAt(after).Length));
        foreach (var (at, length) in parts) add.RemoveAll(item => item.Row == TjaRow.Meter && item.Start == at);
        add.AddRange(parts.Select(part => new TjaItem(TjaRow.Meter, part.At, meterOf(part.Length))));
        var tempo = Timeline.ValueAt(TjaRow.Tempo, end)!;
        if (start == 0 || tempo != Timeline.Items.LastOrDefault(item => item.Row == TjaRow.Tempo && item.Start < start)?.Value) add.Add(new(TjaRow.Tempo, start, tempo));
        add.Add(new(TjaRow.Delay, start, ChartValues.Number(seconds)));
        var shorter = Timeline.End - gone;
        if (!change(() => shortened(Timeline.Edit(remove, add), shorter), [], null, "Convert Range to DELAY")) return Problem;
        if (Marker > start) Marker = moved(Marker.Value);
        (Range, Cursor) = (null, start);
        return null;
    }

    private static string meterOf(TjaBeat length)
    {
        var bar = length / 4;
        var by = Math.Max(1, 4 / divisor(4, bar.Denominator));
        return $"{bar.Numerator * by}/{bar.Denominator * by}";

        static long divisor(long a, long b) => b == 0 ? a : divisor(b, a % b);
    }

    /// <summary>The range in measures so short that their lines are an effect.</summary>
    public string? MakeBarLines(BarLineEffect effect)
    {
        if (FullRange is not var (start, end)) return "Select a range first.";
        if (!(effect.PerSecond > 0) || !double.IsFinite(effect.PerSecond)) return "The density has to be above 0.";
        if (Timeline.Items.Any(item => item.Row == TjaRow.Delay && item.Start >= start && item.Start <= end)) return "Ranges with a DELAY are not supported.";
        var (first, last) = (Timeline.BarAt(start), Timeline.BarAt(end));
        var after = last.Start == end ? end : last.End;
        var added = new List<TjaItem>();
        var lines = new List<TjaBeat>();
        if (first.Start < start) added.Add(new(TjaRow.Meter, first.Start, meterOf(start - first.Start)));
        for (var at = start; at < end;)
        {
            var next = Timeline.Items.Where(item => item.Row == TjaRow.Tempo && item.Start > at && item.Start < end).Select(static item => item.Start).DefaultIfEmpty(end).Min();
            var tempo = Math.Abs((double)(Number(Timeline.ValueAt(TjaRow.Tempo, at)) ?? 120));
            var unit = Units.MinBy(unit => Math.Abs(unit - 240 * effect.PerSecond / tempo));
            var length = new TjaBeat(4, unit);
            var whole = (next - at).Floor(length);
            if (lines.Count + (whole / length).Value > 8192) return "That would be more than 8192 measures: use a shorter range or a lower density.";
            if (whole > 0) added.Add(new(TjaRow.Meter, at, $"1/{unit}"));
            for (var line = at; line < at + whole; line += length) lines.Add(line);
            if (at + whole < next)
            {
                added.Add(new(TjaRow.Meter, at + whole, meterOf(next - at - whole)));
                lines.Add(at + whole);
            }
            at = next;
        }
        if (end < after) added.Add(new(TjaRow.Meter, end, meterOf(after - end)));
        added.Add(new(TjaRow.Meter, after, meterOf(Timeline.BarAt(after).Length)));

        var notes = Timeline.Items.Where(static item => item.Row == TjaRow.Notes).SelectMany(static item => item.Length > 0 ? new[] { item.Start, item.End } : [item.Start])
            .Where(at => at >= start && at < end).ToHashSet();
        if (effect.Scroll is var (from, to))
        {
            var (firstLine, lastLine) = (lines[0], lines[^1]);
            // Notes keep the speed they had, and the lines at their place with them.
            steps(TjaRow.Scroll, at => notes.Contains(at) ? valueAt(TjaRow.Scroll, at)
                : ChartValues.Number(Math.Round(lines.Count == 1 ? from : from + (to - from) * ((at - firstLine) / (lastLine - firstLine)).Value, 6)), lines.Concat(notes));
        }
        if (effect.HideAtNotes) steps(TjaRow.BarLine, at => notes.Contains(at) ? "OFF" : valueAt(TjaRow.BarLine, at), lines);
        var old = Timeline.Items.Where(item => (item.Row == TjaRow.Meter && item.Start >= first.Start && item.Start <= after && item.Start > 0)
            || (item.Start >= start && item.Start < end && ((item.Row == TjaRow.Scroll && effect.Scroll is not null) || (item.Row == TjaRow.BarLine && effect.HideAtNotes))));
        return Edit(old, added, name: "Generate Bar Lines") ? null : Problem;

        void steps(TjaRow row, Func<TjaBeat, string> value, IEnumerable<TjaBeat> places)
        {
            var now = start > 0 ? valueAt(row, start - new TjaBeat(1, 100_000)) : valueAt(row, 0);
            foreach (var at in places.Distinct().Order())
                if (value(at) is var here && here != now) added.Add(new(row, at, now = here));
            if (now != valueAt(row, end) && !Timeline.Items.Any(item => item.Row == row && item.Start == end)) added.Add(new(row, end, valueAt(row, end)));
        }
    }

    // Measures of 1/unit that notes on usual grids still fall into evenly.
    private static readonly int[] Units = [.. Enumerable.Range(1, 40320).Where(static unit => 40320 % unit == 0)];

    /// <summary>#JPOSSCROLL commands on the grid that follow a path over the range.</summary>
    public string? MoveJudge(JudgeMotion motion)
    {
        if (FullRange is not var (start, end)) return "Select a range first.";
        if (Timeline.Items.Count(item => item.Row == TjaRow.JudgeMove && item.Start >= start && item.Start < end) is > 0 and var there)
            return $"The range has {there} JPOS commands already: undo the last generation, or choose an empty range.";
        if (motion.Cycles is < 1 or > 2048) return "The number of cycles has to be from 1 to 2048.";
        if (motion.Kind == JudgeMotionKind.Waypoints && (motion.Points.Count < 2 || motion.Points[0].Percent != 0 || motion.Points[^1].Percent != 100
            || motion.Points.Zip(motion.Points.Skip(1)).Any(static pair => !(pair.Second.Percent > pair.First.Percent))))
            return "The arrivals have to rise from 0% to 100%.";
        var places = new SortedSet<TjaBeat> { start, end };
        for (var at = Floor(start) + GridStep; at < end; at += GridStep)
        {
            if (at > start) places.Add(at);
            if (places.Count > 4096) return "That would be more than 4096 commands: use a coarser grid or a shorter range.";
        }
        // A one-way linear move needs nothing in between.
        if (motion is { Kind: JudgeMotionKind.OneWay, Easing: JudgeEasing.Linear }) places = [start, end];
        // On ticks a measure can still be written with.
        foreach (var turn in motion.Turns())
            if (start + new TjaBeat((long)Math.Round((end - start).Value * turn * 480), 480) is var at && at > start && at < end) places.Add(at);
        var added = new List<TjaItem>();
        var (x, y) = (0d, 0d);
        var steps = places.ToArray();
        for (var index = 1; index < steps.Length; index++)
        {
            var seconds = Math.Round(Timeline.TimeAt(steps[index].Value) - Timeline.TimeAt(steps[index - 1].Value), 6);
            if (seconds < .001) return "A step is shorter than 1 ms: use a coarser grid or fewer cycles.";
            var (nextX, nextY) = motion.At((steps[index] - start).Value / (end - start).Value);
            (nextX, nextY) = motion.WholePixels ? (Math.Round(nextX), Math.Round(nextY)) : (Math.Round(nextX, 6), Math.Round(nextY, 6));
            if (!double.IsFinite(nextX) || !double.IsFinite(nextY)) return "The path is not a number somewhere.";
            added.Add(new(TjaRow.JudgeMove, steps[index - 1], ChartValues.JudgeMove(seconds, Math.Round(nextX - x, 6), Math.Round(nextY - y, 6))));
            (x, y) = (nextX, nextY);
        }
        return Edit([], added, name: "Generate JPOS Motion") ? null : Problem;
    }

    // Branches

    public TjaBranches? Branches => ReferenceEquals(_branchesOf, Timeline) ? _branches : _branches = TjaBranches.Read((_branchesOf = Timeline).Document, Chart);
    private TjaBranches? _branches;
    private TjaTimeline? _branchesOf;

    /// <summary>The bar a place is in.</summary>
    public int BarIndex(TjaBeat beat) => Math.Max(0, Timeline.Bars.IndexOf(Timeline.BarAt(beat)) is >= 0 and var index ? index : Timeline.Bars.Length);

    public TjaBeat BarStart(int bar) => bar < Timeline.Bars.Length ? Timeline.Bars[bar].Start : Timeline.End;

    public bool SetBranches(IEnumerable<TjaBranch> branches, string name)
    {
        if (Branches is not { } now) return false;
        try { return Change(now.With(branches), name: name); }
        catch (ArgumentException error)
        {
            Problem = error.Message;
            return false;
        }
    }
}
