using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// "Game Preview": the lane as a player sees it, the notes flying off when the cursor passes them. Sizes are of a
// screen 1920 wide, as a chart's pixels are of one 1280 wide.
public sealed partial class ChartEditorSession
{
    private const float LaneWidth = 1422, BeatWidth = 356, CircleAt = 120, LaneTop = 12, LaneContent = 195, LaneFoot = 39, LaneHeight = LaneTop * 2 + LaneContent + 6 + LaneFoot;
    private const double Flight = .55;

    /// <summary>A note or a measure's line, with what is in force where it stands.</summary>
    private sealed record Mark(TjaItem? Note, int Number, double Beat, double Time, double EndBeat, double EndTime, double PerSecond, Vector2 Scroll, char Type, bool Hidden, double Appear, double Move, string Sound);

    /// <summary>A chart as the preview needs it.</summary>
    private sealed record Marks(TjaTimeline Timeline, Mark[] Notes, Mark[] Lines, (double Time, double Seconds, Vector2 By)[] Moves);

    private readonly Dictionary<(int Chart, string Route), Marks> _marks = [];

    private Marks marksOf(Strip lane)
    {
        var timeline = timelineOf(lane.Chart, lane.Route);
        if (_marks.TryGetValue((lane.Chart, lane.Route), out var there) && ReferenceEquals(there.Timeline, timeline)) return there;
        var (notes, lines, moves) = (new List<Mark>(), new List<Mark>(), new List<(double, double, Vector2)>());
        var (perSecond, scroll, type, hidden, appear, move) = (2d, Vector2.UnitX, 'N', false, 0d, 0d);
        var (combo, bar) = (0, 0);
        var symbols = timeline.Items.Where(static item => item.Row == TjaRow.Notes).ToArray();
        var at = 0;
        // Commands before the notes and lines at their place.
        foreach (var item in timeline.Items.OrderBy(static item => item.Start).ThenBy(static item => item.Row == TjaRow.Notes))
        {
            while (bar < timeline.Bars.Length && (timeline.Bars[bar].Start < item.Start || (timeline.Bars[bar].Start == item.Start && item.Row == TjaRow.Notes))) line();
            switch (item.Row)
            {
                case TjaRow.Tempo: perSecond = (ChartValues.Number(item.Value) ?? 120) / 60; break;
                case TjaRow.Scroll: scroll = ChartValues.Complex(item.Value) is var (across, down) ? new((float)across, (float)down) : scroll; break;
                case TjaRow.ScrollType: type = item.Value[0]; break;
                case TjaRow.BarLine: hidden = item.Value == "OFF"; break;
                case TjaRow.Sudden: (appear, move) = ChartValues.Sudden(item.Value) ?? (0, 0); break;
                case TjaRow.JudgeMove when ChartValues.JudgeMove(item.Value) is var (seconds, right, below):
                    moves.Add((timeline.TimeAt(item.Start.Value), seconds, new Vector2((float)right, (float)below) * 1.5f));
                    break;
                case TjaRow.Notes:
                    if (counts(item)) combo++;
                    notes.Add(mark(item, combo, item.Start.Value, item.End.Value, sound(item, ++at < symbols.Length ? (symbols[at].Start - item.Start).Value : 9)));
                    break;
            }
        }
        while (bar < timeline.Bars.Length) line();
        return _marks[(lane.Chart, lane.Route)] = new(timeline, [.. notes], [.. lines], [.. moves]);

        void line() => lines.Add(mark(null, bar, timeline.Bars[bar].Start.Value, timeline.Bars[bar++].Start.Value, ""));

        Mark mark(TjaItem? note, int number, double beat, double end, string sound) =>
            new(note, number, beat, timeline.TimeAt(beat), end, timeline.TimeAt(end), perSecond, type == 'B' ? Vector2.UnitX : scroll, type, hidden, appear, move, sound);
    }

    // What the drum says: short when the next note follows closely.
    private static string sound(TjaItem note, double gap) => note.Value[0] switch
    {
        '1' => gap <= .5 ? "ド" : "ドン",
        '2' => gap <= .5 ? "カ" : "カッ",
        '3' or 'A' or 'a' => "ドン(大)",
        '4' or 'B' or 'b' => "カッ(大)",
        '5' or 'D' or 'd' => "連打",
        '6' => "連打(大)",
        '7' or '9' => "ふうせん",
        _ => "",
    };

