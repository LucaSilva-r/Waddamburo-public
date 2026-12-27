using System.Globalization;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// "Chart Events": the song's place under the chart, and what is at the cursor.
public sealed partial class ChartEditorSession
{
    private string _command = "";
    private (int Beats, int Unit)? _typedMeter;
    private bool _scrollInBpm;

    private void eventsWindow()
    {
        if (header("Sync") && table())
        {
            row("Chart Duration");
            ImGui.BeginDisabled();
            ImGui.Button(clock(_chart.Timeline.TimeAt(_chart.Timeline.End.Value)), new(ImGui.GetContentRegionAvail().X * .5f, 0));
            ImGui.EndDisabled();
            tooltip("Where the last measure ends. The chart grows by itself when notes are placed after it.");
            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            if (ImGui.Button("Set Cursor##end", new(-1, 0))) _chart.SetEnd(_chart.Cursor);

            var demo = (double)(ChartEditing.Number(_chart.Document.Header(_chart.Chart, "DEMOSTART")) ?? 0);
            if (row("Song Demo Start", ref demo, .01 / _zoom)) set("DEMOSTART", ChartValues.Number(Math.Max(0, Math.Round(demo, 3))));
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * .5f);
            if (ImGui.InputDouble("##demo", ref demo, 0, 0, "%.3f s") && double.IsFinite(demo) && Math.Abs(demo) < 1e9) set("DEMOSTART", ChartValues.Number(Math.Max(0, demo)));
            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            if (ImGui.Button("Set Cursor##demo", new(-1, 0))) set("DEMOSTART", ChartValues.Number(Math.Round(Math.Max(0, SongTime(_time)), 3)));

            var offset = SongStart * 1000;
            var changed = row("Song Offset", ref offset, 1 / _zoom);
            changed |= spin("offset", ref offset, 1, 10, "%.6g ms");
            if (changed) setOffset(offset / 1000);
            tooltip("From the chart's first measure to the song's start: below 0 when the song starts first.");
            ImGui.EndTable();
        }
        if (!header("Events") || !table()) return;

        // With events selected they are changed in the inspector, and only there.
        var blocked = _settings.OnlyInspectorWhenSelected && _chart.Selected.Any(static item => item.Row != TjaRow.Notes);
        ImGui.BeginDisabled(blocked);
        var tempo = tempoAt(_chart.Cursor);
        if (row("Tempo", ref tempo, 1) | spin("tempo", ref tempo, 1, 10, "%.6g BPM") && tempo != 0) setNumber(TjaRow.Tempo, tempo);
        addRemove(TjaRow.Tempo);

        meterRow();

        var scroll = _chart.Timeline.ValueAt(TjaRow.Scroll, _chart.Cursor) ?? "1";
        if (ChartValues.Complex(scroll) is var (x, y))
        {
            var by = _scrollInBpm ? tempo : 1;
            var (across, down) = (x * by, y * by);
            var (step, fast, format) = _scrollInBpm ? (1d, 10d, "BPM") : (.1, .5, "x");
            var changed = row("Scroll Speed", ref across, step * .05);
            changed |= spin("scroll", ref across, step, fast, $"%.6g{(_scrollInBpm ? " " : "")}{format}");
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("  Vertical");
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            changed |= spin("vertical scroll", ref down, step, fast, $"%.6gi {format}");
            if (changed && by != 0) _chart.SetEvent(TjaRow.Scroll, ChartValues.Complex(across / by, down / by), "scroll");
            if (choices("scroll unit", _scrollInBpm ? 1 : 0, "x", "BPM") is { } unit) _scrollInBpm = unit == 1;
        }
        else textRow(TjaRow.Scroll);
        addRemove(TjaRow.Scroll);

