using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.Game.Tests;

public sealed class TaikoScoreTests
{
    [Fact]
    public void JudgementsUseComboStepsAndStrongCompletionOnlyOnce()
    {
        var score = new TaikoScore(chart() with { ScoreInit = 1000, ScoreDiff = 100 });
        for (var i = 0; i < 10; i++)
            score.Apply(judgement(i, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.Equal(10000, score.Arcade);
        score.Apply(judgement(10, TaikoHitResult.Good), TimeSpan.Zero);
        Assert.Equal(10550, score.Arcade);
        score.Apply(judgement(11, TaikoHitResult.Great, big: true), TimeSpan.Zero);
        Assert.Equal(11650, score.Arcade);
        score.Apply(judgement(11, TaikoHitResult.Great, big: true, completed: true), TimeSpan.Zero);
        Assert.Equal(12750, score.Arcade);
        score.Apply(judgement(12, TaikoHitResult.Miss), TimeSpan.Zero);
        score.Apply(judgement(13, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.Equal(13750, score.Arcade);
        Assert.Equal(1, score.Combo);
    }

    [Fact]
    public void BalloonPopReplacesFinalHitAndUsesGoGoAtNoteStart()
    {
        var score = new TaikoScore(chart(goGo: true));
        var roll = new PlayableLongNote(TimeSpan.Zero, TimeSpan.FromSeconds(3), PlayableLongNoteKind.BigRoll);
        var balloon = new PlayableLongNote(TimeSpan.Zero, TimeSpan.FromSeconds(3), PlayableLongNoteKind.Balloon, 2);
        score.Apply(new TaikoLongNoteProgress(0, roll, 1, false), TimeSpan.FromSeconds(1));
        score.Apply(new TaikoLongNoteProgress(0, roll, 2, false), TimeSpan.FromSeconds(2));
        score.Apply(new TaikoLongNoteProgress(1, balloon, 1, false), TimeSpan.FromSeconds(2));
        score.Apply(new TaikoLongNoteProgress(1, balloon, 2, true), TimeSpan.FromSeconds(2));
        Assert.Equal(5740, score.Arcade); // 200 + 240 roll; 300 + 5000 balloon.
        Assert.Equal(2, score.RollHits);
        Assert.Equal(2, score.BalloonHits);
        Assert.Equal(0, score.Combo);
    }

    [Fact]
    public void ComboBonusOccursAtEachHundredAndBaseStopsGrowing()
    {
        var score = new TaikoScore(chart() with { ScoreInit = 1000, ScoreDiff = 100 });
        for (var i = 0; i < 100; i++)
            score.Apply(judgement(i, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.Equal(100, score.Combo);
        Assert.Equal(136000, score.Arcade);
        score.Apply(judgement(100, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.Equal(137800, score.Arcade);
    }

    [Fact]
    public void GenThreeStepsAndTruncationKeepEveryAwardOnTens()
    {
        var score = new TaikoScore(chart(goGo: true) with { ScoreInit = 420, ScoreDiff = 98 });
        var expected = new (int Combo, long Award)[]
        {
            (0, 420), (9, 420), (10, 510), (29, 510), (30, 610),
            (49, 610), (50, 810), (99, 10810), (100, 1200),
        };
        foreach (var (combo, award) in expected)
        {
            var test = new TaikoScore(chart() with { ScoreInit = 420, ScoreDiff = 98 });
            for (var i = 0; i < combo; i++) test.Apply(judgement(i, TaikoHitResult.Great), TimeSpan.Zero);
            var before = test.Arcade;
            test.Apply(judgement(combo, TaikoHitResult.Great), TimeSpan.Zero);
            Assert.Equal(award, test.Arcade - before);
        }
        score.Apply(judgement(0, TaikoHitResult.Good, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        Assert.Equal(250, score.Arcade); // 420 / 2 = 210, Go-Go makes 252, truncated to 250.
        Assert.Equal(0, score.Arcade % 10);
    }

    [Fact]
    public void MissingScoreHeadersScaleWithChartSize()
    {
        var shortChart = chartWithNotes(50);
        var longChart = chartWithNotes(500);
        var shortScore = new TaikoScore(shortChart);
        var longScore = new TaikoScore(longChart);
        shortScore.Apply(judgement(0, TaikoHitResult.Great), TimeSpan.Zero);
        longScore.Apply(judgement(0, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.True(shortScore.Arcade > longScore.Arcade);
        for (var i = 1; i < shortChart.NoteCount; i++)
            shortScore.Apply(judgement(i, TaikoHitResult.Great), TimeSpan.Zero);
        for (var i = 1; i < longChart.NoteCount; i++)
            longScore.Apply(judgement(i, TaikoHitResult.Great), TimeSpan.Zero);
        Assert.InRange(shortScore.Arcade, 900000, 1100000);
        Assert.InRange(longScore.Arcade, 900000, 1100000);
    }

    [Fact]
    public void GoodAndGoGoAwardsTruncateToTensButComboBonusDoesNotGrow()
    {
        var score = new TaikoScore(chart(goGo: true) with { ScoreInit = 510, ScoreDiff = 0 });
        for (var i = 0; i < 100; i++)
            score.Apply(judgement(i, TaikoHitResult.Great, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        Assert.Equal(71000, score.Arcade); // 100 * 610 + fixed 10000.
        score.Apply(judgement(100, TaikoHitResult.Good), TimeSpan.Zero);
        Assert.Equal(71250, score.Arcade); // 510 / 2 truncates to 250.
    }

    [Theory]
    [InlineData(1950, -25, 1200)] // just before #GOGOSTART at 2 s, hit early: its window reaches Go-Go
    [InlineData(1950, 25, 1200)]
    [InlineData(1900, 25, 1000)]  // 100 ms before: its window closes first, even hit late inside Go-Go
    [InlineData(3050, -25, 1200)] // just after #GOGOEND at 3 s, hit early or late: its window reaches back
    [InlineData(3050, 25, 1200)]
    [InlineData(3100, -25, 1000)] // 100 ms after: never Go-Go, even hit early inside it
    public void GoGoDependsOnTheNotesWindowNotTheHit(int noteMs, int offsetMs, long expected)
    {
        var score = new TaikoScore(chart(goGo: true, goGoEnd: true) with { ScoreInit = 1000, ScoreDiff = 0 }, TimeSpan.FromMilliseconds(75));
        score.Apply(judgement(0, TaikoHitResult.Great, at: TimeSpan.FromMilliseconds(noteMs)), TimeSpan.FromMilliseconds(noteMs + offsetMs));
        Assert.Equal(expected, score.Arcade);
    }

    [Fact]
    public void GreenGoodGoGoAndStrongGoodUseTruncatedIntermediateAwards()
    {
        var normal = new TaikoScore(chart(goGo: true) with { ScoreInit = 330, ScoreDiff = 0 });
        normal.Apply(judgement(0, TaikoHitResult.Great, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        normal.Apply(judgement(1, TaikoHitResult.Good, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        Assert.Equal(580, normal.Arcade); // 390 + 190, not 400 + 200.

        var strong = new TaikoScore(chart(goGo: true) with { ScoreInit = 330, ScoreDiff = 0 });
        strong.Apply(judgement(0, TaikoHitResult.Good, big: true, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        strong.Apply(judgement(0, TaikoHitResult.Good, big: true, completed: true, at: TimeSpan.FromSeconds(2)), TimeSpan.FromSeconds(2));
        Assert.Equal(380, strong.Arcade); // (floor10(330 / 2) then floor10(×1.2)) × 2.
    }

    [Fact]
    public void BalloonKeepsItsStartingGoGoFactorAcrossTheBoundary()
    {
        var timed = chart(goGo: true, goGoEnd: true);
        var score = new TaikoScore(timed);
        var before = new PlayableLongNote(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), PlayableLongNoteKind.Balloon, 2);
        var during = new PlayableLongNote(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), PlayableLongNoteKind.Balloon, 2);
        score.Apply(new TaikoLongNoteProgress(0, before, 1, false), TimeSpan.FromSeconds(2.5));
        score.Apply(new TaikoLongNoteProgress(0, before, 2, true), TimeSpan.FromSeconds(2.6));
        score.Apply(new TaikoLongNoteProgress(1, during, 1, false), TimeSpan.FromSeconds(3.1));
        score.Apply(new TaikoLongNoteProgress(1, during, 2, true), TimeSpan.FromSeconds(3.2));
        Assert.Equal(11660, score.Arcade); // (300 + 5000) + (360 + 6000).
    }

    [Fact]
    public void APerfectPlayIsAMillionWhateverTheChartAndItsDrumrolls()
    {
        var chart = scored(600);
        var normal = play(chart, []);
        Assert.Equal(1_000_000, normal.Value);
        Assert.Equal(1_000_000, play(chart with { ShinuchiBase = 1500 }, []).Value);
        Assert.Equal(1_000_000, play(chart with { ScoreInit = 300, ScoreDiff = 90 }, []).Value);
        var roll = new PlayableLongNote(TimeSpan.Zero, TimeSpan.FromSeconds(3), PlayableLongNoteKind.BigRoll);
        for (var hit = 1; hit <= 40; hit++)
            Assert.True(normal.Apply(new TaikoLongNoteProgress(1, roll, hit, false), TimeSpan.FromSeconds(1)));
        Assert.Equal((1_000_000, 40), (normal.Value, normal.RollHits));
    }

    [Fact]
    public void MistakesCostLikeLazer()
    {
        var chart = scored(600);
        long lost(params (int Note, TaikoHitResult Result)[] mistakes) => 1_000_000 - play(chart, mistakes).Value;
        Assert.InRange(lost((300, TaikoHitResult.Good)), 2_000, 3_000);
        Assert.InRange(lost((0, TaikoHitResult.Miss)), 4_000, 9_000);
        Assert.InRange(lost((300, TaikoHitResult.Miss)), 25_000, 45_000); // the combo broken halfway
        // The balloon not popped: the share of its hits missing, at most a note's worth.
        Assert.InRange(1_000_000 - play(chart, [], balloonHits: 5).Value, 500, 800);
        Assert.True(play(chart, [], balloonHits: 9).Value < 1_000_000);
    }

    [Fact]
    public void TheScoreShownNeverFallsAndEndsOnTheScore()
    {
        var chart = scored(600);
        for (var seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            var score = new TaikoScore(chart);
            var before = 0L;
            void check() { Assert.True(score.Shown >= before && score.Shown <= score.Value); before = score.Shown; }
            for (var i = 0; i < 600; i++)
            {
                // The last seeds give up halfway.
                var roll = seed >= 15 && i > 300 ? 0 : random.Next(20);
                score.Apply(judgement(i, roll < 2 ? TaikoHitResult.Miss : roll < 6 ? TaikoHitResult.Good : TaikoHitResult.Great), TimeSpan.Zero);
                check();
            }
            for (var hit = 1; hit <= 10; hit++)
            {
                score.Apply(new TaikoLongNoteProgress(0, chart.LongNotes[0], hit, hit == 10), TimeSpan.FromSeconds(11));
                check();
            }
            Assert.Equal(score.Value, score.Shown);
        }
    }

    [Theory]
    [InlineData(ChartBranch.Normal)]
    [InlineData(ChartBranch.Expert)]
    [InlineData(ChartBranch.Master)]
    public void TheScoreShownEndsOnTheScoreOnEveryRoute(ChartBranch branch)
    {
        var whole = scored(0);
        // Expert has the most notes: a route longer than master's.
        var chart = new PlayableChart(whole.Key, TimeSpan.Zero, whole.Duration,
            new[] { (ChartBranch.Normal, 60), (ChartBranch.Expert, 130), (ChartBranch.Master, 100) }.SelectMany(static route =>
                Enumerable.Range(0, route.Item2).Select(index => new PlayableHitObject(TimeSpan.FromMilliseconds(index * 1300 / route.Item2),
                    PlayableNoteKind.Don) { Branch = route.Item1 })).OrderBy(static note => note.StartTime),
            whole.TimingPoints, whole.ScrollPoints, whole.EffectPoints, []);
        var score = new TaikoScore(chart);
        for (var (i, before) = (0, 0L); i < chart.NoteCount; i++)
        {
            if (chart.HitObjects[i].Branch != branch) continue;
            score.Apply(new TaikoNoteJudgement(i, chart.HitObjects[i], i % 9 == 0 ? TaikoHitResult.Miss : TaikoHitResult.Great,
                TimeSpan.Zero, false), chart.HitObjects[i].StartTime);
            Assert.True(score.Shown >= before);
            before = score.Shown;
        }
        Assert.Equal(score.Value, score.Shown);
    }

    [Fact]
    public void AGoGoNoteWeighsMoreInTheCombo()
    {
        var chart = scored(600, goGoFrom: 4);
        Assert.True(play(chart, [(599, TaikoHitResult.Good)]).Value < play(chart, [(390, TaikoHitResult.Good)]).Value);
    }

    [Fact]
    public void AStateRestoredGoesOnAsThePlay()
    {
        var chart = scored(600);
        var whole = new TaikoScore(chart);
        for (var i = 0; i < 300; i++)
            whole.Apply(judgement(i, i % 7 == 0 ? TaikoHitResult.Good : TaikoHitResult.Great), TimeSpan.Zero);
        var restored = new TaikoScore(chart);
        restored.Restore(whole.State);
        Assert.Equal(whole.Value, restored.Value);
        foreach (var score in (TaikoScore[])[whole, restored])
            score.Apply(judgement(300, TaikoHitResult.Miss), TimeSpan.Zero);
        Assert.Equal(whole.Value, restored.Value);
        Assert.Equal(whole.Arcade, restored.Arcade);
    }

    [Fact]
    public void ABranchedChartIsMeasuredOnMasterOrOnALongerRoutePlayed()
    {
        PlayableChart branched(int expert, int master)
        {
            var whole = scored(0);
            return new(whole.Key, TimeSpan.Zero, whole.Duration,
                route(ChartBranch.Expert, expert).Concat(route(ChartBranch.Master, master)).OrderBy(static note => note.StartTime),
                whole.TimingPoints, whole.ScrollPoints, whole.EffectPoints, []);
        }
        static IEnumerable<PlayableHitObject> route(ChartBranch branch, int notes) => Enumerable.Range(0, notes)
            .Select(index => new PlayableHitObject(TimeSpan.FromMilliseconds(index * 10), PlayableNoteKind.Don) { Branch = branch });
        static long perfect(PlayableChart chart, ChartBranch branch, int misses = 0)
        {
            var score = new TaikoScore(chart);
            var notes = chart.HitObjects.Where(note => note.Branch == branch).ToArray();
            for (var i = 0; i < notes.Length; i++)
                score.Apply(new TaikoNoteJudgement(i, notes[i], i < misses ? TaikoHitResult.Miss : TaikoHitResult.Great, TimeSpan.Zero, false), notes[i].StartTime);
            return score.Value;
        }
        Assert.Equal(1_000_000, perfect(branched(expert: 60, master: 100), ChartBranch.Master));
        Assert.InRange(perfect(branched(expert: 60, master: 100), ChartBranch.Expert), 500_000, 650_000);
        Assert.Equal(1_000_000, perfect(branched(expert: 130, master: 100), ChartBranch.Expert));
        Assert.Equal(1_000_000, perfect(branched(expert: 130, master: 100), ChartBranch.Master));
        Assert.True(perfect(branched(expert: 130, master: 100), ChartBranch.Expert, misses: 1) < 1_000_000);
    }

    // Notes 10 ms apart, then a 10-hit balloon.
    private static PlayableChart scored(int notes, int goGoFrom = 100) => new(
        new ChartKey(new SongKey(SongSourceKind.Tja, "synthetic"), "scored"),
        TimeSpan.Zero, TimeSpan.FromSeconds(20),
        Enumerable.Range(0, notes).Select(static index => new PlayableHitObject(TimeSpan.FromMilliseconds(index * 10), PlayableNoteKind.Don)),
        [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)],
        [new ChartScrollPoint(TimeSpan.Zero, 1)],
        [new ChartEffectPoint(TimeSpan.Zero, false), new ChartEffectPoint(TimeSpan.FromSeconds(goGoFrom), true)], [],
        [new PlayableLongNote(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(12), PlayableLongNoteKind.Balloon, 10)]);

    /// <summary>Values and note counts of real charts, from Nijiiro's own song table.</summary>
    [Theory]
    [InlineData(TaikoCourse.Oni, 523, 0, 0, 1920)]
    [InlineData(TaikoCourse.Easy, 121, 17, 4.87804, 8230)]
    [InlineData(TaikoCourse.Normal, 154, 27, 5.85365, 6450)]
    [InlineData(TaikoCourse.Hard, 283, 34, 3.90243, 3510)]
    public void NijiirosNoteValueIsWorkedOutFromTheChart(TaikoCourse course, int notes, int balloon, double roll, int expected)
    {
        PlayableLongNote[] longNotes = [
            .. balloon > 0 ? [new PlayableLongNote(TimeSpan.Zero, TimeSpan.FromSeconds(1), PlayableLongNoteKind.Balloon, balloon)] : Array.Empty<PlayableLongNote>(),
            .. roll > 0 ? [new PlayableLongNote(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2 + roll), PlayableLongNoteKind.Roll, 0)] : Array.Empty<PlayableLongNote>()];
        var chart = chartWithNotes(notes) with { LongNotes = [.. longNotes] };
        Assert.Equal(expected, TaikoScore.NijiiroNoteScore(chart, course));
        Assert.Equal(1230, TaikoScore.NijiiroNoteScore(chart with { NijiiroNoteScore = 1230 }, course)); // the table's own
    }

    [Fact]
    public void NijiirosRulesGiveEveryNoteTheSame()
    {
        var chart = chartWithNotes(150) with
        {
            NijiiroNoteScore = 1930, ScoreInit = 1000, ScoreDiff = 100,
            LongNotes = [new PlayableLongNote(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), PlayableLongNoteKind.Balloon, 2)],
        };
        var score = new TaikoScore(chart);
        for (var index = 0; index < 150; index++)
            score.Apply(judgement(index, index == 0 ? TaikoHitResult.Good : TaikoHitResult.Great, big: index == 1), TimeSpan.Zero);
        Assert.True(score.Apply(judgement(1, TaikoHitResult.Great, big: true, completed: true), TimeSpan.Zero)); // its points pop up now
        Assert.Equal(970 + 149 * 1930, score.Nijiiro);
        for (var hit = 1; hit <= 2; hit++)
            score.Apply(new TaikoLongNoteProgress(0, chart.LongNotes[0], hit, hit == 2), TimeSpan.FromSeconds(1));
        Assert.Equal(970 + 149 * 1930 + 200, score.Nijiiro);
        var restored = new TaikoScore(chart);
        restored.Restore(score.State);
        Assert.Equal((score.Nijiiro, score.Arcade, score.Shown), (restored.By(ScoreRules.Nijiiro), restored.By(ScoreRules.Green), restored.By(ScoreRules.Waddamburo)));
    }

    /// <summary>A Nijiiro song newer than Green has filler for Green's rates: scored as a chart without any.</summary>
    [Fact]
    public void NijiirosFillerRatesAreEstimated()
    {
        var chart = chartWithNotes(100) with { ScoreInit = 540, ScoreDiff = 125 };
        long first(PlayableChart played)
        {
            var score = new TaikoScore(played);
            score.Apply(judgement(0, TaikoHitResult.Great), TimeSpan.Zero);
            return score.Arcade;
        }
        Assert.Equal(540, first(chart));
        Assert.Equal(first(chart with { ScoreInit = null, ScoreDiff = null }), first(chart with { NijiiroNoteScore = 9000 }));
    }

    private static TaikoScore play(PlayableChart chart, (int Note, TaikoHitResult Result)[] mistakes, int balloonHits = 10)
    {
        var score = new TaikoScore(chart);
        for (var i = 0; i < chart.NoteCount; i++)
            score.Apply(new TaikoNoteJudgement(i, chart.HitObjects[i],
                mistakes.Any(mistake => mistake.Note == i) ? mistakes.First(mistake => mistake.Note == i).Result : TaikoHitResult.Great,
                TimeSpan.Zero, false), chart.HitObjects[i].StartTime);
        for (var hit = 1; hit <= balloonHits; hit++)
            score.Apply(new TaikoLongNoteProgress(0, chart.LongNotes[0], hit, hit == 10), TimeSpan.FromSeconds(11));
        return score;
    }

    private static TaikoNoteJudgement judgement(int index, TaikoHitResult result,
        bool big = false, bool completed = false, TimeSpan at = default) =>
        new(index, new PlayableHitObject(at, big ? PlayableNoteKind.BigDon : PlayableNoteKind.Don),
            result, TimeSpan.Zero, completed);

    private static PlayableChart chart(bool goGo = false, bool goGoEnd = false) => new(
        new ChartKey(new SongKey(SongSourceKind.Tja, "synthetic"), "score"),
        TimeSpan.Zero, TimeSpan.FromSeconds(4), [],
        [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)],
        [new ChartScrollPoint(TimeSpan.Zero, 1)],
        goGo ? goGoEnd
            ? [new ChartEffectPoint(TimeSpan.Zero, false),
                new ChartEffectPoint(TimeSpan.FromSeconds(2), true),
                new ChartEffectPoint(TimeSpan.FromSeconds(3), false)]
            : [new ChartEffectPoint(TimeSpan.Zero, false),
                new ChartEffectPoint(TimeSpan.FromSeconds(2), true)]
            : [new ChartEffectPoint(TimeSpan.Zero, false)], []);

    private static PlayableChart chartWithNotes(int count) => new(
        new ChartKey(new SongKey(SongSourceKind.Tja, "synthetic"), "estimated"),
        TimeSpan.Zero, TimeSpan.FromSeconds(4),
        Enumerable.Range(0, count).Select(_ => new PlayableHitObject(TimeSpan.Zero, PlayableNoteKind.Don)),
        [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4)],
        [new ChartScrollPoint(TimeSpan.Zero, 1)],
        [new ChartEffectPoint(TimeSpan.Zero, false)], []);
}
