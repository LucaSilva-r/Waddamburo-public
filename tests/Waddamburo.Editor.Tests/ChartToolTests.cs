using System.Text;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor.Tests;

public sealed class ChartToolTests
{
    private static ChartEditing chart(string body, params (TjaBeat Start, TjaBeat End)[] range)
    {
        var editing = new ChartEditing(TjaDocument.Read(Encoding.UTF8.GetBytes($"BPM:120\nCOURSE:Oni\n#START\n{body}#END\n")));
        foreach (var (start, end) in range)
        {
            editing.Cursor = start;
            editing.MarkRange();
            editing.Cursor = end;
            editing.MarkRange();
        }
        return editing;
    }

    private static (double Time, string Value)[] notes(ChartEditing editing) =>
        [.. editing.Timeline.Items.Where(static item => item.Row == TjaRow.Notes).Select(item => (Math.Round(editing.Timeline.TimeAt(item.Start.Value), 5), item.Value))];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARangeBecomesADelay(bool merge)
    {
        var editing = chart("1111,\n0001,\n1111,\n", (new TjaBeat(5), new TjaBeat(6)));
        var before = notes(editing);
        Assert.Null(editing.RangeToDelay(merge, apply: true));
        Assert.Equal(before, notes(editing));
        Assert.Equal(11, editing.Timeline.End.Value);
        Assert.Contains("#DELAY 0.5", editing.Document.ToString());
        Assert.NotNull(chart("1111,\n0100,\n", (new TjaBeat(5), new TjaBeat(6))).RangeToDelay(merge, apply: true));
    }

    [Fact]
    public void ShortMeasuresKeepTheNotes()
    {
        var editing = chart("1111,\n1010,\n#SCROLL 2\n1111,\n", (new TjaBeat(4), new TjaBeat(8)));
        var before = notes(editing);
        Assert.Null(editing.MakeBarLines(new(16, (1, 3), HideAtNotes: true)));
        Assert.Equal(before, notes(editing));
        // Two seconds of 1/32: 16 lines a second at 120 BPM.
        Assert.Equal(1 + 32 + 1, editing.Timeline.Bars.Length);
        Assert.Equal("1", editing.Timeline.ValueAt(TjaRow.Scroll, 4) ?? "1");
        Assert.Equal("3", editing.Timeline.ValueAt(TjaRow.Scroll, new TjaBeat(63, 8)));
        Assert.Equal("2", editing.Timeline.ValueAt(TjaRow.Scroll, 8));
        Assert.Equal("OFF", editing.Timeline.ValueAt(TjaRow.BarLine, 6));
        Assert.Equal("ON", editing.Timeline.ValueAt(TjaRow.BarLine, 8));
        // The file read again is the same chart.
        Assert.Equal(before, notes(new(TjaDocument.Read(editing.Document.ToBytes()))));
    }

    [Theory]
    [InlineData(JudgeMotionKind.OneWay, 100, 50)]
    [InlineData(JudgeMotionKind.RoundTrip, 0, 0)]
    [InlineData(JudgeMotionKind.Shake, 0, 0)]
    [InlineData(JudgeMotionKind.Ellipse, 0, 0)]
    [InlineData(JudgeMotionKind.Bounce, 100, 50)]
    [InlineData(JudgeMotionKind.Zigzag, 100, 50)]
    [InlineData(JudgeMotionKind.Polygon, 0, 0)]
    [InlineData(JudgeMotionKind.Waypoints, 100, 0)]
    public void TheJudgeCircleGoesWhereItShould(JudgeMotionKind kind, double x, double y)
    {
        var editing = chart(",\n,\n,\n", (new TjaBeat(2), new TjaBeat(6)));
        Assert.Null(editing.MoveJudge(new(kind) { X = 100, Y = 50, Cycles = 2 }));
        var moves = editing.Timeline.Items.Where(static item => item.Row == TjaRow.JudgeMove).Select(static item => ChartValues.JudgeMove(item.Value)!.Value).ToArray();
        Assert.Equal(x, moves.Sum(static move => move.X), 3);
        Assert.Equal(y, moves.Sum(static move => move.Y), 3);
        Assert.Equal(2, moves.Sum(static move => move.Seconds), 3);
        Assert.NotNull(editing.MoveJudge(new(kind)));
    }

    [Fact]
    public void BranchesAreMadeAtMeasures()
    {
        var editing = chart("1,\n2,\n3,\n");
        Assert.True(editing.SetBranches([new(1, 2, true, "p, 70, 80")], "Add"));
        editing.Open(0, "#M");
        Assert.Equal(["1", "3"], notes(editing).Select(static note => note.Value));
        Assert.False(editing.SetBranches([new(1, 3, true, "p, 70, 80"), new(2, 3, true, "p, 70, 80")], "Overlap"));
        editing.Undo();
        Assert.False(editing.Timeline.HasBranches);
    }

    [Fact]
    public void TempoIsHeard()
    {
        // Clicks at 174 BPM from 0.35 s on, a quieter one between, over a hum.
        const int rate = 48000;
        var pcm = new float[rate * 30 * 2];
        for (var frame = 0; frame < pcm.Length / 2; frame++) pcm[frame * 2] = pcm[frame * 2 + 1] = (float)(.05 * Math.Sin(frame * .02));
        for (var click = 0; .35 + click * 30 / 174d < 29.8; click++)
        {
            var at = (int)((.35 + click * 30 / 174d) * rate);
            for (var frame = 0; frame < 2000; frame++)
                pcm[(at + frame) * 2] += (float)((click % 2 == 0 ? .6 : .25) * Math.Sin(frame * .3) * Math.Exp(-frame / 400d));
        }
        var (tempo, beat) = TempoGuess.Analyze(pcm, 2, rate)[0];
        Assert.Equal(174, tempo, .02);
        // A beat of the pulse, whichever one the sound starts at.
        Assert.Equal(0, Math.IEEERemainder(beat - .35, 60 / 174d), .01);
        Assert.Empty(TempoGuess.Analyze(new float[rate * 20], 2, rate));
    }

    [Fact]
    public void ValuesAndSettingsAreReadBack()
    {
        foreach (var (text, x, y) in ((string, double, double)[])[("1.5", 1.5, 0), ("-2i", 0, -2), ("1-0.5i", 1, -.5), ("i", 0, 1)])
        {
            Assert.Equal((x, y), ChartValues.Complex(text));
            Assert.Equal((x, y), ChartValues.Complex(ChartValues.Complex(x, y)));
        }
        Assert.Null(ChartValues.Complex("fast"));
        Assert.Equal((.5, -100, 0), ChartValues.JudgeMove("0.5 100 0"));
        Assert.Equal((.5, 3, 4), ChartValues.JudgeMove(ChartValues.JudgeMove(.5, 3, 4)));
        var key = new KeyChord(ImGuiKey.O, Control: true, Shift: true);
        Assert.Equal(key, KeyChord.Parse(key.ToString()));
        Assert.Null(KeyChord.Parse("Ctrl + Nothing"));

        var settings = new ChartEditorSettings { Zoom = 1.5f, Patterns = ["xoo"], Ratios = [[5, 4]], Templates = [new("a", "", "memo", "text", true)] };
        settings.AddRecent("/songs/a.tja");
        var read = ChartEditorSettings.Read(settings.Write());
        Assert.Equal(settings.Write(), read.Write());
        Assert.Equal((1.5f, "xoo", 5, "memo"), (read.Zoom, read.Patterns[0], read.Ratios[0][0], read.Templates[0].Memo));
    }
}
