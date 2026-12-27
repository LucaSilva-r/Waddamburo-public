using ImGuiNET;

namespace Waddamburo.Editor;

public sealed partial class ChartEditorSession
{
    private static readonly string[] SettingsPages = ["Files & Saving", "Timeline", "Editor & Preview", "Audio", "Key Bindings", "About"];
    private int _settingsPage = 1;
    private string _search = "";
    private (Command Command, int Index)? _binding;

    private void settingsWindow()
    {
        if (ImGui.BeginChild("pages", new(ImGui.GetFontSize() * 9, 0), ImGuiChildFlags.Borders))
            for (var index = 0; index < SettingsPages.Length; index++)
                if (ImGui.Selectable(SettingsPages[index], index == _settingsPage)) _settingsPage = index;
        ImGui.EndChild();
        ImGui.SameLine();
        if (ImGui.BeginChild("page"))
        {
            ImGui.PushItemWidth(ImGui.GetFontSize() * 12);
            switch (_settingsPage)
            {
                case 0: filesPage(); break;
                case 1: timelinePage(); break;
                case 2: editorPage(); break;
                case 3: audioPage(); break;
                case 4: keysPage(); break;
                case 5: aboutPage(); break;
            }
            ImGui.PopItemWidth();
        }
        ImGui.EndChild();
    }

    private static bool check(string name, bool value, string help = "")
    {
        ImGui.Checkbox(name, ref value);
        if (help.Length > 0) tooltip(help);
        return value;
    }

    private static float number(string name, float value, float step, string format, float least, float most, string help = "")
    {
        if (ImGui.InputFloat(name, ref value, step, step * 5, format) && !float.IsFinite(value)) value = least;
        if (help.Length > 0) tooltip(help);
        return Math.Clamp(value, least, most);
    }

    private static List<int> divisions(string name, List<int> value, string help)
    {
        var text = string.Join(", ", value);
        // Taken when it is left, or every digit typed would be a grid of its own.
        if (ImGui.InputText(name, ref text, 256, ImGuiInputTextFlags.EnterReturnsTrue)
            && text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(static part => int.TryParse(part, out var number) ? number : 0).ToArray() is { Length: > 0 } numbers
            && numbers.All(static number => number is >= 1 and <= 960)) value = [.. numbers.Distinct().Order()];
        tooltip(help + " Notes in a 4/4 measure, with commas between; Enter takes them.");
        return value;
    }

    private void filesPage()
    {
        ImGui.SeparatorText("Defaults");
        var creator = _settings.Creator;
        if (ImGui.InputTextWithHint("Default Creator Name", "n/a", ref creator, 256)) _settings.Creator = creator;
        tooltip("The name that is filled in when creating a new chart.");
        ImGui.SeparatorText("Opening & Recent Files");
        _settings.RecentFullPath = check("Recent files show their full path", _settings.RecentFullPath);
        if (_settingsPath is not null) ImGui.TextDisabled($"Settings are kept in {_settingsPath}");
    }

