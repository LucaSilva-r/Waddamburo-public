using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// "Chart Inspector": what is selected, changed together.
public sealed partial class ChartEditorSession
{
    /// <summary>A number of some items; <see cref="Get"/> is null for one that has none.</summary>
    private sealed record Field(string Name, string Format, double Step, double Fast, double Drag, Func<TjaItem, double?> Get, Func<TjaItem, double, TjaItem> Set, bool FromRange = false);

    private static readonly (char Symbol, string Name)[] NoteNames =
    [
        ('1', "Don"), ('3', "DON"), ('2', "Ka"), ('4', "KA"), ('5', "Drumroll"), ('6', "DRUMROLL"), ('7', "Balloon"), ('9', "BALLOON"),
        ('A', "DON (Hand)"), ('B', "KA (Hand)"), ('G', "KADON"), ('C', "Bomb"), ('F', "Adlib"), ('D', "Fuseroll"),
    ];

    private static readonly string[] CurveNames = ["Linear", "Ease In", "Ease Out", "Geometric", "Random"];
    private readonly Dictionary<string, (ChartCurve Curve, float Strength, double Least, double Most, int Decimals)> _curves = [];

    private static string noteName(string value) => NoteNames.FirstOrDefault(note => note.Symbol == char.ToUpperInvariant(value[0])).Name ?? value;

    private static bool isBalloon(TjaItem item) => item.Row == TjaRow.Notes && item.Value is "7" or "9" or "D" or "d";

