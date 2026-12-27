using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Tja.Tests;

public sealed class TjaTimelineTests
{
    private const string Head = "TITLE:A\nBPM:120\nCOURSE:Oni\nLEVEL:1\n\n#START\n";

    private static TjaTimeline read(string body, string route = "#N") => new(TjaDocument.Read(Encoding.UTF8.GetBytes(Head + body)), 0, route);

    private static TjaItem note(TjaBeat start, string symbol, TjaBeat length = default, int hits = 0) => new(TjaRow.Notes, start, symbol, length, hits);

    private static void body(string expected, TjaTimeline timeline) => Assert.Equal(expected, timeline.Document.ToString().Split("#START\n")[1]);

    [Fact]
    public void BeatsAreExact()
    {
        Assert.Equal(new TjaBeat(1, 2), new TjaBeat(1, 3) + new TjaBeat(1, 6));
        Assert.Equal(default, new TjaBeat(0, 7));
        Assert.Equal(new TjaBeat(-1, 4), new TjaBeat(-1, 5).Floor(new(1, 4)));
        Assert.Equal(new TjaBeat(-1, 2), new TjaBeat(1, 2) * -1);
        Assert.Equal((TjaBeat)3, new TjaBeat(5, 2).Round(1));
        Assert.Equal((TjaBeat)2, ((TjaBeat)2).Ceiling(1));
        Assert.Equal(new TjaBeat(7, 48), TjaBeat.Near(7d / 48));
    }

    [Fact]
    public void NotesGoWhereTheirBeatIs()
    {
        var timeline = read("#MEASURE 3/4\n1  0 0, // a\n,\n#END\n");
        Assert.Equal([new(0, 0, 3), new(1, 3, 3)], timeline.Bars.ToArray());
        // An untouched measure keeps its text; the chart grows for what is past its end.
        body("#MEASURE 3/4\n1  0 0, // a\n020,\n5,\n000008,\n#END\n", timeline.Edit([], [note(4, "2"), note(6, "5", new(11, 2))]));
        // An added note replaces what it overlaps.
        var roll = read("5008,\n1011,\n#END\n");
        Assert.Equal((TjaBeat)3, roll.Items.Single(static item => item.IsLong).Length);
        body(",\n1011,\n#END\n", roll.Edit([roll.Items.Single(static item => item.IsLong)], []));
        body("07,\n0801,\n#END\n", roll.Edit([], [note(2, "7", 3, 5)]).Edit([note(6, "1")], []));
    }

    [Fact]
    public void ARollMayEndAKusudamaOrTheChart()
    {
        var timeline = read("9009,\n5060,\n#END\n");
        Assert.Equal([3, 2, 2], timeline.Items.Where(static item => item.IsLong).Select(static item => item.Length.Numerator));
        body(",\n06,\n#END\n", timeline.Edit(timeline.Items.Where(static item => item.Value is "9" or "5"), []));
    }

    [Fact]
    public void CommandsChangeInPlace()
    {
        var timeline = read("10\n#SCROLL 2 // fast\n#GOGOSTART\n10,\n1111,\n#GOGOEND\n1111,\n#END\n");
        Assert.Equal(new TjaItem(TjaRow.GoGo, 2, "", 6), timeline.Items.Single(static item => item.Row == TjaRow.GoGo));
        body("1\n#SCROLL 1.5 // fast\n#GOGOSTART\n1,\n1111,\n#GOGOEND\n1111,\n#END\n", timeline.Edit([], [new(TjaRow.Scroll, 2, "1.5")]));
        body("1\n#GOGOSTART\n1,\n1111,\n#GOGOEND\n1111,\n#END\n", timeline.Edit([new(TjaRow.Scroll, 2, "2")], []));
        // Go-Go next to Go-Go ends before it starts, and one over another replaces it.
        body("#GOGOSTART\n1\n#GOGOEND\n#SCROLL 2 // fast\n#GOGOSTART\n1,\n1111,\n#GOGOEND\n1111,\n#END\n", timeline.Edit([], [new(TjaRow.GoGo, 0, "", 2)]));
        body("1\n#SCROLL 2 // fast\n1,\n#GOGOSTART\n1111,\n1111\n#GOGOEND\n,\n#END\n", timeline.Edit([], [new(TjaRow.GoGo, 4, "", 8)]));
        Assert.Throws<ArgumentException>(() => timeline.Edit([], [new(TjaRow.Tempo, 0, "fast")]));
    }

