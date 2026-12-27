using System.Collections.Immutable;

namespace Waddamburo.Providers.Tja;

/// <summary>A stretch of bars with three routes. <see cref="Ended"/>: by a #BRANCHEND, else by the next branch or the chart's end.</summary>
/// <param name="Start">The first bar.</param>
/// <param name="End">The bar after the last.</param>
/// <param name="Ended">Whether the file says where it ends.</param>
/// <param name="Condition">What follows #BRANCHSTART ("p, 70, 80"), a comment too.</param>
public sealed record TjaBranch(int Start, int End, bool Ended, string Condition);

/// <summary>
/// A chart's bars, each once with its routes beside each other, and which of them branch: to make, move and take away
/// branches. Bars nobody touches keep their text.
/// </summary>
public sealed class TjaBranches
{
    private static readonly string[] Routes = ["#N", "#E", "#M"];

    /// <summary>One bar without the branches' own markers.</summary>
    // Before: commands in front of its #BRANCHSTART. After: each route's commands after the bar, where the route's lines
    // end with it (a #GOGOEND before #E).
    internal sealed record Bar(TjaMeasure Normal, TjaMeasure? Expert, TjaMeasure? Master, ImmutableArray<TjaLine> Before, TjaLine[]?[]? After = null);

    private readonly TjaDocument _document;
    private readonly int _chart;

    private readonly ImmutableArray<TjaLine> _closing; // after the last bar and its #BRANCHEND

    private TjaBranches(TjaDocument document, int chart, ImmutableArray<Bar> bars, ImmutableArray<TjaBranch> branches, ImmutableArray<TjaLine> closing) =>
        (_document, _chart, Bars, Items, _closing) = (document, chart, bars, branches, closing);

    internal ImmutableArray<Bar> Bars { get; }

    public ImmutableArray<TjaBranch> Items { get; }

    /// <summary>Null when the routes are written in a way this cannot put back: one missing, out of order, of another length.</summary>
    public static TjaBranches? Read(TjaDocument document, int chart)
    {
        var (measures, closing) = (document.Charts[chart].Measures, document.Charts[chart].Closing);
        var bars = ImmutableArray.CreateBuilder<Bar>();
        var branches = ImmutableArray.CreateBuilder<TjaBranch>();
        string? condition = null;
        var before = ImmutableArray<TjaLine>.Empty;
        List<TjaMeasure>[] routes = [[], [], []];
        var after = new TjaLine[]?[3];
        var rest = ImmutableArray<TjaLine>.Empty;
        var route = -1; // -1: outside, or before the first #N
        for (var index = 0; index <= measures.Length; index++)
        {
            var measure = index < measures.Length ? measures[index] : closing;
            var bare = ImmutableArray.CreateBuilder<TjaLine>();
            var ahead = ImmutableArray<TjaLine>.Empty;
            void take()
            {
                after[route] = [.. bare];
                bare.Clear();
            }
            foreach (var line in measure.Lines)
            {
                switch (line.Command)
                {
                    case "#BRANCHSTART" or "#BRANCHEND" or "#N" or "#E" or "#M" when line.Position.Index != 0:
                        return null;
                    case "#BRANCHSTART":
                        if (condition is not null && !close(ended: false)) return null;
                        // Straight after another branch these are its last route's, but they count from here for all.
                        ahead = bare.ToImmutable();
                        bare.Clear();
                        condition = argument(line);
                        break;
                    case "#BRANCHEND":
                        if (condition is null) break; // one too many does nothing
                        if (route == 2) take();
                        if (!close(ended: true)) return null;
                        break;
                    case "#N" or "#E" or "#M" when condition is not null:
                        if (Array.IndexOf(Routes, line.Command) != route + 1) return null;
                        // Between #BRANCHSTART and #N: the first route's.
                        if (route >= 0) take();
                        route++;
                        break;
                    default:
                        bare.Add(line);
                        break;
                }
            }
            rest = bare.ToImmutable();
            if (condition is not null && route < 0) return null;
            if (ahead.Length > 0 || (condition is not null && route == 0 && routes[0].Count == 0)) before = ahead;
            if (index == measures.Length) break;
            var kept = bare.Count == measure.Lines.Length ? measure : new TjaMeasure(measure.Notes, bare, measure.Tail);
            if (condition is null) bars.Add(new(kept, null, null, []));
            else routes[route].Add(kept);
        }
        return condition is not null && !close(ended: false) ? null : new(document, chart, bars.ToImmutable(), branches.ToImmutable(), rest);

        bool close(bool ended)
        {
            if (route != 2 || routes[0].Count == 0 || routes[1].Count != routes[0].Count || routes[2].Count != routes[0].Count) return false;
            branches.Add(new(bars.Count, bars.Count + routes[0].Count, ended, condition!));
            for (var index = 0; index < routes[0].Count; index++) bars.Add(new(routes[0][index], routes[1][index], routes[2][index], index == 0 ? before : [], index == routes[0].Count - 1 ? after : null));
            after = new TjaLine[]?[3];
            foreach (var measures in routes) measures.Clear();
            (route, condition, before) = (-1, null, []);
            return true;
        }
    }

