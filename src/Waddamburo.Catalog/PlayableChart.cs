using System.Collections.Immutable;

namespace Waddamburo.Catalog;

public enum PlayableNoteKind
{
    Don,
    Ka,
    BigDon,
    BigKa,
}

public readonly record struct PlayableHitObject
{
    public PlayableHitObject(TimeSpan startTime, PlayableNoteKind kind, bool isHand = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startTime, TimeSpan.Zero);
        if (isHand && kind is not (PlayableNoteKind.BigDon or PlayableNoteKind.BigKa))
            throw new ArgumentException("Only big notes can be hand notes.", nameof(isHand));
        StartTime = startTime;
        Kind = kind;
        IsHand = isHand;
    }

    /// <summary>The same note at another time.</summary>
    public PlayableHitObject At(TimeSpan startTime) => new(startTime, Kind, IsHand)
    {
        Text = Text,
        IsKadon = IsKadon,
        IsSynchro = IsSynchro,
        InRun = InRun,
        IsKo = IsKo,
        IsRare = IsRare,
        IsGiant = IsGiant,
        IsSparkle = IsSparkle,
        Branch = Branch,
        ScrollFrom = ScrollFrom + (startTime - StartTime),
    };

    public TimeSpan StartTime { get; }
    public PlayableNoteKind Kind { get; }

    /// <summary>
    /// A hand-in-hand big note (fumen 0xB/0xD, TJA A/B): played like a big note; with two players
    /// the game draws it with feet.
    /// </summary>
    public bool IsHand { get; }

    /// <summary>A Waiwai synchro note: both players play it in a together section (drawn as onp_synchro_*).</summary>
    public bool IsSynchro { get; init; }

    /// <summary>
    /// A note inside a quick run, sung do / ko / katsu rather than don / ka (fumen types 2, 3, 5).
    /// Waiwai never makes these synchro notes (traced session12-notes).
    /// </summary>
    public bool InRun { get; init; }

    /// <summary>A run don sung ko (fumen type 3). Presentation only: not part of the chart hash.</summary>
    public bool IsKo { get; init; }

    /// <summary>
    /// OpenTaiko's Kadon (TJA G): a big note hit with don or ka, drawn purple. Played as a big note whose other hand
    /// may be either colour.
    /// </summary>
    public bool IsKadon { get; init; }

    /// <summary>The onp_moji label the chart forces under this note (TJA #SENOTECHANGE); null: worked out. Presentation only.</summary>
    public string? Text { get; init; }

    /// <summary>A Waiwai rare (heart) note: played as its note, drawn with the collabo's rare art.</summary>
    public bool IsRare { get; init; }

    /// <summary>
    /// 太鼓の達人Wii's giant note (types 14/15): played as its big note, drawn much bigger and rolling down the lane.
    /// Presentation only: not part of the chart hash.
    /// </summary>
    public bool IsGiant { get; init; }

    /// <summary>
    /// 太鼓の達人Wii's sparkling note (types 16-25, items in medleys): played as its note, drawn glowing (Waiwai's synchro
    /// note art). Presentation only: not part of the chart hash.
    /// </summary>
    public bool IsSparkle { get; init; }

    /// <summary>The 譜面分岐 route this note belongs to; null: played on every route.</summary>
    public ChartBranch? Branch { get; init; }

    /// <summary>
    /// Where a fumen note at its measure's very end reads its speed: its own measure's start. The next measure (and its
    /// scroll) starts at the same time, or a few µs before it (float offsets). Presentation only: not part of the chart hash.
    /// </summary>
    public TimeSpan? ScrollFrom { get; init; }

    public bool IsStrong => Kind is PlayableNoteKind.BigDon or PlayableNoteKind.BigKa;
}

public enum PlayableLongNoteKind { Roll, BigRoll, Balloon, Kusudama }

