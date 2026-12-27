using System.Text;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor.Tests;

public sealed class ChartTransformTests
{
    private static ChartEditing open(string body) => new(TjaDocument.Read(Encoding.UTF8.GetBytes("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n" + body + "#END\n")));

    private static string items(ChartEditing chart, params TjaRow[] rows) => string.Join(' ', chart.Timeline.Items.Where(item => rows.Contains(item.Row))
        .Select(static item => $"{item.Value}@{item.Start}{(item.Length > 0 ? $"+{item.Length}" : "")}"));

    private static void range(ChartEditing chart, TjaBeat from, TjaBeat to)
    {
        chart.Division = 192;
        chart.Cursor = from; chart.MarkRange();
        chart.Cursor = to; chart.MarkRange();
    }

    [Fact]
    public void ASelectionIsStretchedAndTurnedRound()
    {
        var chart = open("0120,\n5008,\n");
        chart.SelectWhere(static item => item.Row == TjaRow.Notes);
        chart.ScaleSelected(2, 1, default);
        Assert.Equal("1@1 2@3 5@7+6", items(chart, TjaRow.Notes));
        chart.Undo();
        chart.ScaleSelected(-1, 1, default);
        Assert.Equal("5@1+3 2@6 1@7", items(chart, TjaRow.Notes));
        Assert.Equal("Reverse Items", chart.History.Last().Name);
    }

    [Fact]
    public void AStretchedRangeTakesWhatFollowsAlong()
    {
        var chart = open("1010,\n2020,\n#SCROLL 2\n1000,\n");
        range(chart, 0, 4);
        chart.ScaleRange(1, 2, default);
        Assert.Equal("1@0 1@1 2@2 2@4 1@6", items(chart, TjaRow.Notes));
        Assert.Equal("2/4@0 4/4@2", items(chart, TjaRow.Meter));
        Assert.Equal("2@6", items(chart, TjaRow.Scroll));
        Assert.Equal([2, 4, 4], chart.Timeline.Bars.Take(3).Select(static bar => bar.Length.Numerator));
    }

    [Fact]
    public void KeepingTheTimeChangesBeatsAndTempoTogether()
    {
        var chart = open("1111,\n1111,\n1111,\n");
        var before = chart.Timeline.Items.Where(static item => item.Row == TjaRow.Notes).Select(item => chart.Timeline.TimeAt(item.Start.Value)).ToArray();
        range(chart, 4, 8);
        chart.ScaleRange(3, 2, new(ByTempo: false, KeepTime: true, KeepLength: false, KeepMeter: false, ToGrid: false));
        Assert.Equal("120@0 180@4 120@10", items(chart, TjaRow.Tempo));
        Assert.Equal(before, chart.Timeline.Items.Where(static item => item.Row == TjaRow.Notes).Select(item => Math.Round(chart.Timeline.TimeAt(item.Start.Value), 9)));
        chart.Undo();
        chart.ScaleRange(1, 2, new(ByTempo: true, KeepTime: false, KeepLength: false, KeepMeter: false, ToGrid: false));
        Assert.Equal("120@0 240@4 120@8", items(chart, TjaRow.Tempo));
        Assert.Equal(12, items(chart, TjaRow.Notes).Split(' ').Length);
    }

    [Fact]
    public void AValueHoldsForTheSameNotesWhenTheRangeRunsBackwards()
    {
        var chart = open("1\n#SCROLL 2\n2,\n1,\n");
        range(chart, 0, 4);
        chart.ScaleRange(-1, 1, default);
        // The second half's speed comes first; after the range it is still the one that was there.
        Assert.Equal("2@0 1@2 2@4", items(chart, TjaRow.Scroll));
        Assert.Equal("1@0 2@2 1@4", items(chart, TjaRow.Notes));
    }

    [Fact]
    public void EventsGoInAtTheSelected()
    {
        var chart = open("#SCROLL 1.5\n1111,\n");
        chart.Division = 4;
        chart.SelectWhere(static item => item.Row == TjaRow.Notes);
        chart.InsertAtSelected(TjaRow.Scroll);
        Assert.Equal("1.5@0 1.5@1 1.5@2 1.5@3", items(chart, TjaRow.Scroll));
        Assert.Equal(8, chart.Selected.Count);
        chart.SelectPattern("xo");
        Assert.Equal(4, chart.Selected.Count); // two of each row
        chart.InsertAtSelected(TjaRow.GoGo);
        Assert.Equal("@0+1 @2+1", items(chart, TjaRow.GoGo));
        chart.GoTo(0);
        Assert.False(chart.IsChanged);
        Assert.Equal(2, chart.History.Count());
        range(chart, 0, 3);
        chart.SetMeterFromRange();
        Assert.Equal("3/4@0", items(chart, TjaRow.Meter));
    }
}
