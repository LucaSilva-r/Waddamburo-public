using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// The panels: the file and difficulty on the left, what is at the cursor or selected on the right.
public sealed partial class ChartEditorSession
{
    private static readonly string[] Courses = ["Easy", "Normal", "Hard", "Oni", "Edit"], CourseNames = ["Easy", "Normal", "Hard", "Oni", "Ura"];
    private string _command = "";
    private int[]? _typedMeter;

    private static int courseIndex(string? course) => course?.Trim().ToUpperInvariant() switch
    {
        "0" or "EASY" => 0,
        "1" or "NORMAL" => 1,
        "2" or "HARD" => 2,
        "4" or "EDIT" or "URA" => 4,
        null or "" or "3" or "ONI" => 3,
        _ => -1,
    };

    private string chartName(int chart)
    {
        var course = _chart.Document.Header(chart, "COURSE");
        var name = courseIndex(course) is >= 0 and var index ? CourseNames[index] : course;
        var player = _chart.Document.Charts[chart].Player;
        return player.Length > 0 ? $"{name} {player}" : name!;
    }

    private void set(string name, string value) => _chart.Change(_chart.Document.WithHeader(_chart.Chart, name, value), merge: name);

    private void text(string label, string name, string hint = "")
    {
        var value = _chart.Document.Header(_chart.Chart, name) ?? "";
        ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
        if (ImGui.InputTextWithHint(label, hint, ref value, 1024)) set(name, value.ReplaceLineEndings(""));
    }

    // A header that is a number, by its text: nothing typed is rounded.
    private void number(string label, string name, decimal fallback, double step, string format)
    {
        var value = (double)(ChartEditing.Number(_chart.Document.Header(_chart.Chart, name)) ?? fallback);
        ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
        if (ImGui.InputDouble(label, ref value, step, step * 10, format) && double.IsFinite(value) && Math.Abs(value) < 1e9)
            set(name, TjaDocument.Number(Math.Round((decimal)value, 6)));
    }

