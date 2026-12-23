// The difficulty and performance formulas are ported from osu!lazer's osu!taiko calculators (osu.Game.Rulesets.Taiko/Difficulty and
// osu.Game/Rulesets/Difficulty at 6d791db), copyright (c) ppy Pty Ltd <contact@ppy.sh>, MIT Licence: eng/packaging/licenses/osu.txt.

using Waddamburo.Catalog;

namespace Waddamburo.Game.Scores;

/// <summary>
/// How much one play is worth (pp): the difficulty of the notes themselves, never the chart's stars, and how well they were hit. The
/// numbers are osu!taiko's for the same notes and hit window without mods. Drumrolls and balloons do not count.
/// </summary>
public static class TaikoPerformance
{
    private const double Multiplier = 0.084375, RhythmMultiplier = 0.770 * Multiplier, ReadingMultiplier = 0.100 * Multiplier,
        ColourMultiplier = 0.375 * Multiplier, StaminaMultiplier = 0.445 * Multiplier;

    /// <summary>osu!'s slider multiplier for a taiko map scrolling at the usual speed, which its reading skill expects.</summary>
    private const double BaseVelocity = 1.4;

    /// <summary>Notes further apart than any song (a broken chart) are worth nothing instead of being walked in steps of 0.4 s.</summary>
    private const double LongestMs = 24 * 3600 * 1000d;

    /// <summary>One note to rate: its time in ms, its colour, and the tempo times the scroll it comes at.</summary>
    public readonly record struct RatedNote(double Time, bool IsRim, double ScrollBpm);

    /// <summary>What the notes ask for: <paramref name="Stars"/> on osu!'s scale, and what the performance formula needs beside it.</summary>
    public readonly record struct Difficulty(double Stars, double Rhythm, double MonoStamina, double Consistency);