    private void preview()
    {
        var (corner, size) = (ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail());
        if (size.X < 40 || size.Y < 30) return;
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(corner, corner + size, true);
        Strip[] shown = [.. lanes(allRoutes: false)];
        // The space above is for the combo and the flights, below for the lyrics.
        const float above = 130, below = 60;
        var between = shown.Length > 1 ? 100f : 0;
        var height = above + below + shown.Length * LaneHeight + (shown.Length - 1) * between;
        var scale = Math.Min((size.X - 12 * _ui) / LaneWidth, size.Y / (above * .55f + below * .4f + shown.Length * LaneHeight + (shown.Length - 1) * between));
        var left = corner.X + (size.X - LaneWidth * scale) / 2;
        var top = corner.Y + Math.Max(0, (size.Y - height * scale) / 2) + above * scale;
        if (height * scale > size.Y) top = corner.Y + above * .55f * scale;
        for (var index = 0; index < shown.Length; index++)
            drawLane(draw, shown[index], new(left, top + index * (LaneHeight + between) * scale), scale, new(corner.X, corner.X + size.X));

        var here = _playing ? TjaBeat.Near(Math.Max(0, _chart.Timeline.BeatAt(_time))) : _chart.Cursor;
        if (_chart.Timeline.ValueAt(TjaRow.Lyric, here) is { Length: > 0 } lyric)
            centered(lyric.Replace("\\n", "\n", StringComparison.Ordinal), corner.Y + size.Y - ImGui.GetFontSize() * 1.6f, 1.25f, White);
        if (_settings.ShowComments && _chart.Timeline.ValueAt(TjaRow.Comment, here) is { Length: > 0 } comment)
            text(corner + new Vector2(6, 4) * _ui, comment.Replace("\\n", "\n", StringComparison.Ordinal), _settings.CommentSize * _ui, TextColor);
        draw.PopClipRect();

        void centered(string words, float bottom, float larger, uint color)
        {
            var font = ImGui.GetFontSize() * larger;
            text(new(corner.X + (size.X - ImGui.CalcTextSize(words).X * larger) / 2, bottom - ImGui.CalcTextSize(words).Y * larger + ImGui.GetFontSize()), words, font, color);
        }

        void text(Vector2 at, string words, float font, uint color)
        {
            draw.AddText(ImGui.GetFont(), font, at + new Vector2(1.5f), Dark, words);
            draw.AddText(ImGui.GetFont(), font, at, color, words);
        }
    }

