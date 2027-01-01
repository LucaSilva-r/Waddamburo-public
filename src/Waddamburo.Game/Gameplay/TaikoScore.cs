using Waddamburo.Catalog;

namespace Waddamburo.Game.Gameplay;

public readonly record struct TaikoScoreState(long Arcade, int Combo, int RollHits, int BalloonHits,
    int PendingStrongIndex, long PendingStrongPoints, double Hits = 0, int Judged = 0, double Balloons = 0, double ComboPoints = 0,
    int BalloonsBegun = 0, double PerfectComboPoints = 0, int NextNote = 0, long Shown = 0, long Nijiiro = 0);

/// <summary>Whose rules a score goes by: ours (kept, ranked), or the arcade's of one of the games (arcade_score).</summary>
public enum ScoreRules { Waddamburo, Green, Nijiiro }

/// <summary>
/// One-player score accumulated from accepted gameplay events. <see cref="Value"/> is the score plays are kept and ranked
/// by, the same for every chart (after osu!lazer's taiko): 250,000 for the combo and 750,000 for the accuracy, so
/// 1,000,000 is every note Great and every balloon popped; the drumroll hits (<see cref="RollHits"/>) only rank equal scores. <see cref="Arcade"/> is the
/// chart's own scoring, which dan courses keep.
/// </summary>
/// <remarks>
/// Combo: a note weighs log4 of the combo it makes, from 0.5 up to the 400th's, 1.2 times that in Go-Go; a Good half.
/// Accuracy: Greats and half the Goods over the notes judged, to the power 3.6. A balloon counts as a note there, by the
/// share of its hits made (it has no combo and never lowers the accuracy). Big notes count once. A chart with branches
/// is measured on its master route, or on the notes played when those are more (some have a longer 玄人 route).
/// </remarks>
public sealed class TaikoScore
{
    private readonly PlayableChart _chart;
    private int _base;
    private int _step;
    // A chart of several songs (a dan course): each one's rates, from where it starts.
    private readonly (TimeSpan Start, int Base, int Step)[] _songs;
    private int _pendingStrongIndex = -1;
    private long _pendingStrongPoints;
    private readonly TimeSpan _goodWindow;
    // The new score: the notes judged and their hits (a Good half), the balloons' shares and the combo part so far.
    // _perfectComboPoints and _balloonsBegun: what a perfect play would have by now, and the balloons hit at all.
    private double _hits, _balloons, _comboPoints, _perfectComboPoints;
    private int _judged, _balloonsBegun;
    private readonly int _units; // the master route's notes and balloons
    private readonly double _maxComboPoints;
    // From each note on (by its index, and past the last): the most a route still has, in notes and in combo points.
    private readonly (int Notes, double Combo)[] _left;
    private int _nextNote;
    private readonly int _nijiiroNote;
    private long _nijiiro;

