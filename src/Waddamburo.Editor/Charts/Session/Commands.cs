using System.Diagnostics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// Everything a key does, by the names and with the keys PeepoDrumKit has.
public sealed partial class ChartEditorSession
{
    // Loose: Shift and Alt held besides change what it does, not whether. Repeat: again while the key is held.
    private sealed record Command(string Name, Action Run, KeyChord[] Default, bool Loose = false, bool Repeat = false);

    private static readonly (string Name, string Pattern, ImGuiKey Key)[] Patterns = [("xo", "xo", ImGuiKey._2), ("xoo", "xoo", ImGuiKey._3), ("xooo", "xooo", ImGuiKey._4), ("xxoo", "xxoo", ImGuiKey._5)];
    private static readonly (string Name, int Over, int Under)[] Ratios =
    [
        ("Expand Item/Range Time 2:1", 2, 1), ("Expand Item/Range Time 3:2", 3, 2), ("Expand Item/Range Time 4:3", 4, 3),
        ("Compress Item/Range Time 1:2", 1, 2), ("Compress Item/Range Time 2:3", 2, 3), ("Compress Item/Range Time 3:4", 3, 4),
        ("Compress Item/Range Time 0:1", 0, 1), ("Reverse Item/Range Time -1:1", -1, 1),
    ];
    private static readonly (int Division, ImGuiKey Key)[] GridKeys =
    [
        (4, 0), (5, 0), (6, 0), (7, 0), (8, 0), (9, 0), (10, 0), (12, ImGuiKey._1), (14, 0), (16, ImGuiKey._2), (18, 0), (20, ImGuiKey._5), (24, ImGuiKey._3),
        (28, ImGuiKey._6), (32, ImGuiKey._4), (36, 0), (40, 0), (48, 0), (64, 0), (96, 0), (192, 0),
    ];

    private readonly List<Command> _commands = [];
    private readonly Dictionary<string, KeyChord[]> _keys = [];
    private (string Text, long At)? _status;

    // A roll while its key is held: from where the cursor was to where it is let go.
    private (char Symbol, string Command, TjaBeat From)? _roll;

