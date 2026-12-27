using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// PeepoDrumKit's default keys.
public sealed partial class ChartEditorSession
{
    private static readonly int[] KeySteps = [12, 16, 24, 32, 20, 28];
    private static readonly double[] KeySpeeds = [1, .75, .5, .25];
    private static readonly string[] Patterns = ["xo", "xoo", "xooo", "xxoo"];

    // A roll while its key is held: from where the cursor was to where it is let go.
    private (char Symbol, ImGuiKey Key, TjaBeat From)? _roll;

    private static bool pressed(ImGuiKey key, bool repeat = false) => ImGui.IsKeyPressed(key, repeat);

    private void shortcuts()
    {
        var io = ImGui.GetIO();
        var (control, shift, alt) = (io.KeyCtrl, io.KeyShift, io.KeyAlt);
        if (control)
        {
            controlKeys(shift);
            return;
        }

        if (pressed(ImGuiKey.Space)) togglePlay();
        if (alt && pressed(ImGuiKey.P)) testPlay(_chart.FullRange?.Start ?? _chart.Range?.Start ?? 0);
        if (pressed(ImGuiKey.F1)) _showHelp = true;
        if (pressed(ImGuiKey.F6)) _chart.GridFromBar = !_chart.GridFromBar;
        if (pressed(ImGuiKey.F7)) _chart.StepAfterNote = !_chart.StepAfterNote;
        if (pressed(ImGuiKey.F8)) _follow = !_follow;
        if (pressed(ImGuiKey.F9)) _loopRange = !_loopRange;
        if (pressed(ImGuiKey.M)) toggleMetronome();
        if (pressed(ImGuiKey.Tab)) _chart.MarkRange();
        if (pressed(ImGuiKey.Escape)) { _chart.ClearRange(); _chart.Select([]); }

        noteKeys(shift, alt);

        if (pressed(ImGuiKey.W)) _chart.FlipSelected();
        if (pressed(ImGuiKey.Q)) _chart.ResizeSelected();
        if (pressed(ImGuiKey.Delete) || pressed(ImGuiKey.Backspace)) _chart.DeleteSelected();

        var speedStep = shift ? .25 : alt ? .05 : .1;
        if (pressed(ImGuiKey.C, true)) setSpeed(_speed + speedStep);
        if (pressed(ImGuiKey.Z, true)) setSpeed(_speed - speedStep);
        for (var index = 0; index < KeySpeeds.Length; index++)
            if (pressed(index == 3 ? ImGuiKey._0 : ImGuiKey._7 + index)) setSpeed(KeySpeeds[index]);
        if (shift)
        {
            for (var index = 0; index < Patterns.Length; index++)
                if (pressed(ImGuiKey._2 + index)) _chart.SelectPattern(Patterns[index]);
            if (pressed(ImGuiKey.GraveAccent)) _chart.SelectedToScroll();
        }
        else
            for (var index = 0; index < KeySteps.Length; index++)
                if (pressed(ImGuiKey._1 + index)) _chart.Division = KeySteps[index];

        var (divisions, beyond) = shift ? (ChartEditing.RoughDivisions, 12) : alt ? (ChartEditing.FineDivisions, 1) : (ChartEditing.Divisions, 4);
        if (pressed(ImGuiKey.UpArrow, true) || ImGui.IsMouseClicked((ImGuiMouseButton)4)) _chart.StepDivision(1, divisions, beyond);
        if (pressed(ImGuiKey.DownArrow, true) || ImGui.IsMouseClicked((ImGuiMouseButton)3)) _chart.StepDivision(-1, divisions, beyond);
        if (pressed(ImGuiKey.LeftArrow, true)) step(-1);
        if (pressed(ImGuiKey.RightArrow, true)) step(1);
        if (pressed(ImGuiKey.Home)) go(0);
        if (pressed(ImGuiKey.End)) go(_chart.Timeline.End);

        void step(int direction)
        {
            // Playing: a beat, two, or a grid step; stopped: a grid step or a beat.
            TjaBeat? by = _playing ? alt ? null : shift ? 2 : 1 : shift ? 1 : null;
            if (_playing) _chart.Cursor = _chart.Floor(_chart.Cursor);
            _chart.StepCursor(direction, by);
            go(_chart.Cursor);
            if (!_playing && noteAtCursor() is { } note) drum(note.Value[0] is '2' or '4');
        }
    }