    private void timelinePage()
    {
        ImGui.SeparatorText("Note Input & Grid");
        _settings.StepAfterNote = _chart.StepAfterNote = check($"Auto-step after note input ({keysOf("Timeline: Toggle Auto-Step After Note Input")})", _settings.StepAfterNote, "The cursor goes on one grid step after a note is placed; hold Shift to stay.");
        _settings.GridFromBar = _chart.GridFromBar = check($"Align grid to bar starts ({keysOf("Timeline: Toggle Grid Origin Between Bar and Song Start")})", _settings.GridFromBar);
        _settings.Divisions = divisions("Grid divisions", _settings.Divisions, "What Up and Down step through.");
        _settings.RoughDivisions = divisions("Rough grid divisions", _settings.RoughDivisions, "With Shift held.");
        _settings.FineDivisions = divisions("Precise grid divisions", _settings.FineDivisions, "With Alt held.");
        _settings.BalloonHits = number("Balloon hits per second", _settings.BalloonHits, .5f, "%.4g", .1f, 100, "How many hits a new balloon asks for.");
        _settings.OnlyInspectorWhenSelected = check("Chart Events locked while events are selected", _settings.OnlyInspectorWhenSelected, "Selected events are then changed in the Chart Inspector only.");
        _settings.KeepOldSelected = check("Insert at selected items: keep the old selection", _settings.KeepOldSelected);
        _settings.SelectInserted = check("Insert at selected items: select the inserted", _settings.SelectInserted);
        ImGui.SeparatorText("Scrolling");
        _settings.InvertWheel = check("Invert the mouse wheel", _settings.InvertWheel);
        _settings.WheelDistance = number("Wheel distance", _settings.WheelDistance, 10, "%.0f px", 1, 2000);
        _settings.WheelDistanceFast = number("Wheel distance with Shift", _settings.WheelDistanceFast, 10, "%.0f px", 1, 4000);
        _settings.WheelZoom = number("Wheel zoom factor", _settings.WheelZoom, .05f, "%.2f", 1.01f, 4);
        _settings.ScrollSpeed = number("Smooth scroll speed", _settings.ScrollSpeed, 1, "%.0f", 1, 200);
        ImGui.SeparatorText("Playback");
        _settings.Follow = check($"Follow the cursor ({keysOf("Timeline: Toggle Playback Cursor Follow")})", _settings.Follow);
        _settings.Loop = check($"Loop the range selection ({keysOf("Timeline: Toggle Loop Playback")})", _settings.Loop);
        _settings.SpeedStep = number("Speed step", _settings.SpeedStep, 1, "%.0f%%", 1, 100);
        _settings.SpeedStepRough = number("Speed step with Shift", _settings.SpeedStepRough, 1, "%.0f%%", 1, 100);
        _settings.SpeedStepFine = number("Speed step with Alt", _settings.SpeedStepFine, 1, "%.0f%%", 1, 100);
        ImGui.SeparatorText("Display");
        _settings.SongTime = check("Show times from the song's start", _settings.SongTime, "Instead of from the chart's first measure.");
        _settings.BranchLines = check("Show branch start lines", _settings.BranchLines, "A yellow line at each #BRANCHSTART.");
    }

    private void editorPage()
    {
        ImGui.SeparatorText("Chart Properties");
        _settings.ShowTranslations = check("Show title and subtitle translations", _settings.ShowTranslations);
        _settings.ShowOtherHeaders = check("Show other headers", _settings.ShowOtherHeaders, "Headers of the file and the course that have no field of their own.");
        _settings.PrefixSubtitle = check("Automatically prefix the subtitle with --", _settings.PrefixSubtitle);
        ImGui.SeparatorText("Events & Branches");
        _settings.ShowScrollType = check("Show Scroll Type", _settings.ShowScrollType, "It is always shown when the chart has one; so are the next ones.");
        _settings.ShowJudgeMove = check("Show JPOS Scroll", _settings.ShowJudgeMove);
        _settings.ShowSudden = check("Show Sudden", _settings.ShowSudden);
        _settings.ShowDelay = check("Show DELAY", _settings.ShowDelay);
        _settings.ShowForcedBranches = check("Show forced branch buttons", _settings.ShowForcedBranches, "Buttons for a branch that always goes to one route.");
        ImGui.SeparatorText("Chart Preview");
        var numbers = _settings.MeasureNumbers;
        if (ImGui.Combo("Measure numbers", ref numbers, "Hide\0Show\0Show on hidden bar lines too\0")) _settings.MeasureNumbers = numbers;
        _settings.BarLinesBehind = check("Always draw bar lines behind notes", _settings.BarLinesBehind);
        _settings.ShowComments = check("Show comments", _settings.ShowComments);
        ImGui.SeparatorText("Appearance");
        var zoom = MathF.Round(_settings.Zoom * 100);
        ImGui.SliderFloat("GUI scale", ref zoom, 50, 300, "%.0f%%");
        // Under the mouse the slider itself would grow away.
        if (ImGui.IsItemActive()) _zoomNext = zoom / 100;
        else if (_zoomNext is { } next && float.IsFinite(next)) (_settings.Zoom, _zoomNext) = (Math.Clamp(next, .5f, 3), null);
    }

    private float? _zoomNext;

