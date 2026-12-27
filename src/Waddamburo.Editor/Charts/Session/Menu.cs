using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// The menu bar, in PeepoDrumKit's order and words; the difficulties are tabs at its right.
public sealed partial class ChartEditorSession
{
    private static readonly (string Name, Func<TjaItem, bool> Which)[] Kinds =
    [
        ("Don", static item => item is { Row: TjaRow.Notes, Value: "1" or "3" or "A" or "a" }), ("Ka", static item => item is { Row: TjaRow.Notes, Value: "2" or "4" or "B" or "b" }),
        ("Drumroll", static item => item is { Row: TjaRow.Notes, Value: "5" or "6" }), ("Balloon", isBalloon), ("Notes", static item => item.Row == TjaRow.Notes),
        .. Enum.GetValues<TjaRow>().Where(static row => row != TjaRow.Notes).Select(static row => (plural(row), (Func<TjaItem, bool>)(item => item.Row == row))),
    ];

    private bool command(string label, string name, bool enabled = true, bool selected = false)
    {
        if (!ImGui.MenuItem(label, _keys[name] is { Length: > 0 } keys ? keys[0].ToString() : "", selected, enabled)) return false;
        run(name);
        return true;
    }

    private void menu()
    {
        if (!ImGui.BeginMainMenuBar()) return;
        if (ImGui.BeginMenu("File")) { fileMenu(); ImGui.EndMenu(); }
        if (ImGui.BeginMenu("Edit"))
        {
            var some = _chart.Selected.Count > 0;
            command("Undo", "Editor: Undo", _chart.CanUndo);
            command("Redo", "Editor: Redo", _chart.CanRedo);
            ImGui.Separator();
            command("Cut", "Timeline: Cut", some);
            command("Copy", "Timeline: Copy", some);
            command("Paste", "Timeline: Paste");
            command("Delete", "Timeline: Delete Selection", some);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Selection")) { selectionMenu(); ImGui.EndMenu(); }
        if (ImGui.BeginMenu("Transform")) { transformMenu(); ImGui.EndMenu(); }
        if (_testPlay is not null && ImGui.BeginMenu("Test Play"))
        {
            command("Start from Beginning", "Test Play: Start from Beginning");
            command("Start from Cursor", "Test Play: Start from Cursor");
            command("Start from Marker", "Test Play: Start from Marker", testPlayMark() is not null);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Window"))
        {
            if (ImGui.MenuItem("Toggle Fullscreen", "F11")) _application.ToggleFullscreen();
            if (ImGui.BeginMenu("DPI Scale"))
            {
                command("Zoom In", "Editor: Zoom In");
                command("Zoom Out", "Editor: Zoom Out");
                command("Reset Zoom", "Editor: Reset Zoom");
                ImGui.Separator();
                ImGui.TextDisabled($"Current Scale: {_settings.Zoom * 100:0}%");
                ImGui.EndMenu();
            }
            if (ImGui.MenuItem("Reset Layout")) resetLayout();
            ImGui.Separator();
            foreach (var (name, _) in _windows)
            {
                if (name is "Chart Timeline" or "Settings" or "Usage Guide") continue;
                var open = !_settings.Closed.Contains(name);
                if (!ImGui.MenuItem(name, name == "Stats" ? keysOf("Editor: Open Chart Stats") : "", open)) continue;
                if (open) _settings.Closed.Add(name);
                else show(name);
            }
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Help"))
        {
            command("Settings", "Editor: Open Settings");
            ImGui.Separator();
            command("Usage Guide", "Editor: Open Help");
            ImGui.EndMenu();
        }
        ImGui.Separator();
        if (ImGui.BeginMenu("Courses")) { coursesMenu(); ImGui.EndMenu(); }
        for (var chart = 0; chart < _chart.Document.Charts.Length; chart++) courseTab(chart);
        ImGui.EndMainMenuBar();
    }

    private void fileMenu()
    {
        command("New Chart", "Editor: Chart New");
        if (ImGui.MenuItem("New from Song...")) pick(PickKind.NewFromSong);
        command("Open...", "Editor: Chart Open");
        if (ImGui.BeginMenu("Open Recent", _settings.Recent.Count > 0))
        {
            foreach (var (path, index) in _settings.Recent.Select(static (path, index) => (path, index)).ToArray())
            {
                if (ImGui.MenuItem($"{(_settings.RecentFullPath ? path : Path.GetFileName(path))}##{index}", index < 9 ? $"{index + 1}" : "") || (index < 9 && ImGui.IsKeyPressed(ImGuiKey._1 + index, false)))
                {
                    if (File.Exists(path)) ask(new(PendingKind.Open, path));
                    else
                    {
                        _settings.Recent.Remove(path);
                        _message = $"{path} is not there any more.";
                    }
                    ImGui.CloseCurrentPopup();
                }
                if (!_settings.RecentFullPath) tooltip(path);
            }
            ImGui.Separator();
            if (ImGui.MenuItem("Clear Items")) _settings.Recent.Clear();
            ImGui.EndMenu();
        }
        command("Open Chart Directory...", "Editor: Chart Open Directory", _path is not null);
        ImGui.Separator();
        command("Save", "Editor: Chart Save");
        command("Save As...", "Editor: Chart Save As");
        ImGui.Separator();
        if (ImGui.MenuItem("Exit") && !ask(new(PendingKind.Quit))) _application.RequestQuit();
    }

    private void selectionMenu()
    {
        var (some, range) = (_chart.Selected.Count > 0, _chart.FullRange is not null);
        command("Place/Remove Marker", "Timeline: Place/Remove Marker");
        command("Jump to Marker", "Timeline: Jump to Marker", _chart.Marker is not null);
        command("Select Range to Marker", "Timeline: Select Range to Marker", _chart.Marker is { } marker && marker != _chart.Floor(_chart.Cursor));
        ImGui.Separator();
        command(_chart.Range is { End: null } ? "End Range Selection" : "Start Range Selection", "Timeline: Start/End Range Selection");
        command("Clear Range Selection", "Timeline: Clear Range Selection", _chart.Range is not null);
        ImGui.Separator();
        command("Select All", "Timeline: Select All");
        command("Clear Selection", "Timeline: Clear Selection", some);
        command("Invert Selection", "Timeline: Invert Selection");
        command("Select to End of Chart", "Timeline: Select to End of Chart");
        command("From Range Selection", "Timeline: Select All within Range Selection", range);
        if (ImGui.BeginMenu("Select by Type"))
        {
            if (range) ImGui.TextDisabled("Within the range selection");
            foreach (var (name, which) in Kinds)
                if (ImGui.MenuItem(name, "", false, _chart.Timeline.Items.Any(which))) _chart.SelectWhere(which);
            ImGui.EndMenu();
        }
        ImGui.Separator();
        if (!ImGui.BeginMenu("Refine Selection")) return;
        command("Shift selection Left", "Timeline: Shift selection Left", some);
        command("Shift selection Right", "Timeline: Shift selection Right", some);
        ImGui.Separator();
        foreach (var (name, _, _) in Patterns) command($"Select Item Pattern {name}", $"Timeline: Select Item Pattern {name}", some);
        ImGui.Separator();
        ImGui.BeginDisabled(_settings.Patterns.Count >= 6);
        if (ImGui.Selectable("Add New Pattern...", false, ImGuiSelectableFlags.NoAutoClosePopups)) _settings.Patterns.Add("xoooooo"[..Math.Min(7, _settings.Patterns.Count + 2)]);
        ImGui.EndDisabled();
        for (var index = 0; index < _settings.Patterns.Count; index++)
        {
            var letter = (char)('A' + index);
            command($"Select Custom Pattern {letter}", $"Timeline: Select Item Pattern Custom {letter}", some && _settings.Patterns[index].Length > 0);
            var pattern = _settings.Patterns[index];
            ImGui.SetNextItemWidth(160 * _ui);
            if (ImGui.InputTextWithHint($"##pattern {index}", "Delete?", ref pattern, 64)) _settings.Patterns[index] = string.Concat(pattern.Where(static letter => letter is 'x' or 'o'));
            if (ImGui.IsItemDeactivated() && _settings.Patterns[index].Length == 0) _settings.Patterns.RemoveAt(index--);
        }
        ImGui.EndMenu();
    }

    private static readonly string[] RatioNames = ["2:1 (8th to 4th)", "3:2 (12th to 8th)", "4:3 (16th to 12th)", "1:2 (4th to 8th)", "2:3 (8th to 12th)", "3:4 (12th to 16th)", "0:1 (remove time)", "-1:1 (reverse)"];

    private void transformMenu()
    {
        var notes = _chart.Selected.Any(static item => item.Row == TjaRow.Notes);
        var (some, range) = (_chart.Selected.Count > 0, _chart.FullRange is not null);
        command("Flip Note Types", "Timeline: Flip Note Type", notes);
        command("Toggle Note Sizes", "Timeline: Toggle Note Size", notes);
        command("Quantize Selected Items", "Timeline: Quantize Selected Items", some);
        command("Convert Selected Range to DELAY...", "Timeline: Convert Range to DELAY", range);
        if (ImGui.BeginMenu("Scale/Quantize Items"))
        {
            scaleMenu(some, (over, under) => _chart.ScaleSelected(over, under, _settings.Scale));
            ImGui.EndMenu();
        }
        if (!ImGui.BeginMenu("Scale/Quantize Range")) return;
        scaleMenu(range, (over, under) => _chart.ScaleRange(over, under, _settings.Scale));
        ImGui.EndMenu();
    }

    private void scaleMenu(bool enabled, Action<int, int> scale)
    {
        var how = _settings.Scale;
        toggle("Scale by Tempo", how.ByTempo, value => how with { ByTempo = value }, "Change the tempo instead of the notes' places.");
        toggle("Keep Time Position", how.KeepTime, value => how with { KeepTime = value }, "Change the notes' places and the tempo together, so that everything stays where it is heard.");
        toggle("Keep Time Signature", how.KeepMeter, value => how with { KeepMeter = value }, "Leave the time signatures of a range as they are.");
        toggle("Keep Item Duration", how.KeepLength, value => how with { KeepLength = value }, "Leave drumrolls, balloons and Go-Go ranges as long as they are.");
        toggle("Quantize to Grid", how.ToGrid, value => how with { ToGrid = value }, "Put everything on the current grid.");
        ImGui.Separator();
        for (var index = 0; index < Ratios.Length; index++)
        {
            var (name, over, under) = Ratios[index];
            if (index is 3 or 6) ImGui.Separator();
            var keys = _keys[$"Timeline: {name}"];
            if (ImGui.MenuItem(RatioNames[index], keys.Length > 0 ? keys[0].ToString() : "", false, enabled && !(over == 0 && how.ChangesTempo))) scale(over, under);
        }
        ImGui.Separator();
        ImGui.BeginDisabled(_settings.Ratios.Count >= 6);
        if (ImGui.Selectable("Add New Ratio...", false, ImGuiSelectableFlags.NoAutoClosePopups)) _settings.Ratios.Add([1, 1]);
        ImGui.EndDisabled();
        for (var index = 0; index < _settings.Ratios.Count; index++)
        {
            var ratio = _settings.Ratios[index];
            if (ImGui.MenuItem($"Select Custom Ratio {(char)('A' + index)}: {ratio[0]}:{ratio[1]}", "", false, enabled && ratio[1] != 0)) scale(ratio[0], ratio[1]);
            ImGui.SetNextItemWidth(160 * _ui);
            if (ImGui.InputInt2($"##ratio {index}", ref ratio[0])) (ratio[0], ratio[1]) = (Math.Clamp(ratio[0], -999, 999), Math.Clamp(ratio[1], 0, 999));
            tooltip("0 : 0 deletes it.");
            if (ImGui.IsItemDeactivated() && ratio is [0, 0]) _settings.Ratios.RemoveAt(index--);
        }

        void toggle(string label, bool value, Func<bool, ChartScale> changed, string help)
        {
            if (ImGui.Checkbox(label, ref value)) how = _settings.Scale = changed(value);
            tooltip(help);
        }
    }

    // Difficulties

    private void coursesMenu()
    {
        if (ImGui.BeginMenu("Add New"))
        {
            for (var index = 0; index < Courses.Length; index++)
            {
                if (ImGui.MenuItem(CourseNames[index])) add(index, null);
            }
            ImGui.Separator();
            for (var index = 0; index < Courses.Length; index++)
                if (ImGui.MenuItem($"{CourseNames[index]}, a copy of this one")) add(index, _chart.Chart);
            ImGui.EndMenu();
        }
        compareMenu();
        ImGui.Separator();
        ImGui.TextDisabled("Drag tabs to reorder");

        void add(int course, int? copied)
        {
            var document = _chart.Document.WithNewChart(Courses[course], 1, copied);
            _chart.Change(document, document.Charts.Length - 1, name: "Add Course");
        }
    }

    private int? _draggedTab;

    private void courseTab(int chart)
    {
        ImGui.PushID(chart);
        if (_comparing.Contains(chart)) ImGui.PushStyleColor(ImGuiCol.Text, EditorTheme.Accent);
        else ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.Text));
        if (ImGui.MenuItem(chartName(chart), "", chart == _chart.Chart)) openChart(chart);
        ImGui.PopStyleColor();
        if (ImGui.IsItemActive() && !ImGui.IsItemHovered()) _draggedTab = chart;
        if (_draggedTab is { } dragged && dragged != chart && ImGui.IsMouseDown(ImGuiMouseButton.Left)
            && ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax()))
        {
            var open = _chart.Chart == dragged ? chart : _chart.Chart == chart ? dragged : _chart.Chart;
            _comparing.Clear();
            _chart.Change(_chart.Document.WithSwapped(dragged, chart), open, merge: "order", name: "Reorder Courses");
            _draggedTab = chart;
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _draggedTab = null;
        if (ImGui.BeginPopupContextItem("course"))
        {
            if (ImGui.MenuItem("Edit..."))
            {
                openChart(chart);
                show("Chart Properties");
            }
            if (ImGui.MenuItem("Compare This", "", _comparing.Contains(chart)) && !_comparing.Remove(chart)) _comparing.Add(chart);
            if (ImGui.MenuItem("Delete", "", false, _chart.Document.Charts.Length > 1))
            {
                _comparing.Clear();
                _chart.Change(_chart.Document.WithoutChart(chart), Math.Min(_chart.Chart > chart ? _chart.Chart - 1 : _chart.Chart, _chart.Document.Charts.Length - 2), name: "Delete Course");
            }
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }

    private void openChart(int chart)
    {
        var playing = _playing;
        _chart.Open(chart, _chart.Route);
        if (playing) play(_time);
    }

    // The difficulties and routes drawn under the open one.
    private readonly HashSet<int> _comparing = [];
    private bool _compareRoutes;

    private void compareMenu()
    {
        if (!ImGui.BeginMenu("Compare", _chart.Document.Charts.Length > 1 || _chart.Timeline.HasBranches)) return;
        if (ImGui.MenuItem("Compare All")) _comparing.UnionWith(Enumerable.Range(0, _chart.Document.Charts.Length));
        if (ImGui.MenuItem("Clear Comparison", "", false, _comparing.Count > 0)) _comparing.Clear();
        ImGui.Separator();
        for (var chart = 0; chart < _chart.Document.Charts.Length; chart++)
            if (ImGui.MenuItem($"{chartName(chart)}##compare {chart}", "", _comparing.Contains(chart)) && !_comparing.Remove(chart)) _comparing.Add(chart);
        ImGui.Separator();
        ImGui.MenuItem("Across Branches", "", ref _compareRoutes);
        ImGui.EndMenu();
    }
}
