using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

public sealed partial class ChartEditorSession
{
    private const float PixelsPerSecond = 300, SmallNote = 14, BigNote = 20;
    private static readonly TjaRow[] AlwaysShown = [TjaRow.Tempo, TjaRow.Meter, TjaRow.Notes, TjaRow.Scroll, TjaRow.BarLine, TjaRow.GoGo, TjaRow.Lyric];

    // Sizes of a window that is not zoomed.
    private float SidebarWidth => 240 * _ui;
    private float HeaderHeight => 34 * _ui;
    private float RowHeight => 32 * _ui;
    private float MapHeight => 40 * _ui;
    private float Margin => 32 * _ui;

    private static readonly uint Canvas = rgb(0x282828), Sidebar = rgb(0x323232), RowLine = rgb(0x3c3c3c), BarColor = rgb(0x7d7d7d, .6f), BeatColor = rgb(0x7d7d7d, .28f), GridColor = rgb(0x7d7d7d, .13f),
        WaveColor = rgb(0x7d7d7d, .26f), TripletColor = rgb(0xd8564c, .2f), QuintupletColor = rgb(0x22bcb3, .22f), SeptupletColor = rgb(0xff97ff, .18f), BranchColor = rgb(0xffff00, .8f), BoxColor = rgb(0xe0e0e0, .4f), CursorColor = rgb(0x85ad75), RangeColor = rgb(0x85ad75, .2f), TextColor = rgb(0xdedede), DimText = rgb(0x969696), Dark = rgb(0x1e1e1e), White = rgb(0xffffff),
        DonColor = rgb(0xf34128), KaColor = rgb(0x51c3c2), RollColor = rgb(0xf4b713), BalloonColor = rgb(0xfd7800), GoGoColor = rgb(0xd8564c, .75f), MarkerColor = rgb(0x5fd35f), SelectedColor = rgb(0xffffff, .22f);

    private enum Gesture { None, Cursor, Scrub, Box, Pan, Move, Resize, Map, Cell, Retune }

    private Gesture _gesture;
    private Vector2 _pressedAt;
    private double _dragFrom;
    private TjaBeat _dragBeat;
    // The view: pixels scrolled and the zoom, and where both are going.
    private float _camera = -32, _cameraTo = -32, _zoom = 1, _zoomTo = 1, _down;
    private bool _reveal;
    private int _cell; // of the header's three, the one dragged
    private float _cellMoved;
    private Vector2 _origin, _area; // the canvas right of the sidebar, header included

