using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroSongAvailabilityTests
{
    private static readonly IReadOnlyDictionary<int, NijiiroSongEntry> Songs = new Dictionary<int, NijiiroSongEntry>
    {
        [42] = new(42, "fixture", 0, [1, 2, 3, 4, 5], new bool[5], false, ""),
        [43] = new(43, "oni_only", 0, [1, 2, 3, 4, 0], new bool[5], false, ""),
    };

    [Fact]
    public void AvailabilityResolvesTheCatalogIdForTheRequestedSide()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        NijiiroLuaScreen.BindSongAvailability(manager, Songs,
            (side, songId) => side == 1 && songId == "fixture");

        var available = manager["IsSongEnableSongSelectPlayer"];
        Assert.Equal(LuaValue.False, lua.Call(available, 0, 42)[0]);
        Assert.Equal(LuaValue.True, lua.Call(available, 1, 42)[0]);
        Assert.Equal(LuaValue.False, lua.Call(available, 2, 42)[0]);
        Assert.Equal(LuaValue.False, lua.Call(available, 1, 99)[0]);
        Assert.Equal(LuaValue.False, lua.Call(available, 1, 42.5)[0]);
        Assert.Equal(LuaValue.False, lua.Call(available, 1)[0]);
    }

    [Fact]
    public void UraCanOpenOnlyWhenThePlayerCanPlayTheSongAndItHasAnUraChart()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        NijiiroLuaScreen.BindSongAvailability(manager, Songs, (side, _) => side == 0);

        var openUra = manager["GetUserOpenUraFlag"];
        Assert.Equal(LuaValue.True, lua.Call(openUra, 0, 42)[0]);
        Assert.Equal(LuaValue.False, lua.Call(openUra, 1, 42)[0]);
        Assert.Equal(LuaValue.False, lua.Call(openUra, 0, 43)[0]);
        Assert.Equal(LuaValue.False, lua.Call(openUra, 0, 99)[0]);
    }
}
