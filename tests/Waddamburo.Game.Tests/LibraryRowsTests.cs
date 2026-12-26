using Waddamburo.Game.Library;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Tests;

public sealed class LibraryRowsTests
{
    private static LibraryNode folder(string name, params LibraryNode[] nodes)
    {
        var node = new LibraryNode(LibraryNodeKind.Folder, name);
        node.Children.AddRange(nodes);
        return node;
    }

    private static LibraryNode chart(string name) => new(LibraryNodeKind.Chart, name) { Stars = 7 };

    [Fact]
    public void AChartsSectionsGoWithTheSongUnderTheCursor()
    {
        var song = new LibraryNode(LibraryNodeKind.Song, "Battle");
        song.Children.AddRange([chart("Easy"), chart("Oni")]);
        var rows = new LibraryRows([song, new LibraryNode(LibraryNodeKind.Song, "Plain")])
            { ChartSections = node => node.Title == "Oni" ? "1,2,0" : null };
        var movie = FreeMovies.Load("song_select/song_select");
        rows.Publish(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("chart.sections", 0).Kind);
        Assert.Equal("1,2,0", movie.ProvidedItem("chart.sections", 1).AsString());
        Assert.Null(rows.Select(1));
        rows.Publish(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("chart.sections", 1).Kind);
    }

