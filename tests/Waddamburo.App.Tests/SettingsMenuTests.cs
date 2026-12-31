using Waddamburo.App.Flow.Cabinet;
using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Page = Waddamburo.App.Home.SettingsPage;

namespace Waddamburo.App.Tests;

public sealed partial class SettingsMenuTests
{
    private static OverlayPage child(OverlayPage parent, Page page) =>
        Assert.Single(parent.Rows().Where(row => row.Opens != null).Select(row => row.Opens!()), p => Equals(p.Tag, page));

    [Fact]
    public void TjaFoldersAddUp()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-tja-folders-").FullName;
        try
        {
            string at(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            string standard = at("custom_songs"), ese = at("ESE"), mine = at("Mine"), inside = at("ESE/Pop"), alike = at("ESE 2");
            var warned = 0;
            ArcadeSettings add(ArcadeSettings settings, string folder) => HomeControls.AddTjaFolder(settings, folder, standard, _ => warned++);

            // The standard folder counts once it has songs.
            Assert.Equal([ese], add(new(), ese).TjaFolders(standard));
            File.WriteAllText(Path.Combine(at("custom_songs/Pop"), "a.tja"), "");
            var two = add(new(), ese);
            Assert.Equal([standard, ese], two.TjaFolders(standard));
            Assert.Equal([standard, ese, mine, alike], add(add(two, mine), alike).TjaFolders(standard));
            Assert.Equal(0, warned);
            Assert.Equal(two, add(add(two, ese + Path.DirectorySeparatorChar), inside));
            Assert.Equal(2, warned);
            Assert.Equal([standard], new ArcadeSettings().TjaFolders(standard));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Both drums' card and its key, in either mode; a number shows its last four digits only.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BanapassCardsAreSetUpInControls(bool home)
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null));
        var settings = new ArcadeSettings { Home = home, Card2P = "12345678901234567890" };
        settings = settings with { Buttons = settings.Buttons.With(10, "f5").With(11, "f6") };
        var controls = child(service.Root(settings), Page.Drums);
        var values = child(controls, Page.BanapassCards).Rows().Where(static row => row.Selectable && row.Value is not null).Select(static row => row.Value!()).ToArray();
        Assert.Equal(5, values.Length); // the device, then number and key twice
        Assert.Contains("F5", values[2], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("**** 7890", values[3]);
        Assert.Contains("F6", values[4], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(child(controls, Page.Buttons).Rows(), static row => row.Label.Contains("Card", StringComparison.Ordinal));
    }

    [Fact]
    public void CategoriesKeepWaddamburosOptions() => checkCategories(native: true, home: true);

    private static void checkCategories(bool native, bool home)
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
        Assert.Equal(!native, sections.Contains(Page.Visuals));
        Assert.Equal(!home, sections.Contains(Page.Coin));
        Assert.Equal(!home, sections.Contains(Page.Bookkeeping));
        Assert.Contains(general.Rows(), r => r.Label == Strings.T("settings.language"));
        Assert.Contains(controls.Rows(), r => r.Label == Strings.T("settings.drum_debounce"));
        Assert.Equal(home, network.Rows().Any(r => r.Label == Strings.T("sync.devices")));
        Assert.Contains(network.Rows(), r => r.Label == Strings.T("settings.upload_custom_songs"));
        Assert.Contains(performance.Rows(), r => r.Label == Strings.T("settings.performance_overlay"));
        Assert.Equal(home, performance.Rows().Any(r => r.Label == Strings.T("settings.benchmark")));
        Assert.Contains(general.Rows(), r => r.Label == Strings.T("service.version"));
        Assert.Contains(game.Rows(), r => r.Label == Strings.T("settings.audio_offset"));
        Assert.Equal(home ? 8 : 10, sections.Count(section => !Equals(section, Page.Developer)));
        var songVisuals = native ? game : child(root, Page.Visuals);
        Assert.Equal(7, child(songVisuals, Page.Video).Rows().Count(r => r.Step != null));
        Assert.Equal(8, child(songVisuals, Page.Lyrics).Rows().Count(r => r.Step != null));
        if (!native)
        {
            var visuals = child(root, Page.Visuals);
            Assert.Equal(3, child(game, Page.SongSelect).Rows().Count(r => r.Step != null));
            Assert.Equal(29, new[] { Page.Stage, Page.Lane, Page.Hud }.Sum(p => child(visuals, p).Rows().Count(r => r.Step != null)));
        }
        if (!home)
            Assert.NotEmpty(child(child(root, Page.Coin), Page.Cards).Rows());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SidebarKeepsNestedPages(bool native)
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null));
        var root = service.Root(new ArcadeSettings { WaddamburoFrontend = native, Home = true });
        var sidebar = OverlayMenu.Flatten(root);
        var rows = sidebar.Rows();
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

    /// <summary>The field typed in stays a line clear of a phone's keyboard, and never goes over the page's title.</summary>
    [Theory]
    [InlineData(300, 200, 0)]
    [InlineData(300, 285, 24)]
    [InlineData(300, 600, 339)]
    [InlineData(100, 285, 90)]
    public void AFieldStaysAboveTheKeyboard(float keyboard, float row, float lift) =>
        Assert.Equal(lift, OverlayMenu.LiftOver(keyboard, row, first: 195, line: 39));
}
