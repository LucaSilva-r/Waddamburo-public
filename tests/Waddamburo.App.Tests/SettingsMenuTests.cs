using System.Text.Json.Nodes;
using Waddamburo.App.Flow.Cabinet;
using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Page = Waddamburo.App.Home.SettingsPage;

namespace Waddamburo.App.Tests;

public sealed class SettingsMenuTests
{
    private static OverlayPage child(OverlayPage parent, Page page) =>
        Assert.Single(parent.Rows().Where(row => row.Opens != null).Select(row => row.Opens!()), p => Equals(p.Tag, page));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NijiiroHasItsOwnFrontendAndRespectsCabinetMode(bool home)
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null)) { SwitchMode = _ => { } };
        var settings = new ArcadeSettings { Frontend = FrontendKind.Nijiiro, Home = home, SkinFolder = "fixture" };
        Assert.Same(Frontends.Frontend.Nijiiro, Frontends.Frontend.For(settings));
        var root = service.Root(settings);
        var pages = root.Rows().Where(row => row.Opens != null).Select(row => row.Opens!().Tag).ToArray();
        Assert.DoesNotContain(Page.Skin, pages);
        Assert.DoesNotContain(Page.GreenVisuals, pages);
        Assert.Equal(!home, pages.Contains(Page.Coin));
        var system = child(root, Page.System);
        var row = Assert.Single(system.Rows(), r => r.Label == Strings.T("service.frontend"));
        Assert.Contains(Strings.T("service.frontend.nijiiro"), row.Value!());
        service.Menu.Open(system, home);
        row.Enter!();
        var choices = service.Menu.Page!.Rows();
        Assert.Contains(choices, r => r.Label == Strings.T("service.frontend.nijiiro") && !r.Selectable);
        Assert.Contains(choices, r => r.Label == Strings.T("service.frontend.waddamburo") && r.Selectable);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void CategoriesKeepFrontendAndModeSpecificOptions(bool native, bool home)
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null));
        var settings = new ArcadeSettings { WaddamburoFrontend = native, Home = home };
        var root = service.Root(settings, openDevices: () => { });
        var game = child(root, Page.Game);
        var controls = child(root, Page.Drums);
        var display = child(root, Page.Display);
        var network = child(root, Page.Network);
        var general = child(root, Page.General);
        var performance = child(display, Page.Performance);
        var sections = root.Rows().Where(row => row.Opens != null).Select(row => row.Opens!().Tag).ToArray();
        Assert.Equal(Page.General, sections[0]);
        Assert.Equal(native, sections.Contains(Page.Skin));
        Assert.Equal(!native, sections.Contains(Page.GreenVisuals));
        Assert.Equal(!home, sections.Contains(Page.Coin));
        Assert.Equal(!home, sections.Contains(Page.Bookkeeping));
        Assert.Contains(general.Rows(), r => r.Label == Strings.T("settings.language"));
        Assert.Contains(controls.Rows(), r => r.Label == Strings.T("settings.drum_debounce"));
        Assert.Equal(home, network.Rows().Any(r => r.Label == Strings.T("sync.devices")));
        Assert.Contains(network.Rows(), r => r.Label == Strings.T("settings.upload_custom_songs"));
        Assert.Contains(performance.Rows(), r => r.Label == Strings.T("settings.performance_overlay"));
        Assert.Equal(home, performance.Rows().Any(r => r.Label == Strings.T("settings.benchmark")));
        Assert.Equal(7, child(game, Page.Video).Rows().Count(r => r.Step != null));
        Assert.Equal(8, child(game, Page.Lyrics).Rows().Count(r => r.Step != null));
        if (!native)
        {
            var visuals = child(root, Page.GreenVisuals);
            Assert.Equal(4, child(game, Page.SongSelect).Rows().Count(r => r.Step != null));
            Assert.Equal(29, new[] { Page.Stage, Page.Lane, Page.Hud }.Sum(p => child(visuals, p).Rows().Count(r => r.Step != null)));
        }
        if (!home)
            Assert.NotEmpty(child(child(root, Page.Coin), Page.Cards).Rows());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SidebarKeepsNestedPagesAndShowsLayoutOnceInGeneral(bool native)
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null))
        {
            Skin = new SkinSettings("Test", SkinOption.Parse(JsonNode.Parse("""
                [{"key":"settingsLayout","label":"Layout","type":"choice","choices":["sidebar","pages"],"default":"sidebar"}]
                """)), null),
        };
        var arcade = service.Root(new ArcadeSettings { Home = false });
        Assert.DoesNotContain(child(arcade, Page.General).Rows(), r => r.Label == "Layout");
        var root = service.Root(new ArcadeSettings { WaddamburoFrontend = native, Home = true });
        var sidebar = OverlayMenu.Flatten(root);
        var rows = sidebar.Rows();
        Assert.Contains(child(root, Page.General).Rows(), r => r.Label == "Layout");
        var layout = Assert.Single(rows, r => r.Label == "Layout");
        layout.Step!(1);
        Assert.Equal("pages", service.Skin.Get("settingsLayout")!.GetValue<string>());
        Assert.Single(child(root, Page.General).Rows(), r => r.Label == "Layout").Step!(-1);
        Assert.Equal("sidebar", service.Skin.Get("settingsLayout")!.GetValue<string>());
        Assert.Equal(2, rows.Count(r => r.Clear != null));
        Assert.DoesNotContain(rows, r => r.Label == Strings.T("service.video_scaling"));
        var video = child(sidebar, Page.Video);
        Assert.Contains(video.Rows(), r => r.Label == Strings.T("service.video_scaling"));
        service.Menu.Open(sidebar, true);
        Assert.Single(rows, r => r.Label == Strings.T("service.lyrics")).Enter!();
        Assert.NotNull(service.LyricsPreview);
        service.Menu.Pop();
        Assert.Same(sidebar, service.Menu.Page);
    }
}
