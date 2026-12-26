using Waddamburo.App.Frontends;
using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Lua;
using Waddamburo.Platform.Sdl;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroEntryTests
{
    [Fact]
    public void OnlyTheOutlinedEntryRowHasASeparateFill()
    {
        const string row = "panel/row/text_message_instance/text_credit";
        Assert.Equal(row, NijiiroLuaScreen.CreditFillPath("panel/row/text_message_instance_2/text_credit"));
        Assert.Null(NijiiroLuaScreen.CreditFillPath(row));
        Assert.Null(NijiiroLuaScreen.CreditFillPath("counter/text_credit_instance/text_credit"));
    }

    [Fact]
    public void EntryRowsShowRemainingCostForEachPartySize()
    {
        var words = new Dictionary<string, string>
        {
            ["credit_freeplay"] = "free", ["credit_start"] = "start", ["credit_rest"] = "need %s",
        };
        var bank = new CoinBank(new ArcadeSettings { CreditsOnePlayer = 1, CreditsTwoPlayers = 3 });
        Assert.Equal("free", NijiiroLuaScreen.CreditPrompt(words, null, 1, 0));
        Assert.Equal("need 1", NijiiroLuaScreen.CreditPrompt(words, bank, 1, 0));
        bank.InsertCoin();
        Assert.Equal("start", NijiiroLuaScreen.CreditPrompt(words, bank, 1, 0));
        Assert.Equal("need 2", NijiiroLuaScreen.CreditPrompt(words, bank, 2, 0));
        Assert.True(bank.TryJoin(0));
        Assert.Equal("need 2", NijiiroLuaScreen.CreditPrompt(words, bank, 2, 1));
        bank.InsertCoin();
        bank.InsertCoin();
        bank.InsertCoin();
        Assert.Equal("start", NijiiroLuaScreen.CreditPrompt(words, bank, 2, 1));
    }

    [Fact]
    public void JoiningOnTheRightFirstChargesTheSoloPriceOnce()
    {
        var coins = new CoinBank(new ArcadeSettings { CreditsOnePlayer = 2, CreditsTwoPlayers = 3 });
        var lua = new LuaState();
        var manager = new LuaTable();
        var joined = new List<int>();
        LuaTable[] players = [new(), new()];
        NijiiroLuaScreen.BindCredits(manager, players, coins, joined.Add);
        LuaValue join(int side) => lua.Call(manager["Entry"], side, 1)[0];

        Assert.Equal(LuaValue.False, lua.Call(manager["IsFreePlay"])[0]);
        Assert.Equal(2, manager["GameCost1"].Number);
        Assert.Equal(3, manager["GameCost2"].Number);
        coins.InsertCoin();
        Assert.Equal(LuaValue.False, join(1));
        Assert.Empty(joined);
        coins.InsertCoin();
        coins.InsertCoin();
        Assert.Equal(LuaValue.True, join(1));
        Assert.Equal(LuaValue.False, join(1));
        Assert.Equal(1, lua.Call(manager["GetNowCoin"])[0].Number);
        Assert.Equal(LuaValue.True, join(0));
        Assert.Equal(0, coins.Credits);
        Assert.Equal([1, 0], joined);
    }

    [Fact]
    public void ACardTakesItsDrumUnpaidAndTheNextCreditPaysForIt()
    {
        var coins = new CoinBank(new ArcadeSettings { CreditsOnePlayer = 1, CreditsTwoPlayers = 2 });
        var lua = new LuaState();
        var manager = new LuaTable();
        var claimed = new List<int>();
        LuaTable[] players = [new(), new()];
        NijiiroLuaScreen.BindCredits(manager, players, coins, static _ => { }, claimed.Add);
        bool enter(int side, int type) => lua.Call(manager["Entry"], side, type)[0].IsTruthy;

        // What the script read before stays: it compares that with the entry's outcome (Don-chan's jump in, his shout).
        var before = players[0];
        Assert.True(enter(0, 2));
        Assert.NotEqual(2, before["user_type"].IsNumber ? before["user_type"].Number : 0);
        Assert.False(players[0]["is_use_credit"].IsTruthy);
        Assert.False(enter(0, 1)); // still no credit
        coins.InsertCoin();
        Assert.True(enter(0, 1));
        Assert.Equal(2, players[0]["user_type"].Number); // paid, and still the card's
        Assert.True(players[0]["is_use_credit"].IsTruthy);
        Assert.False(enter(0, 2)); // a card's drum takes no other

        // A paid guest's drum takes a card for nothing.
        coins.InsertCoin();
        Assert.True(enter(1, 1));
        Assert.True(enter(1, 2));
        Assert.Equal(0, coins.Credits);
        Assert.Equal(2, players[1]["user_type"].Number);
        Assert.Equal([0, 1], claimed);
    }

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

    [Theory]
    [InlineData(0, SdlKeyboardKey.F, SdlKeyboardKey.X)]
    [InlineData(1, SdlKeyboardKey.C, SdlKeyboardKey.J)]
    public void OnlyTheOpeningDrumCanConfirmTheGuest(int side, SdlKeyboardKey confirm, SdlKeyboardKey other)
    {
        using var picker = new AccountPicker(null!, "", null, new AvatarCache(null, "", null));
        var picks = 0;
        picker.Open(_ => picks++, side);
        picker.Tick(new SdlKeyboardSnapshot([other]));
        Assert.True(picker.IsOpen);
        picker.Tick(new SdlKeyboardSnapshot([confirm]));
        Assert.False(picker.IsOpen);
        Assert.Equal(1, picks);
    }

    [Fact]
    public void FinalizingEntryKeepsTheCreditedPlayerAndRemembersTheirDrum()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        var left = new LuaTable { ["user_type"] = 2, ["is_use_credit"] = false };
        var right = new LuaTable { ["user_type"] = 2, ["is_use_credit"] = true, ["user_data"] = new LuaTable() };
        LuaTable[] players = [left, right];
        int? soloSide = null;
        NijiiroLuaScreen.BindEntryFinalization(manager, players, side => soloSide ??= side);

        lua.Call(manager["ClearNoCreditEntry"]);
        Assert.Equal(0, players[0]["user_type"].Number);
        Assert.Same(right, players[1]);

        lua.Call(manager["CopySingle2PTo1P"]);
        lua.Call(manager["CopySingle2PTo1P"]);
        Assert.Equal(1, soloSide);
        Assert.Same(right, players[0]);
        Assert.Equal(0, players[1]["user_type"].Number);
        Assert.Equal(LuaValue.False, players[1]["is_use_credit"]);
    }

    [Fact]
    public void FinalizingTwoCreditedPlayersPreservesBothSides()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        var left = new LuaTable { ["user_type"] = 1, ["is_use_credit"] = true };
        var right = new LuaTable { ["user_type"] = 2, ["is_use_credit"] = true };
        LuaTable[] players = [left, right];
        NijiiroLuaScreen.BindEntryFinalization(manager, players, _ => throw new InvalidOperationException("Expected two players."));

        lua.Call(manager["ClearNoCreditEntry"]);
        lua.Call(manager["CopySingle2PTo1P"]);
        Assert.Same(left, players[0]);
        Assert.Same(right, players[1]);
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