    private void addCommands()
    {
        void add(string name, Action run, params KeyChord[] keys) => _commands.Add(new(name, run, keys));
        void loose(string name, Action run, params ImGuiKey[] keys) => _commands.Add(new(name, run, [.. keys.Select(static key => new KeyChord(key))], Loose: true));
        void repeated(string name, Action run, bool loose, params KeyChord[] keys) => _commands.Add(new(name, run, keys, loose, Repeat: true));
        static KeyChord key(ImGuiKey key) => new(key);
        static KeyChord control(ImGuiKey key) => new(key, Control: true);
        static KeyChord controlShift(ImGuiKey key) => new(key, Control: true, Shift: true);
        static KeyChord shift(ImGuiKey key) => new(key, Shift: true);
        static KeyChord alt(ImGuiKey key) => new(key, Alt: true);

        // F11 itself is the window's own.
        add("Editor: Toggle Fullscreen", _application.ToggleFullscreen, alt(ImGuiKey.Enter), alt(ImGuiKey.KeypadEnter));
        add("Editor: Zoom In", () => _settings.Zoom = Math.Min(3, _settings.Zoom + .1f), control(ImGuiKey.Equal), control(ImGuiKey.KeypadAdd));
        add("Editor: Zoom Out", () => _settings.Zoom = Math.Max(.5f, _settings.Zoom - .1f), control(ImGuiKey.Minus), control(ImGuiKey.KeypadSubtract));
        add("Editor: Reset Zoom", () => _settings.Zoom = 1, control(ImGuiKey._0));
        repeated("Editor: Undo", _chartUndo, false, control(ImGuiKey.Z));
        repeated("Editor: Redo", _chartRedo, false, control(ImGuiKey.Y), controlShift(ImGuiKey.Z));
        add("Editor: Open Help", () => show("Usage Guide"), key(ImGuiKey.F1));
        add("Editor: Open Chart Stats", () => show("Stats"), key(ImGuiKey.F3));
        add("Editor: Open Chart Lyrics", () => show("Chart Lyrics"));
        add("Editor: Open Comments", () => show("Comments"));
        add("Editor: Toggle Preview Comments", () => _settings.ShowComments ^= true);
        add("Editor: Open Text Editor", () => show("Text Editor"));
        add("Editor: Open Utilities", () => show("Utilities"));
        add("Editor: Open Settings", () => show("Settings"), control(ImGuiKey.Comma));
        add("Editor: Open Templates", () => show("Templates"));
        add("Editor: Open Chart Branches", () => show("Chart Branches"));
        add("Editor: Increase Master Volume 10%", () => setMaster(_settings.Master + .1f));
        add("Editor: Decrease Master Volume 10%", () => setMaster(_settings.Master - .1f));
        add("Editor: Chart New", () => ask(new(PendingKind.New)), control(ImGuiKey.N));
        add("Editor: Chart Open", () => ask(new(PendingKind.Pick)), control(ImGuiKey.O));
        add("Editor: Chart Open Directory", openFolder, controlShift(ImGuiKey.O));
        add("Editor: Chart Save", () => save(asNew: false), control(ImGuiKey.S));
        add("Editor: Chart Save As", () => save(asNew: true), controlShift(ImGuiKey.S));

        loose("Timeline: Place Note Don", () => placeNote(ka: false), ImGuiKey.F, ImGuiKey.J);
        loose("Timeline: Place Note Ka", () => placeNote(ka: true), ImGuiKey.D, ImGuiKey.K);
        loose("Timeline: Place Note Balloon", () => startLong("Timeline: Place Note Balloon", '7', '9'), ImGuiKey.E, ImGuiKey.I);
        loose("Timeline: Place Note Drumroll", () => startLong("Timeline: Place Note Drumroll", '5', '6'), ImGuiKey.R, ImGuiKey.U);
        add("Timeline: Place Note Adlib", () => placeNote('F'));
        add("Timeline: Place Note KaDon", () => placeNote('G'));
        add("Timeline: Place Note Bomb", () => placeNote('C'));
        loose("Timeline: Place Note Fuseroll", () => startLong("Timeline: Place Note Fuseroll", 'D', 'D'));
        repeated("Timeline: Place Rest / Step Cursor", () => { if (!_playing) step(1); }, true, key(ImGuiKey.G), key(ImGuiKey.H));
        add("Timeline: Select Normal Branch", () => _chart.Open(_chart.Chart, "#N"), control(ImGuiKey._1));
        add("Timeline: Select Expert Branch", () => openRoute("#E"), control(ImGuiKey._2));
        add("Timeline: Select Master Branch", () => openRoute("#M"), control(ImGuiKey._3));
        add("Timeline: Cut", () => copy(cut: true), control(ImGuiKey.X));
        add("Timeline: Copy", () => copy(cut: false), control(ImGuiKey.C));
        add("Timeline: Paste", paste, control(ImGuiKey.V));
        add("Timeline: Delete Selection", () => _chart.DeleteSelected(), key(ImGuiKey.Delete));
        add("Timeline: Place/Remove Marker", () => _chart.ToggleMarker(), control(ImGuiKey.M));
        add("Timeline: Jump to Marker", () => { if (_chart.Marker is { } marker) go(marker); }, alt(ImGuiKey.M));
        add("Timeline: Select Range to Marker", () => _chart.RangeToMarker(), shift(ImGuiKey.M));
        add("Timeline: Start/End Range Selection", () => _chart.MarkRange(), key(ImGuiKey.Tab));
        add("Timeline: Select All", () => _chart.SelectAll(), control(ImGuiKey.A));
        add("Timeline: Clear Selection", () => _chart.Select([]));
        add("Timeline: Clear Range Selection", () => _chart.ClearRange(), key(ImGuiKey.Escape));
        add("Timeline: Invert Selection", () => _chart.InvertSelection());
        add("Timeline: Select to End of Chart", () => _chart.SelectToEnd());
        add("Timeline: Select All within Range Selection", () => _chart.SelectInRange());
        repeated("Timeline: Shift selection Left", () => _chart.ShiftSelected(-1), false, control(ImGuiKey.LeftArrow));
        repeated("Timeline: Shift selection Right", () => _chart.ShiftSelected(1), false, control(ImGuiKey.RightArrow));
        foreach (var (name, pattern, at) in Patterns) add($"Timeline: Select Item Pattern {name}", () => _chart.SelectPattern(pattern), shift(at));
        for (var index = 0; index < 6; index++)
        {
            var custom = index;
            add($"Timeline: Select Item Pattern Custom {(char)('A' + index)}", () => { if (custom < _settings.Patterns.Count) _chart.SelectPattern(_settings.Patterns[custom]); },
                controlShift(ImGuiKey._1 + index));
        }
        foreach (var (name, row) in ((string, TjaRow)[])[("Tempo Change", TjaRow.Tempo), ("Time Signature Change", TjaRow.Meter), ("Scroll Change", TjaRow.Scroll), ("Bar Line Change", TjaRow.BarLine),
            ("Scroll Type", TjaRow.ScrollType), ("JPOS Scroll", TjaRow.JudgeMove), ("Sudden", TjaRow.Sudden), ("Go-Go Range", TjaRow.GoGo), ("Lyric", TjaRow.Lyric)])
            add($"Timeline: Insert {name} at Selected Items", () => insertAtSelected(row));
        add("Timeline: Set Time Signature from Range Selection", () => _chart.SetMeterFromRange());
        add("Timeline: Set JPOS Scroll Duration from Range Selection", () => { if (rangeSeconds() is { } seconds) setJudgeMove(duration: seconds); });
        add("Timeline: Set Sudden Appearance Offset from Range Selection", () => { if (rangeSeconds() is { } seconds) setSudden(appear: seconds); });
        add("Timeline: Set Sudden Movement Offset from Range Selection", () => { if (rangeSeconds() is { } seconds) setSudden(move: seconds); });
        add("Timeline: Set Go-Go Range from Range Selection", () => _chart.SetGoGo());
        add("Timeline: Convert Selection to Scroll Changes", () => insertAtSelected(TjaRow.Scroll), shift(ImGuiKey.GraveAccent));
        add("Timeline: Flip Note Type", () => { _chart.FlipSelected(); drumSelected(); }, key(ImGuiKey.W));
        add("Timeline: Toggle Note Size", () => { _chart.ResizeSelected(); drumSelected(); }, key(ImGuiKey.Q));
        add("Timeline: Quantize Selected Items", () => _chart.QuantizeSelected(), control(ImGuiKey.Q));
        add("Timeline: Convert Range to DELAY", () => _askDelay = true);
        foreach (var (name, over, under) in Ratios) add($"Timeline: {name}", () => scale(over, under));
        for (var index = 0; index < 6; index++)
        {
            var custom = index;
            add($"Timeline: Scale Item/Range Time Custom {(char)('A' + index)}", () => { if (custom < _settings.Ratios.Count) scale(_settings.Ratios[custom][0], _settings.Ratios[custom][1]); });
        }
        repeated("Timeline: Step Cursor Left", () => step(-1), true, key(ImGuiKey.LeftArrow));
        repeated("Timeline: Step Cursor Right", () => step(1), true, key(ImGuiKey.RightArrow));
        add("Timeline: Jump to Timeline Start", () => _cameraTo = -Margin, key(ImGuiKey.Home));
        add("Timeline: Jump to Timeline End", () => _cameraTo = (float)(mapDuration() * PixelsPerSecond * _zoomTo) - _area.X * .5f, key(ImGuiKey.End));
        repeated("Timeline: Increase Grid Division", () => stepDivision(1), true, key(ImGuiKey.UpArrow));
        repeated("Timeline: Decrease Grid Division", () => stepDivision(-1), true, key(ImGuiKey.DownArrow));
        foreach (var (division, at) in GridKeys) add($"Timeline: Set Grid Division 1 / {division}", () => _chart.Division = division, at == 0 ? [] : [key(at)]);
        repeated("Timeline: Increase Playback Speed", () => stepSpeed(1), true, key(ImGuiKey.C));
        repeated("Timeline: Decrease Playback Speed", () => stepSpeed(-1), true, key(ImGuiKey.Z));
        foreach (var (percent, at) in ((int, ImGuiKey)[])[(100, ImGuiKey._7), (75, ImGuiKey._8), (50, ImGuiKey._9), (25, ImGuiKey._0)])
            add($"Timeline: Set Playback Speed {percent}%", () => setSpeed(percent / 100d), key(at));
        loose("Timeline: Toggle Playback", togglePlay, ImGuiKey.Space);
        add("Timeline: Toggle Playback Cursor Follow", () => say($"Follow cursor during playback: {onOff(_settings.Follow ^= true)}"), key(ImGuiKey.F8));
        add("Timeline: Toggle Auto-Step After Note Input", () => say($"Auto-step after note input: {onOff(_chart.StepAfterNote = _settings.StepAfterNote ^= true)}"), key(ImGuiKey.F7));
        add("Timeline: Toggle Grid Origin Between Bar and Song Start", () => say($"Grid origin: {((_chart.GridFromBar = _settings.GridFromBar ^= true) ? "Bar start" : "Song start")}"), key(ImGuiKey.F6));
        add("Timeline: Toggle Loop Playback", () => say($"Loop playback: {onOff(_settings.Loop ^= true)}"), key(ImGuiKey.F9));
        add("Timeline: Toggle Metronome", () => { _metronome = !_metronome; _sounding = null; say($"Metronome: {onOff(_metronome)}"); }, key(ImGuiKey.M));

        add("Test Play: Start from Beginning", () => testPlay(0), controlShift(ImGuiKey.P));
        add("Test Play: Start from Cursor", () => testPlay(_chart.Cursor), control(ImGuiKey.P));
        add("Test Play: Start from Marker", () => { if (testPlayMark() is { } mark) testPlay(mark); }, alt(ImGuiKey.P));
        add("Tempo Calculator: Tap", tap, key(ImGuiKey.Space));
        add("Tempo Calculator: Reset", resetTaps, key(ImGuiKey.Escape));

        readKeys();
        static string onOff(bool on) => on ? "On" : "Off";
    }

