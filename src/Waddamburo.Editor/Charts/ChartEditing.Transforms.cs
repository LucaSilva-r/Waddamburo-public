using System.Globalization;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>How a scale changes what it moves.</summary>
/// <param name="ByTempo">The tempo changes instead of the beats.</param>
/// <param name="KeepTime">Beats and tempo change together: every time stays.</param>
/// <param name="KeepLength">Rolls and Go-Go keep their length (a selection's scale only).</param>
/// <param name="KeepMeter">Time signatures and #SUDDEN keep their values.</param>
/// <param name="ToGrid">Everything lands on the grid.</param>
public readonly record struct ChartScale(bool ByTempo, bool KeepTime, bool KeepLength, bool KeepMeter, bool ToGrid)
{
    public bool ChangesTempo => ByTempo || KeepTime;
}

// Making a passage longer, shorter or backwards.
public sealed partial class ChartEditing
{
    // How far beats move: a tempo's scale leaves them, and never turns them round.
    private static (long Over, long Under, TjaBeat By) beats(int over, int under, ChartScale how)
    {
        var (a, b) = how.ByTempo ? how.KeepTime ? (under, over) : (1, 1) : (over, under);
        if (how.ChangesTempo) (a, b) = (Math.Abs(a), Math.Abs(b));
        return (a, b, new(a, b));
    }

    private static bool canScale(int over, int under, ChartScale how) => under != 0 && (over != 0 || !how.ChangesTempo) && (over != under || how.ToGrid);

    /// <summary>The selected items over:under as far apart, from the first of them; a ratio below 0 puts them backwards.</summary>
    public void ScaleSelected(int over, int under, ChartScale how)
    {
        var old = _selected.ToArray();
        if (old.Length == 0 || !canScale(over, under, how)) return;
        var (_, _, by) = beats(over, under, how);
        var first = old.Min(static item => item.Start);
        var changed = old.Select(item =>
        {
            var length = how.KeepLength ? item.Length : item.Length * by.Abs;
            var start = first + (item.Start - first) * by - (by < 0 ? length : 0);
            if (how.ToGrid && start >= 0) (start, length) = (Round(start), item.Length > 0 ? TjaBeat.Max(GridStep, Round(start + length) - Round(start)) : length);
            return scaled(item, over, under, how) with { Start = start, Length = length };
        }).ToArray();
        // Backwards they went before the first: from there again.
        var shift = (how.ToGrid ? Round(first) : first) - changed.Min(static item => item.Start);
        for (var index = 0; index < changed.Length; index++)
            changed[index] = changed[index] with { Start = movable(old[index]) ? changed[index].Start + shift : old[index].Start };
        Edit(old, changed, changed, name: over == under ? "Quantize Items" : by < 0 ? "Reverse Items" : by < 1 ? "Compress Items" : "Expand Items");
    }