    /// <param name="chart">The chart played.</param>
    /// <param name="goodWindow">The chart's Good window: a note hittable while Go-Go is on counts as Go-Go.</param>
    /// <param name="course">Its course, for a note's value by Nijiiro's rules.</param>
    public TaikoScore(PlayableChart chart, TimeSpan goodWindow = default, TaikoCourse course = TaikoCourse.Oni)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        _goodWindow = goodWindow;
        _nijiiroNote = NijiiroNoteScore(chart, course);
        // Nijiiro's songs newer than Green carry the same filler in place of Green's rates: estimated instead.
        if (chart.NijiiroNoteScore is not null && (chart.ScoreInit, chart.ScoreDiff) is (540, 125) or (660, 162) or (590, 140) or (420, 90))
            chart = chart with { ScoreInit = null, ScoreDiff = null };
        if (chart.ScoreInit is null && chart.ScoreDiff is > int.MaxValue / 4)
            throw new ArgumentOutOfRangeException(nameof(chart), "SCOREDIFF is too large to derive SCOREINIT.");
        var estimated = chart.ScoreInit is null && chart.ScoreDiff is null ? estimateRates(chart.OnRoute(ChartBranch.Normal)) : (Init: 0, Diff: 0);
        _base = chart.ScoreInit ?? (chart.ScoreDiff is { } diff
            ? checked((int)((((long)diff * 4 + 5) / 10) * 10)) : estimated.Init);
        _step = chart.ScoreDiff ?? (chart.ScoreInit is { } init ? init / 4 : estimated.Diff);
        ArgumentOutOfRangeException.ThrowIfNegative(_base);
        ArgumentOutOfRangeException.ThrowIfNegative(_step);
        _songs = [.. chart.Segments.Select(static song =>
        {
            var rates = new TaikoScore(song.Source with { NijiiroNoteScore = null }); // a course's score is ranked: as a server scores it
            return (song.Start, rates._base, rates._step);
        })];
        if (_songs.Length > 0)
            (_base, _step) = (_songs[0].Base, _songs[0].Step);
        // Nijiiro's 続・〆ドレー2000 has its branches but notes on the first alone.
        var route = chart.HitObjects.Any(static note => note.Branch is null or ChartBranch.Master) ? ChartBranch.Master : ChartBranch.Normal;
        var combo = 0;
        foreach (var note in chart.HitObjects)
            if (PlayableChart.IsOn(note.Branch, route))
                _maxComboPoints += comboPoints(note, ++combo);
        var routes = new (int Notes, double Combo)[3];
        foreach (var note in chart.HitObjects)
            for (var at = 0; at < 3; at++)
                if (PlayableChart.IsOn(note.Branch, (ChartBranch)at))
                    routes[at] = (routes[at].Notes + 1, routes[at].Combo + comboPoints(note, routes[at].Notes + 1));
        _left = new (int, double)[chart.NoteCount + 1];
        _left[0] = most(routes);
        var played = new int[3];
        for (var index = 0; index < chart.NoteCount; index++)
        {
            var note = chart.HitObjects[index];
            for (var at = 0; at < 3; at++)
                if (PlayableChart.IsOn(note.Branch, (ChartBranch)at))
                    routes[at] = (routes[at].Notes - 1, routes[at].Combo - comboPoints(note, ++played[at]));
            // The last note of its route: the play is over, whatever the others still have.
            _left[index + 1] = note.Branch is { } own && routes[(int)own].Notes == 0 ? default : most(routes);
        }
        _left[^1] = default; // no rounding left over
        static (int, double) most((int Notes, double Combo)[] routes) =>
            (routes.Max(static route => route.Notes), routes.Max(static route => route.Combo));
        _units = combo + chart.LongNotes.Count(note => note.IsBalloon && PlayableChart.IsOn(note.Branch, route));
    }

    /// <summary>The score: up to 1,000,000. A dan course's is <see cref="Arcade"/>.</summary>
    public long Value
    {
        get
        {
            if (_songs.Length > 0) return Arcade;
            // ponytail: on a route longer than master's the score runs ahead until the end, where it is right.
            var units = Math.Max(_units, _judged + _balloonsBegun);
            var perfectCombo = Math.Max(_maxComboPoints, _perfectComboPoints);
            var accuracy = units == 0 ? 0 : (_balloons + (_judged == 0 ? 0 : _judged * Math.Pow(_hits / _judged, 3.6))) / units;
            var combo = perfectCombo > 0 ? _comboPoints / perfectCombo : accuracy; // a chart of balloons only
            return (long)Math.Round(250_000 * combo + 750_000 * accuracy);
        }
    }

    /// <summary>
    /// The score to show during the song: what the play is worth with every note to come missed. It never falls (a Good or a
    /// Miss lowers <see cref="Value"/>, a share of the notes judged) and is <see cref="Value"/> once the last note is judged.
    /// </summary>
    public long Shown { get; private set; }

    private long shown()
    {
        if (_songs.Length > 0) return Arcade;
        var left = _left[_nextNote];
        var notes = _judged + left.Notes;
        var units = Math.Max(_units, notes + _balloonsBegun);
        var perfectCombo = Math.Max(_maxComboPoints, _perfectComboPoints + left.Combo);
        var accuracy = units == 0 ? 0 : (_balloons + (notes == 0 ? 0 : notes * Math.Pow(_hits / notes, 3.6))) / units;
        var combo = perfectCombo > 0 ? _comboPoints / perfectCombo : accuracy;
        // The most: a route changed to a longer one makes each note worth less.
        return Math.Max(Shown, (long)Math.Round(250_000 * combo + 750_000 * accuracy));
    }

    /// <summary>The score by the chart's own rules (its SCOREINIT/SCOREDIFF, 真打, or Nijiiro's).</summary>
    public long Arcade { get; private set; }

    /// <summary>
    /// The score by Nijiiro's rules: every Great is worth the same (<see cref="NijiiroNoteScore"/>), a Good half of it (rounded
    /// up to ten), and every drumroll and balloon hit 100. A dan course's is <see cref="Arcade"/>: it is ranked.
    /// </summary>
    public long Nijiiro => _songs.Length > 0 ? Arcade : _nijiiro;

    /// <summary>The score so far as a player who sees these rules is shown it.</summary>
    public long By(ScoreRules rules) => rules switch { ScoreRules.Green => Arcade, ScoreRules.Nijiiro => Nijiiro, _ => Shown };

    public int Combo { get; private set; }
    public int RollHits { get; private set; }
    public int BalloonHits { get; private set; }

    /// <summary>Everything the score carries, to restore it at a point of a reviewed play.</summary>
    public TaikoScoreState State => new(Arcade, Combo, RollHits, BalloonHits, _pendingStrongIndex, _pendingStrongPoints,
        _hits, _judged, _balloons, _comboPoints, _balloonsBegun, _perfectComboPoints, _nextNote, Shown, _nijiiro);

    public void Restore(TaikoScoreState state) =>
        (Arcade, Combo, RollHits, BalloonHits, _pendingStrongIndex, _pendingStrongPoints, _hits, _judged, _balloons, _comboPoints,
            _balloonsBegun, _perfectComboPoints, _nextNote, Shown, _nijiiro) =
        (state.Arcade, state.Combo, state.RollHits, state.BalloonHits, state.PendingStrongIndex, state.PendingStrongPoints,
            state.Hits, state.Judged, state.Balloons, state.ComboPoints, state.BalloonsBegun, state.PerfectComboPoints,
            state.NextNote, state.Shown, state.Nijiiro);

    private double comboPoints(PlayableHitObject note, int combo) =>
        Math.Clamp(Math.Log(combo, 4), 0.5, s_longestCombo) * (isGoGo(note) ? 1.2 : 1);

    private static readonly double s_longestCombo = Math.Log(400, 4);

    public bool Apply(TaikoNoteJudgement judgement, TimeSpan time)
    {
        var changed = apply(judgement, time);
        if (judgement.Result is not null)
            _nextNote = Math.Clamp(judgement.NoteIndex + 1, _nextNote, _left.Length - 1);
        Shown = shown();
        return changed;
    }

    private bool apply(TaikoNoteJudgement judgement, TimeSpan time)
    {
        foreach (var song in _songs)
            if (time >= song.Start)
                (_base, _step) = (song.Base, song.Step);
        var previous = Value;
        if (judgement.StrongHitCompleted)
        {
            var completes = judgement.NoteIndex == _pendingStrongIndex;
            if (completes)
                Arcade += _pendingStrongPoints;
            _pendingStrongIndex = -1;
            _pendingStrongPoints = 0;
            return completes; // told even where it adds nothing: the hit's points pop up with its second half
        }

        if (judgement.Result is not { } result) return false;
        _judged++;
        _perfectComboPoints += comboPoints(judgement.HitObject, _judged);
        if (result == TaikoHitResult.Miss)
        {
            Combo = 0;
            return Value != previous; // the accuracy fell
        }
        var share = result == TaikoHitResult.Good ? 0.5 : 1;
        _hits += share;
        _comboPoints += comboPoints(judgement.HitObject, Combo + 1) * share;

        _nijiiro += result == TaikoHitResult.Good ? (_nijiiroNote + 19) / 20 * 10 : _nijiiroNote;

        // 真打: the same value for every hit, a Good half of it rounded up to ten; no bonuses.
        if (_chart.ShinuchiBase is { } shinuchi)
        {
            var value = result == TaikoHitResult.Good ? (shinuchi / 2 + 9) / 10 * 10 : shinuchi;
            Arcade += value;
            if (judgement.HitObject.IsStrong)
                (_pendingStrongIndex, _pendingStrongPoints) = (judgement.NoteIndex, value);
            Combo++;
            return true;
        }

        // Gen 3 uses four score steps after 10, 30, 50 and 100 combo.
        var step = Combo >= 100 ? 8 : Combo >= 50 ? 4 : Combo >= 30 ? 2 : Combo >= 10 ? 1 : 0;
        var basic = ((long)_base + (long)_step * step) / 10 * 10;
        var points = result == TaikoHitResult.Good ? basic / 20 * 10 : basic;
        if (isGoGo(judgement.HitObject)) points = truncateToTen(points * 6, 5);
        Arcade += points;
        if (judgement.HitObject.IsStrong)
        {
            _pendingStrongIndex = judgement.NoteIndex;
            _pendingStrongPoints = points;
        }
        Combo++;
        if (Combo % 100 == 0)
            Arcade += 10000;
        return true;
    }

    public bool Apply(TaikoLongNoteProgress progress, TimeSpan time)
    {
        var previous = Arcade; // every hit adds to it; a drumroll's never to Value
        if (progress.Note.IsBalloon)
        {
            BalloonHits++;
            if (progress.Hits <= 1) _balloonsBegun++;
            // The pop gives whatever is left (a kusudama two players share pops before either's own hits would).
            var required = Math.Max(1, progress.Note.RequiredHits);
            _balloons += progress.IsPopped ? 1 - (double)(Math.Clamp(progress.Hits, 1, required) - 1) / required : 1d / required;
        }
        else RollHits++;
        var goGo = _chart.IsGoGoAt(progress.Note.IsBalloon ? progress.Note.StartTime : time, progress.Note.Branch);
        var points = progress.Note.IsBalloon
            ? progress.IsPopped ? 5000L : 300L
            : progress.Note.Kind == PlayableLongNoteKind.BigRoll ? 200L : 100L;
        Arcade += goGo && _chart.ShinuchiBase is null ? points * 6 / 5 : points;
        _nijiiro += 100;
        Shown = shown();
        return Arcade != previous;
    }

    // A note is Go-Go when Go-Go is on anywhere in its Good window, at either end: the hit's timing never
    // decides it, so two all-Great plays score the same (two Dondafuls scored differently, 2026-11-07).
    private bool isGoGo(PlayableHitObject note) =>
        _chart.IsGoGoDuring(note.StartTime - _goodWindow, note.StartTime + _goodWindow, note.Branch);

    private static long truncateToTen(long numerator, long denominator) =>
        numerator / (denominator * 10) * 10;

    /// <summary>
    /// What a note is worth by Nijiiro's rules (<see cref="Nijiiro"/>): its table's value for its own songs,
    /// else worked out as that table is. Every note Great, every balloon popped and the drumrolls hit at a fair pace come to
    /// just over 1,000,000.
    /// </summary>
    /// <remarks>
    /// The pace, 16.84 hits a second on Oni and Ura and less on the easier courses, was fitted to V8.18's table: worked out
    /// from the charts alone, 92% of its 3,614 values come out exact and 99.6% within ten points.
    /// </remarks>
    public static int NijiiroNoteScore(PlayableChart chart, TaikoCourse course)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (chart.NijiiroNoteScore is { } known)
            return known;
        var route = chart.HitObjects.Any(static note => note.Branch is null or ChartBranch.Master) ? ChartBranch.Master : ChartBranch.Normal;
        var notes = chart.HitObjects.Count(note => PlayableChart.IsOn(note.Branch, route));
        if (notes == 0)
            return 10;
        var pace = 16.84 * course switch
        {
            TaikoCourse.Easy => 0.4,
            TaikoCourse.Normal => 0.5,
            TaikoCourse.Hard => 2 / 3d,
            _ => 1,
        };
        var hits = chart.LongNotes.Where(note => PlayableChart.IsOn(note.Branch, route)).Sum(note => note.IsBalloon ? note.RequiredHits
            : (long)Math.Round((note.EndTime - note.StartTime).TotalSeconds * pace, MidpointRounding.AwayFromZero));
        return (int)Math.Max(10, (1_000_000 - 100 * hits + notes * 10 - 1) / (notes * 10) * 10);
    }

    private static (int Init, int Diff) estimateRates(PlayableChart chart)
    {
        if (chart.NoteCount == 0) return (1000, 100);
        // When a chart omits both headers, choose an approximate million-point
        // all-Great ceiling with a 4:1 initial-score-to-difference ratio.
        decimal units = 0;
        var effectIndex = 0;
        var goGo = false;
        for (var index = 0; index < chart.NoteCount; index++)
        {
            var note = chart.HitObjects[index];
            while (effectIndex < chart.EffectPoints.Length && chart.EffectPoints[effectIndex].Time <= note.StartTime)
                goGo = chart.EffectPoints[effectIndex++].IsGoGo;
            var step = index >= 100 ? 8 : index >= 50 ? 4 : index >= 30 ? 2 : index >= 10 ? 1 : 0;
            units += (4 + step) * (note.IsStrong ? 2 : 1) * (goGo ? 1.2m : 1m);
        }
        var budget = Math.Max(10000, 1000000 - 10000 * (chart.NoteCount / 100));
        var diff = Math.Max(1, (int)Math.Round(budget / units, MidpointRounding.AwayFromZero));
        return ((diff * 4 + 5) / 10 * 10, diff);
    }
}
