using Waddamburo.App.Flow.Gameplay;
using Waddamburo.Platform.Sdl;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Lua;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroOptionsTests
{
    [Fact]
    public void BoardIconsUseTheExactSpeedAndOnlyActiveModifiers()
    {
        Assert.Empty(NijiiroLaneMovies.OptionLabels(default));
        Assert.Equal(["speedx1.3", "doron", "abekobe", "kimagure"],
            NijiiroLaneMovies.OptionLabels(new(false, 3, true, true, TaikoRandom.Kimagure)));
        Assert.Equal(["speedx4", "detarame", "note_pos"],
            NijiiroLaneMovies.OptionLabels(new(false, 14, false, false, TaikoRandom.Detarame) { NotePosition = -3 }));
    }

    [Fact]
    public void CourseBoardUpdatesPreserveUnchangedSettings()
    {
        var before = new NijiiroOptions(3, true, false, 1, 7, -2, 1, 1);
        var update = new LuaTable { ["speed"] = 11, ["dron"] = 0, ["reverse"] = 1, ["randomlv"] = 2 };
        Assert.Equal(before with { Speed = 11, Doron = false, Reverse = true, Random = 2 },
            NijiiroLuaScreen.ReadOptions(update, before));
    }

    [Theory]
    [InlineData(LocalPlayerSlot.PlayerOne, SdlKeyboardKey.Z, SdlKeyboardKey.V, SdlKeyboardKey.D)]
    [InlineData(LocalPlayerSlot.PlayerTwo, SdlKeyboardKey.D, SdlKeyboardKey.K, SdlKeyboardKey.Z)]
    public void SkipNeedsTenAlternatingHitsOnTheOtherDrum(LocalPlayerSlot player, SdlKeyboardKey left,
        SdlKeyboardKey right, SdlKeyboardKey own)
    {
        var skip = new GameplayFlow.RimSkip(player);
        for (var hit = 0; hit < 12; hit++)
        {
            skip.Press(own);
            skip.Press(left);
        }
        // Nine alternating hits, then the player's own drum: the count starts over.
        for (var hit = 0; hit < 9; hit++) skip.Press(hit % 2 == 0 ? left : right);
        skip.Press(own);
        skip.Press(right);
        Assert.False(skip.Skipped);
        for (var hit = 0; hit < 9; hit++) skip.Press(hit % 2 == 0 ? left : right);
        Assert.False(skip.Skipped);
        skip.Press(right);
        Assert.True(skip.Skipped);
    }

    private static NijiiroSongEntry song(int id) => new(id, $"song{id}", 0, [1, 2, 3, 4, 0], new bool[5], false, "");

    [Theory]
    [InlineData(1, "3201")]
    [InlineData(2, "0321")]
    [InlineData(3, "0132")]
    [InlineData(4, "2013")]
    public void MissingCrownPriorityKeepsOrderWithinEachGroup(int priority, string expected)
    {
        var ordered = NijiiroLuaScreen.Prioritize([song(3), song(2), song(0), song(1)], priority, entry => entry.UniqueId);
        Assert.Equal(expected, string.Concat(ordered.Select(entry => entry.UniqueId)));
    }

    [Theory]
    [InlineData("touhou", "event1:2,1|pops:3|event3:")]
    [InlineData("pad", "event3:2,1|pops:3|event1:1,3")]
    public void TheEventsFolderComesFirstWithItsSongsOnly(string key, string expected)
    {
        NijiiroFolder[] folders = [new("pops", 100, "", [3], []), new("event1", 1, "", [1, 3], []), new("event3", 3, "", [], [])];
        static string text(IEnumerable<NijiiroFolder> shown) => string.Join('|', shown.Select(f => $"{f.Id}:{string.Join(',', f.Songs)}"));
        NijiiroSongEntry[] catalog = [song(1), song(2), song(3)];
        Assert.Equal(expected, text(NijiiroLuaScreen.EventFirst(folders, new(key, "", "", ["song2", "missing", "song1"]), catalog)));
        Assert.Equal(text(folders), text(NijiiroLuaScreen.EventFirst(folders, new(key, "", "", ["missing"]), catalog)));
    }

    [Fact]
    public void PersonalFoldersFollowSavedOrderAndSkipMissingAndDuplicateSongs()
    {
        var entries = NijiiroLuaScreen.PersonalFolder([song(1), song(2), song(3)], ["song3", "missing", "song1", "song3"]);
        Assert.Equal([3, 1], entries.Select(entry => entry.UniqueId));
    }
}
