using Waddamburo.Catalog;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Gameplay;

/// <summary>A note's place on the stage: its transform (position, turn, size) and opacity.</summary>
public readonly record struct NotePlacement(LumenMatrix Transform, float Alpha);

/// <summary>
/// Where notes and bar lines are on the 1280x720 stage, and when they are on the lane: functions of chart time alone.
/// A plain chart scrolls right to left at its tempo and scroll; the chart's gimmicks bend that: complex and backwards
/// scroll, #DIRECTION, #SUDDEN, scrolling by beat, the target's #JPOSSCROLL moves and the note mods of modcharts.
/// </summary>
public sealed class NoteGeometry
{
    private readonly PlayableChart _chart;
    private readonly ChartEffects _effects;
    private readonly ChartModValues _mods;
    private readonly bool _noteMods;
    private readonly bool _beatsRunBack; // a negative tempo counts the beats down (TJA #BPMCHANGE -x)

    /// <param name="chart">The chart whose notes are placed.</param>
    /// <param name="hitX">The target's x on the lane.</param>
    /// <param name="hitY">The target's y on the lane.</param>
    /// <param name="mods">The chart's modifiers (speed, hidden, and the like).</param>
    /// <param name="laneScale">How much a skin's place scales the lane about the target: notes are worked out on a level
    /// lane of scale 1, so the stage's right edge on it is further out by 1 / scale.</param>
    /// <param name="artScale">The part of <paramref name="laneScale"/> that is the art's own (Nijiiro's 1920x1080 movies:
    /// 2/3): notes are drawn at it, but still travel the stage's distances.</param>
    public NoteGeometry(PlayableChart chart, float hitX, float hitY, ChartModValues mods, float laneScale = 1, float artScale = 1)
    {
        _chart = chart;
        _effects = chart.Effects;
        _mods = mods;
        HitX = hitX;
        HitY = hitY;
        _noteMods = mods.Touches("notes");
        _beatsRunBack = _effects.Beats.Any(static point => point.BeatsPerSecond < 0);
        // A compact 4:3 layout shifts the target left. Include the extra approach distance
        // even when a chart has its own effects and the layout runs as a second pass.
        var framing = chart.Effects.Layout.IsEmpty ? mods : new ChartModValues(chart.Effects.Layout);
        if (StageEffects.Squeezes && framing.Value("camera", "aspect", TimeSpan.Zero) < 1)
            LaneExtension = Math.Max(0, -(float)framing.Value("playfield", "x", TimeSpan.Zero));
        WideView = LaneExtension > 0 || mods.Touches("playfield") || mods.Touches("camera");
        _laneScale = laneScale > 0.01f ? laneScale : 1;
        ArtScale = artScale;
    }

    internal float LaneExtension { get; }

    private readonly float _laneScale;

    /// <summary>The lane's scale about the target (1: as authored).</summary>
    public float LaneScale => _laneScale;

    /// <summary>The scale the lane's art is drawn at on an unscaled lane.</summary>
    public float ArtScale { get; }

    /// <summary>A place in stage pixels from the target, on the level lane (in the art's own pixels).</summary>
    public (float X, float Y) OnLane((float X, float Y) at) => ArtScale == 1 ? at
        : (HitX + (at.X - HitX) / ArtScale, HitY + (at.Y - HitY) / ArtScale);

    // Where a stage x lies on the level lane (the lane's scale undone about the target).
    private float laneX(float stageX) => HitX + (stageX - HitX) / _laneScale;

    /// <summary>The hit target's centre before any #JPOSSCROLL move.</summary>
    public float HitX { get; }
    public float HitY { get; }
    public float NoteOffsetX { get; set; }

    /// <summary>A moved camera or playfield can bring the lane's far ends into view: notes are kept further out.</summary>
    public bool WideView { get; }

    /// <summary>
    /// Gameplay stays centred on a stage narrower than 1280 (the skin's scenes.json "narrow": "center"): the lane's
    /// right edge is then the 1280 box's minus half what the stage lacks, not the stage's width.
    /// </summary>
    public static bool NarrowCentred { get; set; }