    /// <summary>The range over:under as long: all that is in it moves, what follows it comes along.</summary>
    public void ScaleRange(int over, int under, ChartScale how)
    {
        if (FullRange is not var (first, last) || !canScale(over, under, how)) return;
        var (a, b, by) = beats(over, under, how);
        var after = (last - first) * by.Abs;
        var (shift, back) = (after - (last - first), by < 0);
        var barred = Timeline.BarAt(first).Start == first && (Timeline.BarAt(last).Start == last || last == Timeline.End);

        TjaBeat move(TjaBeat beat)
        {
            if (beat < first) return beat;
            if (beat > last) return beat + shift;
            if (how.ToGrid) beat = TjaBeat.Max(first, TjaBeat.Min(last, Round(beat)));
            return back ? first + (last - beat) * by.Abs : first + (beat - first) * by.Abs;
        }

        var added = new List<TjaItem>();
        foreach (var row in Timeline.Items.GroupBy(static item => item.Row))
        {
            var values = row.Key is TjaRow.Tempo or TjaRow.Meter or TjaRow.Scroll or TjaRow.BarLine or TjaRow.ScrollType or TjaRow.Sudden;
            if (!values)
            {
                foreach (var item in row)
                {
                    var (start, end) = (move(item.Start), move(item.End));
                    // Backwards, what reaches out of the range stays the way it was.
                    if (start > end) (start, end) = item.Start >= first && item.End <= last ? (end, start) : (item.Start, item.Start < first ? item.End : item.End + shift);
                    if (item.Start >= first && item.Start <= last) added.Add(scaled(item, over, under, how) with { Start = start, Length = end - start });
                    else added.Add(item with { Start = start, Length = end - start });
                }
                continue;
            }
            // A value holds until the next: the range gets its own first, and what comes after it keeps its own.
            var inside = row.Where(item => item.Start >= first && item.Start < last).ToList();
            var changes = (row.Key == TjaRow.Tempo && how.ChangesTempo) || (row.Key == TjaRow.Meter && !how.KeepMeter && barred && (Math.Abs(a) != Math.Abs(b) || over * under < 0));
            var turned = back && inside.Count > 0;
            var follows = row.Any(item => item.Start == last);
            if ((changes || turned) && !inside.Exists(item => item.Start == first)) inside.Insert(0, new(row.Key, first, valueAt(row.Key, first)));
            for (var index = 0; index < inside.Count; index++)
            {
                var end = index + 1 < inside.Count ? inside[index + 1].Start : last;
                added.Add((row.Key != TjaRow.Meter || barred ? scaled(inside[index], over, under, how) : inside[index]) with { Start = back ? move(end) : move(inside[index].Start) });
            }
            if ((changes || turned) && !follows && inside.Count > 0) added.Add(inside[^1] with { Start = first + after });
            added.AddRange(row.Where(item => item.Start < first));
            added.AddRange(row.Where(item => item.Start >= last).Select(item => item with { Start = item.Start + shift }));
        }
        Edit(Timeline.Items, added, [], name: over == under ? "Quantize Range" : back ? "Reverse Range" : by < 1 ? "Compress Range" : "Expand Range");
    }

    // An item's value the scale changes.
    private static TjaItem scaled(TjaItem item, int over, int under, ChartScale how)
    {
        if (over == under) return item;
        var ratio = (decimal)over / under;
        switch (item.Row)
        {
            case TjaRow.Tempo when how.ChangesTempo && Number(item.Value) is { } tempo:
                return item with { Value = rounded(how.ByTempo ? tempo / ratio : tempo * ratio) };
            case TjaRow.Delay when !how.KeepTime && Number(item.Value) is { } delay:
                return item with { Value = rounded(delay * ratio) };
            case TjaRow.Sudden when !how.KeepTime && !how.KeepMeter:
                return item with { Value = string.Join(' ', item.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part => Number(part) is { } seconds ? rounded(seconds * Math.Abs(ratio)) : part)) };
            case TjaRow.JudgeMove when !how.KeepTime && !how.KeepLength && item.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } parts && Number(parts[0]) is { } seconds:
                return item with { Value = $"{rounded(seconds * Math.Abs(ratio))} {string.Join(' ', parts[1..])}" };
            case TjaRow.Meter when !how.KeepMeter && item.Value.Split('/') is [var count, var unit] && long.TryParse(count, out var numerator) && long.TryParse(unit, out var denominator):
                var (a, b, _) = beats(over, under, how);
                if (a == 0) return item;
                return item with { Value = meter(numerator * Math.Abs(a) * (how.ChangesTempo && ratio < 0 ? -1 : 1), denominator * Math.Abs(b), denominator) };
            default: return item;
        }
    }

    // Simplified, but by quarters still when they were quarters.
    private static string meter(long count, long unit, long like)
    {
        for (var by = Math.Min(Math.Abs(count), unit); by > 1; by--)
            if (count % by == 0 && unit % by == 0 && unit / by % like == 0) return $"{count / by}/{unit / by}";
        return $"{count}/{unit}";
    }

    private static string rounded(decimal value) => Math.Round(value, 6).ToString("0.######", CultureInfo.InvariantCulture);
}