    private void properties()
    {
        if (!ImGui.BeginTabBar("chart")) return;
        if (ImGui.BeginTabItem("Song"))
        {
            text("Title", "TITLE");
            text("Title (ja)", "TITLEJA");
            text("Title (en)", "TITLEEN");
            text("Subtitle", "SUBTITLE", "--Artist");
            text("Charter", "MAKER");
            text("Song file", "WAVE");
            if (ImGui.Button("Choose song...")) pick(PickKind.Song);
            ImGui.SameLine();
            ImGui.TextDisabled(_loading is not null ? "Loading..." : _songProblem ?? (_waveform is { } wave ? clock(wave.Duration) : "No song"));
            ImGui.Separator();
            number("Offset", "OFFSET", 0, .001, "%.3f");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Seconds from the first measure to the song's start: below 0 when the song starts first.");
            if (ImGui.Button("First measure at the cursor")) set("OFFSET", (SongStart - _time).ToString("0.000", CultureInfo.InvariantCulture));
            number("Preview start", "DEMOSTART", 0, .1, "%.3f");
            if (ImGui.Button("Preview from the cursor")) set("DEMOSTART", Math.Max(0, SongTime(_time)).ToString("0.000", CultureInfo.InvariantCulture));
            number("Song volume", "SONGVOL", 100, 1, "%.0f");
            number("Drum volume", "SEVOL", 100, 1, "%.0f");
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Difficulty"))
        {
            var course = courseIndex(_chart.Document.Header(_chart.Chart, "COURSE"));
            ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
            if (ImGui.Combo("Course", ref course, CourseNames, CourseNames.Length)) set("COURSE", Courses[course]);
            var level = (int)(ChartEditing.Number(_chart.Document.Header(_chart.Chart, "LEVEL")) ?? 1);
            ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
            if (ImGui.SliderInt("Stars", ref level, 1, 10)) set("LEVEL", TjaDocument.Number(level));
            text("Charter", $"NOTESDESIGNER{Math.Max(0, course)}");
            text("Score init", "SCOREINIT");
            text("Score diff", "SCOREDIFF");
            ImGui.Separator();
            var notes = _chart.Timeline.Items.Where(static item => item.Row == TjaRow.Notes).ToArray();
            ImGui.TextUnformatted($"{notes.Count(static note => !note.IsLong)} notes, {notes.Count(static note => note.IsLong)} rolls and balloons, {_chart.Timeline.Bars.Length} measures");
            if (_chart.Timeline.HasBranches)
            {
                ImGui.TextUnformatted("Branch shown");
                foreach (var route in (string[])["#N", "#E", "#M"])
                {
                    ImGui.SameLine();
                    if (ImGui.RadioButton(routeName(route), _chart.Route == route)) _chart.Open(_chart.Chart, route);
                }
            }
            ImGui.Separator();
            if (ImGui.Button("Add")) ImGui.OpenPopup("add");
            if (ImGui.BeginPopup("add"))
            {
                for (var index = 0; index < Courses.Length; index++)
                {
                    if (Enumerable.Range(0, _chart.Document.Charts.Length).Any(chart => courseIndex(_chart.Document.Header(chart, "COURSE")) == index)) continue;
                    if (ImGui.MenuItem(CourseNames[index])) add(index, null);
                    if (ImGui.MenuItem($"{CourseNames[index]}, a copy of {chartName(_chart.Chart)}")) add(index, _chart.Chart);
                }
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            ImGui.BeginDisabled(_chart.Document.Charts.Length < 2);
            if (ImGui.Button("Remove")) _chart.Change(_chart.Document.WithoutChart(_chart.Chart));
            ImGui.EndDisabled();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Playback"))
        {
            ImGui.SliderFloat("Song", ref _songVolume, 0, 1);
            ImGui.SliderFloat("Drum", ref _drumVolume, 0, 1);
            var speed = (float)_speed * 100;
            if (ImGui.SliderFloat("Speed", ref speed, 10, 200, "%.0f%%")) setSpeed(speed / 100);
            if (ImGui.Checkbox("Metronome (M)", ref _metronome)) _sounding = null;
            ImGui.Checkbox("Loop the range (F9)", ref _loopRange);
            ImGui.Checkbox("View follows the cursor (F8)", ref _follow);
            var fromBar = _chart.GridFromBar;
            if (ImGui.Checkbox("Grid starts at each bar (F6)", ref fromBar)) _chart.GridFromBar = fromBar;
            var after = _chart.StepAfterNote;
            if (ImGui.Checkbox("Cursor goes on after a note (F7)", ref after)) _chart.StepAfterNote = after;
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();

        void add(int course, int? copied)
        {
            var document = _chart.Document.WithNewChart(Courses[course], 1, copied);
            _chart.Change(document, document.Charts.Length - 1);
        }
    }

    private void events()
    {
        if (_chart.Selected.Count > 0)
        {
            selection();
            ImGui.Separator();
        }
        var bar = _chart.Timeline.BarAt(_chart.Cursor);
        ImGui.TextDisabled($"Measure {Math.Max(1, _chart.Timeline.Bars.IndexOf(bar) + 1)}, beat {(_chart.Cursor - bar.Start).Value + 1:0.###}");
        numberEvent(TjaRow.Tempo, "Tempo", 1, "%.6g");
        meterEvent();
        numberEvent(TjaRow.Scroll, "Scroll speed", .1, "%.6g");
        ImGui.TextUnformatted("Bar line"); choice(TjaRow.BarLine, ("On", "ON"), ("Off", "OFF"));
        ImGui.TextUnformatted("Go-Go Time");
        ImGui.SameLine(ImGui.GetFontSize() * 7);
        ImGui.BeginDisabled(_chart.FullRange is null);
        if (ImGui.Button("Set the range")) _chart.SetGoGo();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Mark a range with Tab at its start and at its end.");
        if (_chart.Timeline.Items.FirstOrDefault(item => item.Row == TjaRow.GoGo && item.Start <= _chart.Cursor && _chart.Cursor < item.End) is { } goGo)
        {
            ImGui.SameLine();
            if (ImGui.Button("Remove##gogo")) _chart.Edit([goGo], []);
        }
        if (!ImGui.CollapsingHeader("More")) return;
        ImGui.TextUnformatted("Scroll type"); choice(TjaRow.ScrollType, ("NM", "NM"), ("HB", "HB"), ("BM", "BM"));
        numberEvent(TjaRow.Delay, "Delay (s)", .01, "%.6g");
        textEvent(TjaRow.Lyric, "Lyric");
        textEvent(TjaRow.JudgeMove, "Judge move");
        textEvent(TjaRow.Sudden, "Sudden");
        textEvent(TjaRow.Comment, "Comment");
        ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
        if (ImGui.InputTextWithHint("Command", "#SECTION", ref _command, 256, ImGuiInputTextFlags.EnterReturnsTrue) && _chart.SetEvent(TjaRow.Other, _command.Trim())) _command = "";
    }

    private void numberEvent(TjaRow row, string label, double step, string format)
    {
        // A Delay counts where it is only.
        var text = _chart.EventAt(row)?.Value ?? (row == TjaRow.Delay ? "0" : _chart.Timeline.ValueAt(row, _chart.Cursor));
        if (text is not null && ChartEditing.Number(text) is null) textEvent(row, label); // a scroll speed can be "1+2i"
        else
        {
            var value = (double)(ChartEditing.Number(text) ?? 1);
            ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 9);
            if (ImGui.InputDouble($"{label}##{row}", ref value, step, step * 10, format) && double.IsFinite(value) && Math.Abs(value) < 1e9)
                _chart.SetEvent(row, TjaDocument.Number(Math.Round((decimal)value, 9)), row.ToString());
            remove(row);
        }
    }

    private void textEvent(TjaRow row, string label)
    {
        var value = _chart.EventAt(row)?.Value ?? "";
        ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 9);
        if (ImGui.InputText($"{label}##{row}", ref value, 1024) && value.Trim().Length > 0) _chart.SetEvent(row, value.ReplaceLineEndings(""), row.ToString());
        remove(row);
    }

    private void meterEvent()
    {
        var parts = (_chart.Timeline.ValueAt(TjaRow.Meter, _chart.Cursor) ?? "4/4").Split('/');
        var meter = _typedMeter ?? [(int)(ChartEditing.Number(parts[0]) ?? 4), (int)(ChartEditing.Number(parts[^1]) ?? 4)];
        ImGui.BeginDisabled(_chart.Timeline.HasBranches);
        ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 9);
        // Half typed it would move every bar line: it counts once the field is left.
        if (ImGui.InputInt2("Time signature", ref meter[0])) _typedMeter = meter;
        if (_typedMeter is not null && ImGui.IsItemDeactivated())
        {
            _typedMeter = null;
            // It takes a bar: at its line.
            if (meter[0] is > 0 and < 1000 && meter[1] is > 0 and < 1000)
                _chart.Edit([], [new(TjaRow.Meter, _chart.Timeline.BarAt(_chart.Cursor).Start, $"{meter[0]}/{meter[1]}")]);
        }
        if (_chart.EventAt(TjaRow.Meter) is { } item && item.Start > 0)
        {
            ImGui.SameLine(ImGui.GetWindowWidth() - ImGui.GetFontSize() * 2.5f);
            if (ImGui.SmallButton("x##Meter")) _chart.Edit([item], []);
        }
        ImGui.EndDisabled();
    }

    private void remove(TjaRow row)
    {
        if (_chart.EventAt(row) is not { } item || (row == TjaRow.Tempo && item.Start == 0)) return;
        ImGui.SameLine(ImGui.GetWindowWidth() - ImGui.GetFontSize() * 2.5f);
        if (ImGui.SmallButton($"x##{row}")) _chart.Edit([item], []);
    }

    private void choice(TjaRow row, params (string Name, string Value)[] choices)
    {
        var now = _chart.Timeline.ValueAt(row, _chart.Cursor) ?? choices[0].Value;
        foreach (var (name, value) in choices)
        {
            ImGui.SameLine(value == choices[0].Value ? ImGui.GetFontSize() * 7 : 0);
            if (ImGui.RadioButton($"{name}##{row}", now == value)) _chart.SetEvent(row, value);
        }
        remove(row);
    }

    private void selection()
    {
        var items = _chart.Selected;
        ImGui.TextUnformatted($"{items.Count} selected");
        var first = items.MinBy(static item => item.Start)!;
        var row = first.Row;
        if (items.All(static item => item is { Row: TjaRow.Notes, Value: "7" or "9" or "D" or "d" }))
        {
            var hits = first.Hits;
            ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
            if (ImGui.InputInt("Hits", ref hits)) change(item => item with { Hits = Math.Clamp(hits, 1, 9999) }, "hits");
        }
        else if (items.All(item => item.Row == row) && row is TjaRow.Tempo or TjaRow.Scroll or TjaRow.Delay && ChartEditing.Number(first.Value) is { } number)
        {
            var value = (double)number;
            ImGui.SetNextItemWidth(-ImGui.GetFontSize() * 7);
            if (ImGui.InputDouble($"{rowName(row)} of all", ref value, row == TjaRow.Tempo ? 1 : .1, 1, "%.6g") && double.IsFinite(value) && Math.Abs(value) < 1e9)
                change(item => item with { Value = TjaDocument.Number(Math.Round((decimal)value, 9)) }, "value");
        }
        if (ImGui.Button("Don / ka (W)")) _chart.FlipSelected();
        ImGui.SameLine();
        if (ImGui.Button("Size (Q)")) _chart.ResizeSelected();
        ImGui.SameLine();
        if (ImGui.Button("To the grid (Ctrl+Q)")) _chart.QuantizeSelected();

        void change(Func<TjaItem, TjaItem> make, string merge)
        {
            var changed = items.Select(make).ToArray();
            _chart.Edit([.. items], changed, changed, merge);
        }
    }

    // What the game shows, plainly: one lane, scroll speeds and bar lines, nothing to hit.
    private void preview()
    {
        var position = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        if (size.X < 80 || size.Y < 60) return;
        var draw = ImGui.GetWindowDrawList();
        var height = Math.Min(size.Y - 24, size.X * .16f);
        var top = position.Y + (size.Y - 24 - height) / 2;
        var (judge, middle, scale) = (position.X + height * .75f, top + height / 2, height / 90);
        draw.PushClipRect(position, position + size, true);
        var goGo = _chart.Timeline.Items.Any(item => item.Row == TjaRow.GoGo && item.Start <= _chart.Cursor && _chart.Cursor < item.End);
        draw.AddRectFilled(new(position.X, top), new(position.X + size.X, top + height), goGo ? rgb(0x4a2220) : Dark);
        draw.AddCircle(new(judge, middle), SmallNote * scale, DimText, 0, 2);
        draw.AddCircle(new(judge, middle), BigNote * scale, RowLine, 0, 2);

        // By NMSCROLL: a measure of 4/4 at speed 1 is as long as the lane shows in the game.
        // ponytail: HBSCROLL and BMSCROLL charts are drawn by it too; the test play has the real thing.
        var measure = 13.5f * height * .9f;
        var (tempo, scroll, visible) = (120d, 1d, true);
        var ahead = new List<(TjaItem Item, float X, float End)>();
        var bars = _chart.Timeline.Bars;
        var nextBar = 0;
        foreach (var item in _chart.Timeline.Items)
        {
            while (nextBar < bars.Length && bars[nextBar].Start < item.Start) line(bars[nextBar++].Start);
            if (item.Row == TjaRow.Tempo) tempo = Math.Abs((double)(ChartEditing.Number(item.Value) ?? 120));
            else if (item.Row == TjaRow.Scroll) scroll = (double)(ChartEditing.Number(item.Value) ?? 1);
            else if (item.Row == TjaRow.BarLine) visible = item.Value == "ON";
            else if (item.Row == TjaRow.Notes)
            {
                var (from, to) = (at(item.Start), at(item.End));
                if (_chart.Timeline.TimeAt(item.End.Value) < _time) continue;
                if (item.IsLong && item.Value is "7" or "9" && from < judge) (from, to) = (judge, judge);
                if (Math.Min(from, to) < position.X + size.X + 50 && Math.Max(from, to) > position.X - 50) ahead.Add((item, from, to));
            }
        }
        while (nextBar < bars.Length) line(bars[nextBar++].Start);
        for (var index = ahead.Count - 1; index >= 0; index--)
            drawNote(draw, ahead[index].Item, new(ahead[index].X, middle), ahead[index].End, small: false, scale);
        draw.PopClipRect();
        ImGui.SetCursorScreenPos(new(position.X, position.Y + size.Y - ImGui.GetTextLineHeight()));
        var problem = _chart.Problem ?? _message ?? _readProblem;
        if (problem is null) ImGui.TextDisabled("F/J don, D/K ka (Alt: big), E/I balloon, R/U roll, Space play, F1 all keys");
        else ImGui.TextColored(new Vector4(1, .7f, .3f, 1), problem);

        float at(TjaBeat beat) => judge + (float)((_chart.Timeline.TimeAt(beat.Value) - _time) * tempo / 240 * scroll * measure);

        void line(TjaBeat beat)
        {
            if (visible && at(beat) is var x && x > position.X && x < position.X + size.X) draw.AddLine(new(x, top), new(x, top + height), DimText);
        }
    }
}