public readonly record struct PlayableLongNote
{
    public PlayableLongNote(TimeSpan startTime, TimeSpan endTime, PlayableLongNoteKind kind, int requiredHits = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startTime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(endTime, startTime);
        ArgumentOutOfRangeException.ThrowIfNegative(requiredHits);
        if (kind is PlayableLongNoteKind.Balloon or PlayableLongNoteKind.Kusudama && requiredHits == 0)
            throw new ArgumentOutOfRangeException(nameof(requiredHits));
        StartTime = startTime;
        EndTime = endTime;
        Kind = kind;
        RequiredHits = requiredHits;
    }
    /// <summary>The same note at another time.</summary>
    public PlayableLongNote At(TimeSpan startTime, TimeSpan endTime) => new(startTime, endTime, Kind, RequiredHits) { Branch = Branch };

    public TimeSpan StartTime { get; }
    public TimeSpan EndTime { get; }
    public PlayableLongNoteKind Kind { get; }
    public int RequiredHits { get; }

    /// <summary>The 譜面分岐 route this note belongs to; null: played on every route.</summary>
    public ChartBranch? Branch { get; init; }
    public bool IsBalloon => Kind is PlayableLongNoteKind.Balloon or PlayableLongNoteKind.Kusudama;
}

/// <summary>The three 譜面分岐 routes: 普通, 玄人 and 達人 (lane_hit's BRANCH_NORMAL/KUROUTO/TATSUJIN).</summary>
public enum ChartBranch : byte { Normal, Expert, Master }

/// <summary>
/// One route's requirement at a check: branch points at least <see cref="Master"/> go to master, at least
/// <see cref="Expert"/> to expert, else normal. -1 (fumen) on either: the route stays as it is.
/// </summary>
public readonly record struct ChartBranchThreshold(int Expert, int Master)
{
    public static readonly ChartBranchThreshold Stay = new(-1, -1);

    public ChartBranch Next(ChartBranch current, int points) => Expert < 0 || Master < 0 ? current
        : points >= Master ? ChartBranch.Master : points >= Expert ? ChartBranch.Expert : ChartBranch.Normal;
}

/// <summary>
/// A 譜面分岐 check. At <see cref="Time"/> (the measure before the branch, drawn with a yellow bar line) the
/// branch points earned since the previous check pick the route played from <see cref="Start"/>, by the
/// threshold row of the route being played.
/// </summary>
public readonly record struct ChartBranchCheck(TimeSpan Time, TimeSpan Start,
    ChartBranchThreshold FromNormal, ChartBranchThreshold FromExpert, ChartBranchThreshold FromMaster)
{
    public ChartBranchThreshold For(ChartBranch current) => current switch
    {
        ChartBranch.Normal => FromNormal,
        ChartBranch.Expert => FromExpert,
        _ => FromMaster,
    };
}

/// <summary>Branch points per judgement (the fumen header's; Green's usual 20/10/0/1/20/10/1/30/30).</summary>
public readonly record struct ChartBranchPoints(int Great, int Good, int Bad, int Roll,
    int BigGreat, int BigGood, int BigRoll, int Balloon, int Kusudama)
{
    public static readonly ChartBranchPoints Default = new(20, 10, 0, 1, 20, 10, 1, 30, 30);
}

/// <summary>A chart's 譜面分岐: its checks in time order and what each judgement is worth.</summary>
public sealed record ChartBranching(ImmutableArray<ChartBranchCheck> Checks, ChartBranchPoints Points)
{
    /// <summary>
    /// Every route has the same notes, so its notes carry no route: the checks only change what the lane shows.
    /// They change no play, so such a chart hashes and stores as one with no branching.
    /// </summary>
    public bool SameNotes { get; init; }
}

/// <summary>One route's tempo and scroll over the whole chart, ordered by time.</summary>
public sealed record ChartRouteControls(ImmutableArray<ChartTimingPoint> Timing, ImmutableArray<ChartScrollPoint> Scroll)
{
    /// <summary>This route's Go-Go, only when it differs from <see cref="PlayableChart.EffectPoints"/> (TJA); else empty.</summary>
    public ImmutableArray<ChartEffectPoint> Effects { get; init; } = [];

    /// <summary>This route's bar lines, only when they differ from <see cref="PlayableChart.BarLines"/> (TJA); else empty.</summary>
    public ImmutableArray<ChartBarLine> Bars { get; init; } = [];
}

public readonly record struct ChartTimingPoint
{
    public ChartTimingPoint(TimeSpan time, double beatsPerMinute, int beatsPerMeasure, int beatUnit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        if (!double.IsFinite(beatsPerMinute) || beatsPerMinute <= 0)
            throw new ArgumentOutOfRangeException(nameof(beatsPerMinute));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(beatsPerMeasure);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(beatUnit);
        Time = time;
        BeatsPerMinute = beatsPerMinute;
        BeatsPerMeasure = beatsPerMeasure;
        BeatUnit = beatUnit;
    }

    public ChartTimingPoint At(TimeSpan time) => new(time, BeatsPerMinute, BeatsPerMeasure, BeatUnit);

    public TimeSpan Time { get; }
    public double BeatsPerMinute { get; }
    public int BeatsPerMeasure { get; }
    public int BeatUnit { get; }
}

