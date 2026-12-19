using Waddamburo.Features.DonRoom;

namespace Waddamburo.App.Tests;

public sealed class ShopBrowserTests
{
    [Theory]
    [InlineData("song")]
    [InlineData("kigurumi")]
    [InlineData("head")]
    [InlineData("body")]
    [InlineData("make")]
    [InlineData("puchi")]
    [InlineData("drum")]
    public void MovementAndFirstTapChangeThePreviewBeforeConfirmation(string kind)
    {
        var shop = new ShopBrowser([new ShopTab("Goods", [
            new ShopGood(kind, 1, "First", 1, false),
            new ShopGood(kind, 2, "Second", 1, false),
        ])], wallet: 2);
        shop.Move(1, 0, 5);
        Assert.Equal(2, shop.Current?.Id);
        shop.FocusGood(0);
        Assert.Equal(1, shop.Current?.Id);
        Assert.Null(shop.Asking);
        Assert.True(shop.Choose(0));
        Assert.Equal(shop.Current, shop.Asking?.Good);
    }

    [Fact]
    public void FocusingAGoodAndAnswerDoesNotCommitEitherChoice()
    {
        var shop = new ShopBrowser([new ShopTab("Songs", [
            new ShopGood("song", 1, "First", 100, false),
            new ShopGood("song", 2, "Second", 200, false),
        ])], wallet: 300);
        shop.PickTab(0);
        shop.FocusGood(1);
        Assert.False(shop.OnTabs);
        Assert.Equal(1, shop.Cursor);
        Assert.Null(shop.Asking);
        Assert.True(shop.Choose());
        shop.FocusAnswer(1);
        Assert.Equal(1, shop.Asking!.Value.Answer);
        Assert.Null(shop.Confirm());
        Assert.Equal(300, shop.Wallet);
    }

    [Fact]
    public void AsksBeforeBuyingAndOnlyWhatThePlayerCanAfford()
    {
        var shop = new ShopBrowser([new ShopTab("Puchi", [
            new ShopGood("puchi", 1, "Owned", 500, Owned: true),
            new ShopGood("puchi", 2, "Cheap", 500, false),
            new ShopGood("puchi", 3, "Dear", 900, false),
        ])], wallet: 600);
        Assert.Equal(["Cheap", "Dear", "Owned"], shop.Goods.Select(static good => good.Name)); // not owned first
        Assert.True(shop.Choose());
        Assert.Equal(2, shop.Asking!.Value.Good.Id);
        shop.Move(1, 0, 5); // to "no"
        Assert.Null(shop.Confirm());
        Assert.True(shop.Choose());
        var bought = shop.Confirm();
        Assert.Equal(2, bought!.Id);
        shop.Bought(bought, 100);
        Assert.Equal(100, shop.Wallet);
        Assert.False(shop.Choose()); // owned now
        Assert.False(shop.Choose(1)); // too dear
        Assert.False(shop.Choose(2)); // owned
        shop.Move(0, -1, 5);
        Assert.True(shop.OnTabs);
    }
}
