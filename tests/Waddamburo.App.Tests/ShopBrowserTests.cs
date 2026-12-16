using Waddamburo.Features.DonRoom;

namespace Waddamburo.App.Tests;

public sealed class ShopBrowserTests
{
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