public readonly record struct ChartScrollPoint
{
    public ChartScrollPoint(TimeSpan time, double multiplier)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        if (!double.IsFinite(multiplier))
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        Time = time;
        Multiplier = multiplier;
    }

    public ChartScrollPoint At(TimeSpan time) => new(time, Multiplier) { Imaginary = Imaginary, Show = Show, Wait = Wait, ByBeat = ByBeat };

    /// <summary>The same point at <paramref name="speed"/> times the speed (the player's scroll speed option).</summary>
    public ChartScrollPoint Scaled(double speed) =>
        new(Time, Multiplier * speed) { Imaginary = Imaginary * speed, Show = Show, Wait = Wait, ByBeat = ByBeat };

    public TimeSpan Time { get; }
    public double Multiplier { get; }

    /// <summary>
    /// TJA complex scroll (<c>#SCROLL 1+2i</c>): the vertical speed, as <see cref="Multiplier"/> is the horizontal one
    /// (positive: the note starts below the target). Drawing only, so it stays out of <see cref="ChartHash"/>.
    /// </summary>
    public double Imaginary { get; init; }

    /// <summary>TJA #SUDDEN: a note under this point shows only this long before its time; null: always. Drawing only.</summary>
    public TimeSpan? Show { get; init; }

    /// <summary>TJA #SUDDEN: a note under this point stays where it would be this long before its time, then moves; null: always moves.</summary>
    public TimeSpan? Wait { get; init; }

    /// <summary>
    /// TJA #HBSCROLL/#BMSCROLL: a note under this point is placed by the beats left to it (<see cref="ChartEffects.BeatAt"/>),
    /// not the seconds, so a tempo change moves it only as it is reached and #DELAY stops the lane. Drawing only.
    /// </summary>
    public bool ByBeat { get; init; }
}

public readonly record struct ChartEffectPoint
{
    public ChartEffectPoint(TimeSpan time, bool isGoGo)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        Time = time;
        IsGoGo = isGoGo;
    }

    public ChartEffectPoint At(TimeSpan time) => new(time, IsGoGo);

    public TimeSpan Time { get; }
    public bool IsGoGo { get; }
}

public readonly record struct ChartBarLine
{
    public ChartBarLine(TimeSpan time, bool isVisible)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        Time = time;
        IsVisible = isVisible;
    }

    public ChartBarLine At(TimeSpan time) => new(time, IsVisible);

    public TimeSpan Time { get; }
    public bool IsVisible { get; }
}

/// <summary>One song of a chart made of several (a dan course): its own rates apply from <paramref name="Start"/>.</summary>
public sealed record ChartSegment(TimeSpan Start, TaikoCourse Course, PlayableChart Source);

/// <summary>A lyrics line shown from <paramref name="Time"/> (chart time) until the next one; empty text clears it.</summary>
public sealed record ChartLyric(TimeSpan Time, string Text);

public sealed record PlayableChart
{
    public PlayableChart(
        ChartKey key,
        TimeSpan authoredOffset,
        TimeSpan duration,
        IEnumerable<PlayableHitObject> hitObjects,
        IEnumerable<ChartTimingPoint> timingPoints,
        IEnumerable<ChartScrollPoint> scrollPoints,
        IEnumerable<ChartEffectPoint> effectPoints,
        IEnumerable<ChartBarLine> barLines,
        IEnumerable<PlayableLongNote>? longNotes = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        Key = key;
        AuthoredOffset = authoredOffset;
        Duration = duration;
        HitObjects = ordered(hitObjects, static value => value.StartTime, nameof(hitObjects));
        TimingPoints = nonEmptyOrdered(timingPoints, static value => value.Time, nameof(timingPoints));
        ScrollPoints = nonEmptyOrdered(scrollPoints, static value => value.Time, nameof(scrollPoints));
        EffectPoints = nonEmptyOrdered(effectPoints, static value => value.Time, nameof(effectPoints));
        LongNotes = ordered(longNotes ?? [], static value => value.StartTime, nameof(longNotes));
        if (LongNotes.Any(note => note.EndTime > duration))
            throw new ArgumentException("A long note cannot end after the chart duration.", nameof(longNotes));
        BarLines = ordered(barLines, static value => value.Time, nameof(barLines));
        if (!HitObjects.IsEmpty && HitObjects[^1].StartTime > duration)
            throw new ArgumentException("A hit object cannot occur after the chart duration.", nameof(duration));
    }