    /// <summary>How far the target has moved (#JPOSSCROLL) at <paramref name="time"/>.</summary>
    public (float X, float Y) JudgeOffset(TimeSpan time)
    {
        if (_effects.JudgeMoves.IsEmpty) return (0, 0);
        var (x, y) = _effects.JudgeOffsetAt(time);
        return ((float)x, (float)y);
    }

    /// <summary>The target's centre at <paramref name="time"/>.</summary>
    public (float X, float Y) Origin(TimeSpan time)
    {
        var (x, y) = JudgeOffset(time);
        return (HitX + x, HitY + y);
    }

    /// <summary>
    /// Where something due at <paramref name="noteTime"/> is at <paramref name="time"/>, moving by its scroll point at
    /// <paramref name="controlTime"/>. <paramref name="hitNote"/>: #SUDDEN's wait holds it (OpenTaiko: hit notes only).
    /// </summary>
    public (float X, float Y) Point(TimeSpan noteTime, TimeSpan time, TimeSpan controlTime, ChartBranch? route, bool hitNote = false)
    {
        var (ox, oy) = Origin(time);
        var scroll = _chart.ScrollPointAt(controlTime, route);
        var now = hitNote && scroll.Wait is { } wait && noteTime - time > wait ? noteTime - wait : time;
        // #HBSCROLL/#BMSCROLL: by the beats left (four to 948 px), else by the seconds at the note's tempo.
        // ponytail: the beat count is the main route's; a 譜面分岐 route with its own tempo scrolls by it too.
        var distance = scroll.ByBeat ? (_effects.BeatAt(noteTime) - _effects.BeatAt(now)) * 948 / 4
            : (noteTime - now).TotalSeconds * ScrollPixelsPerSecond(_chart.BeatsPerMinuteAt(controlTime, route), 1);
        var (x, y) = (ox + NoteOffsetX + distance * scroll.Multiplier, oy + distance * scroll.Imaginary);
        if (_noteMods)
            (x, y) = noteMods(x, y, distance, noteTime, time);
        return OnLane(((float)Math.Clamp(x, -100_000, 100_000), (float)Math.Clamp(y, -100_000, 100_000)));
    }

    /// <summary>
    /// A note, its text (<paramref name="yOffset"/> below it) or a bar line at <paramref name="time"/>; null when it is
    /// hidden (#SUDDEN) or off the stage. <paramref name="hitNote"/>: a hit note or its text (#SUDDEN and note mods
    /// apply); <paramref name="barLine"/>: it stands across the way it travels (complex scroll), notes stay upright.
    /// </summary>
    public NotePlacement? Place(TimeSpan noteTime, TimeSpan time, ChartBranch? route, float yOffset = 0, bool hitNote = false,
        bool barLine = false, TimeSpan? controlTime = null)
    {
        var scroll = _chart.ScrollPointAt(controlTime ?? noteTime, route);
        if (hitNote && scroll.Show is { } show && noteTime - time > show)
            return null;
        var (x, y) = Point(noteTime, time, controlTime ?? noteTime, route, hitNote);
        y += yOffset;
        // Kept past the edge by more than the biggest note's half width, so a note is whole from its first pixel in.
        var margin = WideView ? 1500 : 150;
        // A left-anchored lane on a stage of another width: its right edge is the stage's width (fewer notes at 4:3), or
        // a centred one's on a narrower stage (NarrowCentred);
        // past 16:9 no more notes than at 16:9 (as osu!taiko): they fade in beyond the 16:9 screen's edge, where a 16:9
        // screen never shows them. Edges are on the level lane (a scaled lane reaches further).
        var stage = Waddamburo.Lumen.Rendering.LumenStage.Width;
        var right = WideView ? 1280 : laneX(NarrowCentred && stage < 1280 ? (1280 + stage) / 2 : Math.Min(stage, 1280));
        var capped = !WideView && stage > 1280;
        var stageY = HitY + (y - HitY) * _laneScale;
        if (x < -margin || x > right + (capped ? 100 : margin) || stageY < -margin || stageY > 720 + margin)
            return null;
        var (turn, size, alpha) = (0d, 1f, 1f);
        if (capped && x > right)
            alpha = Math.Clamp((right + 100 - (float)x) / 100, 0, 1);
        if (barLine && scroll.Imaginary != 0)
            turn = Math.Atan2(scroll.Imaginary, scroll.Multiplier);
        // Note mods on the note itself: dizzy turns it by how far it is, zoom sizes it, alpha fades it.
        if (hitNote && _noteMods)
            (turn, size, alpha) = (_mods.Value("notes", "dizzy", time) * (x - HitX) / 100,
                (float)_mods.Value("notes", "zoom", time), Math.Clamp((float)_mods.Value("notes", "alpha", time), 0, 1));
        var (cos, sin) = ((float)Math.Cos(turn), (float)Math.Sin(turn));
        return new NotePlacement(new LumenMatrix(size * cos, size * sin, -size * sin, size * cos, x, y), capped && x > right ? Math.Min(alpha, Math.Clamp((right + 100 - (float)x) / 100, 0, 1)) : alpha);
    }

