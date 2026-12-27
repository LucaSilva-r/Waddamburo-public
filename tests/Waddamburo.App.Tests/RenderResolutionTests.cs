using Waddamburo.App.Home;
using Waddamburo.Game.Flow;

namespace Waddamburo.App.Tests;

public sealed class RenderResolutionTests
{
    [Fact]
    public void TheRowGoesFrom360ToTheScreensOwnLines()
    {
        var row = SettingsCatalog.On(SettingsPage.Display, new ArcadeSettings()).Single(row => row.Label == Strings.T("settings.render_resolution"));
        ArcadeSettings step(ArcadeSettings s, int by) => row.Set(s, Math.Clamp(row.Step(row.Get(s), by), row.Minimum, row.Maximum));
        var before = SettingsCatalog.ScreenLines;
        try
        {
            SettingsCatalog.ScreenLines = 1080;
            var settings = new ArcadeSettings();
            Assert.Equal(0, step(settings, 1).RenderHeight);
            var seen = new List<int>();
            for (var press = 0; press < 7; press++) seen.Add((settings = step(settings, -1)).RenderHeight);
            Assert.Equal([900, 720, 540, 480, 360, 360, 360], seen);
            for (var press = 0; press < 5; press++) settings = step(settings, 1);
            Assert.Equal(0, settings.RenderHeight);
            // Saved for a bigger screen: this one's own.
            Assert.Equal(row.Show(new ArcadeSettings()), row.Show(new ArcadeSettings { RenderHeight = 1440 }));
            SettingsCatalog.ScreenLines = 2160;
            Assert.Equal(1440, step(new ArcadeSettings(), -1).RenderHeight);
        }
        finally
        {
            SettingsCatalog.ScreenLines = before;
        }
    }
}