        choiceRow(TjaRow.BarLine, ["Visible", "Hidden"], ["ON", "OFF"]);
        if (_settings.ShowScrollType || has(TjaRow.ScrollType)) choiceRow(TjaRow.ScrollType, ["NMSCROLL", "HBSCROLL", "BMSCROLL"], ["NM", "HB", "BM"]);
        if (_settings.ShowJudgeMove || has(TjaRow.JudgeMove))
        {
            if (ChartValues.JudgeMove(_chart.EventAt(TjaRow.JudgeMove)?.Value ?? "0.5 0 1") is var (seconds, right, below))
            {
                var changed = row("JPOS Scroll", ref right, .5);
                changed |= spin("move", ref right, 1, 5, "%.6gpx");
                ImGui.SetNextItemWidth(-1);
                changed |= spin("move down", ref below, 1, 5, "%.6gipx");
                ImGui.SetNextItemWidth(-1 - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X);
                changed |= spin("move time", ref seconds, .1, .5, "%.6gs");
                if (changed) setJudgeMove(seconds, right, below);
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                if (iconButton(Icon.FromRange, "Set from Range Selection##jpos", rangeSeconds() is not null)) setJudgeMove(duration: rangeSeconds());
            }
            else textRow(TjaRow.JudgeMove);
            addRemove(TjaRow.JudgeMove);
        }
        if (_settings.ShowSudden || has(TjaRow.Sudden))
        {
            if (ChartValues.Sudden(_chart.Timeline.ValueAt(TjaRow.Sudden, _chart.Cursor) ?? "0 0") is var (appear, move))
            {
                var beside = -1 - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X;
                var changed = row("Sudden", ref appear, .005);
                ImGui.SetNextItemWidth(beside);
                changed |= spin("appear", ref appear, .1, .5, "%.6gs (show)");
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                if (iconButton(Icon.FromRange, "Set from Range Selection##show", rangeSeconds() is not null)) setSudden(appear: rangeSeconds());
                ImGui.SetNextItemWidth(beside);
                changed |= spin("moves", ref move, .1, .5, "%.6gs (move)");
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                if (iconButton(Icon.FromRange, "Set from Range Selection##move", rangeSeconds() is not null)) setSudden(move: rangeSeconds());
                if (changed) setSudden(appear, move);
            }
            else textRow(TjaRow.Sudden);
            addRemove(TjaRow.Sudden);
        }

        row("Go-Go Time");
        var goGo = _chart.Timeline.Items.FirstOrDefault(item => item.Row == TjaRow.GoGo && item.Start <= _chart.Cursor && _chart.Cursor < item.End);
        if (goGo is not null)
        {
            if (wideButton("Remove##gogo", true, 1)) _chart.Edit([goGo], []);
        }
        else if (wideButton("Set from Range Selection##gogo", _chart.FullRange is not null, 1)) _chart.SetGoGo();
        insertIcon(TjaRow.GoGo);

