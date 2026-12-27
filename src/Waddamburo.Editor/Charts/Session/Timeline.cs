using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

public sealed partial class ChartEditorSession
{
    private const float PixelsPerSecond = 300, SidebarWidth = 200, HeaderHeight = 36, RowHeight = 32, NotesHeight = 48, MapHeight = 38, Margin = 32;
    private const float SmallNote = 14, BigNote = 20;
    private static readonly TjaRow[] AlwaysShown = [TjaRow.Tempo, TjaRow.Meter, TjaRow.Notes, TjaRow.Scroll, TjaRow.BarLine, TjaRow.GoGo];

    private static readonly uint Canvas = rgb(0x282828), Sidebar = rgb(0x323232), RowLine = rgb(0x3c3c3c), BarColor = rgb(0x7d7d7d, .6f), BeatColor = rgb(0x7d7d7d, .28f), GridColor = rgb(0x7d7d7d, .13f),
        WaveColor = rgb(0x7d7d7d, .35f), CursorColor = rgb(0x85ad75), RangeColor = rgb(0x85ad75, .2f), TextColor = rgb(0xdedede), DimText = rgb(0x969696), Dark = rgb(0x1e1e1e), White = rgb(0xffffff),
        DonColor = rgb(0xf34128), KaColor = rgb(0x51c3c2), RollColor = rgb(0xf4b713), BalloonColor = rgb(0xfd7800), GoGoColor = rgb(0xd8564c, .75f), SelectedColor = rgb(0xffffff, .22f);

    private enum Gesture { None, Cursor, Scrub, Box, Pan, Move, Resize, Map, Sidebar }