    private void _chartUndo() => _chart.Undo();
    private void _chartRedo() => _chart.Redo();

    private void readKeys()
    {
        foreach (var command in _commands)
            _keys[command.Name] = _settings.Keys.TryGetValue(command.Name, out var bound) ? [.. bound.Select(KeyChord.Parse).OfType<KeyChord>()] : command.Default;
    }

    private void bind(Command command, KeyChord[] keys)
    {
        _keys[command.Name] = keys;
        if (keys.SequenceEqual(command.Default)) _settings.Keys.Remove(command.Name);
        else _settings.Keys[command.Name] = [.. keys.Select(static key => key.ToString())];
    }

    private string keysOf(string command) => string.Join(" or ", _keys[command]);

    private void run(string command) => _commands.First(item => item.Name == command).Run();

    private void shortcuts()
    {
        var io = ImGui.GetIO();
        // The tempo calculator's keys are only its own, and first, while it has the focus.
        var tapping = _focused == "BPM & Offset";
        foreach (var command in _commands)
        {
            var calculator = command.Name.StartsWith("Tempo Calculator", StringComparison.Ordinal);
            if (calculator && !tapping) continue;
            foreach (var chord in _keys[command.Name])
            {
                if (!ImGui.IsKeyPressed(chord.Key, command.Repeat)) continue;
                var pressed = new KeyChord(chord.Key, io.KeyCtrl, io.KeyShift, io.KeyAlt);
                if (tapping && !calculator && _commands.Any(other => other.Name.StartsWith("Tempo Calculator", StringComparison.Ordinal) && _keys[other.Name].Contains(pressed))) continue;
                if (pressed != chord && !(command.Loose && pressed.Control == chord.Control && (pressed.Shift || !chord.Shift) && (pressed.Alt || !chord.Alt)
                    // Another command's own keys are not this one with a modifier.
                    && !_commands.Any(other => _keys[other.Name].Contains(pressed)))) continue;
                command.Run();
                break;
            }
        }
        if (ImGui.IsMouseClicked((ImGuiMouseButton)4)) stepDivision(1);
        if (ImGui.IsMouseClicked((ImGuiMouseButton)3)) stepDivision(-1);
    }

