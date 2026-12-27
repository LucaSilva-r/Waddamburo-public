using System.Text;

namespace Waddamburo.Providers.Tja.Tests;

public sealed class TjaDocumentTests
{
    private static TjaDocument read(string text) => TjaDocument.Read(Encoding.UTF8.GetBytes(text));

    [Theory]
    [InlineData("")]
    [InlineData("TITLE:A")]
    [InlineData("TITLE:A\r\nWEIRD:1\r\nCOURSE:Oni\r\n#START\r\n1111,2222, // two\r\n\r\n#FOO 1\r\n  10 // half\r\nZ1 ,\r\n#GOGOEND\r\n#END\r\n\r\ntrailing")]
    [InlineData("#START P1\n1,\n#END\n#START P2\n1,1\n#END")]
    [InlineData("#START\n1,1,")] // no #END
    [InlineData("#START\n1,#END\n")] // not an #END
    [InlineData("#START\r1,\r\n\n,\n#END")]
    public void AnUneditedFileIsWrittenBackAsItWas(string text)
    {
        var document = read(text);
        Assert.Equal(text, document.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes(text), document.ToBytes());
    }

    [Fact]
    public void AnEditTouchesOnlyItsMeasure()
    {
        var document = read("TITLE:A\nCOURSE:Oni\n#START\n1000200010002000,2222, // b\n  #SCROLL 2 // c\n10\n#GOGOSTART\n10,\n#END\n");
        var chart = document.Charts[0];
        Assert.Equal(3, chart.Measures.Length);
        Assert.Equal(" // b", chart.Measures[1].Tail);
        Assert.Equal([new TjaLine(new(0, 1), "  #SCROLL 2 // c"), new TjaLine(new(1, 2), "#GOGOSTART")], chart.Measures[2].Lines.ToArray());
        Assert.Equal("#SCROLL", chart.Measures[2].Lines[0].Command);

        var edited = document.WithMeasure(0, 1, chart.Measures[1].WithNotes([new(new(0, 3), '3'), new(new(1, 3), '1')]));
        Assert.Equal("TITLE:A\nCOURSE:Oni\n#START\n1000200010002000,\n310, // b\n  #SCROLL 2 // c\n10\n#GOGOSTART\n10,\n#END\n", edited.ToString());
        // In the fewest characters, broken by its commands.
        edited = document.WithMeasure(0, 2, chart.Measures[2].WithCommand(new(new(1, 4), "#BPMCHANGE 150")).WithCommand(new(new(1, 2), "#BPMCHANGE 160")));
        Assert.EndsWith("  #SCROLL 2 // c\n1\n#BPMCHANGE 150\n0\n#GOGOSTART\n#BPMCHANGE 160\n10,\n#END\n", edited.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void CommandsKeepTheirPlaceInEmptyMeasuresAndAtTheEnd()
    {
        var document = read("COURSE:Oni\n#START\n0000,\n#SCROLL 2\n,\n11\n#GOGOEND\n,\n#LYRIC x\n#END\n");
        var measures = document.Charts[0].Measures;
        Assert.Equal("COURSE:Oni\n#START\n,\n#SCROLL 2\n0,\n1\n#GOGOSTART\n1\n#GOGOEND\n,\n#LYRIC x\n#END\n", document.WithMeasures(0,
            [measures[0].WithNotes([]), measures[1].WithNotes([]), measures[2].WithCommand(new(new(1, 2), "#GOGOSTART"))]).ToString());
        // A longer chart leaves what came before #END where it was.
        Assert.EndsWith("#GOGOEND\n,\n#LYRIC x\n0,\n,\n#END\n", document.Extended(0, 2).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void BalloonCountsFollowTheirNotes()
    {
        var document = read("COURSE:Oni\nBALLOON:5,,x // c\n\n#START P1\n7080,\n9009,\n7008,\n#END\n#START P2\n7080,\n#END\nCOURSE:Hard\n#START\n7008,\n#END\n");
        var chart = document.Charts[0];
        Assert.Equal([5, 1, 1], chart.Measures.SelectMany(measure => measure.Notes).Where(note => note.IsBalloon && note.Position.Index == 0).Select(note => note.Hits));
        Assert.Equal(5, document.Charts[1].Measures[0].Notes[0].Hits);
        Assert.Null(document.Header(2, "BALLOON"));
        // Moving a balloon needs no new header; removing one does, and P2 keeps the counts it had.
        Assert.Contains("BALLOON:5,,x // c", document.WithMeasure(0, 1, TjaMeasure.Empty.WithNotes([new(new(1, 4), '9', 1), new(new(1, 2), '8')])).ToString(), StringComparison.Ordinal);
        var edited = document.WithMeasure(0, 0, TjaMeasure.Empty.WithNotes([new(new(0, 1), '1')])).WithMeasure(0, 2, TjaMeasure.Empty.WithNotes([new(new(0, 1), '7', 30), new(new(1, 2), '8')]));
        Assert.Equal("COURSE:Oni\nBALLOON:1,30 // c\n\n#START P1\n1,\n9009,\n78,\n#END\nBALLOON:5,,x\n#START P2\n7080,\n#END\nCOURSE:Hard\n#START\n7008,\n#END\n", edited.ToString());
        Assert.Equal([1, 30, 5, 1], TjaDocument.Read(edited.ToBytes()).Charts.SelectMany(c => c.Measures).SelectMany(m => m.Notes).Where(n => n.Hits > 0).Select(n => n.Hits));
    }

    [Fact]
    public void BranchBalloonsKeepTheirOwnLists()
    {
        var document = read("COURSE:Oni\nBALLOON:9\nBALLOONNOR:1\nBALLOONEXP:2\nBALLOONMAS:3\n#START\n7008,\n#BRANCHSTART p,1,2\n#N\n7008,\n#E\n7008,\n#M\n7008,\n#BRANCHEND\n#END\n");
        var measures = document.Charts[0].Measures;
        Assert.Equal([9, 1, 2, 3], measures.Select(measure => measure.Notes[0].Hits));
        var edited = document.WithMeasure(0, 2, measures[2].WithNotes([measures[2].Notes[0] with { Hits = 20 }, measures[2].Notes[1]]));
        Assert.Contains("BALLOON:9\nBALLOONNOR:1\nBALLOONEXP:20\nBALLOONMAS:3\n", edited.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void HeadersAreChangedInPlaceOrAddedInOrder()
    {
        var document = read("// mine\n\nTITLE:A // t\nOFFSET:-1\nBPM:120\n\nCOURSE:Oni\nLEVEL:8\n\n#START\n,\n#END\n\nCOURSE:Hard\n\n#START\n,\n#END\n");
        Assert.Equal("8", document.Header(0, "level"));
        Assert.Null(document.Header(1, "LEVEL"));
        Assert.Equal("120", document.Header(1, "BPM"));
        var edited = document.WithHeader(0, "TITLE", "B").WithHeader(0, "WAVE", "a.ogg").WithHeader(1, "LEVEL", "5").WithHeader(0, "BALLOON", "3");
        Assert.Equal("// mine\n\nTITLE:B // t\nOFFSET:-1\nBPM:120\nWAVE:a.ogg\n\nCOURSE:Oni\nLEVEL:8\nBALLOON:3\n\n#START\n,\n#END\n\nCOURSE:Hard\nLEVEL:5\n\n#START\n,\n#END\n", edited.ToString());
        Assert.Throws<ArgumentException>(() => document.WithHeader(0, "TITLE", "a\n#END"));
    }

    [Fact]
    public void ANewChartIsWrittenAsPeepoDrumKitStartsOne()
    {
        var bytes = TjaDocument.Create("曲", "song.ogg", 128.5m, -1.25m, level: 7).ToBytes();
        Assert.Equal("\uFEFFTITLE:曲\nBPM:128.5\nWAVE:song.ogg\nOFFSET:-1.250\n\nCOURSE:Oni\nLEVEL:7\n\n#START\n,\n#END\n", Encoding.UTF8.GetString(bytes));
        Assert.Equal(bytes, TjaDocument.Read(bytes).ToBytes());
    }

    [Fact]
    public void TheFilesEncodingIsKeptWhileItFits()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var shiftJis = Encoding.GetEncoding(932);
        var document = TjaDocument.Read(shiftJis.GetBytes("TITLE:太鼓\r\n#START\r\n,\r\n#END\r\n"));
        Assert.Equal(shiftJis.GetBytes("TITLE:達人\r\n#START\r\n,\r\n#END\r\n"), document.WithHeader(0, "TITLE", "達人").ToBytes());
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFTITLE:태고\r\n#START\r\n,\r\n#END\r\n"), document.WithHeader(0, "TITLE", "태고").ToBytes());
        // Plain ASCII says nothing about its encoding: marked as UTF-8 once it has more.
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFTITLE:太鼓\n#START\n,\n#END\n"), read("TITLE:A\n#START\n,\n#END\n").WithHeader(0, "TITLE", "太鼓").ToBytes());
    }

    [Fact]
    public void AMeasureRefusesWhatWouldBreakTheFile()
    {
        Assert.Throws<ArgumentException>(() => TjaMeasure.Empty.WithNotes([new(new(0, 1), '1'), new(new(0, 4), '2')]));
        Assert.Throws<ArgumentException>(() => TjaMeasure.Empty.WithNotes([new(new(1, 1), '1')]));
        Assert.Throws<ArgumentException>(() => TjaMeasure.Empty.WithNotes([new(default, ',')]));
        Assert.Throws<ArgumentException>(() => TjaMeasure.Empty.WithCommand(new(default, "1111,")));
        Assert.Throws<ArgumentException>(() => TjaMeasure.Empty.WithCommand(new(default, "#LYRIC a\n#END")));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TjaPosition(5, 4));
        Assert.Equal(default, new TjaPosition(0, 16));
    }

    [Fact]
    public void ChartsComeAndGo()
    {
        var one = TjaDocument.Read("TITLE:A\nBPM:120\nCOURSE:Oni\nLEVEL:9\nBALLOON:7\n#START\n70000008,\n#END\n"u8);
        var two = one.WithNewChart("Hard", 5, copied: 0);
        Assert.Equal("Hard", two.Header(1, "COURSE"));
        Assert.Equal("7", two.Header(1, "BALLOON"));
        Assert.Equal(one.ToString() + "\nCOURSE:Hard\nLEVEL:5\nBALLOON:7\n\n#START\n70000008,\n#END\n", two.ToString());
        Assert.Equal(one.ToString(), two.WithoutChart(1).ToString());
        Assert.Equal("TITLE:A\nBPM:120\n\nCOURSE:Hard\nLEVEL:5\nBALLOON:7\n\n#START\n70000008,\n#END\n", two.WithoutChart(0).ToString());
        Assert.Throws<InvalidOperationException>(() => one.WithoutChart(0));
    }
}