    private Gesture _gesture;
    private Vector2 _pressedAt;
    private double _dragFrom;
    private TjaBeat _dragBeat;
    // The view: pixels scrolled and the zoom, and where both are going.
    private float _camera = -Margin, _cameraTo = -Margin, _zoom = 1, _zoomTo = 1, _down;
    private bool _follow = true, _reveal;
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
        drawMap(draw, position + new Vector2(0, size.Y - MapHeight), size.X);
    }

    private TjaRow[] shownRows() => [.. Enum.GetValues<TjaRow>().Where(row => AlwaysShown.Contains(row) || _chart.Timeline.Items.Any(item => item.Row == row))];

    private static float rowHeight(TjaRow row) => row == TjaRow.Notes ? NotesHeight : RowHeight;

    // The view

    private void moveCamera()
    {
        var io = ImGui.GetIO();
        if (_playing && _follow)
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
        var by = 1 - MathF.Exp(-20 * io.DeltaTime);
        _camera = Math.Abs(_cameraTo - _camera) < .25f ? _cameraTo : _camera + (_cameraTo - _camera) * by;
        _zoom = Math.Abs(_zoomTo - _zoom) < .0005f ? _zoomTo : _zoom + (_zoomTo - _zoom) * by;
    }

    private void zoom(float factor, float around)
    {
        var to = Math.Clamp(_zoomTo * factor, .02f, 20);
        var pixels = around - _origin.X;
        _cameraTo = Math.Max(-Margin, (_cameraTo + pixels) * to / _zoomTo - pixels);
        _zoomTo = to;
    }

    // The mouse

    private void mouse(bool hovered, TjaRow[] rows)
    {
        var io = ImGui.GetIO();
        var at = io.MousePos;
        var inside = hovered && at.X >= _origin.X && at.Y < _origin.Y + _area.Y;
        var inHeader = inside && at.Y < _origin.Y + HeaderHeight;
        var onMap = hovered && at.Y >= _origin.Y + _area.Y;
        if (hovered && io.MouseWheel != 0)
        {
            if (io.KeyAlt) zoom(MathF.Pow(1.2f, io.MouseWheel), at.X);
            else if (io.KeyCtrl || at.X < _origin.X) _down -= io.MouseWheel * RowHeight;
            else _cameraTo -= io.MouseWheel * (io.KeyShift ? 250 : 100);
        }
        if (hovered && io.MouseWheelH != 0) _cameraTo -= io.MouseWheelH * 100;

        if (_gesture == Gesture.None && hovered)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Middle) && inside) begin(Gesture.Pan);
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && inside) begin(Gesture.Box);
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (onMap) begin(Gesture.Map);
                else if (inHeader) begin(Gesture.Scrub);
                else if (inside && selectedUnder(at, rows) is var (_, tail))
                {
                    begin(tail ? Gesture.Resize : Gesture.Move);
                    _dragBeat = beatAt(at.X);
                    _chart.BeginDrag();
                }
                else if (inside) begin(Gesture.Cursor);
            }
            if (inside && !inHeader && _gesture == Gesture.None && selectedUnder(at, rows) is var (_, end))
                ImGui.SetMouseCursor(end ? ImGuiMouseCursor.ResizeEW : ImGuiMouseCursor.ResizeAll);
        }

        switch (_gesture)
        {
            case Gesture.Cursor when ImGui.IsMouseClicked(ImGuiMouseButton.Left):
                seek(_chart.Floor(beatAt(at.X)));
                if (!_playing && noteAtCursor() is { } note) drum(note.Value[0] is '2' or '4');
                break;
            case Gesture.Scrub:
                // Past the edges the view goes along.
                if (at.X < _origin.X + 30) _cameraTo -= 1200 * io.DeltaTime;
                if (at.X > _origin.X + _area.X - 30) _cameraTo += 1200 * io.DeltaTime;
                if (io.MouseDelta != default || ImGui.IsMouseClicked(ImGuiMouseButton.Left)) seek(io.KeyShift ? beatAt(at.X) : _chart.Floor(beatAt(at.X)));
                break;
            case Gesture.Pan:
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                _camera = _cameraTo = Math.Max(-Margin, _cameraTo - io.MouseDelta.X);
                _down -= io.MouseDelta.Y;
                break;
            case Gesture.Move or Gesture.Resize:
                _chart.Drag((beatAt(at.X) - _dragBeat).Round(_chart.GridStep), _gesture == Gesture.Resize);
                break;
            case Gesture.Map:
                _cameraTo = (float)((at.X - ImGui.GetItemRectMin().X) / ImGui.GetItemRectSize().X * mapDuration() * PixelsPerSecond * _zoomTo - _area.X / 2);
                break;
        }
        var button = _gesture switch { Gesture.Pan => ImGuiMouseButton.Middle, Gesture.Box => ImGuiMouseButton.Right, _ => ImGuiMouseButton.Left };
        if (_gesture == Gesture.None || ImGui.IsMouseDown(button)) return;
        if (_gesture == Gesture.Box) selectBox(rows, at);
        if (_gesture is Gesture.Move or Gesture.Resize) _chart.EndDrag();
        _gesture = Gesture.None;

        void begin(Gesture gesture) => (_gesture, _pressedAt, _dragFrom) = (gesture, at, timeAt(at.X));
    }

    // A selected item a press would drag, and whether by its end.
    private (TjaItem Item, bool Tail)? selectedUnder(Vector2 at, TjaRow[] rows)
    {
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            var height = rowHeight(row);
            if (at.Y >= y && at.Y < y + height)
            {
                foreach (var item in _chart.Selected)
                {
                    if (item.Row != row) continue;
                    var reach = row != TjaRow.Notes ? 8 : isBig(item) ? 23 : 17;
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

    private void selectBox(TjaRow[] rows, Vector2 to)
    {
        var io = ImGui.GetIO();
        var (from, until) = (Math.Min(x(_dragFrom), to.X), Math.Max(x(_dragFrom), to.X));
        var (above, below) = (Math.Min(_pressedAt.Y, to.Y), Math.Max(_pressedAt.Y, to.Y));
        var items = new List<TjaItem>();
        if (until - from >= 4 || below - above >= 4)
        {
            var y = _origin.Y + HeaderHeight - _down;
            foreach (var row in rows)
            {
                var middle = y + rowHeight(row) / 2;
                if (middle >= above && middle <= below)
                    items.AddRange(_chart.Timeline.Items.Where(item => item.Row == row && x(item.End) >= from && x(item.Start) <= until));
                y += rowHeight(row);
            }
        }
        _chart.Select(items, add: io.KeyShift && !io.KeyAlt, remove: io.KeyAlt && !io.KeyShift, toggle: io.KeyShift && io.KeyAlt);
    }

    // Drawing

    private void drawWaveform(ImDrawListPtr draw)
    {
        if (_waveform is null) return;
        var (top, height) = (_origin.Y + HeaderHeight, _area.Y - HeaderHeight);
        var middle = top + height / 2;
        var step = 1 / (PixelsPerSecond * _zoom);
        for (var column = 0; column < _area.X; column++)
        {
            var time = SongTime(timeAt(_origin.X + column));
            if (_waveform.Peak(time, time + step) * height * .48f is > .5f and var tall)
                draw.AddRectFilled(new(_origin.X + column, middle - tall), new(_origin.X + column + 1, middle + tall), WaveColor);
        }
    }

    private void drawGrid(ImDrawListPtr draw)
    {
        var (left, right) = (_origin.X, _origin.X + _area.X);
        var (top, bottom) = (_origin.Y, _origin.Y + _area.Y);
        draw.AddRectFilled(_origin, new(right, top + HeaderHeight), Dark);
        var labelled = float.NegativeInfinity;
        var number = 0;
        foreach (var bar in _chart.Timeline.Bars)
        {
            var (start, end) = (x(bar.Start), x(bar.End));
            if (start > right) break;
            number++;
            if (end < left - 80) continue;
            if ((end - start) / bar.Length.Value * _chart.GridStep.Value >= 7) lines(bar, _chart.GridStep, GridColor);
            if ((end - start) / bar.Length.Value >= 7) lines(bar, 1, BeatColor);
            if (end - start >= 3) draw.AddLine(new(start, top + HeaderHeight - 8), new(start, bottom), BarColor);
            if (start - labelled < 62) continue;
            labelled = start;
            draw.AddLine(new(start, top), new(start, top + HeaderHeight), BarColor);
            draw.AddText(new(start + 4, top + 1), TextColor, number.ToString(CultureInfo.InvariantCulture));
            draw.AddText(new(start + 4, top + 17), DimText, clock(_chart.Timeline.TimeAt(bar.Start.Value)));
        }
        if (x(_chart.Timeline.End) is var last && last <= right) draw.AddRectFilled(new(Math.Max(left, last), top + HeaderHeight), new(right, bottom), rgb(0x000000, .25f));
        if (_chart.Range is var (from, until))
        {
            var (a, b) = (x(from), x(until ?? _chart.Floor(_chart.Cursor)));
            draw.AddRectFilled(new(Math.Min(a, b), top + HeaderHeight), new(Math.Max(a, b) + 1, bottom), RangeColor);
        }

        void lines(TjaBar bar, TjaBeat step, uint color)
        {
            for (var beat = bar.Start + step; beat < bar.End; beat += step)
                if (x(beat) is var at && at >= left && at <= right) draw.AddLine(new(at, top + HeaderHeight), new(at, bottom), color);
        }
    }

    private static string clock(double seconds) => (seconds < 0 ? "-" : "") + TimeSpan.FromSeconds(Math.Abs(seconds)).ToString(@"mm\:ss\.fff", CultureInfo.InvariantCulture);

    private static bool isBig(TjaItem note) => note.Value[0] is '3' or '4' or '6' or '9' or 'A' or 'B' or 'a' or 'b';

    private void drawRow(ImDrawListPtr draw, TjaRow row, float top)
    {
        var height = rowHeight(row);
        var middle = top + height / 2;
        var (left, right) = (_origin.X - 40, _origin.X + _area.X + 40);
        var small = _zoom < .2f;
        // From the last: an earlier note lies over a later one, as on the lane.
        for (var index = _chart.Timeline.Items.Length - 1; index >= 0; index--)
        {
            var item = _chart.Timeline.Items[index];
            if (item.Row != row) continue;
            var (start, end) = (x(item.Start), x(item.End));
            if (start > right || (row is TjaRow.Notes or TjaRow.GoGo && end < left)) continue;
            var selected = _chart.Selected.Contains(item);
            if (row == TjaRow.Notes)
            {
                drawNote(draw, item, new(start, middle), end, small);
                if (selected) draw.AddRect(new(start - 17, middle - 17), new(end + 17, middle + 17), White, 3, 0, 1.5f);
            }
            else if (row == TjaRow.GoGo)
            {
                draw.AddRectFilled(new(start, top + 3), new(end, top + height - 3), GoGoColor, 3);
                if (selected) draw.AddRect(new(start, top + 3), new(end, top + height - 3), White, 3, 0, 1.5f);
            }
            else
            {
                var color = rowColor(row);
                var text = label(item);
                var width = ImGui.CalcTextSize(text).X + 10;
                if (start + width < _origin.X) continue;
                draw.AddLine(new(start, top), new(start, top + height), color, selected ? 3 : 1.5f);
                draw.AddRectFilled(new(start, top + 5), new(start + width, top + height - 5), color, 3, ImDrawFlags.RoundCornersRight);
                if (selected) draw.AddRect(new(start, top + 4), new(start + width, top + height - 4), White, 3, 0, 1.5f);
                draw.AddText(new(start + 5, middle - ImGui.GetTextLineHeight() / 2), White, text);
            }
        }
        if (row != TjaRow.Notes || _roll is not var (symbol, _, from)) return;
        var to = _playing ? _chart.Round(_chart.Cursor) : _chart.Floor(_chart.Cursor);
        var (first, final) = from < to ? (from, to) : (to, from);
        drawNote(draw, new(TjaRow.Notes, first, symbol.ToString(), final - first), new(x(first), middle), x(final), small);
    }

    private static string label(TjaItem item) => item.Row switch
    {
        TjaRow.Scroll => item.Value + "x",
        TjaRow.BarLine => item.Value == "ON" ? "On" : "Off",
        TjaRow.Delay => item.Value + " s",
        _ => item.Value.Length > 40 ? item.Value[..40] + "..." : item.Value,
    };

    private static uint rowColor(TjaRow row) => row switch
    {
        TjaRow.Tempo => rgb(0xd84c31, .86f),
        TjaRow.Meter => rgb(0xc79a10, .9f),
        TjaRow.Scroll => rgb(0x1ea76c, .86f),
        TjaRow.BarLine => rgb(0x2c9ebe, .86f),
        TjaRow.Lyric => rgb(0x3f7cc4, .86f),
        TjaRow.Comment => rgb(0x6c6c6c, .9f),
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

    private static void drawNote(ImDrawListPtr draw, TjaItem note, Vector2 at, float end, bool small, float scale = 1)
    {
        var symbol = note.Value[0];
        var color = noteColor(symbol);
        var radius = (isBig(note) ? BigNote : SmallNote) * scale;
        if (small)
        {
            draw.AddRectFilled(new(at.X - 1.5f, at.Y - radius), new(Math.Max(end, at.X) + 1.5f, at.Y + radius), color);
            return;
        }
        if (end > at.X)
        {
            draw.AddCircleFilled(at with { X = end }, radius, White);
            draw.AddRectFilled(new(at.X, at.Y - radius), new(end, at.Y + radius), White);
            draw.AddCircleFilled(at with { X = end }, radius - 2, color);
            draw.AddRectFilled(new(at.X, at.Y - radius + 2), new(end, at.Y + radius - 2), color);
        }
        draw.AddCircleFilled(at, radius, White);
        draw.AddCircleFilled(at, radius - 2, color);
        var text = note.Hits > 0 ? note.Hits.ToString(CultureInfo.InvariantCulture) : "123456789".Contains(symbol) ? "" : note.Value;
        if (text.Length > 0) draw.AddText(at - ImGui.CalcTextSize(text) / 2, White, text);
    }

    private void drawCursor(ImDrawListPtr draw)
    {
        var at = x(_playing ? _time : _chart.Timeline.TimeAt(_chart.Cursor.Value));
        draw.AddLine(new(at, _origin.Y), new(at, _origin.Y + _area.Y), CursorColor, 2);
        draw.AddTriangleFilled(new(at - 6, _origin.Y), new(at + 6, _origin.Y), new(at, _origin.Y + 9), CursorColor);
        if (_gesture != Gesture.Box) return;
        var mouse = ImGui.GetMousePos();
        draw.AddRectFilled(new(x(_dragFrom), _pressedAt.Y), mouse, SelectedColor);
        draw.AddRect(new(x(_dragFrom), _pressedAt.Y), mouse, White);
    }

    private void drawSidebar(ImDrawListPtr draw, Vector2 position, TjaRow[] rows)
    {
        draw.AddRectFilled(position, new(_origin.X, _origin.Y + _area.Y), Sidebar);
        draw.AddText(position + new Vector2(8, 1), TextColor, $"{clock(_time)}   {_speed * 100:0}%");
        draw.AddText(position + new Vector2(8, 17), DimText, $"Grid 1 / {_chart.Division}{(_metronome ? "   metronome" : "")}{(_loopRange ? "   loop" : "")}");
        draw.PushClipRect(position + new Vector2(0, HeaderHeight), new(_origin.X, _origin.Y + _area.Y), true);
        var y = _origin.Y + HeaderHeight - _down;
        foreach (var row in rows)
        {
            var name = rowName(row) + (row == TjaRow.Notes && _chart.Timeline.HasBranches ? $" ({routeName(_chart.Route)})" : "");
            draw.AddText(new(position.X + 8, y + rowHeight(row) / 2 - ImGui.GetTextLineHeight() / 2), TextColor, name);
            y += rowHeight(row);
            draw.AddLine(new(position.X, y), new(_origin.X, y), RowLine);
        }
        draw.PopClipRect();
        draw.AddLine(new(_origin.X, position.Y), new(_origin.X, _origin.Y + _area.Y), RowLine);
    }

    private static string rowName(TjaRow row) => row switch
    {
        TjaRow.Meter => "Time signature",
        TjaRow.Scroll => "Scroll speed",
        TjaRow.BarLine => "Bar line",
        TjaRow.GoGo => "Go-Go Time",
        TjaRow.ScrollType => "Scroll type",
        TjaRow.JudgeMove => "Judge circle move",
        TjaRow.Other => "Other commands",
        TjaRow.Lyric => "Lyrics",
        TjaRow.Comment => "Comments",
        _ => row.ToString(),
    };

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
