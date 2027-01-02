using Waddamburo.App.Flow.Cabinet;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Tests;

public sealed class CabinetTouchTests
{
    private const ulong Second = 1_000_000_000;

    // The row is centred, and holds only what does something on that screen.
    [Fact]
    public void ButtonsFollowTheScreen()
    {
        static TouchIcon?[] icons(CabinetTouch.State state) => [.. CabinetTouch.Buttons(state).Select(static button => button.Icon)];
        Assert.Equal([TouchIcon.Coin, TouchIcon.Card1, TouchIcon.Card2], icons(new(true, true, true)));
        Assert.Equal([TouchIcon.Coin], icons(new(true, false, false))); // song select
        Assert.Equal([TouchIcon.Card2], icons(new(false, false, true))); // free play, one card
        Assert.Empty(icons(default)); // a song, the results
        foreach (var state in (CabinetTouch.State[])[new(true, true, true), new(true, true, false), new(true, false, false)])
        {
            var row = CabinetTouch.Buttons(state);
            Assert.Equal(1, row[0].X + row[^1].X + row[^1].Width, .01f);
            Assert.All(row.Zip(row.Skip(1)), static pair => Assert.True(pair.First.X + pair.First.Width <= pair.Second.X));
        }
    }

    [Fact]
    public void ControlsShowAfterATouchAndGoAgain()
    {
        var touch = new TouchPresence(shown: true) { OnlyTouched = true };
        Assert.False(touch.Shown(0)); // a phone in arcade mode starts clean
        touch.Touch(5 * Second);
        Assert.True(touch.Shown(14 * Second));
        Assert.False(touch.Shown(15 * Second));
        touch.Holds = true; // a song
        Assert.True(touch.Shown(100 * Second));
        touch.Dismiss(); // keys
        Assert.False(touch.Shown(100 * Second));
    }

    [Fact]
    public void HomeControlsStayUntilKeysPlay()
    {
        var touch = new TouchPresence(shown: true);
        Assert.True(touch.Shown(100 * Second));
        touch.Dismiss();
        Assert.False(touch.Shown(100 * Second));
        touch.Touch(0);
        Assert.True(touch.Shown(100 * Second));
    }

    [Theory]
    [InlineData(.02f, .5f, .4f, true)]
    [InlineData(.02f, .5f, 2f, false)] // a slow drag
    [InlineData(.3f, .9f, .4f, false)] // not from the top
    [InlineData(.02f, .25f, .4f, false)] // too short
    [InlineData(.02f, .5f, .4f, false, .5f)] // sideways
    public void SwipeDownFromTheTop(float from, float to, float seconds, bool swiped, float across = 0)
    {
        var swipe = new TopSwipe();
        swipe.Down(7, .4f, from, 0);
        var at = (ulong)(seconds * Second);
        Assert.False(swipe.Move(7, .4f, from + .05f, at / 2, 16f / 9));
        Assert.Equal(swiped, swipe.Move(7, .4f + across, to, at, 16f / 9));
        if (swiped)
            Assert.False(swipe.Move(7, .4f, 1, at, 16f / 9)); // once
    }
}