    private static uint rgb(uint color, float alpha = 1) => ImGui.ColorConvertFloat4ToU32(new((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, alpha));

    private float x(double time) => _origin.X + (float)(time * PixelsPerSecond * _zoom - _camera);
    private float x(TjaBeat beat) => x(_chart.Timeline.TimeAt(beat.Value));
    private double timeAt(float x) => (x - _origin.X + _camera) / (PixelsPerSecond * _zoom);
    private TjaBeat beatAt(float x) => TjaBeat.Near(Math.Max(0, _chart.Timeline.BeatAt(timeAt(x))));

    private void timeline()
    {
        var position = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        if (size.X < SidebarWidth + 64 || size.Y < HeaderHeight + MapHeight) return;
        (_origin, _area) = (position + new Vector2(SidebarWidth, 0), new(size.X - SidebarWidth, size.Y - MapHeight));
        var draw = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton("canvas", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        var hovered = ImGui.IsItemHovered();

        var rows = shownRows();
        var height = rows.Sum(rowHeight);
        _down = Math.Clamp(_down, 0, Math.Max(0, height - (_area.Y - HeaderHeight)));
        mouse(hovered, rows);
        moveCamera();

        draw.AddRectFilled(position, position + size, Canvas);
        draw.PushClipRect(_origin, _origin + _area, true);
        drawWaveform(draw);
        drawGrid(draw);
        draw.PushClipRect(_origin with { Y = _origin.Y + HeaderHeight }, _origin + _area, true);
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            drawRow(draw, row, y);
            y += rowHeight(row);
            draw.AddLine(new(_origin.X, y), new(_origin.X + _area.X, y), RowLine);
        }
        draw.PopClipRect();
        drawCursor(draw);
        draw.PopClipRect();
        drawSidebar(draw, position, rows);
        drawMap(draw, new(_origin.X, _origin.Y + _area.Y), _area.X);
    }

    /// <summary>A row of the timeline; one of notes may be another difficulty's or route's.</summary>
    private readonly record struct Strip(TjaRow Row, int Chart, string Route);

    private Strip[] shownRows()
    {
        var used = new HashSet<TjaRow>(AlwaysShown);
        foreach (var item in _chart.Timeline.Items) used.Add(item.Row);
        return [.. Enum.GetValues<TjaRow>().Where(used.Contains).SelectMany(row => row == TjaRow.Notes ? lanes(allRoutes: true) : [open(row)])];
    }

    private Strip open(TjaRow row) => new(row, _chart.Chart, _chart.Route);

    private bool isOpen(Strip row) => row.Chart == _chart.Chart && row.Route == _chart.Route;

    // The open chart's notes, its other routes and what it is compared with, always in the same order.
    private IEnumerable<Strip> lanes(bool allRoutes)
    {
        for (var chart = 0; chart < _chart.Document.Charts.Length; chart++)
        {
            if (chart != _chart.Chart && !_comparing.Contains(chart)) continue;
            var mine = chart == _chart.Chart;
            var branched = ((mine && allRoutes) || _compareRoutes) && timelineOf(chart, "#N").HasBranches;
            foreach (var route in (string[])["#N", "#E", "#M"])
                if (branched || route == (mine ? _chart.Route : "#N"))
                    yield return new(TjaRow.Notes, chart, route);
        }
    }

    private readonly Dictionary<(int Chart, string Route), TjaTimeline> _others = [];

    private TjaTimeline timelineOf(int chart, string route)
    {
        if (chart == _chart.Chart && route == _chart.Route) return _chart.Timeline;
        if (_others.TryGetValue((chart, route), out var there) && ReferenceEquals(there.Document, _chart.Document)) return there;
        return _others[(chart, route)] = new(_chart.Document, chart, route);
    }

    private float rowHeight(Strip row) => row.Row == TjaRow.Notes ? 48 * _ui : RowHeight;

    // Which note of the combo each is.
    private TjaTimeline? _countedOf;
    private readonly Dictionary<TjaBeat, int> _combos = [];

    private int comboAt(TjaBeat beat)
    {
        if (!ReferenceEquals(_countedOf, _chart.Timeline))
        {
            (_countedOf, var combo) = (_chart.Timeline, 0);
            _combos.Clear();
            foreach (var item in _chart.Timeline.Items)
                if (counts(item)) _combos[item.Start] = ++combo;
        }
        return _combos.GetValueOrDefault(beat);
    }

    private static bool counts(TjaItem item) => item.Row == TjaRow.Notes && item.Value[0] is '1' or '2' or '3' or '4' or 'A' or 'a' or 'B' or 'b' or 'G' or 'g';

    // The view

    private void moveCamera()
    {
        var io = ImGui.GetIO();
        if (_playing && _settings.Follow)
        {
            // Held at a third of the width once it is there.
            var at = (float)(_time * PixelsPerSecond * _zoomTo) - _area.X * .35f;
            if (_gesture is Gesture.None or Gesture.Cursor && at > -Margin) _cameraTo = at;
            if (Math.Abs(_camera - _cameraTo) < 60) _camera = _cameraTo;
        }
        else if (_reveal)
        {
            var at = (float)(_time * PixelsPerSecond * _zoomTo);
            if (at < _cameraTo + _area.X * .1f || at > _cameraTo + _area.X * .85f) _cameraTo = at - _area.X * .35f;
        }
        _reveal = false;
        _cameraTo = Math.Max(-Margin, _cameraTo);
        var by = 1 - MathF.Exp(-_settings.ScrollSpeed * io.DeltaTime);
        _camera = Math.Abs(_cameraTo - _camera) < .25f ? _cameraTo : _camera + (_cameraTo - _camera) * by;
        _zoom = Math.Abs(_zoomTo - _zoom) < .0005f ? _zoomTo : _zoom + (_zoomTo - _zoom) * by;
    }

    private void zoom(float factor, float around)
    {
        var to = Math.Clamp(_zoomTo * factor, .02f, 40);
        var pixels = around - _origin.X;
        _cameraTo = Math.Max(-Margin, (_cameraTo + pixels) * to / _zoomTo - pixels);
        _zoomTo = to;
    }

    // The mouse

    private void mouse(bool hovered, Strip[] rows)
    {
        var io = ImGui.GetIO();
        var at = io.MousePos;
        var inside = hovered && at.X >= _origin.X && at.Y < _origin.Y + _area.Y;
        var inHeader = inside && at.Y < _origin.Y + HeaderHeight;
        var onMap = hovered && at.Y >= _origin.Y + _area.Y;
        if (hovered && io.MouseWheel != 0)
        {
            var wheel = _settings.InvertWheel ? -io.MouseWheel : io.MouseWheel;
            if (io.KeyAlt) zoom(MathF.Pow(_settings.WheelZoom, io.MouseWheel), at.X);
            else if (io.KeyCtrl || at.X < _origin.X) _down -= wheel * RowHeight;
            else _cameraTo += wheel * (io.KeyShift ? _settings.WheelDistanceFast : _settings.WheelDistance) * _ui;
        }
        if (hovered && io.MouseWheelH != 0) _cameraTo -= io.MouseWheelH * _settings.WheelDistance * _ui;
        var cell = hovered && at.X < _origin.X && at.Y < _origin.Y + HeaderHeight ? (int)((at.X - _origin.X + SidebarWidth) / SidebarWidth * 3) : -1;
        if (cell >= 0 || _gesture == Gesture.Cell) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        var line = inHeader && io.KeyCtrl && _gesture == Gesture.None ? barLineAt(at.X) : null;
        if (line is not null || _gesture == Gesture.Retune) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);

        if (_gesture == Gesture.None && hovered)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Middle) && inside) begin(Gesture.Pan);
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && inside) begin(Gesture.Box);
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (onMap) begin(Gesture.Map);
                else if (cell >= 0)
                {
                    begin(Gesture.Cell);
                    (_cell, _cellMoved) = (cell, 0);
                }
                else if (line is { } bar)
                {
                    begin(Gesture.Retune);
                    _dragBeat = bar;
                }
                else if (inHeader) begin(Gesture.Scrub);
                else if (inside && selectedUnder(at, rows) is var (_, tail))
                {
                    begin(tail ? Gesture.Resize : Gesture.Move);
                    _dragBeat = beatAt(at.X);
                    _chart.BeginDrag();
                }
                else if (inside) begin(Gesture.Cursor);
                else if (hovered && stripAt(at.Y, rows) is { } strip && strip.Row == TjaRow.Notes && !isOpen(strip)) openStrip(strip);
            }
            if (inside && !inHeader && _gesture == Gesture.None && selectedUnder(at, rows) is var (_, end))
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        }

        switch (_gesture)
        {
            case Gesture.Cursor when ImGui.IsMouseClicked(ImGuiMouseButton.Left):
                if (stripAt(at.Y, rows) is { } clicked && clicked.Row == TjaRow.Notes && !isOpen(clicked)) openStrip(clicked);
                seek(_chart.Floor(beatAt(at.X)));
                if (!_playing) drumAtCursor();
                break;
            case Gesture.Scrub:
                // Past the edges the view goes along.
                var speed = 2500 * _ui * io.DeltaTime * (io.KeyAlt ? .25f : 1) * (io.KeyShift ? 2 : 1);
                var edge = 36 * _ui;
                if (at.X < _origin.X + edge) _cameraTo -= speed;
                if (at.X > _origin.X + _area.X - edge) _cameraTo += speed;
                if (_chart.Floor(beatAt(at.X)) is var scrubbed && (scrubbed != _chart.Cursor && !_playing || io.MouseDelta != default || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
                {
                    var other = scrubbed != _chart.Cursor;
                    seek(scrubbed);
                    if (other && !_playing) drumAtCursor();
                }
                break;
            case Gesture.Cell:
                _cellMoved += io.MouseDelta.X;
                // The time by the pixel, the others by a step every few.
                if (_cell == 0 && io.MouseDelta.X != 0) seek(TjaBeat.Near(Math.Max(0, _chart.Timeline.BeatAt(_time + io.MouseDelta.X / (PixelsPerSecond * _zoom)))));
                for (; _cell > 0 && Math.Abs(_cellMoved) >= 12 * _ui; _cellMoved -= Math.Sign(_cellMoved) * 12 * _ui)
                    if (_cell == 1) stepSpeed(Math.Sign(_cellMoved));
                    else stepDivision(Math.Sign(_cellMoved));
                break;
            case Gesture.Retune:
                if (io.MouseDelta.X != 0) retune(timeAt(at.X));
                break;
            case Gesture.Pan:
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                _camera = _cameraTo = Math.Max(-Margin, _cameraTo - io.MouseDelta.X);
                _down -= io.MouseDelta.Y;
                break;
            case Gesture.Move or Gesture.Resize:
                var before = _chart.Timeline;
                _chart.Drag(_chart.Floor(beatAt(at.X)) - _chart.Floor(_dragBeat), _gesture == Gesture.Resize);
                if (!_playing && !ReferenceEquals(before, _chart.Timeline)
                    && _chart.Selected.FirstOrDefault(item => item.Row == TjaRow.Notes && (_gesture == Gesture.Resize ? item.End : item.Start) == _chart.Floor(_chart.Cursor)) is { } landed) drum(landed.Value[0]);
                break;
            case Gesture.Map:
                _cameraTo = (float)((at.X - _origin.X) / _area.X * mapDuration() * PixelsPerSecond * _zoomTo - _area.X / 2);
                break;
        }
        var button = _gesture switch { Gesture.Pan => ImGuiMouseButton.Middle, Gesture.Box => ImGuiMouseButton.Right, _ => ImGuiMouseButton.Left };
        if (_gesture == Gesture.None || ImGui.IsMouseDown(button)) return;
        if (_gesture == Gesture.Box) selectBox(rows, at);
        if (_gesture is Gesture.Move or Gesture.Resize) _chart.EndDrag();
        if (_gesture == Gesture.Retune) _chart.EndMerge();
        _gesture = Gesture.None;

        void begin(Gesture gesture) => (_gesture, _pressedAt, _dragFrom) = (gesture, at, timeAt(at.X));
    }

    private Strip? stripAt(float at, Strip[] rows)
    {
        var y = _origin.Y + HeaderHeight - _down;
        if (at < _origin.Y + HeaderHeight || at >= _origin.Y + _area.Y) return null;
        foreach (var row in rows)
        {
            if (at >= y && at < y + rowHeight(row)) return row;
            y += rowHeight(row);
        }
        return null;
    }

    private void openStrip(Strip strip)
    {
        var playing = _playing;
        _chart.Open(strip.Chart, strip.Route);
        if (playing) play(_time);
    }

    // A measure's line a Ctrl press would drag; the first one has no tempo before it.
    private TjaBeat? barLineAt(float at)
    {
        var near = _chart.Timeline.Bars.Select(static bar => bar.Start).Append(_chart.Timeline.End).Where(static start => start > 0).MinBy(start => Math.Abs(x(start) - at));
        return near > 0 && Math.Abs(x(near) - at) <= 7 * _ui ? near : null;
    }

    // The tempo before a measure's line so that the line is at a time.
    private void retune(double seconds)
    {
        if (_chart.Timeline.Items.LastOrDefault(item => item.Row == TjaRow.Tempo && item.Start < _dragBeat) is not { } tempo || ChartValues.Number(tempo.Value) is not ({ } bpm and not 0)) return;
        var from = _chart.Timeline.TimeAt(tempo.Start.Value);
        var beats = (_dragBeat - tempo.Start).Value * 60 / bpm;
        var wanted = beats + seconds - _chart.Timeline.TimeAt(_dragBeat.Value);
        if (wanted / beats is not (> .05 and < 20) || seconds <= from) return;
        _chart.Edit([tempo], [tempo with { Value = ChartValues.Number(Math.Round(bpm * beats / wanted, 3)) }], merge: "retune", name: "Change Tempo");
    }

    // A selected item a press would drag, and whether by its end.
    private (TjaItem Item, bool Tail)? selectedUnder(Vector2 at, Strip[] rows)
    {
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            var height = rowHeight(row);
            if (at.Y >= y && at.Y < y + height)
            {
                foreach (var item in _chart.Selected)
                {
                    if (item.Row != row.Row || !isOpen(row)) continue;
                    var reach = (row.Row != TjaRow.Notes ? 8 : isBig(item) ? 23 : 17) * _ui;
                    var (start, end) = (x(item.Start), x(item.End));
                    if (item.Length > 0 && Math.Abs(at.X - end) <= Math.Min(reach, Math.Max(6, (end - start) / 3))) return (item, true);
                    if (at.X >= start - reach && at.X <= end + reach) return (item, false);
                }
                return null;
            }
            y += height;
        }
        return null;
    }

    private void selectBox(Strip[] rows, Vector2 to)
    {
        var io = ImGui.GetIO();
        var (from, until) = (Math.Min(x(_dragFrom), to.X), Math.Max(x(_dragFrom), to.X));
        var (above, below) = (Math.Min(_pressedAt.Y, to.Y), Math.Max(_pressedAt.Y, to.Y));
        var items = new List<TjaItem>();
        // Hardly moved it is a click, which selects nothing and clears nothing.
        if (until - from < 4 * _ui || below - above < 4 * _ui) return;
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            var middle = y + rowHeight(row) / 2;
            // A note by its middle, anything else wherever it is touched.
            if (isOpen(row) && (row.Row == TjaRow.Notes ? middle >= above && middle <= below : y + rowHeight(row) >= above && y <= below))
                items.AddRange(_chart.Timeline.Items.Where(item => item.Row == row.Row && x(item.End) >= from && x(item.Start) <= until));
            y += rowHeight(row);
        }
        _chart.Select(items, add: io.KeyShift && !io.KeyAlt, remove: io.KeyAlt && !io.KeyShift, toggle: io.KeyShift && io.KeyAlt);
    }

    // Drawing

    private void drawWaveform(ImDrawListPtr draw)
    {
        if (_waveform is null) return;
        // As tall as the usual rows, behind them.
        var (top, height) = (_origin.Y + HeaderHeight, Math.Min(_area.Y - HeaderHeight, 240 * _ui));
        var middle = top + height / 2;
        var step = 1 / (PixelsPerSecond * _zoom);
        for (var column = 0; column < _area.X; column++)
        {
            var time = SongTime(timeAt(_origin.X + column));
            if (_waveform.Peak(time, time + step) * height * .32f is > .5f and var tall)
                draw.AddRectFilled(new(_origin.X + column, middle - tall), new(_origin.X + column + 1, middle + tall), WaveColor);
        }
    }

    private void drawGrid(ImDrawListPtr draw)
    {
        var (left, right) = (_origin.X, _origin.X + _area.X);
        var (top, bottom) = (_origin.Y, _origin.Y + _area.Y);
        var text = ImGui.GetTextLineHeight();
        draw.AddRectFilled(_origin, new(right, top + HeaderHeight), Dark);
        var labelled = float.NegativeInfinity;
        var number = -1;
        foreach (var bar in _chart.Timeline.Bars)
        {
            var (start, end) = (x(bar.Start), x(bar.End));
            if (start > right) break;
            number++;
            if (end < left - 80 * _ui) continue;
            var beat = (end - start) / bar.Length.Value;
            if (beat * _chart.GridStep.Value >= 6 * _ui) steps(bar);
            if (beat >= 6 * _ui) lines(bar.Start, bar, 1, BeatColor);
            if (end - start >= 3) draw.AddLine(new(start, top + HeaderHeight * .75f), new(start, bottom), BarColor);
            if (start - labelled < 66 * _ui) continue;
            labelled = start;
            draw.AddLine(new(start, top), new(start, top + HeaderHeight), BarColor);
            draw.AddText(new(start + 4 * _ui, top), TextColor, number.ToString(CultureInfo.InvariantCulture));
            draw.AddText(new(start + 4 * _ui, top + HeaderHeight - text - 1), DimText, clock(shownTime(_chart.Timeline.TimeAt(bar.Start.Value))));
        }
        if (x(_chart.Timeline.End) is var last && last <= right) draw.AddRectFilled(new(Math.Max(left, last), top + HeaderHeight), new(right, bottom), rgb(0x000000, .25f));
        if (_settings.BranchLines && _chart.Timeline.HasBranches)
            foreach (var branch in _chart.Branches?.Items ?? [])
                draw.AddLine(new(x(_chart.BarStart(branch.Start)), top + HeaderHeight), new(x(_chart.BarStart(branch.Start)), bottom), BranchColor, 2 * _ui);
        if (ChartValues.Number(_chart.Document.Header(_chart.Chart, "DEMOSTART")) is { } demo)
        {
            var at = new Vector2(x(demo + SongStart), top + HeaderHeight);
            draw.AddTriangleFilled(at, at + new Vector2(9, 0) * _ui, at - new Vector2(0, 9) * _ui, rgb(0x85ad75, .7f));
        }
        if (_chart.Marker is { } marker) draw.AddLine(new(x(marker), top), new(x(marker), bottom), MarkerColor, 2 * _ui);
        if (_chart.Range is var (from, until))
        {
            var (a, b) = (x(from), x(until ?? _chart.Floor(_chart.Cursor)));
            draw.AddRectFilled(new(Math.Min(a, b), top + HeaderHeight), new(Math.Max(a, b) + 1, bottom), RangeColor);
            draw.AddLine(new(a, top), new(a, bottom), CursorColor);
            draw.AddLine(new(b, top), new(b, bottom), CursorColor);
        }

        void steps(TjaBar bar)
        {
            var (step, odd) = (_chart.GridStep, 1);
            while (_chart.Division % (odd * 2) == 0) odd *= 2;
            var color = (_chart.Division / odd) switch { 1 => GridColor, var part when part % 7 == 0 => SeptupletColor, var part when part % 5 == 0 => QuintupletColor, var part when part % 3 == 0 => TripletColor, _ => GridColor };
            lines(_chart.GridFromBar ? bar.Start : bar.Start.Floor(step), bar, step, color);
        }

        void lines(TjaBeat from, TjaBar bar, TjaBeat step, uint color)
        {
            for (var beat = from + step; beat < bar.End; beat += step)
                if (beat > bar.Start && x(beat) is var at && at >= left && at <= right) draw.AddLine(new(at, top + HeaderHeight), new(at, bottom), color);
        }
    }

    private double shownTime(double seconds) => _settings.SongTime ? SongTime(seconds) : seconds;

    private static bool isBig(TjaItem note) => note.Value[0] is '3' or '4' or '6' or '9' or 'A' or 'B' or 'a' or 'b';

    private void drawRow(ImDrawListPtr draw, Strip strip, float top)
    {
        var (row, mine, timeline) = (strip.Row, isOpen(strip), timelineOf(strip.Chart, strip.Route));
        var height = rowHeight(strip);
        var middle = top + height / 2;
        var (left, right) = (_origin.X - 40 * _ui, _origin.X + _area.X + 40 * _ui);
        var small = _zoom < .2f;
        var text = ImGui.GetTextLineHeight();
        var next = float.PositiveInfinity;
        // From the last: an earlier note lies over a later one, as on the lane.
        for (var index = timeline.Items.Length - 1; index >= 0; index--)
        {
            var item = timeline.Items[index];
            if (item.Row != row) continue;
            var (start, end) = (x(timeline.TimeAt(item.Start.Value)), x(timeline.TimeAt(item.End.Value)));
            var until = next;
            next = start;
            if (start > right || (row is TjaRow.Notes or TjaRow.GoGo && end < left)) continue;
            var selected = mine && _chart.Selected.Contains(item);
            switch (row)
            {
                case TjaRow.Notes:
                    drawNote(draw, item, new(start, middle), end, small, _ui, mine ? 1 : .4f);
                    if (!selected) break;
                    var reach = (isBig(item) ? 23 : 17) * _ui;
                    draw.AddRectFilled(new(start - reach, middle - reach), new(end + reach, middle + reach), rgb(0xd0d0d0, .05f));
                    draw.AddRect(new(start - reach, middle - reach), new(end + reach, middle + reach), BoxColor);
                    if (comboAt(item.Start) is > 0 and var combo && combo.ToString(CultureInfo.InvariantCulture) is var number)
                        draw.AddText(new(start - ImGui.CalcTextSize(number).X / 2, middle - reach - text), TextColor, number);
                    break;
                case TjaRow.GoGo:
                    box(start, end, rgb(0x4d4946), rgb(0x332d2d));
                    break;
                case TjaRow.Lyric:
                    if (item.Value.Length > 0) box(start, Math.Min(until, x(timeline.End)), rgb(0x4d4946), rgb(0x383432));
                    label(item.Value);
                    break;
                case TjaRow.JudgeMove when ChartValues.JudgeMove(item.Value) is var (seconds, _, _):
                    box(start, start + (float)(seconds * PixelsPerSecond * _zoom), rgb(0x8f3f66), rgb(0x383136));
                    label(item.Value);
                    break;
                default:
                    if (Math.Min(until, start + 600 * _ui) < _origin.X) break;
                    label(row switch
                    {
                        TjaRow.Tempo => item.Value + " BPM",
                        TjaRow.Scroll => item.Value + "x",
                        TjaRow.BarLine => item.Value == "ON" ? "Visible" : "Hidden",
                        TjaRow.Delay => item.Value + " s",
                        TjaRow.ScrollType => item.Value + "SCROLL",
                        _ => item.Value,
                    });
                    draw.AddLine(new(start, top), new(start, top + height), selected ? White : rowColor(item), selected ? 3 : 1.5f);
                    break;
            }

            void box(float from, float to, uint outer, uint inner)
            {
                var (a, b) = (new Vector2(from, top + 1), new Vector2(Math.Max(from + 2, to), top + height - 1));
                draw.AddRectFilled(a, b, selected ? rgb(0x979797) : Dark);
                draw.AddRectFilled(a + new Vector2(1), b - new Vector2(1), outer);
                if (b.X - a.X > 8) draw.AddRectFilled(a + new Vector2(3), b - new Vector2(3), inner);
            }

            // As much as fits before the next one.
            void label(string value)
            {
                if (small && until - start < 12 * _ui) return;
                draw.PushClipRect(new(start, top), new(Math.Max(start, until - 2), top + height), true);
                draw.AddText(new Vector2(start + 5 * _ui, middle - text / 2) + Vector2.One, Dark, value);
                draw.AddText(new(start + 4 * _ui, middle - text / 2), TextColor, value);
                draw.PopClipRect();
            }
        }
        if (row != TjaRow.Notes || !mine || _roll is not var (symbol, _, from)) return;
        var to = longEnd();
        var (first, final) = from < to ? (from, to) : (to, from);
        drawNote(draw, new(TjaRow.Notes, first, symbol.ToString(), final - first), new(x(first), middle), x(final), small, _ui);
    }

    private static uint rowColor(TjaItem item) => item.Row switch
    {
        TjaRow.Tempo => rgb(0xd84c31, .86f),
        TjaRow.Meter => rgb(0xe2be22, .86f),
        TjaRow.Scroll => item.Value.EndsWith('i') ? rgb(0x86a31d, .86f) : rgb(0x1ea76c, .86f),
        TjaRow.BarLine => rgb(0x2c9ebe, .86f),
        TjaRow.ScrollType => rgb(0x22e2e2, .86f),
        TjaRow.Sudden => rgb(0xff9126, .86f),
        TjaRow.Comment => rgb(0x969696, .9f),
        _ => rgb(0x8a5fb8, .86f),
    };

    private static uint noteColor(char symbol) => symbol switch
    {
        '1' or '3' or 'A' or 'a' => DonColor,
        '2' or '4' or 'B' or 'b' => KaColor,
        '5' or '6' => RollColor,
        '7' or '9' or 'D' or 'd' => BalloonColor,
        _ => rgb(0x8a5fb8),
    };

    private static uint faded(uint color, float alpha) => alpha >= 1 ? color : (color & 0xffffff) | ((uint)((color >> 24) * Math.Clamp(alpha, 0, 1)) << 24);

    private static void drawNote(ImDrawListPtr draw, TjaItem note, Vector2 at, float end, bool small, float scale = 1, float alpha = 1, int? hits = null)
    {
        var symbol = note.Value[0];
        var (color, rim) = (faded(noteColor(symbol), alpha), faded(NoteRim, alpha));
        var radius = (isBig(note) ? BigNote : SmallNote) * scale;
        var inside = radius - 2.6f * scale;
        if (small)
        {
            draw.AddRectFilled(new(at.X - 1.5f, at.Y - radius), new(Math.Max(end, at.X) + 1.5f, at.Y + radius), color);
            return;
        }
        if (end > at.X)
        {
            draw.AddCircleFilled(at with { X = end }, radius, rim);
            draw.AddRectFilled(new(at.X, at.Y - radius), new(end, at.Y + radius), rim);
            draw.AddCircleFilled(at with { X = end }, inside, color);
            draw.AddRectFilled(new(at.X, at.Y - inside), new(end, at.Y + inside), color);
        }
        draw.AddCircleFilled(at, radius, rim);
        draw.AddCircleFilled(at, inside, color);
        var text = (hits ?? note.Hits) is > 0 and var count ? count.ToString(CultureInfo.InvariantCulture) : "123456789".Contains(symbol) ? "" : note.Value;
        if (text.Length > 0) draw.AddText(at - ImGui.CalcTextSize(text) / 2, faded(White, alpha), text);
    }

    private static readonly uint NoteRim = rgb(0xf5ecdd);

    private void drawCursor(ImDrawListPtr draw)
    {
        var at = x(_playing ? _time : _chart.Timeline.TimeAt(_chart.Cursor.Value));
        draw.AddLine(new(at, _origin.Y), new(at, _origin.Y + _area.Y), CursorColor, 1.5f * _ui);
        draw.AddTriangleFilled(new(at - 11 * _ui, _origin.Y), new(at + 11 * _ui, _origin.Y), new(at, _origin.Y + 10 * _ui), CursorColor);
        if (_gesture != Gesture.Box) return;
        var mouse = ImGui.GetMousePos();
        draw.AddRectFilled(new(x(_dragFrom), _pressedAt.Y), mouse, SelectedColor);
        draw.AddRect(new(x(_dragFrom), _pressedAt.Y), mouse, White);
    }

    private void drawSidebar(ImDrawListPtr draw, Vector2 position, Strip[] rows)
    {
        var text = ImGui.GetTextLineHeight();
        draw.AddRectFilled(position, new(_origin.X, _origin.Y + _area.Y), Dark);
        draw.AddRectFilled(position, new(_origin.X, _origin.Y + HeaderHeight), Sidebar);
        string[] cells = [clock(shownTime(_time)), $"{_speed * 100:0}%", $"1 / {_chart.Division}"];
        for (var index = 0; index < cells.Length; index++)
        {
            var middle = position + new Vector2((index + .5f) * SidebarWidth / 3, HeaderHeight / 2);
            draw.AddText(middle - ImGui.CalcTextSize(cells[index]) / 2, _gesture == Gesture.Cell && _cell == index ? CursorColor : TextColor, cells[index]);
        }
        draw.PushClipRect(position + new Vector2(0, HeaderHeight), new(_origin.X, _origin.Y + _area.Y), true);
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            var name = ChartEditing.RowName(row.Row);
            if (row.Row == TjaRow.Notes)
            {
                if (row.Chart != _chart.Chart) name = chartName(row.Chart);
                if (row.Route != "#N") name += $" ({routeName(row.Route)})";
            }
            draw.AddText(new(position.X + 8 * _ui, y + (rowHeight(row) - text) / 2), isOpen(row) ? TextColor : DimText, name);
            y += rowHeight(row);
            draw.AddLine(new(position.X, y), new(_origin.X, y), RowLine);
        }
        draw.PopClipRect();
        draw.AddLine(new(_origin.X, position.Y), new(_origin.X, _origin.Y + _area.Y), RowLine);
        // What is switched on, in the corner under the rows.
        var on = string.Join("   ", new[] { _metronome ? "Metronome" : "", _settings.Loop ? "Loop" : "", _settings.StepAfterNote ? "Auto-step" : "" }.Where(static part => part.Length > 0));
        draw.AddText(new(position.X + 8 * _ui, _origin.Y + _area.Y + (MapHeight - text) / 2), DimText, on);
    }

    private static string routeName(string route) => route switch { "#E" => "Expert", "#M" => "Master", _ => "Normal" };

    private double mapDuration() => Math.Max(1, Math.Max(_chart.Timeline.TimeAt(_chart.Timeline.End.Value), (_waveform?.Duration ?? 0) + SongStart));

    // The whole chart small, to go anywhere in it.
    private void drawMap(ImDrawListPtr draw, Vector2 position, float width)
    {
        var duration = mapDuration();
        draw.AddRectFilled(position, position + new Vector2(width, MapHeight), Dark);
        float at(double time) => position.X + (float)(time / duration * width);
        var middle = position.Y + MapHeight / 2;
        if (_waveform is not null)
            for (var column = 0; column < width; column++)
            {
                var time = SongTime(column * duration / width);
                var tall = _waveform.Peak(time, time + duration / width) * MapHeight * .45f;
                draw.AddRectFilled(new(position.X + column, middle - tall), new(position.X + column + 1, middle + tall), WaveColor);
            }
        foreach (var item in _chart.Timeline.Items)
        {
            if (item.Row is not (TjaRow.Notes or TjaRow.GoGo)) continue;
            var (start, end) = (at(_chart.Timeline.TimeAt(item.Start.Value)), at(_chart.Timeline.TimeAt(item.End.Value)));
            if (item.Row == TjaRow.GoGo) draw.AddRectFilled(new(start, position.Y + MapHeight - 5), new(end, position.Y + MapHeight), GoGoColor);
            else draw.AddRectFilled(new(start, middle - 5), new(Math.Max(start + 1.5f, end), middle + 5), noteColor(item.Value[0]));
        }
        var (from, to) = (at(timeAt(_origin.X)), at(timeAt(_origin.X + _area.X)));
        draw.AddRectFilled(new(from, position.Y), new(to, position.Y + MapHeight), SelectedColor, 2);
        draw.AddRect(new(from, position.Y), new(to, position.Y + MapHeight), DimText, 2);
        draw.AddLine(new(at(_time), position.Y), new(at(_time), position.Y + MapHeight), CursorColor, 2);
    }
}
