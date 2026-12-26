using Waddamburo.Game.Flow;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroEntryTests
{
    [Fact]
    public void ACardTouchKeepsItsCardUntilTheNextOneStarts()
    {
        var card = new Waddamburo.Game.Scores.ScoreProfile(7, "x");
        var touch = new NijiiroCardTouch();
        touch.Accept(card);
        Assert.Equal(NijiiroConnectStatus.None, touch.Status); // nobody asked for one
        touch.Start();
        touch.Read();
        touch.Accept(card);
        touch.Reject();
        Assert.Equal(NijiiroConnectStatus.Success, touch.Status);
        Assert.Same(card, touch.Card);
        touch.Start();
        Assert.Null(touch.Card);
        touch.Reject();
        Assert.True(touch.Ended);
    }

    [Fact]
    public void AGuestChoosesAmongOutfitsOfTheirStyles()
    {
        var catalog = Waddamburo.Skins.Nijiiro.Lua.NijiiroCatalogData.Empty with
        {
            GuestCostumes = [("head", 4, [true, false, false, true]), ("body", 7, [false, false, true, true]), ("face", 14, [false, false, true, true])],
        };
        int[][] outfits = catalog.GuestPresets(new Random(1));
        Assert.Equal([[0, 4, 0, 0, 0], [0, 0, 0, 0, 0], [0, 0, 7, 0, 14], [0, 4, 7, 0, 14]], outfits);
        var look = Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.DefaultLook with { Presets = outfits };
        Assert.Equal([0, 4, 7, 14, 0], Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.Preset(look, 4)!.Costume);
        Assert.Equal([0, 0, 0, 0, 0], Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.Preset(look, 0)!.Costume);
    }

    [Fact]
    public void TheCreditsForTwoCountWhatTheFirstPlayerPaid()
    {
        var bank = new CoinBank(new ArcadeSettings { CreditsOnePlayer = 1, CreditsTwoPlayers = 3 });
        Assert.Equal(3, bank.MissingForPair(0));
        bank.ServiceCredit();
        Assert.Equal(2, bank.MissingForPair(0));
        Assert.True(bank.TryJoin(0));
        Assert.Equal(2, bank.MissingForPair(1));
        Assert.Equal(0, bank.MissingForPair(2));
    }
}