    private void drawLane(ImDrawListPtr draw, Strip lane, Vector2 corner, float scale, Vector2 sides)
    {
        var marks = marksOf(lane);
        var timeline = marks.Timeline;
        var now = _time;
        var beat = timeline.BeatAt(now);
        var black = rgb(0x000000);
        Vector2 p(float x, float y) => corner + new Vector2(x, y) * scale;
        void words(Vector2 middle, string text, float height, uint color)
        {
            var font = Math.Max(6, height * scale);
            draw.AddText(ImGui.GetFont(), font, middle - ImGui.CalcTextSize(text) * (font / ImGui.GetFontSize()) / 2, color, text);
        }

        var goGo = timeline.Items.Any(item => item.Row == TjaRow.GoGo && item.Start.Value <= beat && beat < item.End.Value);
        draw.AddRectFilled(p(0, 0), p(LaneWidth, LaneHeight), black);
        draw.AddRectFilled(p(4, LaneTop), p(LaneWidth - 4, LaneTop + LaneContent), goGo ? rgb(0x4a2320) : Canvas);
        draw.AddRectFilled(p(4, LaneTop + LaneContent + 6), p(LaneWidth - 4, LaneHeight - LaneTop), rgb(0x848484));

        // Where the circle has been moved to by now.
        var circle = new Vector2(CircleAt, LaneTop + LaneContent / 2);
        foreach (var (start, seconds, by) in marks.Moves)
            if (start <= now) circle += by * (seconds <= 0 ? 1 : (float)Math.Min(1, (now - start) / seconds));
        var center = p(circle.X, circle.Y);
        if (goGo) draw.AddCircleFilled(center, 84 * scale, rgb(0xff7a1a, .35f));
        draw.AddCircleFilled(center, 39 * scale, rgb(0x525252));
        draw.AddCircle(center, 50 * scale, rgb(0x6e6e6e), 0, Math.Max(1, 5 * scale));
        draw.AddCircle(center, 74 * scale, rgb(0x6e6e6e), 0, Math.Max(1, 4 * scale));

        Vector2 at(Mark mark, bool end)
        {
            var (when, there) = end ? (mark.EndTime, mark.EndBeat) : (mark.Time, mark.Beat);
            // It waits where it would be at that moment until it starts to move.
            var (clock, place) = mark.Move > 0 && now < mark.Time - mark.Move ? (mark.Time - mark.Move, timeline.BeatAt(mark.Time - mark.Move)) : (now, beat);
            return circle + mark.Scroll * (float)((mark.Type == 'N' ? (when - clock) * mark.PerSecond : there - place) * BeatWidth);
        }

        bool unseen(Mark mark) => mark.Appear > 0 && now < mark.Time - mark.Appear;

        draw.PushClipRect(p(4, 0) with { Y = corner.Y - 1000 }, p(LaneWidth - 4, 0) with { Y = corner.Y + 4000 }, true);
        if (_settings.BarLinesBehind) lines();
        // From the last: an earlier note lies over a later one.
        for (var index = marks.Notes.Length - 1; index >= 0; index--)
        {
            var mark = marks.Notes[index];
            var note = mark.Note!;
            if (mark.EndTime <= now || unseen(mark)) continue;
            var (start, end) = (at(mark, false), at(mark, true));
            var balloon = note.Value[0] is '7' or '9' or 'D' or 'd';
            int? hits = null;
            // A balloon waits on the circle while it is hit.
            if (balloon && mark.Time <= now)
            {
                start = circle;
                hits = Math.Max(1, note.Hits - (int)(note.Hits * (now - mark.Time) / Math.Max(1e-6, mark.EndTime - mark.Time)));
            }
            if (balloon) end = start;
            if (Math.Max(start.X, end.X) < -80 || Math.Min(start.X, end.X) > LaneWidth + 80 || Math.Max(start.Y, end.Y) < -1200 || Math.Min(start.Y, end.Y) > 1600) continue;
            var (from, to) = (p(start.X, start.Y), p(end.X, end.Y));
            if (end.X < start.X && !balloon) (from, to) = (to, from);
            // Sizes in the timeline: 14 and 20 for 48 and 70 here.
            drawNote(draw, note, from, to.X, false, scale * 48 / SmallNote, 1, hits);
            if (isOpen(lane) && _chart.Selected.Contains(note))
            {
                var reach = (isBig(note) ? 76 : 56) * scale;
                draw.AddRect(from - new Vector2(reach), new Vector2(to.X, from.Y) + new Vector2(reach), BoxColor);
            }
            if (mark.Sound.Length > 0) words(p(start.X, LaneTop + LaneContent + 6 + LaneFoot / 2), mark.Sound, 34, White);
        }
        if (!_settings.BarLinesBehind) lines();
        draw.PopClipRect();

        // The notes hit just now, on their way up and out to the right; a roll's one after the other.
        draw.PushClipRect(new(sides.X, corner.Y - 1000), new(sides.Y, corner.Y + LaneHeight * scale + 1000), true);
        for (var index = marks.Notes.Length - 1; index >= 0; index--)
        {
            var mark = marks.Notes[index];
            var symbol = mark.Note!.Value[0];
            if (mark.Time > now || mark.EndTime + Flight < now || symbol is 'C' or 'c' or 'F' or 'f') continue;
            if (!mark.Note.IsLong) fly(mark.Note, now - mark.Time);
            else if (symbol is '5' or '6')
                for (var time = mark.Time; time <= Math.Min(now, mark.EndTime); time += 1 / Math.Max(1, _settings.RollHits))
                    if (now - time < Flight) fly(new(TjaRow.Notes, default, symbol == '6' ? "3" : "1"), now - time);
        }
        draw.PopClipRect();

        var last = Array.FindLastIndex(marks.Notes, mark => mark.Time <= now);
        if (last >= 0 && marks.Notes[last].Number is > 0 and var combo) words(p(circle.X, -58), combo.ToString(CultureInfo.InvariantCulture), 84, White);
        if (marks.Notes.LastOrDefault(mark => mark.Time <= now && now < mark.EndTime && mark.Note!.Value[0] is '5' or '6') is { } roll && roll.Time <= now && now < roll.EndTime)
            words(p(circle.X + 200, -58), ((int)((now - roll.Time) * _settings.RollHits) + 1).ToString(CultureInfo.InvariantCulture), 70, RollColor);
        if (lane.Route != "#N" || lane.Chart != _chart.Chart || _comparing.Count > 0)
{
            var name = chartName(lane.Chart) + (lane.Route == "#N" ? "" : $" ({routeName(lane.Route)})");
            draw.AddText(p(LaneWidth, 0) - ImGui.CalcTextSize(name) - new Vector2(0, 2), DimText, name);
        }

        void lines()
        {
            foreach (var mark in marks.Lines)
            {
                if ((mark.Hidden && _settings.MeasureNumbers < 2) || unseen(mark)) continue;
                var place = at(mark, false);
                if (place.X < 4 || place.X > LaneWidth || Math.Abs(place.Y - circle.Y) > 1200) continue;
                if (!mark.Hidden) draw.AddLine(p(place.X, place.Y - LaneContent / 2), p(place.X, place.Y + LaneContent / 2), rgb(0xbdbdbd), Math.Max(1, 3 * scale));
                if (_settings.MeasureNumbers > 0) words(p(place.X + 14, place.Y - LaneContent / 2 + 14), mark.Number.ToString(CultureInfo.InvariantCulture), 30, White);
            }
        }

        void fly(TjaItem note, double since)
        {
            var way = (float)(since / Flight);
            var place = circle + new Vector2((LaneWidth - CircleAt - 40) * way, -620 * way * (1.75f - way * 1.1f));
            var point = p(place.X, place.Y);
            drawNote(draw, note, point, point.X, false, scale * 48 / SmallNote, Math.Min(1, (1 - way) * 5));
        }
    }
}
