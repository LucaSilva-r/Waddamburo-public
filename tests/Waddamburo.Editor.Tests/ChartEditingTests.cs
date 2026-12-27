using System.Text;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor.Tests;

public sealed class ChartEditingTests
{
    private static ChartEditing open(string body) => new(TjaDocument.Read(Encoding.UTF8.GetBytes("BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n" + body + "#END\n")));

    private static string notes(ChartEditing chart) => string.Join(' ', chart.Timeline.Items.Where(static item => item.Row == TjaRow.Notes)
        .Select(static item => $"{item.Value}@{item.Start}{(item.Length > 0 ? $"+{item.Length}" : "")}"));

    [Fact]
    public void ANoteIsPlacedChangedAndTakenAway()
    {
        var chart = open("0,\n");
        chart.PlaceNote('1', playing: false);
        chart.PlaceNote('4', playing: false);
        Assert.Equal("4@0", notes(chart));
        chart.PlaceNote('1', playing: true);
        Assert.Equal("4@0", notes(chart));
        chart.PlaceNote('2', playing: false);
        Assert.Equal("", notes(chart));
        chart.Undo(); chart.Undo();
        Assert.Equal("1@0", notes(chart));
        chart.Redo();
        Assert.Equal("4@0", notes(chart));
        chart.PlaceLong('7', 3, 1);
        Assert.Equal("4@0 7@1+2", notes(chart));
        Assert.Equal(16, chart.Timeline.Items.Single(static item => item.IsLong).Hits);
        chart.Cursor = 2; // in the balloon: nothing
        chart.PlaceNote('1', playing: false);
        Assert.Equal("4@0 7@1+2", notes(chart));
        Assert.True(chart.IsChanged);
    }

    [Fact]
    public void TheCursorKeepsToTheBarsGrid()
    {
        var chart = open("#MEASURE 5/16\n0,\n0,\n");
        chart.Division = 4;
        chart.StepCursor(1); chart.StepCursor(1);
        Assert.Equal(new TjaBeat(5, 4), chart.Cursor); // the bar's end, not a beat from the last
        chart.StepCursor(-1);
        Assert.Equal((TjaBeat)1, chart.Cursor);
        chart.StepCursor(-1); chart.StepCursor(-1);
        Assert.Equal((TjaBeat)0, chart.Cursor);
        chart.Division = 192;
        chart.StepDivision(1, ChartEditing.Divisions, 4);
        Assert.Equal(196, chart.Division);
        chart.StepDivision(-1, ChartEditing.Divisions, 4);
        chart.StepDivision(-1, ChartEditing.Divisions, 4);
        Assert.Equal(96, chart.Division);
    }

    [Fact]
    public void ADragIsOneStepAndStopsAtOtherNotes()
    {
        var chart = open("1010,\n0020,\n");
        chart.Select(chart.Timeline.Items.Where(static item => item.Value == "1"));
        chart.BeginDrag();
        chart.Drag(1); chart.Drag(2); chart.Drag(4); chart.Drag(-1);
        chart.EndDrag();
        Assert.Equal("1@2 1@4 2@6", notes(chart)); // by 4 one would be on the ka, by -1 before the start
        Assert.Equal(2, chart.Selected.Count);
        chart.Undo();
        Assert.Equal("1@0 1@2 2@6", notes(chart));
        Assert.False(chart.CanUndo);
        chart.PlaceLong('5', 0, 1);
        chart.Select(chart.Timeline.Items.Where(static item => item.IsLong));
        chart.BeginDrag(); chart.Drag(new(1, 2), tail: true); chart.Drag(-1, tail: true); chart.EndDrag();
        Assert.Equal("5@0+3/2 1@2 2@6", notes(chart));
    }

    [Fact]
    public void CopiesPasteAtTheCursor()
    {
        var chart = open("10\n#SCROLL 1.5\n20,\n7008,\n");
        chart.SelectAll();
        chart.Select(chart.Selected.Where(static item => item.Row is TjaRow.Tempo or TjaRow.Meter).ToArray(), remove: true);
        var copy = chart.Copy();
        Assert.StartsWith("// PeepoDrumKit Clipboard\nNote { 0, 0, 0, 0, 0 };\n", copy, StringComparison.Ordinal);
        Assert.Contains("Note { 40320, 30240, 6, 1, 0 };\n", copy, StringComparison.Ordinal);
        chart.Cursor = 8;
        Assert.True(chart.Paste(copy));
        Assert.Equal("1@0 2@2 7@4+3 1@8 2@10 7@12+3", notes(chart));
        Assert.Equal(new TjaItem(TjaRow.Scroll, 10, "1.5"), chart.Selected.Single(static item => item.Row == TjaRow.Scroll));
        Assert.False(chart.Paste("something else"));
    }

    [Fact]
    public void ARangeIsFilledAndMadeGoGo()
    {
        var chart = open("0020,\n");
        chart.Division = 4;
        chart.MarkRange();
        chart.Cursor = 3;
        chart.MarkRange();
        chart.FillRange('1');
        chart.SetGoGo();
        Assert.Equal("1@0 1@1 2@2 1@3", notes(chart));
        Assert.Equal((TjaBeat)3, chart.Timeline.Items.Single(static item => item.Row == TjaRow.GoGo).Length);
        chart.Select(chart.Timeline.Items.Where(static item => item.Row == TjaRow.Notes));
        chart.SelectPattern("xo");
        chart.FlipSelected();
        Assert.Equal("2@0 1@1 1@2 1@3", notes(chart));
    }

    [Fact]
    public void AValueDraggedIsOneStep()
    {
        var chart = open("0,\n");
        chart.SetEvent(TjaRow.Tempo, "121", "tempo");
        chart.SetEvent(TjaRow.Tempo, "122", "tempo");
        Assert.False(chart.SetEvent(TjaRow.Tempo, "x"));
        Assert.NotNull(chart.Problem);
        Assert.Equal("122", chart.Document.Header(0, "BPM"));
        chart.Undo();
        Assert.Equal("120", chart.Document.Header(0, "BPM"));
        Assert.False(chart.IsChanged);
    }
}