    // On every frame, a question open or not: a key let go ends its roll.
    private void endLong()
    {
        if (_roll is not var (symbol, command, from) || _keys[command].Any(static chord => ImGui.IsKeyDown(chord.Key))) return;
        _roll = null;
        var to = longEnd();
        if (_playing) _playedIn.Add(from < to ? from : to);
        _chart.PlaceLong(symbol, from, to, _settings.BalloonHits);
    }

    private TjaBeat longEnd() => _playing ? _chart.Round(_chart.Cursor) : _chart.Floor(_chart.Cursor);

    private void startLong(string command, char small, char big)
    {
        if (_roll is not null) return;
        drum('1');
        _roll = (ImGui.GetIO().KeyAlt ? big : small, command, longEnd());
    }

    private void placeNote(bool ka) => placeNote(ka ? ImGui.GetIO().KeyAlt ? '4' : '2' : ImGui.GetIO().KeyAlt ? '3' : '1');

    private void placeNote(char symbol)
    {
        var shift = ImGui.GetIO().KeyShift;
        drum(symbol);
        if (shift && _chart.FullRange is not null)
        {
            _chart.FillRange(symbol);
            return;
        }
        if (_playing) _playedIn.Add(_chart.Round(_chart.Cursor));
        _chart.PlaceNote(symbol, _playing);
        if (!_playing && _chart.StepAfterNote && !shift) step(1);
    }

