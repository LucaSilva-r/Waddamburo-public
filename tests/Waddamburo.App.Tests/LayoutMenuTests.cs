using Waddamburo.App.Home;

namespace Waddamburo.App.Tests;

public sealed class LayoutMenuTests
{
    [Fact]
    public void BuiltInLayoutAppliesDirectlyBelowStock()
    {
        var menu = new HomeMenu(() => new(), _ => { }, () => { }, _ => { });
        menu.Open(gameplay: true, layout: true);
        menu.Pick(2);
        Assert.Equal(HomeMenuAction.UseLayout, menu.Pick(1));
        Assert.Equal(Gameplay.PlayerLayouts.FourThree, menu.LayoutName);
        Assert.False(menu.IsOpen);
    }

    [Theory]
    [InlineData(false, "modcharts/layouts/")]
    [InlineData(true, "modcharts/layouts-2p/")]
    public void EmptyLayoutMenuShowsTheMatchingImportFolderOnMobile(bool two, string folder)
    {
        var original = HomeMenu.TwoPlayerLayouts;
        try
        {
            HomeMenu.TwoPlayerLayouts = () => two;
            var menu = new HomeMenu(() => new(), _ => { }, () => { }, _ => { });
            menu.Open(gameplay: true, layout: true);
            menu.Pick(2);
            if (Waddamburo.Platform.Sdl.PlatformInfo.IsMobile)
                Assert.Contains(folder, menu.Message);
            else
                Assert.Null(menu.Message);
        }
        finally { HomeMenu.TwoPlayerLayouts = original; }
    }

    [Fact]
    public void LargeLayoutCollectionsUseTheScrollableList()
    {
        var original = HomeMenu.LayoutNames;
        try
        {
            HomeMenu.LayoutNames = () => [.. Enumerable.Range(1, 25).Select(n => $"sync/desktop/Layout {n}")];
            var menu = new HomeMenu(() => new(), _ => { }, () => { }, _ => { });
            menu.Open(gameplay: true, layout: true);
            Assert.False(menu.ScrollLayouts);
            menu.Pick(2);
            Assert.True(menu.ScrollLayouts);
            Assert.Equal(HomeMenuAction.UseLayout, menu.Pick(26));
            Assert.Equal("sync/desktop/Layout 25", menu.LayoutName);
        }
        finally { HomeMenu.LayoutNames = original; }
    }

    [Fact]
    public void SyncedLayoutAppliesWithoutEditOrDeleteActions()
    {
        var original = HomeMenu.LayoutNames;
        try
        {
            HomeMenu.LayoutNames = () => ["sync/desktop/Example"];
            var menu = new HomeMenu(() => new(), _ => { }, () => { }, _ => { });
            menu.Open(gameplay: true, layout: true);
            menu.Pick(2);
            Assert.Contains("Example", menu.Rows[2]);
            Assert.DoesNotContain("desktop", menu.Rows[2]);
            Assert.Equal(HomeMenuAction.UseLayout, menu.Pick(2));
            Assert.Equal("sync/desktop/Example", menu.LayoutName);
        }
        finally { HomeMenu.LayoutNames = original; }
    }

    [Theory]
    [InlineData(0, "UseLayout")]
    [InlineData(1, "EditLayout")]
    [InlineData(2, "RemoveLayout")]
    public void SavedLayoutOpensActionsBeforeChangingAnything(int row, string expected)
    {
        var original = HomeMenu.LayoutNames;
        try
        {
            HomeMenu.LayoutNames = () => ["Example"];
            var menu = new HomeMenu(() => new(), _ => { }, () => { }, _ => { });
            menu.Open(gameplay: true, layout: true);
            Assert.Equal(HomeMenuAction.None, menu.Pick(2));
            var list = menu.PageIdentity;
            Assert.Equal(HomeMenuAction.None, menu.Pick(2));
            Assert.NotSame(list, menu.PageIdentity);
            Assert.True(menu.IsOpen);
            var action = menu.Pick(row);
            if (row == 2)
            {
                Assert.Equal(HomeMenuAction.None, action);
                Assert.Equal(1, menu.Selection);
                Assert.Equal(HomeMenuAction.None, menu.Back());
                Assert.Equal(row, menu.Selection);
                Assert.Equal(HomeMenuAction.None, menu.Pick(row));
                action = menu.Pick(0);
            }
            Assert.Equal(expected, action.ToString());
            Assert.Equal("Example", menu.LayoutName);
        }
        finally { HomeMenu.LayoutNames = original; }
    }
}