    [Fact]
    public void SongBadgesAreIndependentOfDanRankAndClearedWithTheirRow()
    {
        var song = new LibraryNode(LibraryNodeKind.Song, "Badges")
        {
            SongIcons = "time_new,officialcup", SongRank = 10, BranchCourses = 20,
        };
        var rows = new LibraryRows([song, new LibraryNode(LibraryNodeKind.Song, "Plain") { SongRank = 11 }]);
        Assert.Null(rows.Window(0, 2));
        var movie = FreeMovies.Load("song_select/song_select");
        rows.Publish(movie);
        Assert.Equal("time_new,officialcup", movie.ProvidedItem("row.icons", 0).AsString());
        Assert.Equal(10d, movie.ProvidedItem("row.songRank", 0).AsNumber());
        Assert.Equal(20d, movie.ProvidedItem("row.branches", 0).AsNumber());
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.rank", 0).Kind);
        string[] fields = ["row.icons", "row.songRank", "row.branches"];
        foreach (var field in fields)
            Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem(field, 1).Kind);
        rows.Forget(movie);
        foreach (var field in fields)
            Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem(field, 0).Kind);
    }

    [Fact]
    public void RefillGivesAClosedFolderOtherRowsUnderTheSameCursor()
    {
        static LibraryNode song(string title) => new(LibraryNodeKind.Song, title);
        var picks = new LibraryNode(LibraryNodeKind.Folder, "By difficulty");
        var rows = new LibraryRows([song("First"), picks]);
        rows.Select(1);
        Assert.NotNull(rows.Open(1)); // nothing picked yet

        Assert.Null(rows.Refill(picks, 2, static children => children.AddRange([song("A"), song("B")])));
        Assert.Equal(2, picks.Count);
        Assert.Null(rows.Open(1));
        Assert.Equal(["First", "By difficulty", "A", "B"], rows.Rows.Select(static row => row.Node.Title));
        Assert.NotNull(rows.Refill(picks, 0, static _ => { })); // open: its rows are shown

        Assert.Null(rows.Close(1));
        Assert.Null(rows.Refill(picks, 1, static children => children.Add(song("C"))));
        Assert.Null(rows.Open(1));
        Assert.Equal(["First", "By difficulty", "C"], rows.Rows.Select(static row => row.Node.Title));
        Assert.Same(picks, rows.Selected);
    }

    [Fact]
    public void CourseCrownsAreScopedToTheDrumAndPublishedWindow()
    {
        var rows = new LibraryRows([new LibraryNode(LibraryNodeKind.Song, "A"), new LibraryNode(LibraryNodeKind.Song, "B")])
        {
            CourseCrowns = (_, side) => side == 0 ? "clear,,,," : ",fullCombo,,,",
        };
        var movie = FreeMovies.Load("song_select/song_select");
        Assert.Null(rows.Window(0, 1));
        rows.Publish(movie);
        Assert.Equal("clear,,,,", movie.ProvidedItem("row.crowns", 0, 1).AsString());
        Assert.Equal(",fullCombo,,,", movie.ProvidedItem("row.crowns", 0, 2).AsString());
        Assert.Null(rows.Window(1, 1));
        rows.Publish(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.crowns", 0, 2).Kind);
        rows.Forget(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.crowns", 1, 1).Kind);
    }

    [Fact]
    public void FoldersOpenInPlaceAndTheCursorStaysOnItsNode()
    {
        var rows = new LibraryRows([folder("Green", folder("六段", chart("a"), chart("b"))), folder("Blue")]);
        Assert.Equal(["Green", "Blue"], rows.Rows.Select(static row => row.Node.Title));
        Assert.Null(rows.Open(0));
        Assert.Null(rows.Open(1));
        Assert.Equal([("Green", 0), ("六段", 1), ("a", 2), ("b", 2), ("Blue", 0)], rows.Rows.Select(static row => (row.Node.Title, row.Depth)));
        Assert.Null(rows.Select(4));
        Assert.Null(rows.Close(1)); // the course closes under the cursor: it stays on Blue
        Assert.Equal("Blue", rows.Selected?.Title);
        Assert.Equal(2, rows.Cursor);
        Assert.NotNull(rows.Open(2)); // Blue holds nothing
        Assert.NotNull(rows.Select(9));
    }

    [Fact]
    public void OneFolderOpenAtATimeClosesTheOthersButNotTheOnesAbove()
    {
        var rows = new LibraryRows([folder("Namco", folder("Anime", chart("a")), folder("Pop", chart("b"))), folder("Osu", chart("c"))], oneOpen: true);
        Assert.Null(rows.Open(0));
        Assert.Null(rows.Open(1)); // Anime, inside Namco: Namco stays open
        Assert.False(rows.TakeClosedOthers());
        Assert.Equal(["Namco", "Anime", "a", "Pop", "Osu"], rows.Rows.Select(static row => row.Node.Title));
        Assert.Equal(2, rows.Depth);
        Assert.Null(rows.Open(3)); // Pop: Anime closes
        Assert.True(rows.TakeClosedOthers());
        Assert.Equal(["Namco", "Anime", "Pop", "b", "Osu"], rows.Rows.Select(static row => row.Node.Title));
        Assert.Null(rows.Open(4)); // Osu: Namco and Pop close
        Assert.Equal(["Namco", "Osu", "c"], rows.Rows.Select(static row => row.Node.Title));
        Assert.Null(rows.Select(0)); // Namco, beside the open Osu
        Assert.Equal(1, rows.OpenSibling());
        Assert.Null(rows.Select(2));
        Assert.Equal(-1, rows.OpenSibling()); // inside Osu: nothing open beside "c"
        Assert.Equal(1, rows.Depth);
    }

    [Fact]
    public void OnlyTheWindowIsPublishedAndRowsThatLeaveItAreDropped()
    {
        var rows = new LibraryRows([folder("A"), folder("B"), folder("C")]);
        var movie = FreeMovies.Load("song_select/song_select");
        Assert.Null(rows.Window(0, 2));
        rows.Publish(movie);
        Assert.Equal(3d, movie.Provided("rows.count").AsNumber());
        Assert.Equal("A", movie.ProvidedItem("row.title", 0).AsString());
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.title", 2).Kind);
        Assert.Null(rows.Window(1, 2));
        rows.Publish(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.title", 0).Kind);
        Assert.Equal("C", movie.ProvidedItem("row.title", 2).AsString());
    }

    [Fact]
    public void RowSupportIsPublishedInWindowAndClearedOutside()
    {
        var rows = new LibraryRows([chart("a"), chart("b")])
        {
            Support = node => node.Title == "a" ? "0,3,3,2" : null,
        };
        var movie = FreeMovies.Load("song_select/song_select");
        Assert.Null(rows.Window(0, 2));
        rows.Publish(movie);
        Assert.Equal("0,3,3,2", movie.ProvidedItem("row.support", 0).AsString());
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.support", 1).Kind);
        Assert.Null(rows.Window(1, 1));
        rows.Publish(movie);
        Assert.Equal(LumenHostValueKind.Undefined, movie.ProvidedItem("row.support", 0).Kind);
    }
}