        if (_settings.ShowDelay || has(TjaRow.Delay))
        {
            // One counts where it is only.
            var delay = ChartValues.Number(_chart.EventAt(TjaRow.Delay)?.Value) ?? 0;
            if (row("Delay", ref delay, .001) | spin("delay", ref delay, .001, .1, "%.6gs")) setNumber(TjaRow.Delay, delay);
            if (_chart.EventAt(TjaRow.Delay) is not null && _chart.Timeline.TimeAt(_chart.Floor(_chart.Cursor).Value) is var after)
                ImGui.TextDisabled($"Playback: {after - delay:0.000} s -> {after:0.000} s");
            addRemove(TjaRow.Delay);
        }
        if (has(TjaRow.Other))
        {
            row("Other Commands");
            foreach (var other in _chart.Timeline.Items.Where(item => item.Row == TjaRow.Other && item.Start == _chart.Floor(_chart.Cursor)).ToArray())
            {
                if (ImGui.SmallButton($"x##{other.Value}")) _chart.Edit([other], []);
                ImGui.SameLine();
                ImGui.TextUnformatted(other.Value);
            }
        }
        row("Add Command");
        if (ImGui.InputTextWithHint("##command", "#SECTION", ref _command, 256, ImGuiInputTextFlags.EnterReturnsTrue) && _chart.SetEvent(TjaRow.Other, _command.Trim())) _command = "";
        ImGui.EndDisabled();
        ImGui.EndTable();
    }

    private bool has(TjaRow row) => _chart.Timeline.Items.Any(item => item.Row == row);

    private double tempoAt(TjaBeat beat) => ChartValues.Number(_chart.Timeline.ValueAt(TjaRow.Tempo, beat)) ?? 120;

    private void setNumber(TjaRow row, double value) => _chart.SetEvent(row, ChartValues.Number(value), row.ToString());

    private void setOffset(double seconds) => set("OFFSET", ChartValues.Number(Math.Round(seconds, 6)));

    private void setJudgeMove(double? duration = null, double? right = null, double? down = null)
    {
        var now = ChartValues.JudgeMove(_chart.EventAt(TjaRow.JudgeMove)?.Value) ?? (.5, 0, 0);
        _chart.SetEvent(TjaRow.JudgeMove, ChartValues.JudgeMove(Math.Max(0, duration ?? now.Seconds), right ?? now.X, down ?? now.Y), "jpos");
    }

    private void setSudden(double? appear = null, double? move = null)
    {
        var now = ChartValues.Sudden(_chart.Timeline.ValueAt(TjaRow.Sudden, _chart.Cursor)) ?? (0, 0);
        _chart.SetEvent(TjaRow.Sudden, ChartValues.Sudden(appear ?? now.Appear, move ?? now.Move), "sudden");
    }

    private void textRow(TjaRow row)
    {
        ChartEditorSession.row(ChartEditing.RowName(row));
        var value = _chart.EventAt(row)?.Value ?? _chart.Timeline.ValueAt(row, _chart.Cursor) ?? "";
        if (ImGui.InputText($"##{row}", ref value, 1024) && value.Trim().Length > 0) _chart.SetEvent(row, value.ReplaceLineEndings(""), row.ToString());
    }

    private void choiceRow(TjaRow row, string[] names, string[] values)
    {
        ChartEditorSession.row(ChartEditing.RowName(row));
        var on = Array.IndexOf(values, _chart.Timeline.ValueAt(row, _chart.Cursor) ?? values[0]);
        if (choices(row.ToString(), on, names) is { } chosen) _chart.SetEvent(row, values[chosen]);
        addRemove(row);
    }

    // "Add" what is there already in force, or "Remove" what starts here.
    private void addRemove(TjaRow row)
    {
        if (_chart.EventAt(row) is { } item)
        {
            if (wideButton($"Remove##{row}", !(row == TjaRow.Tempo && item.Start == 0), 1)) _chart.Edit([item], []);
        }
        else if (wideButton($"Add##{row}", true, 1)) _chart.AddEvent(row);
        insertIcon(row);
    }

    private void insertIcon(TjaRow row)
    {
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        if (iconButton(Icon.InsertAtSelected, $"Insert at Selected Items##{row}", _chart.Selected.Any(item => item.Row != row))) insertAtSelected(row);
    }

    private void meterRow()
    {
        row("Time Signature");
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var now = _typedMeter ?? ChartValues.Meter(_chart.Timeline.ValueAt(TjaRow.Meter, _chart.Cursor));
        var (beats, unit) = ((double)now.Beats, (double)now.Unit);
        var width = (ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - gap * 3 - ImGui.CalcTextSize("/").X) / 2;
        ImGui.SetNextItemWidth(width);
        var typed = spin("beats", ref beats, 1, 4, "%.0f");
        var left = ImGui.IsItemDeactivated();
        ImGui.SameLine(0, gap); ImGui.TextUnformatted("/"); ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(width);
        if (spin("unit", ref unit, 1, 4, "%.0f"))
        {
            // 4, 8, 16...: the arrows double and halve it.
            if (unit == now.Unit + 1) unit = now.Unit * 2;
            else if (unit == now.Unit - 1) unit = Math.Max(1, now.Unit / 2);
            typed = true;
        }
        left |= ImGui.IsItemDeactivated();
        if (typed) _typedMeter = ((int)Math.Clamp(beats, 0, 999), (int)Math.Clamp(unit, 0, 999));
        // Half typed it would move every bar line: it counts once the field is left.
        if (_typedMeter is var (count, of) && (left || !ImGui.IsAnyItemActive()))
        {
            _typedMeter = null;
            if (count > 0 && of > 0) _chart.SetMeter($"{count}/{of}");
        }
        ImGui.SameLine(0, gap);
        if (iconButton(Icon.FromRange, "Set from Range Selection##meter", _chart.FullRange is not null)) _chart.SetMeterFromRange();
        var bar = _chart.Timeline.BarAt(_chart.Cursor).Start;
        if (_chart.Timeline.Items.FirstOrDefault(item => item.Row == TjaRow.Meter && item.Start == bar) is { } item)
        {
            if (wideButton("Remove##meter", item.Start > 0, 1)) _chart.Edit([item], []);
        }
        else if (wideButton("Add##meter", true, 1)) _chart.SetMeter(_chart.Timeline.ValueAt(TjaRow.Meter, _chart.Cursor) ?? "4/4");
        insertIcon(TjaRow.Meter);
    }

    private static string clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Abs(Math.Round(seconds, 3)));
        return $"{(seconds < -.0005 ? "-" : "")}{((int)time.TotalMinutes).ToString("00", CultureInfo.InvariantCulture)}:{time.Seconds:00}.{time.Milliseconds:000}";
    }
}