    /// <summary>
    /// When a note due at <paramref name="noteTime"/> can be on the lane (so a frame skips the rest with one comparison).
    /// <paramref name="controlTime"/>: where its speed is read, when not at the note (<see cref="ScrollTime"/>).
    /// </summary>
    public (TimeSpan From, TimeSpan Until) Window(TimeSpan noteTime, ChartBranch? route, TimeSpan? controlTime = null)
    {
        var at = controlTime ?? noteTime;
        var scroll = _chart.ScrollPointAt(at, route);
        var speed = ScrollPixelsPerSecond(_chart.BeatsPerMinuteAt(at, route), Math.Sqrt(scroll.Multiplier * scroll.Multiplier + scroll.Imaginary * scroll.Imaginary));
        // A moved camera or playfield: listed as long as any of it could be on screen (a turned or shrunk lane).
        if (WideView && !scroll.ByBeat && speed >= 1 && scroll.Show is null && scroll.Wait is null)
            return (noteTime - TimeSpan.FromSeconds(4000 / speed), noteTime + TimeSpan.FromSeconds(4000 / speed));
        // A beat count that runs back (negative tempo) comes back to a note's beat more than once, and the note shows on
        // every pass, not due yet or already missed (OpenTaiko, YataiDON: user-checked). ponytail: listed the whole chart.
        if (scroll.ByBeat && _beatsRunBack)
            return (TimeSpan.MinValue, TimeSpan.MaxValue);
        if (scroll.ByBeat && !_effects.Beats.IsEmpty)
        {
            // Within a screen's diagonal of the target, in beats; a #DELAY on the way keeps it listed longer.
            var beat = _effects.BeatAt(noteTime);
            var reachBeats = 1500 / (948 / 4.0 * Math.Max(0.01, Math.Sqrt(scroll.Multiplier * scroll.Multiplier + scroll.Imaginary * scroll.Imaginary)));
            var from = _effects.TimeAtBeat(beat - reachBeats);
            if (scroll.Show is { } appear && noteTime - appear > from)
                from = noteTime - appear;
            return (from, _effects.TimeAtBeat(beat + reachBeats) + TimeSpan.FromSeconds(1));
        }
        // #SUDDEN: shown from its appear time (a note held still may wait on screen from the start).
        if (scroll.Show is not null || scroll.Wait is not null)
            return (scroll.Show is { } show ? noteTime - show : TimeSpan.MinValue, noteTime + TimeSpan.FromSeconds(1500 / Math.Max(1, speed)));
        if (scroll.Multiplier > 0 && scroll.Imaginary == 0 && _effects.JudgeMoves.IsEmpty)
            return VisibleWindow(noteTime, pixelsPerSecond(at, route), HitX, DrawnRight);
        // Backwards or slanted scroll, a moving target: from any side, within a screen's diagonal of the target.
        var reach = TimeSpan.FromSeconds(1500 / speed);
        return speed < 1 ? (TimeSpan.MinValue, TimeSpan.MaxValue) : (noteTime - reach, noteTime + reach);
    }

