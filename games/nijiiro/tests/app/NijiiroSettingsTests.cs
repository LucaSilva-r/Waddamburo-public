using Waddamburo.App.Flow.Cabinet;
using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Page = Waddamburo.App.Home.SettingsPage;

namespace Waddamburo.App.Tests;

public sealed class NijiiroSettingsTests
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
        Assert.Same(Frontends.NijiiroModule.Offers, Frontends.Frontend.For(settings));
        var root = service.Root(settings);
        var pages = root.Rows().Where(row => row.Opens != null).Select(row => row.Opens!().Tag).ToArray();
        Assert.DoesNotContain(Page.Skin, pages);
        Assert.DoesNotContain(Page.GreenVisuals, pages);
        Assert.Equal(!home, pages.Contains(Page.Coin));
        var system = child(root, Page.General);
        var row = Assert.Single(system.Rows(), r => r.Label == Strings.T("service.frontend"));
        Assert.Contains(Strings.T("service.frontend.nijiiro"), row.Value!());
        service.Menu.Open(system, home);
        row.Enter!();
        var choices = service.Menu.Page!.Rows();
        Assert.Contains(choices, r => r.Label == Strings.T("service.frontend.nijiiro") && !r.Selectable);
        Assert.Contains(choices, r => r.Label == Strings.T("service.frontend.waddamburo") && r.Selectable);
    }
}
