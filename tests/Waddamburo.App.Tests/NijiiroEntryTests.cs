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
}