    private void go(TjaBeat beat)
    {
        seek(beat);
        _reveal = true;
    }

    private void controlKeys(bool shift)
    {
        if (pressed(ImGuiKey.N)) ask(new(PendingKind.New));
        if (pressed(ImGuiKey.O)) { if (shift) openFolder(); else ask(new(PendingKind.Pick)); }
        if (pressed(ImGuiKey.S)) save(asNew: shift);
        if (pressed(ImGuiKey.Z, true)) { if (shift) _chart.Redo(); else _chart.Undo(); }
        if (pressed(ImGuiKey.Y, true)) _chart.Redo();
        if (pressed(ImGuiKey.A)) _chart.SelectAll();
        if (pressed(ImGuiKey.C)) copy(cut: false);
        if (pressed(ImGuiKey.X)) copy(cut: true);
        if (pressed(ImGuiKey.V)) paste();
        if (pressed(ImGuiKey.Q)) _chart.QuantizeSelected();
        if (pressed(ImGuiKey.LeftArrow, true)) _chart.ShiftSelected(-1);
        if (pressed(ImGuiKey.RightArrow, true)) _chart.ShiftSelected(1);
        if (pressed(ImGuiKey.P)) testPlay(shift ? 0 : _chart.Cursor);
        foreach (var (key, route) in ((ImGuiKey, string)[])[(ImGuiKey._1, "#N"), (ImGuiKey._2, "#E"), (ImGuiKey._3, "#M")])
            if (pressed(key) && _chart.Timeline.HasBranches) _chart.Open(_chart.Chart, route);
    }

    private void noteKeys(bool shift, bool alt)
    {
        foreach (var (key, ka) in ((ImGuiKey, bool)[])[(ImGuiKey.F, false), (ImGuiKey.J, false), (ImGuiKey.D, true), (ImGuiKey.K, true)])
        {
            if (!pressed(key)) continue;
            drum(ka);
            var symbol = ka ? alt ? '4' : '2' : alt ? '3' : '1';
            if (shift && _chart.FullRange is not null) _chart.FillRange(symbol);
            else
            {
                if (_playing) _playedIn.Add(_chart.Round(_chart.Cursor));
                _chart.PlaceNote(symbol, _playing);
                _reveal |= !_playing && _chart.StepAfterNote;
            }
        }
        // A rest: on without a note.
        if (_chart.StepAfterNote && !_playing && (pressed(ImGuiKey.G, true) || pressed(ImGuiKey.H, true))) { _chart.StepCursor(1); _reveal = true; }

        var at = _playing ? _chart.Round(_chart.Cursor) : _chart.Floor(_chart.Cursor);
        foreach (var (key, symbol) in ((ImGuiKey, char)[])[(ImGuiKey.E, '7'), (ImGuiKey.I, '7'), (ImGuiKey.R, '5'), (ImGuiKey.U, '5')])
            if (_roll is null && pressed(key))
            {
                drum(ka: false);
                _roll = (alt ? symbol == '7' ? '9' : '6' : symbol, key, at);
            }
        if (_roll is var (kind, held, from) && !ImGui.IsKeyDown(held))
        {
            _roll = null;
            if (_playing) _playedIn.Add(from < at ? from : at);
            _chart.PlaceLong(kind, from, at);
        }
    }

    private TjaItem? noteAtCursor() => _chart.EventAt(TjaRow.Notes) is { } note && note.Start == _chart.Cursor ? note : null;

    private void toggleMetronome()
    {
        _metronome = !_metronome;
        _sounding = null;
    }

    private void copy(bool cut)
    {
        if (_chart.Selected.Count == 0) return;
        ImGui.SetClipboardText(cut ? _chart.Cut() : _chart.Copy());
    }

    private void paste() => _chart.Paste(ImGui.GetClipboardText() ?? "");
}
