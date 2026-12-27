using System.Text;

namespace Waddamburo.Providers.Tja.Tests;

public sealed class TjaBranchesTests
{
    private const string Head = "BPM:120\nCOURSE:Oni\nLEVEL:1\n#START\n";

    private static TjaDocument read(string body) => TjaDocument.Read(Encoding.UTF8.GetBytes(Head + body + "#END\n"));

    private static string body(TjaDocument document) => document.ToString()[Head.Length..^"#END\n".Length];

    [Fact]
    public void ABranchIsMadeMovedAndTakenAway()
    {
        var plain = read("1111,\n#SCROLL 2\n2020,\n1,\n2,\n");
        var made = TjaBranches.Read(plain, 0)!.With([new(1, 3, true, "p, 70, 80")]);
        Assert.Equal("1111,\n#BRANCHSTART p, 70, 80\n#N\n#SCROLL 2\n22,\n1,\n#E\n#SCROLL 2\n0,\n,\n#M\n#SCROLL 2\n0,\n,\n#BRANCHEND\n2,\n", body(made).Replace("2020", "22"));

        var charted = new TjaTimeline(made, 0, "#M").Edit([], [new(TjaRow.Notes, 5, "2")]).Document;
        var branches = TjaBranches.Read(charted, 0)!;
        Assert.Equal(new TjaBranch(1, 3, true, "p, 70, 80"), Assert.Single(branches.Items));
        // What was charted on a route goes along with the bars that stay in the branch.
        var moved = new TjaTimeline(branches.With([new(0, 2, false, "r, 1, 2")]), 0, "#M");
        Assert.Contains(moved.Items, static item => item is { Row: TjaRow.Notes, Value: "2" } && item.Start == 5);
        Assert.Equal(4, moved.Bars.Length);
        Assert.Equal(body(plain), body(TjaBranches.Read(made, 0)!.With([])).Replace("22,", "2020,"));
    }

    [Fact]
    public void WhatIsNotChangedKeepsItsText()
    {
        var document = read("1000,\n#SECTION\n#BRANCHSTART r, 1, 2\n#N\n10 00,\n#GOGOSTART\n1,\n#GOGOEND\n\n#E\n2,\n2,\n#M\n3,\n3,\n#BRANCHSTART p,1,2\n#N\n1,\n#E\n2,\n#M\n3,\n#BRANCHEND\n1,//end\n");
        var branches = TjaBranches.Read(document, 0)!;
        Assert.Equal<TjaBranch>([new(1, 3, false, "r, 1, 2"), new(3, 4, true, "p,1,2")], branches.Items);
        Assert.Equal(document.ToString(), branches.With(branches.Items).ToString());
        // Its #GOGOEND stays the normal route's, however long the branch is.
        var longer = new TjaTimeline(branches.With([new(1, 4, true, "p, 1, 2")]), 0);
        Assert.Equal((8, 4), longer.Items.Where(static item => item.Row == TjaRow.GoGo).Select(static item => ((int)item.Start.Value, (int)item.Length.Value)).Single());
        Assert.Null(TjaBranches.Read(read("#BRANCHSTART r, 1, 2\n#N\n1,\n#M\n1,\n"), 0));
    }

    [Fact]
    public void ABranchedChartTakesATimeSignature()
    {
        var document = read("1111,\n#BRANCHSTART r, 1, 2\n#N\n1000,\n1010,\n#E\n2,\n2,\n#M\n3,\n3,\n#BRANCHEND\n1,\n");
        var timeline = new TjaTimeline(document, 0);
        var changed = timeline.Edit([], [new(TjaRow.Meter, 4, "2/4"), new(TjaRow.Meter, 12, "4/4")]);
        Assert.Equal([4, 2, 2, 2, 2, 4], changed.Bars.Select(static bar => (int)bar.Length.Value));
        foreach (var route in (string[])["#N", "#E", "#M"])
            Assert.Equal(new TjaTimeline(document, 0, route).Items.Where(static item => item.Row == TjaRow.Notes), new TjaTimeline(changed.Document, 0, route).Items.Where(static item => item.Row == TjaRow.Notes));
        Assert.Throws<InvalidOperationException>(() => timeline.Edit([], [new(TjaRow.Meter, 0, "3/4")]));
        Assert.Equal(body(document), body(changed.Edit(changed.Items.Where(static item => item.Row == TjaRow.Meter && item.Start > 0), []).Document).Replace("\n11,", "\n1010,").Replace("#N\n1,", "#N\n1000,"));
    }

    [Fact]
    public void CommentsAndCoursesMove()
    {
        var document = TjaDocument.Read(Encoding.UTF8.GetBytes("//by me\nTITLE:a\n\nCOURSE:Oni\nLEVEL:9\n//hard\n\n#START\n1,\n#END\n\nCOURSE:Easy\nLEVEL:2\n#START\n2,\n#END\n"));
        Assert.Equal(["by me"], document.Comments(null));
        Assert.Equal(["hard"], document.Comments(0));
        Assert.Equal("//by you\n//too\n", document.WithComments(null, ["by you", "too"]).ToString()[..15]);
        Assert.Equal(["easy"], document.WithComments(1, ["easy"]).Comments(1));
        var swapped = document.WithSwapped(0, 1);
        Assert.Equal(("Easy", "9", "a"), (swapped.Header(0, "COURSE"), swapped.Header(1, "LEVEL"), swapped.Header(1, "TITLE")));
        Assert.Equal(document.ToString(), swapped.WithSwapped(0, 1).ToString());
        Assert.Equal([("COURSE", "Easy"), ("LEVEL", "2")], document.Headers(1));
        Assert.Equal("P1", document.WithPlayer(1, "P1").Charts[1].Player);
        Assert.Equal("b", document.WithText(document.ToString().Replace("TITLE:a", "TITLE:b")).Header(0, "TITLE"));
    }
}