    [Fact]
    public void TheFirstTempoIsTheHeaders()
    {
        var timeline = read("1,\n#END\n");
        Assert.Equal("120", timeline.ValueAt(TjaRow.Tempo, 0));
        var edited = timeline.Edit([], [new(TjaRow.Tempo, 0, "150"), new(TjaRow.Tempo, 2, "200")]);
        Assert.Equal("150", edited.Document.Header(0, "BPM"));
        body("1\n#BPMCHANGE 200\n0,\n#END\n", edited);
        Assert.Equal(2 * 60d / 150 + 60d / 200, edited.TimeAt(3), 9);
        Assert.Equal(3, edited.BeatAt(edited.TimeAt(3)), 9);
    }

    [Fact]
    public void AMeterMovesTheBarLinesNotTheNotes()
    {
        var timeline = read("1000, // a\n1111,\n#SCROLL 2\n1020,\n#END\n");
        var edited = timeline.Edit([], [new(TjaRow.Meter, 4, "3/4")]);
        body("1000, // a\n#MEASURE 3/4\n111,\n1\n#SCROLL 2\n10,\n2,\n#END\n", edited);
        Assert.Equal(timeline.Items.Where(static item => item.Row is not TjaRow.Meter), edited.Items.Where(static item => item.Row is not TjaRow.Meter));
        // And back.
        body("1000, // a\n1111,\n#SCROLL 2\n12,\n,\n#END\n", edited.Edit([new(TjaRow.Meter, 4, "3/4")], []));
        Assert.Throws<InvalidOperationException>(() => read("1,\n#BRANCHSTART p,1,2\n#N\n1,\n#E\n2,\n#M\n3,\n#BRANCHEND\n#END\n").Edit([], [new(TjaRow.Meter, 0, "3/4")]));
    }

    [Fact]
    public void ABranchedChartIsEditedOnItsRoute()
    {
        const string text = "1,\n#BRANCHSTART p,1,2\n#N\n1,\n#E\n#SCROLL 2\n2,\n#M\n3,\n#BRANCHEND\n1111,\n#END\n";
        var expert = read(text, "#E");
        Assert.True(expert.HasBranches);
        Assert.Equal([0, 2, 4], expert.Bars.Select(static bar => bar.Measure));
        Assert.Equal(["1", "2", "1", "1", "1", "1"], expert.Items.Where(static item => item.Row == TjaRow.Notes).Select(static item => item.Value));
        // A tempo where the routes part is for all of them, a scroll speed for this one.
        body(text.Replace("#SCROLL 2\n2,", "#SCROLL 3\n21,", StringComparison.Ordinal).Replace("#BRANCHSTART", "#BPMCHANGE 90\n#BRANCHSTART", StringComparison.Ordinal),
            expert.Edit([], [note(6, "1"), new(TjaRow.Tempo, 4, "90"), new(TjaRow.Scroll, 4, "3")]));
        // A route the branch lacks is its first one.
        Assert.Equal((TjaBeat)4, read("#BRANCHSTART p,1,2\n#E\n1,\n#BRANCHEND\n#END\n").End);
    }

    [Fact]
    public void TimesAreThePlayers()
    {
        var timeline = read("#MEASURE 7/8\n1111111,\n1\n#BPMCHANGE 93.7\n10\n#DELAY 0.25\n1\n#DELAY -0.1\n1,\n#MEASURE 3/4\n1\n#BPMCHANGE -210\n11,\n#END\n");
        var chart = TjaCatalogProvider.ReadChart(timeline.Document.ToBytes(), new ChartKey(new SongKey(SongSourceKind.Tja, "a"), "oni"), TaikoCourse.Oni);
        Assert.Equal(chart.HitObjects.Select(static hit => hit.StartTime.TotalSeconds),
            timeline.Items.Where(static item => item.Row == TjaRow.Notes).Select(item => timeline.TimeAt(item.Start.Value)), static (a, b) => Math.Abs(a - b) < 1e-5);
    }
}
