using Waddamburo.App.Frontends;
using Waddamburo.Lumen.Lua;
using Waddamburo.Platform.Sdl;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroEntryTests
{
    [Theory]
    [InlineData(0, SdlKeyboardKey.F, SdlKeyboardKey.X)]
    [InlineData(1, SdlKeyboardKey.C, SdlKeyboardKey.J)]
    public void OnlyTheOpeningDrumCanConfirmTheGuest(int side, SdlKeyboardKey confirm, SdlKeyboardKey other)
    {
        using var picker = new AccountPicker(null!, "", null, "", null);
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