    private void audioPage()
    {
        ImGui.SeparatorText("Volume & Sound Effects");
        _settings.Master = volume("Master", _settings.Master);
        _settings.BalloonVolume = volume("Balloon pop", _settings.BalloonVolume);
        _settings.MetronomeVolume = volume("Metronome", _settings.MetronomeVolume);
        _settings.RollHits = number("Drumroll hits per second", _settings.RollHits, .5f, "%.4g", 1, 60, "How fast drumrolls sound during playback.");
        ImGui.TextDisabled("The song's and the drum's own volumes are the chart's, in Chart Properties.");
        if (_audio is null) ImGui.TextDisabled("There is no sound: no audio device was found.");

        float volume(string name, float value)
        {
            var percent = value * 100;
            if (ImGui.SliderFloat(name, ref percent, 0, 100, "%.0f%%", ImGuiSliderFlags.AlwaysClamp) && float.IsFinite(percent)) _sounding = null;
            return percent / 100;
        }
    }

    private void keysPage()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Type to search...", ref _search, 64);
        ImGui.TextDisabled("Click a key to change it, right-click to take it away.");
        if (!ImGui.BeginTable("keys", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable)) return;
        foreach (var command in _commands)
        {
            var keys = _keys[command.Name];
            if (_search.Length > 0 && !command.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) && !keys.Any(key => key.ToString().Contains(_search, StringComparison.OrdinalIgnoreCase))) continue;
            ImGui.PushID(command.Name);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var custom = _settings.Keys.ContainsKey(command.Name);
            if (custom) ImGui.TextColored(EditorTheme.Accent, command.Name);
            else ImGui.TextUnformatted(command.Name);
            ImGui.TableNextColumn();
            for (var index = 0; index <= keys.Length; index++)
            {
                if (index > 0) ImGui.SameLine();
                var waiting = _binding is var (bound, at) && bound == command && at == index;
                // The same key on two commands does both.
                var twice = index < keys.Length && _commands.Any(other => other != command && !both(other, command) && _keys[other.Name].Contains(keys[index]));
                if (twice) ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, .6f, .3f, 1));
                if (ImGui.Button($"{(waiting ? "[Press any Key]" : index < keys.Length ? keys[index].ToString() : "+")}##{index}")) _binding = (command, index);
                if (twice)
                {
                    ImGui.PopStyleColor();
                    tooltip("Another command has this key too.");
                }
                if (index < keys.Length && ImGui.IsItemClicked(ImGuiMouseButton.Right)) bind(command, [.. keys.Where((_, other) => other != index)]);
            }
            if (custom)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Default")) bind(command, command.Default);
            }
            ImGui.PopID();
        }
        ImGui.EndTable();

        static bool both(Command one, Command other) => one.Name.StartsWith("Tempo Calculator", StringComparison.Ordinal) != other.Name.StartsWith("Tempo Calculator", StringComparison.Ordinal);
    }

    // The next key pressed is the command's; a click elsewhere leaves it as it was.
    private void readBinding()
    {
        if (_binding is not var (command, index)) return;
        if (_frame > 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _binding = null;
            return;
        }
        var io = ImGui.GetIO();
        foreach (var key in KeyChord.All)
        {
            if (!ImGui.IsKeyPressed(key, false)) continue;
            var keys = _keys[command.Name].ToList();
            var chord = new KeyChord(key, io.KeyCtrl, io.KeyShift, io.KeyAlt);
            if (index < keys.Count) keys[index] = chord;
            else keys.Add(chord);
            bind(command, [.. keys.Distinct()]);
            _binding = null;
            return;
        }
    }

    private static void aboutPage()
    {
        ImGui.TextUnformatted("Waddamburo chart editor");
        ImGui.TextWrapped("It works the way PeepoDrumKit does, whose keys, mouse and panels its users know, and writes TJA files the way it does. It shares no code with it.");
    }

    // The keys and the mouse, as they are bound now.
    private void guideWindow()
    {
        foreach (var (title, lines) in guide())
        {
            if (!header(title) || !ImGui.BeginTable(title, 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV)) continue;
            foreach (var (what, keys) in lines)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.PushTextWrapPos();
                ImGui.TextUnformatted(what);
                ImGui.TableNextColumn();
                ImGui.TextColored(EditorTheme.Accent, keys);
                ImGui.PopTextWrapPos();
            }
            ImGui.EndTable();
        }

        (string Title, (string What, string Keys)[] Lines)[] guide() =>
        [
            ("Notes",
            [
                ("Place or remove a don", keysOf("Timeline: Place Note Don")), ("Place or remove a ka", keysOf("Timeline: Place Note Ka")),
                ("Balloon: hold, move the cursor, let go", keysOf("Timeline: Place Note Balloon")), ("Drumroll: the same way", keysOf("Timeline: Place Note Drumroll")),
                ("A big one", "Alt + the note's key"), ("Fill the range selection", "Shift + the note's key"),
                ("Selected notes: don or ka, small or big", $"{keysOf("Timeline: Flip Note Type")}, {keysOf("Timeline: Toggle Note Size")}"),
                ("Remove what is selected", keysOf("Timeline: Delete Selection")),
            ]),
            ("Cursor & Grid",
            [
                ("Move the cursor", $"Left click, {keysOf("Timeline: Step Cursor Left")}, {keysOf("Timeline: Step Cursor Right")} (Shift: a beat)"),
                ("Finer or coarser grid", $"{keysOf("Timeline: Increase Grid Division")}, {keysOf("Timeline: Decrease Grid Division")} (Shift: rough, Alt: precise)"),
                ("Grid 1/12, 1/16, 1/24, 1/32, 1/20, 1/28", "1 to 6"),
                ("Start and end of the timeline", $"{keysOf("Timeline: Jump to Timeline Start")}, {keysOf("Timeline: Jump to Timeline End")}"),
                ("Play and pause", keysOf("Timeline: Toggle Playback")),
                ("Playback speed", $"{keysOf("Timeline: Increase Playback Speed")}, {keysOf("Timeline: Decrease Playback Speed")}, 7 to 0 (Shift: rough, Alt: precise)"),
                ("Metronome", keysOf("Timeline: Toggle Metronome")),
            ]),
            ("Mouse",
            [
                ("Scroll", "Wheel (Shift: faster, Ctrl: up and down)"), ("Zoom", "Alt + wheel"), ("Move the view", "Drag with the middle button"),
                ("Select with a box", "Drag with the right button (Shift: add, Alt: take out, both: swap)"), ("Move the selected, or change a roll's length", "Drag it, or its end"),
                ("Change the tempo so that a measure line fits the song", "Ctrl + drag the line in the timeline's header"),
                ("Change a value", "Drag its name left and right (panels)"),
            ]),
            ("Selection",
            [
                ("Range selection: its start, then its end", keysOf("Timeline: Start/End Range Selection")), ("Clear the range", keysOf("Timeline: Clear Range Selection")),
                ("Select all", keysOf("Timeline: Select All")), ("The neighbours of what is selected", $"{keysOf("Timeline: Shift selection Left")}, {keysOf("Timeline: Shift selection Right")}"),
                ("Of the selected keep xo, xoo, xooo, xxoo", "Shift + 2 to 5"),
                ("Marker: place, jump to it, range to it", $"{keysOf("Timeline: Place/Remove Marker")}, {keysOf("Timeline: Jump to Marker")}, {keysOf("Timeline: Select Range to Marker")}"),
                ("Scroll speeds at the selected notes", keysOf("Timeline: Convert Selection to Scroll Changes")),
            ]),
            ("Files",
            [
                ("New, open, save, save as", $"{keysOf("Editor: Chart New")}, {keysOf("Editor: Chart Open")}, {keysOf("Editor: Chart Save")}, {keysOf("Editor: Chart Save As")}"),
                ("Undo, redo", $"{keysOf("Editor: Undo")}, {keysOf("Editor: Redo")}"),
                ("Open a chart, or start one from a song", "Drop the file on the window"),
                ("Test play from the cursor, the start, the marker", $"{keysOf("Test Play: Start from Cursor")}, {keysOf("Test Play: Start from Beginning")}, {keysOf("Test Play: Start from Marker")}"),
                ("All keys, and to change them", $"Settings ({keysOf("Editor: Open Settings")}), Key Bindings"),
            ]),
        ];
    }
}