    private void inspector()
    {
        if (!header("Selected Items")) return;
        var items = _chart.Selected.OrderBy(static item => item.Start).ToArray();
        if (items.Length == 0)
        {
            var text = "( Nothing Selected )";
            var space = ImGui.GetContentRegionAvail();
            ImGui.SetCursorPos(ImGui.GetCursorPos() + new System.Numerics.Vector2(Math.Max(0, (space.X - ImGui.CalcTextSize(text).X) / 2), Math.Max(0, (space.Y - ImGui.GetFontSize()) / 2)));
            ImGui.TextDisabled(text);
            return;
        }
        if (!table()) return;
        var rows = items.GroupBy(static item => item.Row).OrderBy(static row => row.Key).ToArray();
        var name = rows.Length == 1 ? plural(rows[0].Key) : "Items";
        row($"Selected {(items.Length == 1 ? name.TrimEnd('s') : name)}: {items.Length}");
        var (first, last) = (clock(shownTime(_chart.Timeline.TimeAt(items[0].Start.Value))), clock(shownTime(_chart.Timeline.TimeAt(items[^1].Start.Value))));
        ImGui.TextDisabled(items.Length == 1 ? first : $"({first} ... {last})");
        if (rows.Length > 1)
        {
            row("Refine Selection");
            ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new System.Numerics.Vector2(0, .5f));
            foreach (var kind in rows)
                if (ImGui.Button($"[ {plural(kind.Key)} ]  x{kind.Count()}", new(-1, 0))) _chart.Select(kind);
            ImGui.PopStyleVar();
        }
        else inspect(rows[0].Key, items);
        ImGui.EndTable();
    }

    private static string plural(TjaRow row) => row switch
    {
        TjaRow.Notes => "Notes",
        TjaRow.Meter => "Time Signatures",
        TjaRow.BarLine => "Bar Lines",
        TjaRow.GoGo => "Go-Go Ranges",
        TjaRow.Other or TjaRow.Lyric or TjaRow.Comment => ChartEditing.RowName(row),
        _ => ChartEditing.RowName(row) + "s",
    };

    private void inspect(TjaRow kind, TjaItem[] items)
    {
        switch (kind)
        {
            case TjaRow.Notes:
                inspectNotes(items);
                break;
            case TjaRow.Tempo:
                field(items, new("Tempo", "%.6g BPM", 1, 10, 1, static item => ChartValues.Number(item.Value), static (item, value) => value == 0 ? item : item with { Value = ChartValues.Number(value) }));
                break;
            case TjaRow.Meter:
                inspectMeters(items);
                break;
            case TjaRow.Scroll:
                inspectScroll(items);
                break;
            case TjaRow.BarLine:
                combo("Bar Line Visible", items, ["Visible", "Hidden"], ["ON", "OFF"]);
                break;
            case TjaRow.ScrollType:
                combo("Scroll Type", items, ["NMSCROLL", "HBSCROLL", "BMSCROLL"], ["NM", "HB", "BM"]);
                break;
            case TjaRow.JudgeMove:
                field(items, new("JPOS Scroll Move", "%.6gpx", 1, 5, .5, static item => ChartValues.JudgeMove(item.Value)?.X, static (item, value) => judge(item, right: value)));
                field(items, new("Vertical JPOS Scroll Move", "%.6gipx", 1, 5, .5, static item => ChartValues.JudgeMove(item.Value)?.Y, static (item, value) => judge(item, down: value)));
                field(items, new("JPOS Scroll Duration", "%.6gs", .1, .5, .005, static item => ChartValues.JudgeMove(item.Value)?.Seconds, static (item, value) => judge(item, Math.Max(0, value)), FromRange: true));
                break;
            case TjaRow.Sudden:
                field(items, new("Sudden Appearance Offset", "%.6gs", .1, .5, .005, static item => ChartValues.Sudden(item.Value)?.Appear,
                    static (item, value) => ChartValues.Sudden(item.Value) is { } now ? item with { Value = ChartValues.Sudden(value, now.Move) } : item, FromRange: true));
                field(items, new("Sudden Movement Offset", "%.6gs", .1, .5, .005, static item => ChartValues.Sudden(item.Value)?.Move,
                    static (item, value) => ChartValues.Sudden(item.Value) is { } now ? item with { Value = ChartValues.Sudden(now.Appear, value) } : item, FromRange: true));
                break;
            case TjaRow.Delay:
                field(items, new("Delay", "%.6g ms", 1, 5, 1, static item => ChartValues.Number(item.Value) * 1000, static (item, value) => item with { Value = ChartValues.Number(value / 1000) }, FromRange: true));
                break;
            case TjaRow.Lyric or TjaRow.Comment or TjaRow.Other when items.Length == 1:
                row(ChartEditing.RowName(kind));
                var text = items[0].Value;
                if (ImGui.InputText("##text", ref text, 2048)) apply(items, item => item with { Value = text.ReplaceLineEndings("") }, "text");
                break;
        }

        static TjaItem judge(TjaItem item, double? seconds = null, double? right = null, double? down = null) => ChartValues.JudgeMove(item.Value) is { } now
            ? item with { Value = ChartValues.JudgeMove(seconds ?? now.Seconds, right ?? now.X, down ?? now.Y) } : item;
    }

    private void inspectNotes(TjaItem[] items)
    {
        var kinds = NoteNames.Where(note => items.Any(item => char.ToUpperInvariant(item.Value[0]) == note.Symbol)).ToArray();
        row("Note Type");
        var shown = string.Join(", ", kinds.Select(static note => note.Name));
        if (ImGui.BeginCombo("##type", kinds.Length == 1 ? shown : $"({shown})"))
        {
            foreach (var (symbol, name) in NoteNames)
            {
                // Rolls, balloons and single notes stay what they are: their length and hits have no meaning in another.
                var possible = items.Any(item => group(item.Value[0]) == group(symbol));
                if (ImGui.Selectable(name, kinds.Any(note => note.Symbol == symbol), possible ? 0 : ImGuiSelectableFlags.Disabled))
                    apply(items, item => group(item.Value[0]) == group(symbol) ? item with { Value = symbol.ToString() } : item);
            }
            ImGui.EndCombo();
        }
        row("Note Type Size");
        string[] sizes = ["Small", "Big", "Hand"];
        var same = items.Select(static item => size(item.Value[0])).Distinct().ToArray();
        if (ImGui.BeginCombo("##size", same.Length == 1 ? sizes[same[0]] : $"({string.Join(", ", same.Order().Select(index => sizes[index]))})"))
        {
            for (var index = 0; index < sizes.Length; index++)
                if (ImGui.Selectable(sizes[index], same.Contains(index))) apply(items, item => item with { Value = sized(item.Value[0], index).ToString() });
            ImGui.EndCombo();
        }
        var balloons = items.Where(isBalloon).ToArray();
        if (balloons.Length == 0) return;
        var seconds = balloons.Select(item => _chart.Timeline.TimeAt(item.End.Value) - _chart.Timeline.TimeAt(item.Start.Value)).ToArray();
        row("Balloon Duration");
        ImGui.TextUnformatted(seconds.Max() - seconds.Min() < .0005 ? $"{seconds[0]:0.000} s" : $"{seconds.Min():0.000} - {seconds.Max():0.000} s");
        row("Expected Hits per Second");
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * .55f);
        double hits = Math.Round(_settings.BalloonHits, 3);
        if (spin("hits", ref hits, .1, 1, "%.4g hits/s")) _settings.BalloonHits = (float)Math.Clamp(hits, .1, 100);
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        if (ImGui.Button("Calculate", new(-1, 0)))
            apply(items, item => isBalloon(item) ? item with { Hits = Math.Clamp((int)Math.Round((_chart.Timeline.TimeAt(item.End.Value) - _chart.Timeline.TimeAt(item.Start.Value)) * _settings.BalloonHits), 1, 9999) } : item);
        field(items, new("Balloon Pop Count", "%.0f", 1, 4, .05, static item => isBalloon(item) ? item.Hits : null, static (item, value) => item with { Hits = (int)Math.Clamp(Math.Round(value), 1, 9999) }), interpolate: false);

        static int group(char symbol) => symbol is '5' or '6' ? 1 : symbol is '7' or '9' or 'D' or 'd' ? 2 : 0;
        static int size(char symbol) => symbol is '3' or '4' or '6' or '9' or 'G' ? 1 : symbol is 'A' or 'a' or 'B' or 'b' ? 2 : 0;
        static char sized(char symbol, int size) => symbol switch
        {
            '1' or '3' or 'A' or 'a' => "13A"[size],
            '2' or '4' or 'B' or 'b' => "24B"[size],
            '5' or '6' => size == 0 ? '5' : '6',
            '7' or '9' => size == 0 ? '7' : '9',
            _ => symbol,
        };
    }

    private void inspectMeters(TjaItem[] items)
    {
        row("Time Signature");
        var values = items.Select(static item => item.Value).Distinct().ToArray();
        var now = _typedMeters ?? ChartValues.Meter(values[0]);
        int[] pair = [now.Beats, now.Unit];
        if (ImGui.InputInt2("##meters", ref pair[0])) _typedMeters = (Math.Clamp(pair[0], 0, 999), Math.Clamp(pair[1], 0, 999));
        if (values.Length > 1) tooltip(string.Join(", ", values));
        if (_typedMeters is not var (beats, unit) || !ImGui.IsItemDeactivated()) return;
        _typedMeters = null;
        if (beats > 0 && unit > 0) apply(items, item => item with { Value = $"{beats}/{unit}" });
    }

    private (int Beats, int Unit)? _typedMeters;

    private void inspectScroll(TjaItem[] items)
    {
        double by(TjaItem item) => _scrollInBpm ? tempoAt(item.Start) is not 0 and var tempo ? tempo : 1 : 1;
        var unit = _scrollInBpm ? " BPM" : "x";
        var (step, fast) = _scrollInBpm ? (1d, 10d) : (.1, .5);
        if (_settings.ScrollByAngle)
        {
            field(items, new("Scroll Speed", "%.6g" + unit, step, fast, step * .05, item => polar(item)?.Speed * by(item),
                (item, value) => polar(item) is { } now ? turned(item, value / by(item), now.Angle) : item));
            field(items, new("Scroll Angle", "%.6g deg", 1, 15, .5, item => polar(item)?.Angle, (item, value) => polar(item) is { } now ? turned(item, now.Speed, value) : item));
        }
        else
        {
            field(items, new("Scroll Speed", "%.6g" + unit, step, fast, step * .05, item => ChartValues.Complex(item.Value)?.X * by(item),
                (item, value) => ChartValues.Complex(item.Value) is { } now ? item with { Value = ChartValues.Complex(value / by(item), now.Y) } : item));
            field(items, new("Vertical Scroll Speed", $"%.6gi{unit}", step, fast, step * .05, item => ChartValues.Complex(item.Value)?.Y * by(item),
                (item, value) => ChartValues.Complex(item.Value) is { } now ? item with { Value = ChartValues.Complex(now.X, value / by(item)) } : item));
        }
        row("Scroll Speed Unit");
        if (choices("unit", _scrollInBpm ? 1 : 0, "x", "BPM") is { } chosen) _scrollInBpm = chosen == 1;
        row("Scroll Input Mode");
        if (choices("mode", _settings.ScrollByAngle ? 1 : 0, "Real / Imaginary", "Angle / Speed") is { } mode) _settings.ScrollByAngle = mode == 1;

        static (double Speed, double Angle)? polar(TjaItem item) => ChartValues.Complex(item.Value) is var (x, y)
            ? y == 0 ? (x, 0) : (Math.Sqrt(x * x + y * y), Math.Atan2(y, x) * 180 / Math.PI) : null;
        static TjaItem turned(TjaItem item, double speed, double angle)
        {
            var (y, x) = Math.SinCos(angle * Math.PI / 180);
            return item with { Value = ChartValues.Complex(Math.Round(speed * x, 6), Math.Round(speed * y, 6)) };
        }
    }

    private void combo(string label, TjaItem[] items, string[] names, string[] values)
    {
        row(label);
        var same = items.Select(static item => item.Value).Distinct().ToArray();
        if (!ImGui.BeginCombo($"##{label}", same.Length == 1 && Array.IndexOf(values, same[0]) is >= 0 and var at ? names[at]
            : $"({string.Join(", ", values.Select((value, index) => same.Contains(value) ? names[index] : null).OfType<string>())})")) return;
        for (var index = 0; index < names.Length; index++)
            if (ImGui.Selectable(names[index], same.Contains(values[index]))) apply(items, item => item with { Value = values[index] });
        ImGui.EndCombo();
    }

    // One value for all, or added to each when they differ; then a curve between the first and the last.
    private void field(TjaItem[] items, Field field, bool interpolate = true)
    {
        var having = items.Where(item => field.Get(item) is not null).ToArray();
        if (having.Length == 0) return;
        var values = having.Select(item => Math.Round(field.Get(item)!.Value, 6)).ToArray();
        var mixed = values.Max() != values.Min();
        var value = mixed ? 0 : values[0];
        var before = value;
        var typed = false;
        var changed = row(field.Name, ref value, field.Drag);
        if (field.FromRange) ImGui.SetNextItemWidth(-1 - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X);
        if (spin(field.Name, ref value, field.Step, field.Fast, field.Format, mixed ? $"({shown(values.Min())} ... {shown(values.Max())})" : null))
        {
            changed = true;
            typed = ImGui.GetIO().WantTextInput;
        }
        if (changed) apply(items, item => field.Get(item) is { } now ? field.Set(item, mixed && !typed ? Math.Round(now + value - before, 6) : value) : item, field.Name);
        if (field.FromRange)
        {
            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            var seconds = rangeSeconds();
            if (iconButton(Icon.FromRange, $"Set from Range Selection##{field.Name}", seconds is not null))
                apply(items, item => field.Get(item) is null ? item : field.Set(item, seconds!.Value * (field.Format.EndsWith("ms", StringComparison.Ordinal) ? 1000 : 1)));
        }
        if (!interpolate) return;

        row($"Interpolate: {field.Name}");
        ImGui.PushID($"interpolate {field.Name}");
        ImGui.BeginDisabled(having.Length < 2 || having[0].Start == having[^1].Start);
        var (curve, strength, least, most, decimals) = _curves.GetValueOrDefault(field.Name, (ChartCurve.Linear, 1, values.Min(), values.Max(), 2));
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var half = (ImGui.GetContentRegionAvail().X - gap) / 2;
        var (from, to) = curve == ChartCurve.Random ? (least, most) : (values[0], values[^1]);
        var set = false;
        ImGui.SetNextItemWidth(half);
        set |= spin("from", ref from, field.Step, field.Fast, field.Format);
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(half);
        set |= spin("to", ref to, field.Step, field.Fast, field.Format);
        var chosen = (int)curve;
        ImGui.SetNextItemWidth(curve == ChartCurve.Linear ? -1 : half);
        if (ImGui.Combo("##curve", ref chosen, CurveNames, CurveNames.Length))
        {
            (curve, strength) = ((ChartCurve)chosen, chosen == (int)ChartCurve.Geometric ? 1 : strength);
            if (curve == ChartCurve.Random) (from, to) = (values.Min(), values.Max());
            set = curve != ChartCurve.Random;
        }
        if (curve is ChartCurve.EaseIn or ChartCurve.EaseOut or ChartCurve.Geometric)
        {
            ImGui.SameLine(0, gap);
            ImGui.SetNextItemWidth(-1);
            set |= ImGui.SliderFloat("##strength", ref strength, curve == ChartCurve.Geometric ? .1f : 0, curve == ChartCurve.Geometric ? 5 : 2, "%.2f", ImGuiSliderFlags.AlwaysClamp);
        }
        var random = false;
        if (curve == ChartCurve.Random)
        {
            (least, most) = (from, to);
            ImGui.SameLine(0, gap);
            ImGui.SetNextItemWidth(half * .5f);
            ImGui.SliderInt("##decimals", ref decimals, 0, 4, "%d dp");
            ImGui.SameLine(0, gap);
            random = ImGui.Button("Apply", new(-1, 0));
        }
        _curves[field.Name] = (curve, strength, least, most, decimals);
        if (random)
            apply(items, item => field.Get(item) is null ? item : field.Set(item, Math.Round(Math.Min(least, most) + Random.Shared.NextDouble() * Math.Abs(most - least), decimals)));
        else if (set && curve != ChartCurve.Random)
        {
            var (start, length) = (having[0].Start.Value, (having[^1].Start - having[0].Start).Value);
            apply(items, item => field.Get(item) is null ? item : field.Set(item, Math.Round(ChartCurves.At(curve, strength, from, to, (item.Start.Value - start) / length), 6)), $"interpolate {field.Name}");
        }
        ImGui.EndDisabled();
        ImGui.PopID();

        string shown(double number) => ChartValues.Number(number);
    }

    /// <summary>The selected items changed, as one step; with a name a value being dragged stays one.</summary>
    private void apply(TjaItem[] items, Func<TjaItem, TjaItem> change, string? merge = null)
    {
        var changed = items.Select(change).ToArray();
        _chart.Edit(items, changed, changed, merge);
    }
}