    /// <summary>
    /// Where a note's speed is read: at the note, or at its measure's start for a fumen note that ends its measure
    /// (<see cref="PlayableHitObject.ScrollFrom"/>).
    /// </summary>
    public static TimeSpan ScrollTime(PlayableHitObject note) => note.ScrollFrom ?? note.StartTime;

    /// <summary>A bar line follows whichever route is playing, so it stays listed for as long as the slowest would show it.</summary>
    public (TimeSpan From, TimeSpan Until) BarWindow(TimeSpan time) => _chart.ScrollPointAt(time).ByBeat || WideView
        ? Window(time, null)
        : VisibleWindow(time, Enum.GetValues<ChartBranch>().Min(route => pixelsPerSecond(time, route)), HitX, DrawnRight);

    private double pixelsPerSecond(TimeSpan controlTime, ChartBranch? route) =>
        ScrollPixelsPerSecond(_chart.BeatsPerMinuteAt(controlTime, route), _chart.ScrollAt(controlTime, route));

    /// <summary>
    /// Scroll velocity on the 1280x720 stage: four beats at scroll 1 span 948 pixels,
    /// including the offscreen approach. The hit target's position does not set the speed.
    /// </summary>
    // Public reference and independent runtime measurements: docs/development/gameplay-integration.md.
    public static double ScrollPixelsPerSecond(double beatsPerMinute, double scrollMultiplier) =>
        beatsPerMinute / 240 * 948 * scrollMultiplier;

    /// <summary>
    /// When something moving at this speed is between x -100 and <paramref name="right"/> (1380 for a lane as authored),
    /// the lane's drawn range; always, if it barely moves.
    /// </summary>
    public static (TimeSpan From, TimeSpan Until) VisibleWindow(TimeSpan noteTime, double pixelsPerSecond, float hitX, float right = 1380) =>
        pixelsPerSecond < 1
            ? (TimeSpan.MinValue, TimeSpan.MaxValue)
            : (noteTime - TimeSpan.FromSeconds((right - hitX) / pixelsPerSecond), noteTime + TimeSpan.FromSeconds((hitX + 100) / pixelsPerSecond));

    /// <summary>How far right on the level lane things stay listed: the 16:9 edge on it and the margin Place keeps.</summary>
    public float DrawnRight => (_laneScale == 1 ? 1380 : laneX(1280) + 150) + LaneExtension;

    // NotITG-style note mods, by screen axis: drunk and beat across the lane, tipsy and wave along it.
    private (double X, double Y) noteMods(double x, double y, double distance, TimeSpan noteTime, TimeSpan time)
    {
        var seconds = time.TotalSeconds;
        // Every offset fades out over the last 200 px, so a note always arrives on the target (a wobble that
        // carries it over or under the judgement circle would make it unreadable).
        var fade = Math.Min(1, Math.Abs(distance) / 200);
        var (x0, y0) = (x, y);
        var drunk = _mods.Value("notes", "drunk", time);
        if (drunk != 0) y += drunk * 30 * Math.Cos(seconds * 2.5 + distance / 120);
        var tipsy = _mods.Value("notes", "tipsy", time);
        if (tipsy != 0) x += tipsy * 25 * Math.Cos(seconds * 5 + noteTime.TotalSeconds * 4);
        var wave = _mods.Value("notes", "wave", time);
        if (wave != 0) x += wave * 20 * Math.Sin(distance / 38);
        var beat = _mods.Value("notes", "beat", time);
        if (beat != 0)
        {
            // A bump on every beat that fades over the first fifth of it.
            var count = _effects.Beats.IsEmpty ? seconds * _chart.BeatsPerMinuteAt(time) / 60 : _effects.BeatAt(time);
            var phase = count - Math.Floor(count);
            if (phase < 0.2)
                y += beat * 20 * (1 - phase / 0.2) * Math.Sin(distance / 15 + Math.PI / 2);
        }
        return (x0 + (x - x0) * fade, y0 + (y - y0) * fade);
    }
}