    /// <summary>The pp of a play of <paramref name="notes"/> (the ones it met, in order, on the routes it took) on <paramref name="chart"/>.</summary>
    /// <param name="chart">The chart, for its tempo and scroll.</param>
    /// <param name="notes">The notes the play was judged on.</param>
    /// <param name="greatWindow">The 良 window it was judged with.</param>
    /// <param name="great">良.</param>
    /// <param name="good">可.</param>
    /// <param name="miss">不可.</param>
    public static double Of(PlayableChart chart, IEnumerable<PlayableHitObject> notes, TimeSpan greatWindow, int great, int good, int miss)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(notes);
        var window = greatWindow.TotalMilliseconds;
        var rated = Rate([.. notes.Select(note => new RatedNote(note.StartTime.TotalMilliseconds,
            note.Kind is PlayableNoteKind.Ka or PlayableNoteKind.BigKa,
            chart.BeatsPerMinuteAt(note.StartTime, note.Branch) * Math.Abs(chart.ScrollAt(note.StartTime, note.Branch))))], window);
        return Points(rated, window, great, good, miss);
    }

    /// <summary>The most pp <paramref name="chart"/> gives: every note 良, on its most valuable route.</summary>
    public static double Max(PlayableChart chart, TimeSpan greatWindow)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return (chart.Branching is null ? [ChartBranch.Normal] : Enum.GetValues<ChartBranch>()).Max(branch =>
        {
            var route = chart.OnRoute(branch);
            return Of(route, route.HitObjects, greatWindow, route.NoteCount, 0, 0);
        });
    }

    /// <summary>The difficulty of notes ordered by time, judged with a 良 window of <paramref name="greatWindow"/> ms.</summary>
    public static Difficulty Rate(IReadOnlyList<RatedNote> rated, double greatWindow)
    {
        ArgumentNullException.ThrowIfNull(rated);
        if (rated.Count < 3 || rated[^1].Time - rated[0].Time > LongestMs)
            return default;
        var notes = read(rated);
        var rhythm = new Skill(notes, 0.4, note => rhythmOf(note, 2 * greatWindow) * logistic(staminaOf(note) - 0.5, 1 / 15.0, 50));
        double load = 0;
        var reading = new Skill(notes, 0.4, note => load = load * (logistic(note.InStreak, 4, -1 / 25.0, 0.5) + 0.5) * 0.4 + readingOf(note));
        var colour = new Skill(notes, 0.8, static note => colourOf(note) * 0.12);
        var stamina = new Skill(notes, 0.4, static note => staminaOf(note) * 1.1 * (1 + 0.5 * reverseLerp(note.InStreak, 5, 20)));
        var mono = new Skill(notes, 0.4, static note => staminaOf(note) * 1.1,
            static (note, strain) => strain / (1 + Math.Exp(-(note.InStreak - 10) / 2.0)));

        var staminaValue = stamina.Value();
        var staminaSkill = staminaValue * StaminaMultiplier;
        var colourSkill = colour.Value() * ColourMultiplier;
        var rhythmSkill = rhythm.Value() * RhythmMultiplier;
        var readingSkill = reading.Value() * ReadingMultiplier;
        var monoFactor = staminaSkill == 0 ? 1 : Math.Pow(mono.Value() * StaminaMultiplier / staminaSkill, 5);
        var pattern = Math.Pow(staminaSkill * colourSkill, 0.10);
        var top = staminaValue * 0.1;
        var length = 1 + 0.15 * reverseLerp(stamina.Objects.Sum(strain => logistic(strain / top, 0.88, 10, 1.1)), 1000, 1555);

        List<double> combine(List<double> rhythms, List<double> readings, List<double> colours, List<double> staminas) =>
            [.. Enumerable.Range(0, colours.Count).Select(index => norm(2,
                norm(1.5, colours[index] * ColourMultiplier, staminas[index] * StaminaMultiplier * length),
                rhythms[index] * RhythmMultiplier * pattern, readings[index] * ReadingMultiplier)).Where(static peak => peak > 0).OrderDescending()];

        var objects = combine(rhythm.Objects, reading.Objects, colour.Objects, stamina.Objects);
        if (objects.Count == 0)
            return default;
        var stars = 10.43 * Math.Log(weightedSum(combine(rhythm.Peaks, reading.Peaks, colour.Peaks, stamina.Peaks)) * 1.4 / 8 + 1);
        return new(stars, rhythmSkill * stars / (rhythmSkill + readingSkill + colourSkill + staminaSkill), monoFactor,
            objects.Sum() / (objects.Take(1 + objects.Count / 20).Average() * objects.Count));
    }

    /// <summary>The pp of a play with these counts on notes of this difficulty.</summary>
    public static double Points(Difficulty difficulty, double greatWindow, int great, int good, int miss)
    {
        double hits = great + good + miss;
        if (great == 0 || greatWindow <= 0 || !(difficulty.Stars > 0))
            return 0;
        // The unstable rate (ten times the timing's deviation) this share of 良 shows with 99 % confidence.
        double unstableRate(double accuracy)
        {
            const double z = 2.32634787404;
            var lower = (hits * accuracy + z * z / 2) / (hits + z * z)
                - z / (hits + z * z) * Math.Sqrt(hits * accuracy * (1 - accuracy) + z * z / 4);
            return 10 * greatWindow / (Math.Sqrt(2) * inverseErf(lower));
        }
        var rate = unstableRate(great / hits);
        var hard = hits * difficulty.Consistency;

        // Rhythm counts less the looser it was played: fully at every 良, not at all at 80 %.
        var (best, worst) = (unstableRate(1), unstableRate(0.8));
        var rhythmPenalty = 1 - logistic(rate, (best + worst) / 2, 10 / (worst - best),
            0.25 * Math.Pow(reverseLerp(difficulty.Rhythm / difficulty.Stars, 0.15, 0.4), 3));
        var basis = 5 * Math.Max(1, difficulty.Stars * rhythmPenalty / 0.110) - 4;
        var value = Math.Min(Math.Pow(basis, 3) / 69052.51, Math.Pow(basis, 2.25) / 1250)
            * (1 + 0.10 * Math.Max(0, difficulty.Stars - 10))
            * (1 + 0.25 * hard / (hard + 4000))
            * Math.Pow(0.97 + 0.03 * hard / (hard + 1500), miss)
            * Math.Pow(erf((500 - 300 * difficulty.MonoStamina) / (Math.Sqrt(2) * rate)), 2 + difficulty.MonoStamina);
        var accuracy = 470 * Math.Pow(0.9885, rate) * (1 + Math.Pow(50 / rate, 2) * Math.Pow(difficulty.Stars, 2.8) / 600)
            * (1 + 0.3 * hard / (hard + 4000));
        var points = (hard == 0 ? 0 : value * 1.08) + accuracy * 1.1;
        return double.IsFinite(points) ? points : 0;
    }

    /// <summary>A note and what surrounds it. The first two only give the others their intervals.</summary>
    private sealed class Note
    {
        public required int Index;
        public required double Time, Delta, ScrollBpm;
        public required bool IsRim;
        public Note? Previous;
        public Note? Next;
        /// <summary>The notes of this colour so far, this one included at <see cref="InColour"/>.</summary>
        public required List<Note> Colour;
        public required int InColour;
        /// <summary>This interval over the one before, as the nearest usual ratio.</summary>
        public double Ratio = 1;
        public Streak Streak = null!;
        public int InStreak;
        public Rhythm Rhythm = null!;
        public Pattern Pattern = null!;
    }

    /// <summary>Notes of one colour in a row.</summary>
    private sealed class Streak
    {
        public readonly List<Note> Notes = [];
        public Alternation Parent = null!;
        public int Index;
    }

    /// <summary>Streaks of one length in a row.</summary>
    private sealed class Alternation
    {
        public readonly List<Streak> Streaks = [];
        public Repetition Parent = null!;
        public int Index;
        public bool SameLength(Alternation other) => other.Streaks[0].Notes.Count == Streaks[0].Notes.Count;
        public bool IsRepeatedBy(Alternation other) => SameLength(other) && other.Streaks.Count == Streaks.Count
            && other.Streaks[0].Notes[0].IsRim == Streaks[0].Notes[0].IsRim;
    }

    /// <summary>Alternations repeating each other, and how many of these ago the same came last (17: not in the last 16).</summary>
    private sealed class Repetition(Repetition? previous)
    {
        public readonly List<Alternation> Parts = [];
        public int Interval = 17;

        public void FindInterval()
        {
            var other = previous;
            for (var interval = 1; interval < 16 && other is not null; interval++, other = other.Before)
            {
                if (Parts.Count != other.Parts.Count || !Parts.Take(2).Zip(other.Parts).All(static pair => pair.First.SameLength(pair.Second)))
                    continue;
                Interval = interval;
                return;
            }
        }

        private Repetition? Before => previous;
    }

    /// <summary>Notes at one interval.</summary>
    private sealed class Rhythm
    {
        public readonly List<Note> Notes;
        public readonly Rhythm? Previous;
        public readonly double? NoteInterval;
        public readonly double Ratio = 1;
        public readonly double Interval = double.PositiveInfinity;
        public double Duration => Notes[^1].Time - Notes[0].Time;

        public Rhythm(Rhythm? previous, List<Note> notes)
        {
            (Previous, Notes) = (previous, notes);
            if (notes.Count > 1)
            {
                var interval = Math.Round(typicalInterval(notes));
                NoteInterval = previous?.NoteInterval is { } last && Math.Abs(interval - last) <= Margin ? last : interval;
            }
            if (previous is null)
                return;
            if (previous.NoteInterval is { } before && NoteInterval is { } now)
                Ratio = now / before;
            Interval = notes[0].Time - previous.Notes[0].Time;
            if (Math.Abs(Interval) <= Margin)
                Interval = 0;
        }

        /// <summary>The second note's interval, as the median of the group's intervals within the margin of it.</summary>
        private static double typicalInterval(List<Note> notes)
        {
            var intervals = notes.Select(static note => note.Delta).Distinct().Order().ToList();
            for (var start = 0; ;)
            {
                var end = start;
                while (end < intervals.Count && Math.Abs(intervals[end] - intervals[start]) <= Margin)
                    end++;
                if (notes[1].Delta <= intervals[end - 1])
                    return (intervals[(start + end - 1) / 2] + intervals[(start + end) / 2]) / 2;
                start = end;
            }
        }
    }

    /// <summary>Rhythms starting at one interval from each other.</summary>
    private sealed record Pattern(Pattern? Previous, List<Rhythm> Rhythms)
    {
        private double Interval => Rhythms[Rhythms.Count > 1 ? 1 : 0].Interval;
        public double Ratio => Previous is null ? 1 : Interval / Previous.Interval;
    }

    /// <summary>Intervals this close (ms) are the same.</summary>
    private const double Margin = 5;

    private static readonly double[] _ratios = [1, 2, 1.0 / 2, 3, 1.0 / 3, 3.0 / 2, 2.0 / 3, 5.0 / 4, 4.0 / 5];

    private static List<Note> read(IReadOnlyList<RatedNote> rated)
    {
        var notes = new List<Note>(rated.Count);
        List<Note> centre = [], rim = [];
        for (var i = 2; i < rated.Count; i++)
        {
            var own = rated[i].IsRim ? rim : centre;
            var note = new Note
            {
                Index = notes.Count, Time = rated[i].Time, Delta = rated[i].Time - rated[i - 1].Time, IsRim = rated[i].IsRim,
                ScrollBpm = rated[i].ScrollBpm * BaseVelocity, Previous = notes.LastOrDefault(), Colour = own, InColour = own.Count,
            };
            if (note.Previous is { } previous)
            {
                previous.Next = note;
                var ratio = note.Delta / previous.Delta;
                note.Ratio = _ratios.MinBy(usual => Math.Abs(usual - ratio));
            }
            own.Add(note);
            notes.Add(note);
        }

        List<Streak> streaks = [];
        foreach (var note in notes)
        {
            if (note.Previous?.IsRim != note.IsRim)
                streaks.Add(new Streak());
            note.Streak = streaks[^1];
            note.InStreak = note.Streak.Notes.Count;
            note.Streak.Notes.Add(note);
        }
        List<Alternation> alternations = [];
        for (var i = 0; i < streaks.Count; i++)
        {
            if (i == 0 || streaks[i].Notes.Count != streaks[i - 1].Notes.Count)
                alternations.Add(new Alternation());
            streaks[i].Parent = alternations[^1];
            streaks[i].Index = alternations[^1].Streaks.Count;
            alternations[^1].Streaks.Add(streaks[i]);
        }
        List<Repetition> repetitions = [];
        bool repeats(int at) => at < alternations.Count - 2 && alternations[at].IsRepeatedBy(alternations[at + 2]);
        for (var i = 0; i < alternations.Count; i++)
        {
            var from = i;
            while (repeats(i))
                i++;
            if (i > from)
                i++;
            var repetition = new Repetition(repetitions.LastOrDefault());
            foreach (var part in alternations.GetRange(from, i - from + 1))
            {
                part.Parent = repetition;
                part.Index = repetition.Parts.Count;
                repetition.Parts.Add(part);
            }
            repetitions.Add(repetition);
        }
        repetitions.ForEach(static repetition => repetition.FindInterval());

        List<Rhythm> rhythms = [];
        foreach (var group in byInterval(notes, static note => note.Delta))
        {
            rhythms.Add(new Rhythm(rhythms.LastOrDefault(), group));
            group.ForEach(note => note.Rhythm = rhythms[^1]);
        }
        Pattern? pattern = null;
        foreach (var group in byInterval(rhythms, static rhythm => rhythm.Interval))
        {
            pattern = new Pattern(pattern, group);
            foreach (var note in group.SelectMany(static rhythm => rhythm.Notes))
                note.Pattern = pattern;
        }
        return notes;
    }

    private static IEnumerable<List<T>> byInterval<T>(List<T> items, Func<T, double> interval)
    {
        bool same(int left, int right) => Math.Abs(interval(items[left]) - interval(items[right])) <= Margin;
        for (var i = 0; i < items.Count;)
        {
            var group = new List<T> { items[i++] };
            var changed = false;
            for (; i < items.Count - 1; i++)
            {
                if (!same(i, i + 1))
                {
                    // The note before a longer interval still belongs to the shorter one.
                    if (interval(items[i + 1]) > interval(items[i]) + Margin)
                        group.Add(items[i++]);
                    changed = true;
                    break;
                }
                group.Add(items[i]);
            }
            if (!changed && items.Count > 2 && i < items.Count && same(items.Count - 1, items.Count - 2))
                group.Add(items[i++]);
            yield return group;
        }
    }

    /// <summary>One skill's strain, which each note adds to and time wears off: at every note, and the highest of every 0.4 s.</summary>
    private sealed class Skill
    {
        public readonly List<double> Objects = [];
        public readonly List<double> Peaks = [];

        /// <param name="notes">The notes.</param>
        /// <param name="decay">What is left of the strain after a second.</param>
        /// <param name="added">What a note adds.</param>
        /// <param name="shown">What of the strain counts at a note; null: all, and it carries into the next section.</param>
        public Skill(List<Note> notes, double decay, Func<Note, double> added, Func<Note, double, double>? shown = null)
        {
            const double section = 400;
            double strain = 0, peak = 0, end = Math.Ceiling(notes[0].Time / section) * section;
            foreach (var note in notes)
            {
                for (; note.Time > end; end += section)
                {
                    Peaks.Add(peak);
                    peak = shown is null ? strain * Math.Pow(decay, (end - note.Previous!.Time) / 1000) : 0;
                }
                strain = strain * Math.Pow(decay, note.Delta / 1000) + added(note);
                Objects.Add(shown is null ? strain : shown(note, strain));
                peak = Math.Max(peak, Objects[^1]);
            }
            Peaks.Add(peak);
        }

        public double Value() => weightedSum(Peaks.Where(static peak => peak > 0).OrderDescending());
    }

    /// <summary>Peaks from the highest down, each counting nine tenths of the one before.</summary>
    private static double weightedSum(IEnumerable<double> peaks)
    {
        double sum = 0, weight = 1;
        foreach (var peak in peaks)
        {
            sum += peak * weight;
            weight *= 0.9;
        }
        return sum;
    }

    private static double staminaOf(Note note)
    {
        if (note.Index < 2)
            return 0.5;
        // Two fingers a colour in a mixed pattern, all eight on a long run of one.
        var streak = note.Streak.Notes;
        var fingers = streak[0].Previous is { } before && note.Time - before.Time < 300
            || streak[^1].Next is { } after && after.Time - note.Time < 300 ? 2 : 8;
        static double speed(double interval) => 20 / Math.Max(interval, 1);
        return note.InColour < fingers ? 0.5
            : 0.5 + speed(note.Time - note.Colour[note.InColour - fingers].Time) + 0.5 * speed(note.Time - note.Previous!.Previous!.Time);
    }

    private static double readingOf(Note note)
    {
        var bpm = Math.Max(1, note.ScrollBpm);
        // A dense pattern reads easier at high speed.
        var dense = logistic(21000 / bpm / Math.Max(1, note.Delta), 0.925, 15);
        return 0.5 * logistic(bpm, 420, 1 / 12.0) + (1 - 0.33 * dense) * logistic(bpm, 560 + 8 * dense, (1 + 0.5 * dense) / 16);
    }

    private static double colourOf(Note note)
    {
        static double early(int index) => 1 / (1 + Math.Exp(Math.E * index - 2 * Math.E));
        static double repetition(Repetition of) => 2 * (1 - early(of.Interval));
        static double alternation(Alternation of) => early(of.Index) * repetition(of.Parent);
        var (streak, parent) = (note.Streak, note.Streak.Parent);
        var value = 0.0;
        if (streak.Notes[0] == note)
        {
            value += early(streak.Index) * alternation(parent) * 0.5;
            if (streak.Index == 0)
            {
                value += alternation(parent);
                if (parent.Index == 0)
                    value += repetition(parent.Parent);
            }
        }
        // A steady rhythm makes the colours easier. (osu! compares with the note two before, then settles for that note's ratio.)
        if (note.Index < 2)
            return value;
        var before = note.Previous!.Previous!;
        return Math.Abs(1 - note.Ratio / before.Ratio) <= 0.01 ? value * (1 - note.Ratio * 0.4)
            : before.Index < 2 ? value : value * (1 - before.Ratio * 0.4);
    }

    private static double rhythmOf(Note note, double window)
    {
        var rhythm = note.Rhythm;
        // Only a rhythm's first note is hard, and a pattern's first note is one.
        if (rhythm.Notes[0] != note)
            return 0;
        var repeated = repeatPenalty(rhythm, window);
        var change = ratioDifficulty(rhythm.Ratio) * repeated;
        if (rhythm.Previous?.NoteInterval is { } interval && rhythm.Notes.Count > 1
            && rhythm.Duration - interval * rhythm.Notes.Count is > 0 and var longer)
            change *= logistic(longer / window, 0.35, 2);
        change = 10 * Math.Pow(change * logistic(rhythm.Duration / window, 0.3, 2), 0.75);
        var pattern = note.Pattern.Rhythms[0] == rhythm ? 1.15 * ratioDifficulty(note.Pattern.Ratio) : 0;
        return Math.Max(change, pattern) * repeated * gapPenalty(rhythm.Previous);
    }

    /// <summary>Rhythms coming back within the last few, and those that fit in one hit window, are easier.</summary>
    private static double repeatPenalty(Rhythm rhythm, double window)
    {
        double same(int count)
        {
            var intervals = new List<double>();
            var other = rhythm;
            for (var i = 0; i < count && other is not null; i++, other = other.Previous)
                if (other.NoteInterval is { } interval)
                    intervals.Add(interval);
            if (intervals.Count < count)
                return 1;
            for (var i = 0; i < count; i++)
                for (var j = i + 1; j < count; j++)
                    if (Math.Abs(1 - intervals[i] / intervals[j]) <= 0.1)
                        return 0.8;
            return 1;
        }
        return Math.Min(same(3), rhythm.Notes.Count < 6 ? same(4) : 1) * Math.Max(1 - rhythm.Duration * 2 / window, 0.5);
    }

    private static double gapPenalty(Rhythm? previous)
    {
        if (previous is null)
            return 1;
        var gap = previous.Notes[0].Delta;
        return 1 - 0.75 * logistic(gap / Math.Max(previous.NoteInterval ?? gap, 1), 1.75, 20) * reverseLerp(previous.Notes.Count, 8, 2);
    }

    private static double ratioDifficulty(double ratio)
    {
        ratio = double.IsNormal(ratio) ? ratio : 0;
        var value = 8 / (1 + ratio) + bell(ratio, 0.5) - bell(ratio, 0.3);
        for (var i = 1; i <= 8; i++)
            value -= Math.Pow(Math.Cos(i * Math.PI * ratio), 4);
        return Math.Max(value, 0) / Math.Sqrt(8);

        static double bell(double x, double width) => Math.Exp(-Math.E * (x - 1) * (x - 1) / (width * width));
    }

    private static double logistic(double x, double middle, double slope, double most = 1) => most / (1 + Math.Exp(slope * (middle - x)));

    private static double reverseLerp(double x, double start, double end) => Math.Clamp((x - start) / (end - start), 0, 1);

    private static double norm(double power, params ReadOnlySpan<double> values)
    {
        double sum = 0;
        foreach (var value in values)
            sum += Math.Pow(value, power);
        return Math.Pow(sum, 1 / power);
    }

    /// <summary>The error function (Abramowitz and Stegun 7.1.26).</summary>
    private static double erf(double x)
    {
        var t = 1 / (1 + 0.3275911 * Math.Abs(x));
        var tail = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429)))) * Math.Exp(-x * x);
        return x == 0 ? 0 : Math.Sign(x) * (1 - tail);
    }

    private static double inverseErf(double x)
    {
        if (x is <= 0 or >= 1)
            return x <= 0 ? 0 : double.PositiveInfinity;
        const double a = 0.147;
        var log = Math.Log(1 - x * x);
        var half = 2 / (Math.PI * a) + log / 2;
        return Math.Sqrt(Math.Sqrt(half * half - log / a) - half) + (x >= 0.85 ? Math.Pow((x - 0.85) / 0.293, 8) : 0);
    }
}