    private void step(int direction)
    {
        var io = ImGui.GetIO();
        // Playing: a beat, two, or a grid step; stopped: a grid step or a beat.
        TjaBeat? by = _playing ? io.KeyAlt ? null : io.KeyShift ? 2 : 1 : io.KeyShift ? 1 : null;
        if (_playing) _chart.Cursor = _chart.Floor(_chart.Cursor);
        _chart.StepCursor(direction, by);
        go(_chart.Cursor);
        if (!_playing) drumAtCursor();
    }

    private void go(TjaBeat beat)
    {
        seek(beat);
        _reveal = true;
    }

    private void stepDivision(int direction)
    {
        var io = ImGui.GetIO();
        var (divisions, beyond) = io.KeyShift ? (_settings.RoughDivisions, 12) : io.KeyAlt ? (_settings.FineDivisions, 1) : (_settings.Divisions, 4);
        _chart.StepDivision(direction, divisions, beyond);
    }

    private void stepSpeed(int direction)
    {
        var io = ImGui.GetIO();
        var by = Math.Max(1, io.KeyShift ? _settings.SpeedStepRough : io.KeyAlt ? _settings.SpeedStepFine : _settings.SpeedStep);
        // To the next multiple of the step.
        var steps = _speed * 100 / by;
        setSpeed((direction > 0 ? Math.Floor(steps + 1.001) : Math.Ceiling(steps - 1.001)) * by / 100);
    }

    private void openRoute(string route)
    {
        if (_chart.Timeline.HasBranches) _chart.Open(_chart.Chart, route);
    }

    private void insertAtSelected(TjaRow row) => _chart.InsertAtSelected(row, _settings.KeepOldSelected, _settings.SelectInserted);

    private void scale(int over, int under)
    {
        if (_chart.FullRange is not null) _chart.ScaleRange(over, under, _settings.Scale);
        else _chart.ScaleSelected(over, under, _settings.Scale);
        drumSelected();
    }

    private double? rangeSeconds() => _chart.FullRange is var (start, end) ? Math.Round(_chart.Timeline.TimeAt(end.Value) - _chart.Timeline.TimeAt(start.Value), 6) : null;

    private TjaBeat? testPlayMark() => _chart.Marker ?? _chart.Range?.Start;

    private void setMaster(float volume) => say($"Master volume: {(_settings.Master = Math.Clamp(volume, 0, 1)) * 100:0}%");

    private void say(string text) => _status = (text, Stopwatch.GetTimestamp());

    private void copy(bool cut)
    {
        if (_chart.Selected.Count == 0) return;
        ImGui.SetClipboardText(cut ? _chart.Cut() : _chart.Copy());
    }

    private void paste()
    {
        if (_chart.Paste(ImGui.GetClipboardText() ?? "")) drumSelected();
    }

    private void drumAtCursor()
    {
        if (_chart.EventAt(TjaRow.Notes) is { } note && note.Start == _chart.Cursor) drum(note.Value[0]);
    }

    private void drumSelected()
    {
        if (_chart.Selected.Where(static item => item.Row == TjaRow.Notes).MinBy(static item => item.Start) is { } note) drum(note.Value[0]);
    }
}
