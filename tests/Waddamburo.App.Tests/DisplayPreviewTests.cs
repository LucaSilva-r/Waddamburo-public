using Waddamburo.App.Flow.Cabinet;
using Waddamburo.App.Home;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Tests;

public sealed class DisplayPreviewTests
{
    private sealed class Clock : TimeProvider
    {
        public int Seconds { get; set; }
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(61, false)]
    [InlineData(2, true)]
    public void BackOrDeadlineCancelsOnlyOnce(int elapsed, bool back)
    {
        var clock = new Clock();
        using var modal = new ModalDialog(null!, "", _ => { }, clock);
        var cancelled = 0;
        modal.OpenTimed("Confirm", 15, seconds => seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ("Revert", () => cancelled++), ("Keep", () => Assert.Fail("Unexpected confirmation")));
        Assert.True(modal.Timed);
        clock.Seconds = elapsed;
        Assert.True(modal.Tick(SdlKeyboardSnapshot.Empty, back));
        Assert.False(modal.Tick(SdlKeyboardSnapshot.Empty, false));
        Assert.False(modal.Timed);
        Assert.Equal(1, cancelled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingsWaitForConfirmationOnlyIfModeChanged(bool keep)
    {
        Action<bool>? decide = null;
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null))
        {
            PreviewDisplay = (proposed, answer) =>
            {
                Assert.True(proposed.Fullscreen);
                decide = answer;
            },
        };
        var root = service.Root(new ArcadeSettings { Home = true });
        service.Menu.Open(root, home: true);
        var display = Assert.Single(root.Rows().Where(row => row.Opens != null).Select(row => row.Opens!()),
            page => Equals(page.Tag, SettingsPage.Display));
        var mode = Assert.Single(display.Rows(), row => row.Label == Strings.T("settings.fullscreen"));
        var initial = mode.Value!();
        mode.Step!(1);
        Assert.Null(decide);
        root.Back!();
        Assert.True(service.IsOpen);
        Assert.NotNull(decide);
        decide(keep);
        Assert.False(service.IsOpen);
        Assert.Equal(keep, mode.Value() != initial);
        decide = null;
        service.Menu.Open(service.Root(new ArcadeSettings { Home = true }), home: true);
        service.Menu.Page!.Back!();
        Assert.Null(decide);
        Assert.False(service.IsOpen);
    }

    [Fact]
    public void RevertingTheModePreservesOtherEdits()
    {
        var original = new ArcadeSettings { Fullscreen = true, ExclusiveFullscreen = true, RefreshRate = 144 };
        var proposed = original with
        {
            Fullscreen = false, ExclusiveFullscreen = false, FullscreenWidth = 1280, FullscreenHeight = 720,
            RefreshRate = 60, Vsync = !original.Vsync,
        };
        Assert.Equal(original with { Vsync = proposed.Vsync }, ServiceMenu.WithMode(proposed, original));
    }
}