    public ChartKey Key { get; init; }
    public TimeSpan AuthoredOffset { get; }
    public TimeSpan Duration { get; init; }
    public ImmutableArray<PlayableHitObject> HitObjects { get; private init; }
    public ImmutableArray<ChartTimingPoint> TimingPoints { get; }
    public ImmutableArray<ChartScrollPoint> ScrollPoints { get; private init; }
    public ImmutableArray<ChartEffectPoint> EffectPoints { get; }
    public ImmutableArray<ChartBarLine> BarLines { get; }
    public ImmutableArray<PlayableLongNote> LongNotes { get; init; }
    public int NoteCount => HitObjects.Length;
    /// <summary>Authored star rating, when the source has one.</summary>
    public int? Level { get; init; }
    /// <summary>Optional TJA base score and ten-combo increment.</summary>
    public int? ScoreInit { get; init; }
    public int? ScoreDiff { get; init; }

    /// <summary>
    /// Played with the 真打 (shin-uchi) option: every Great is worth this, a Good half of it (rounded up to
    /// ten), with no combo growth, 100-combo bonus or Go-Go factor. Null: the normal scoring.
    /// </summary>
    public int? ShinuchiBase { get; init; }

    /// <summary>What Nijiiro's song table says a note of this chart is worth (its songs only). Like <see cref="NoteScore"/> only
    /// for the arcade score shown: not in <see cref="ChartHash"/>.</summary>
    public int? NijiiroNoteScore { get; init; }

    /// <summary>
    /// Scored by Nijiiro's rules: every Great is worth this, a Good half of it (rounded up to ten), and every drumroll and
    /// balloon hit 100. No combo growth, 100-combo bonus, Go-Go factor, big note bonus or bonus for a pop. Null: not.
    /// </summary>
    public int? NoteScore { get; init; }

    /// <summary>
    /// The chart's 譜面分岐, when it has one: its notes then carry <see cref="PlayableHitObject.Branch"/>
    /// and only the route being played is judged and drawn (<c>TaikoJudgementSession.BranchAt</c>).
    /// <see cref="TimingPoints"/>, <see cref="ScrollPoints"/>, <see cref="EffectPoints"/> and <see cref="BarLines"/>
    /// are the main route's; each route's own are <see cref="RouteControls"/>.
    /// </summary>
    public ChartBranching? Branching { get; init; }

    /// <summary>
    /// How each route's notes move, indexed by <see cref="ChartBranch"/>; empty when every route moves as
    /// <see cref="TimingPoints"/> and <see cref="ScrollPoints"/> say. Only drawing reads tempo and scroll: they change
    /// no judgement or score, so they stay out of <see cref="ChartHash"/> and a server's stored chart. A route's own
    /// Go-Go scores its notes and its bar lines are drawn by a server's replay, so <see cref="ChartHash"/> carries them.
    /// </summary>
    public ImmutableArray<ChartRouteControls> RouteControls { get; init; } = [];

    /// <summary>
    /// What the chart draws beyond its notes (TJA #JPOSSCROLL, #HBSCROLL's beat count, #EASE/#SET modcharts); drawing
    /// only, so not in <see cref="ChartHash"/>. <see cref="ChartEffects.None"/> for almost every chart.
    /// </summary>
    public ChartEffects Effects { get; init; } = ChartEffects.None;

    /// <summary>The song's lyrics in chart time, in order (TJA #LYRIC, or its LYRICS .lrc file); none for most charts.</summary>
    public ImmutableArray<ChartLyric> Lyrics { get; init; } = [];

    /// <summary>The background video the chart names (TJA BGMOVIE, an osu! beatmap's Video event), when its file exists.</summary>
    public ChartVideo? Video { get; init; }

    /// <summary>The tempo at <paramref name="time"/>: every note asks on every frame, so this does not walk the list.</summary>
    public double BeatsPerMinuteAt(TimeSpan time, ChartBranch? route = null)
    {
        var points = route is { } own && !RouteControls.IsEmpty ? RouteControls[(int)own].Timing : TimingPoints;
        var (low, high) = (0, points.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (points[middle].Time <= time)
                low = middle + 1;
            else
                high = middle;
        }
        return points[Math.Max(low - 1, 0)].BeatsPerMinute;
    }

