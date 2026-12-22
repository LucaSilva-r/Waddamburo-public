using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroRecordTests
{
    [Fact]
    public void PreparedBestIsScopedToOnePlayerSongAndCourse()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        var calls = 0;
        NijiiroLuaScreen.BindRecords(manager, (side, song, course) =>
        {
            calls++;
            return (song * 100 + side * 10 + course, 1);
        });
        double score(int side, int song, int course) =>
            lua.Call(manager["GetEnsoRecordInfo"], side, song, course)[0].Table!["hiScore"].Table!["score"].Number;

        lua.Call(manager["SetPlayerHiScoreFromBestScore"], 0, 8, 3);
        Assert.Equal(814, score(1, 8, 4));
        Assert.Equal(803, score(0, 8, 3));
        Assert.Equal(2, calls);
        Assert.Equal(803, score(0, 8, 3));
        Assert.Equal(3, calls);
        lua.Call(manager["SetPlayerHiScoreFromBestScore"], 0, 8, 3);
        Assert.Equal(804, score(0, 8, 4));
        lua.Call(manager["SetPlayerHiScoreFromBestScore"], 0, 8, 3);
        Assert.Equal(903, score(0, 9, 3));
    }

    [Fact]
    public void SongRecordIncludesUraAndDistinguishesUnplayedFromZero()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        NijiiroLuaScreen.BindRecords(manager, (side, song, course) => (side, song, course) switch
        {
            (1, 8, 0) => (0, 0),
            (1, 8, 3) => (950000, 2),
            (1, 8, 4) => (900000, 3),
            _ => null,
        });
        var song = lua.Call(manager["GetMusicRecordInfo"], 1, 8)[0].Table!;
        Assert.Equal(5, song["crown"].Table!.Length);
        Assert.Equal(3, song["crown"].Table![5].Number);
        Assert.Equal(6, song["scoreRank"].Table![4].Number);
        Assert.Equal(5, song["scoreRank"].Table![5].Number);
        Assert.Equal(950000, song["hiScore"].Table!["score"].Number);
        var zero = lua.Call(manager["GetEnsoRecordInfoOriginal"], 1, 8, 0)[0].Table!;
        Assert.Equal(1, zero["hiScore"].Table!["userdata_status"].Number);
        var empty = lua.Call(manager["GetMusicRecordInfo"], 0, 8)[0].Table!;
        Assert.Equal(0, empty["hiScore"].Table!["userdata_status"].Number);
    }

    [Fact]
    public void AiBattleRecordListsTheSectionsCrowns()
    {
        var lua = new LuaState();
        var manager = new LuaTable();
        NijiiroLuaScreen.BindRecords(manager, static (_, _, _) => null, static (_, song, _) => song == 8 ? [1, 2, 3, 0, 1] : []);
        LuaTable crowns(int song) => lua.Call(manager["GetEnsoRecordInfo"], 0, song, 3)[0].Table!["crown_section"].Table!;
        Assert.Equal([1, 2, 3, 0, 1], Enumerable.Range(1, crowns(8).Length).Select(index => (int)crowns(8)[index].Number));
        Assert.Equal(0, crowns(9).Length);
    }
}
