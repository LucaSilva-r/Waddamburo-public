using Waddamburo.Catalog;

namespace Waddamburo.Game.Gameplay;

/// <summary>
/// Soul gauge: 10000 points, cleared at 60/70/80% by course, filled by per-note amounts that
/// depend on course, star band and note count. The amounts come from tja2fumen's table
/// (MIT, see Data/soul-gauge-rates.LICENSE.txt), which reproduces those of official charts.
/// </summary>
public sealed class TaikoSoulGauge
{
    public const int Max = 10000;
    /// <summary>Segments of the authored gauge movies.</summary>
    public const int Segments = 50;

    // Fractional: a branch's amounts keep their fractions (W3).
    private double _points;
    // Each route's amounts as a share of the normal route's: normal combo ÷ the route's combo.
    private readonly double[] _routeScale = [1, 1, 1];
    private readonly int _scale = 1;
    private double _great;
    private double _good;
    private double _miss;
    private readonly (TimeSpan Start, double Great, double Good, double Miss)[] _songs = [];

    public TaikoSoulGauge(TaikoCourse course, int? level, int noteCount)
    {
        Clear = ClearFor(course);
        (_great, _good, _miss) = rates(course, Math.Clamp(level ?? 10, 1, 10), noteCount);
    }

    /// <summary>
    /// The gauge a chart plays with, live, in a review and when rescored: a dan course's (its songs' thirds) when the
    /// chart is one, else the chart's own. <paramref name="exact"/>: the course's Nijiiro rule (see the songs' constructor).
    /// </summary>
    public static TaikoSoulGauge For(PlayableChart chart, TaikoCourse course, bool exact = false)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.Segments.IsEmpty ? new TaikoSoulGauge(course, chart) : new TaikoSoulGauge(chart.Segments, exact);
    }

    /// <summary>
    /// A chart's gauge: rates from its normal route, a branched route's scaled by <see cref="PlayableChart.GaugeRatio"/>.
    /// osu! charts sit in course slots by star order only: they fill as Oni, as they are judged.
    /// </summary>
    public TaikoSoulGauge(TaikoCourse course, PlayableChart chart)
        : this(chart.Key.Song.Source.IsOsu() ? TaikoCourse.Oni : course, chart.Level,
            chart.OnRoute(ChartBranch.Normal).NoteCount)
    {
        foreach (var route in Enum.GetValues<ChartBranch>())
            _routeScale[(int)route] = chart.GaugeRatio(route);
    }

    /// <summary>
    /// A dan course's gauge: every song's amounts divided by 3, rounded towards zero (traced session30: predicts
    /// the gauge after each of 5 songs within a percent; the wiki's 達人 examples, 15 to 5 and 14 to 4, agree).
    /// </summary>
    /// <param name="songs">The course's songs.</param>
    /// <param name="exact">Nijiiro: thirds keep their fractions (the wiki's 復活！ムラサキ達人 reaches soul at 2161 combos
    /// this way, and at Green's 2408 rounded), so the gauge counts in thirds of a point.</param>
    public TaikoSoulGauge(IReadOnlyList<ChartSegment> songs, bool exact = false)
        : this(songs[0].Course, songs[0].Source.Level, songs[0].Source.NoteCount)
    {
        _scale = exact ? 3 : 1;
        _songs = [.. songs.Select(song =>
        {
            var (great, good, miss) = rates(song.Course, Math.Clamp(song.Source.Level ?? 10, 1, 10), song.Source.NoteCount);
            return exact ? (song.Start, great, good, miss)
                : (song.Start, Math.Truncate(great / 3), Math.Truncate(good / 3), Math.Truncate(miss / 3));
        })];
        (_great, _good, _miss) = (_songs[0].Great, _songs[0].Good, _songs[0].Miss);
    }

    public int Clear { get; }

    /// <summary>The clear line of <paramref name="course"/>'s gauge (of <see cref="Max"/>).</summary>
    public static int ClearFor(TaikoCourse course) => course switch
    {
        TaikoCourse.Easy => 6000,
        TaikoCourse.Normal or TaikoCourse.Hard => 7000,
        _ => 8000,
    };
    public int Value => (int)(_points / _scale);

    /// <summary>Sets the gauge to a point of a reviewed play.</summary>
    public void Restore(int value) => _points = Math.Clamp(value, 0, Max) * _scale;
    public int FilledSegments => Value * Segments / Max;

    public TaikoGaugeState State => Value >= Max ? TaikoGaugeState.Full
        : Value >= Clear ? TaikoGaugeState.Cleared
        : TaikoGaugeState.BelowClear;

    /// <summary>Applies one note judgement; returns whether the gauge moved.</summary>
    public bool Apply(TaikoNoteJudgement judgement)
    {
        if (judgement.StrongHitCompleted || judgement.Result is not { } result) return false;
        foreach (var song in _songs)
            if (judgement.HitObject.StartTime >= song.Start)
                (_great, _good, _miss) = (song.Great, song.Good, song.Miss);
        var previous = Value;
        _points = Math.Clamp(_points + _routeScale[(int)(judgement.HitObject.Branch ?? ChartBranch.Normal)] * (result switch
        {
            TaikoHitResult.Great => _great,
            TaikoHitResult.Good => _good,
            _ => _miss,
        }), 0, Max * _scale);
        return Value != previous;
    }

    // A row of the table that every band still reads as an official chart's (Oni 9-10: 10/5/-20, full at 80%).
    private const int ReferenceNotes = 1250;

    /// <summary>
    /// Per-note amounts. The table's integers stop filling the gauge on long charts (Oni 9-10 from 2124 notes: 2339
    /// notes give +2 each, 47% at best) and it ends at 2500. There the reference row's amounts are spread over the
    /// chart as fractions, so a long chart fills like a 1250-note one.
    /// </summary>
    private static (double Great, double Good, double Miss) rates(TaikoCourse course, int stars, int notes)
    {
        if (notes < 1) return (10, 5, -20);
        // Short charts never fill (one note: +1003); only the long tail is replaced.
        if (notes <= ReferenceNotes || (notes < 2500 && row(course, stars, notes) is var table && table.Great * notes >= Max))
            return row(course, stars, notes);
        var (great, good, miss) = row(course, stars, ReferenceNotes);
        var scale = (double)ReferenceNotes / notes;
        return (great * scale, good * scale, miss * scale);
    }

    private static (int Great, int Good, int Miss) row(TaikoCourse course, int stars, int notes)
    {
        var band = course switch
        {
            TaikoCourse.Easy => "Easy-" + (stars switch { 1 => "1", 2 or 3 => "23", _ => "45" }),
            TaikoCourse.Normal => "Normal-" + (stars switch { <= 2 => "12", 3 => "3", 4 => "4", _ => "57" }),
            TaikoCourse.Hard => "Hard-" + (stars switch { <= 2 => "12", 3 => "3", 4 => "4", _ => "58" }),
            _ => "Oni-" + (stars switch { <= 7 => "17", 8 => "8", _ => "910" }),
        };
        using var stream = typeof(TaikoSoulGauge).Assembly.GetManifestResourceStream("Waddamburo.Game.SoulGaugeRates.csv")
            ?? throw new InvalidOperationException("Soul gauge rate table is missing.");
        using var reader = new StreamReader(stream);
        var columns = reader.ReadLine()!.Split(',');
        for (var line = 1; line < notes; line++) reader.ReadLine();
        var values = reader.ReadLine()!.Split(',');
        int value(string kind) => int.Parse(values[Array.IndexOf(columns, $"{kind}_{band}")],
            System.Globalization.CultureInfo.InvariantCulture);
        return (value("good"), value("ok"), value("bad"));
    }
}