    /// <summary>The scroll multiplier at <paramref name="time"/>, 1 before the first point.</summary>
    public double ScrollAt(TimeSpan time, ChartBranch? route = null) => ScrollPointAt(time, route).Multiplier;

    /// <summary>The scroll point in effect at <paramref name="time"/> (horizontal and vertical speed), 1 before the first.</summary>
    public ChartScrollPoint ScrollPointAt(TimeSpan time, ChartBranch? route = null)
    {
        var points = route is { } own && !RouteControls.IsEmpty ? RouteControls[(int)own].Scroll : ScrollPoints;
        var (low, high) = (0, points.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (points[middle].Time <= time)
                low = middle + 1;
            else
                high = middle;
        }
        return low == 0 ? new ChartScrollPoint(TimeSpan.Zero, 1) : points[low - 1];
    }

    /// <summary>The Go-Go points of <paramref name="route"/>; null, or a route without its own, the main route's.</summary>
    public ImmutableArray<ChartEffectPoint> EffectPointsOn(ChartBranch? route) =>
        route is { } own && !RouteControls.IsEmpty && !RouteControls[(int)own].Effects.IsEmpty
            ? RouteControls[(int)own].Effects : EffectPoints;

    /// <summary>The bar lines of <paramref name="route"/>; null, or a route without its own, the main route's.</summary>
    public ImmutableArray<ChartBarLine> BarLinesOn(ChartBranch? route) =>
        route is { } own && !RouteControls.IsEmpty && !RouteControls[(int)own].Bars.IsEmpty
            ? RouteControls[(int)own].Bars : BarLines;

    /// <summary>Whether <paramref name="route"/> is in Go-Go at <paramref name="time"/>.</summary>
    public bool IsGoGoAt(TimeSpan time, ChartBranch? route = null)
    {
        var active = false;
        foreach (var point in EffectPointsOn(route))
        {
            if (point.Time > time) break;
            active = point.IsGoGo;
        }
        return active;
    }

    /// <summary>
    /// The fumen header's soul gauge ratios (normal, expert, master), only where they differ from
    /// <see cref="GaugeRatio"/>'s rule (8 of Green's 101 branched charts); empty otherwise.
    /// </summary>
    public ImmutableArray<double> GaugeRatios { get; init; } = [];

    /// <summary>
    /// What <paramref name="route"/>'s soul gauge amounts are scaled by: normal combo ÷ the route's, never above 1
    /// (89 of Green's 101 branched fumens store exactly this; 4 more only differ by the cap).
    /// </summary>
    public double GaugeRatio(ChartBranch route) => !GaugeRatios.IsEmpty ? GaugeRatios[(int)route]
        : Branching is null ? 1
        : Math.Min(1, (double)OnRoute(ChartBranch.Normal).NoteCount / Math.Max(1, OnRoute(route).NoteCount));

    /// <summary>Whether <paramref name="route"/> is in Go-Go at any point of [<paramref name="from"/>, <paramref name="to"/>].</summary>
    public bool IsGoGoDuring(TimeSpan from, TimeSpan to, ChartBranch? route = null) =>
        IsGoGoAt(from, route) || EffectPointsOn(route).Any(point => point.IsGoGo && point.Time > from && point.Time <= to);

    /// <summary>
    /// The checks with <see cref="ChartBranchCheck.Time"/> when they are really judged: as their route's first
    /// measure enters the lane, one 4/4 measure before it is hit, whatever the measure before it (traced on
    /// ghnpan_m, whose bar line before the branch is a quarter of a measure away). The stored Time is the previous
    /// bar line, which it only is after a full measure; it stays as it is because it is part of the chart's hash.
    /// </summary>
    public ImmutableArray<ChartBranchCheck> JudgedChecks => Branching is { } branching
        ? [.. branching.Checks.Select(check => check with
            { Time = check.Start - TimeSpan.FromSeconds(240 / BeatsPerMinuteAt(check.Start)) })]
        : [];

    /// <summary>The songs this chart is made of, when several: score and gauge use each one's rates.</summary>
    public ImmutableArray<ChartSegment> Segments { get; init; } = [];

    /// <summary>Whether a note tagged <paramref name="branch"/> plays on <paramref name="route"/>.</summary>
    public static bool IsOn(ChartBranch? branch, ChartBranch route) => branch is null || branch == route;

