using Waddamburo.App.Home;
using Waddamburo.Platform.Sdl;
using static Waddamburo.App.Home.MenuFocus;

namespace Waddamburo.App.Tests;

public sealed class MenuFocusTests
{
    // As the leaderboard: the lists and Back, the difficulties (Oni current), two plays (the first has a link).
    private static readonly Line[] Board = [new(4, 1), new(4, 3), new(2), new(1)];

    [Fact]
    public void TheRimsWalkEveryStopBothWays()
    {
        var stops = Board.SelectMany(static (line, at) => Enumerable.Range(0, line.Count).Select(index => new Stop(at, index))).ToArray();
        for (var i = 0; i < stops.Length; i++)
        {
            Assert.Equal(stops[Math.Min(i + 1, stops.Length - 1)], Move(Board, stops[i], FocusMove.Next));
            Assert.Equal(stops[Math.Max(i - 1, 0)], Move(Board, stops[i], FocusMove.Previous));
        }
    }

    [Theory]
    [InlineData(0, 1, "Right", 0, 2)] // Left and Right stay in the line
    [InlineData(0, 0, "Left", 0, 0)]
    [InlineData(0, 3, "Right", 0, 3)]
    [InlineData(2, 0, "Right", 2, 1)]
    [InlineData(2, 1, "Up", 1, 3)] // Up and Down land on the line's current stop
    [InlineData(1, 0, "Up", 0, 1)]
    [InlineData(2, 1, "Down", 3, 0)]
    [InlineData(3, 0, "Down", 3, 0)]
    [InlineData(9, 0, "Up", 3, 0)] // the list got shorter
    public void TheArrowsMoveByLine(int line, int index, string move, int toLine, int toIndex) =>
        Assert.Equal(new Stop(toLine, toIndex), Move(Board, new(line, index), Enum.Parse<FocusMove>(move)));

    // As TaikOnline's costumes: tabs that show their page (Head), the sets, 8 items five wide with the worn one third.
    private static readonly Line[] Room = [new(6, 1, Keeps: true), new(3, 0), new(8, 2, Columns: 5, Keeps: true)];

    [Theory]
    [InlineData(2, 1, "Down", 2, 6)] // by row inside the grid
    [InlineData(2, 4, "Down", 2, 7)] // the last row is short
    [InlineData(2, 5, "Down", 2, 5)] // no row below
    [InlineData(2, 6, "Up", 2, 1)]
    [InlineData(2, 4, "Right", 2, 5)] // runs on into the next row
    [InlineData(2, 4, "Up", 1, 0)] // out of it from its first row
    [InlineData(2, 0, "Previous", 1, 2)]
    [InlineData(1, 1, "Down", 2, 2)] // into it on the worn item, whichever way
    [InlineData(1, 2, "Next", 2, 2)]
    [InlineData(1, 0, "Previous", 0, 1)] // back onto the page shown
    public void AGridMovesByRow(int line, int index, string move, int toLine, int toIndex) =>
        Assert.Equal(new Stop(toLine, toIndex), Move(Room, new(line, index), Enum.Parse<FocusMove>(move)));

    [Fact]
    public void EmptyLinesArePassedOver() =>
        Assert.Equal(new Stop(2, 0), Move([new(1), new(0), new(1)], new(0, 0), FocusMove.Down));

    [Fact]
    public void AnArrowIsOneStepThoughItAlsoHitsARim()
    {
        SdlKeyboardSnapshot keys(params SdlKeyboardKey[] pressed) => new(pressed, [], TimeSpan.Zero);
        Assert.Equal(FocusMove.Left, Read(keys(SdlKeyboardKey.Left, SdlInputBindings.Pads[0])));
        Assert.Equal(FocusMove.Down, Read(keys(SdlKeyboardKey.Down, SdlInputBindings.Pads[7])));
        Assert.Equal(FocusMove.Previous, Read(keys(SdlInputBindings.Pads[4])));
        Assert.Equal(FocusMove.None, Read(keys(SdlInputBindings.Pads[1])));
    }

    [Fact]
    public void AStepSoundsKaAndTheCentreDon()
    {
        static SdlKeyboardSnapshot keys(params SdlKeyboardKey[] pressed) => new(pressed, [], TimeSpan.Zero);
        Assert.False(Sound(keys(SdlKeyboardKey.Left)));
        Assert.False(Sound(keys(SdlInputBindings.Pads[3])));
        Assert.True(Sound(keys(SdlInputBindings.Pads[1])));
        Assert.True(Sound(keys(SdlKeyboardKey.Enter)));
        Assert.Null(Sound(keys(SdlKeyboardKey.Escape)));
    }
}