    /// <summary>
    /// The chart with these branches. A bar that joins one starts its other routes with its own commands and no notes; one
    /// that leaves keeps what was on #N.
    /// </summary>
    /// <exception cref="ArgumentException">They overlap or reach over the chart's end.</exception>
    public TjaDocument With(IEnumerable<TjaBranch> branches) => Write(Bars, branches);

    internal TjaDocument Write(ImmutableArray<Bar> bars, IEnumerable<TjaBranch> branches)
    {
        var ordered = branches.OrderBy(static branch => branch.Start).ToArray();
        for (var index = 0; index < ordered.Length; index++)
            if (ordered[index].Start < 0 || ordered[index].End <= ordered[index].Start || ordered[index].End > bars.Length || (index > 0 && ordered[index - 1].End > ordered[index].Start))
                throw new ArgumentException("A branch would lie over another, or over the chart's end.", nameof(branches));
        var chart = _document.Charts[_chart];
        var measures = new List<TjaMeasure>();
        var (at, end) = (0, false);
        TjaLine[] pending = []; // what the bar just written has after it
        foreach (var branch in ordered)
        {
            common(branch.Start);
            for (var route = 0; route < Routes.Length; route++)
                for (var index = branch.Start; index < branch.End; index++)
                {
                    var bar = bars[index];
                    var measure = route switch { 0 => bar.Normal, 1 => bar.Expert ?? commands(bar.Normal), _ => bar.Master ?? commands(bar.Normal) };
                    var marks = new List<TjaLine>();
                    var blank = 0;
                    if (index == branch.Start)
                    {
                        if (route == 0)
                        {
                            // Empty lines stay in front of the branch.
                            blank = measure.Lines.TakeWhile(static line => line.Command.Length == 0 && line.Position.Index == 0).Count();
                            if (end) marks.Add(new(default, "#BRANCHEND"));
                            end = false;
                            marks.AddRange([.. measure.Lines[..blank], .. bar.Before, new(default, "#BRANCHSTART " + branch.Condition)]);
                        }
                        marks.Add(new(default, Routes[route]));
                    }
                    write(measure, marks, blank, bar.After?[bar.Expert is null ? 0 : route]);
                }
            (at, end) = (branch.End, branch.Ended);
            // Without its end the bars after it would be its last route's.
            if (!end && at < bars.Length && !ordered.Any(next => next.Start == at)) end = true;
        }
        common(bars.Length);
        var last = new TjaMeasure(chart.Closing.Notes, [.. pending, .. end ? new TjaLine[] { new(default, "#BRANCHEND") } : [], .. _closing], chart.Closing.Tail);
        // What is as it was keeps its text: also where an empty line or a comment was in front of a marker.
        var old = chart.Measures.ToLookup(key);
        for (var index = 0; index < measures.Count; index++)
            if (measures[index] is { Source: null } made && old[key(made)].FirstOrDefault(measure => !measure.Continues && same(measure, made)) is { } there) measures[index] = there;
        return _document.WithMeasures(_chart, measures, same(chart.Closing, last) ? null : last);

        static (int, int, TjaNote) key(TjaMeasure measure) => (measure.Notes.Length, measure.Lines.Length, measure.Notes.IsEmpty ? default : measure.Notes[0]);

        static bool same(TjaMeasure one, TjaMeasure other) => one.Tail == other.Tail && one.Notes.SequenceEqual(other.Notes)
            && one.Lines.Where(static line => line.Command.Length > 0).SequenceEqual(other.Lines.Where(static line => line.Command.Length > 0))
            && one.Lines.Where(static line => line.Command.Length == 0).SequenceEqual(other.Lines.Where(static line => line.Command.Length == 0));

        void common(int until)
        {
            for (; at < until; at++)
            {
                List<TjaLine> marks = [.. end ? new TjaLine[] { new(default, "#BRANCHEND") } : [], .. bars[at].Before];
                end = false;
                write(bars[at].Normal, marks, 0, bars[at].After?[0]);
            }
        }

        void write(TjaMeasure measure, List<TjaLine> marks, int skipped, TjaLine[]? after)
        {
            measures.Add(pending.Length + marks.Count == 0 ? measure : new(measure.Notes, [.. pending, .. marks, .. measure.Lines[skipped..]], measure.Tail));
            pending = after ?? [];
        }
    }

    // A new route: the same tempo, measures and speeds, nothing to hit.
    private static TjaMeasure commands(TjaMeasure measure) =>
        new([], measure.Lines.Where(static line => line.Command is not ("" or "#LEVELHOLD" or "#SECTION")));

    private static string argument(TjaLine line)
    {
        var text = line.Text.Trim();
        return text[line.Command.Length..].Trim();
    }
}