    /// <summary>
    /// The chart as one route, without branching: what per-chart figures (soul gauge note count, score
    /// rates, 真打 base) are worked out from. A chart without branching is returned as it is.
    /// Its notes lose their route tag: with no branching, a session plays the normal route, so a tagged master
    /// note would be neither drawn nor judged (dan courses on 2026-11-06: no notes at all on branched songs).
    /// </summary>
    public PlayableChart OnRoute(ChartBranch route) => Branching is null ? this
        : new PlayableChart(Key, AuthoredOffset, Duration,
            HitObjects.Where(note => IsOn(note.Branch, route)).Select(static note => note with { Branch = null }),
            RouteControls.IsEmpty ? TimingPoints : RouteControls[(int)route].Timing,
            RouteControls.IsEmpty ? ScrollPoints : RouteControls[(int)route].Scroll,
            EffectPointsOn(route), BarLinesOn(route),
            LongNotes.Where(note => IsOn(note.Branch, route)).Select(static note => note with { Branch = null }))
        {
            Level = Level,
            ScoreInit = ScoreInit,
            ScoreDiff = ScoreDiff,
            ShinuchiBase = ShinuchiBase,
            NijiiroNoteScore = NijiiroNoteScore,
            NoteScore = NoteScore,
            Effects = Effects,
            Lyrics = Lyrics,
        };

    /// <summary>The same chart with these notes (drawing-only fields changed, e.g. their forced labels); checked as the constructor checks.</summary>
    public PlayableChart WithHitObjects(IEnumerable<PlayableHitObject> hitObjects) =>
        this with { HitObjects = ordered(hitObjects, static value => value.StartTime, nameof(hitObjects)) };

    /// <summary>The same chart with these scroll points (drawing-only fields changed); checked as the constructor checks.</summary>
    public PlayableChart WithScrollPoints(IEnumerable<ChartScrollPoint> scrollPoints) =>
        this with { ScrollPoints = nonEmptyOrdered(scrollPoints, static value => value.Time, nameof(scrollPoints)) };

    private static ImmutableArray<T> nonEmptyOrdered<T>(
        IEnumerable<T> values,
        Func<T, TimeSpan> time,
        string parameterName)
    {
        var materialized = ordered(values, time, parameterName);
        if (materialized.IsEmpty)
            throw new ArgumentException("A control-point stream must contain an initial value.", parameterName);
        if (time(materialized[0]) != TimeSpan.Zero)
            throw new ArgumentException("A control-point stream must begin at chart time zero.", parameterName);
        return materialized;
    }

    private static ImmutableArray<T> ordered<T>(
        IEnumerable<T> values,
        Func<T, TimeSpan> time,
        string parameterName)
    {
        ArgumentNullException.ThrowIfNull(values, parameterName);
        var materialized = values.ToImmutableArray();
        for (var index = 1; index < materialized.Length; index++)
        {
            if (time(materialized[index]) < time(materialized[index - 1]))
                throw new ArgumentException("Chart events must be ordered by time.", parameterName);
        }
        return materialized;
    }
}

public interface IPlayableChartProvider
{
    CatalogProviderId Id { get; }

    ValueTask<PlayableChart> LoadChartAsync(
        ChartKey chart,
        CatalogAssetKey asset,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A chart's background video: its file, and when it starts after the song's audio (TJA MOVIEOFFSET in seconds,
/// osu!'s Video event in milliseconds; negative: before it).
/// </summary>
public sealed record ChartVideo(string Path, TimeSpan Offset)
{
    /// <summary>Added onto the backdrops (light on black: hologram videos), which then stay; the dancers go.</summary>
    public bool Additive { get; init; }

    /// <summary>
    /// Brightness is opacity (a luma key, for light on black: hologram videos): alpha = 1 - (1 - brightness)^curve,
    /// the colour divided back so it matches the video over black. Null: off; a bigger curve keeps dark parts more solid.
    /// </summary>
    public float? LumaCurve { get; init; }

    /// <summary>A colour (0xRRGGBB) drawn transparent, a green screen's; null: none.</summary>
    public int? KeyColor { get; init; }

    /// <summary>How far from <see cref="KeyColor"/> (RGB distance, 0-441) a pixel still counts as it.</summary>
    public int KeyTolerance { get; init; } = 60;

    /// <summary>The box the chart puts the video in (1280x720 stage pixels; it fills it), over the player's choice of area.</summary>
    public (float X, float Y, float Width, float Height)? Area { get; init; }
}
