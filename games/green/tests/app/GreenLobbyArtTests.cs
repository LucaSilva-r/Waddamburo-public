using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Tests;

public sealed partial class SkinScenesShippedTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void GreenLobbyFollowsTheJoinedSideAndMovesThroughAllFiveChoices(int side)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, "games", "shared", "skin", "online", "lobby");
        var art = new Waddamburo.Skins.Green.LobbyArtwork().ForPackage(folder, "online/packeddata.ddp", "lobby/lobby.lm");
        Assert.NotNull(art);
        // No archive in this folder. All optional textures must fall back to the authored skin.
        var content = Waddamburo.Game.LumenMovieContent.LoadPackage(folder, static _ => (1, 1, new byte[4]), resolveTexture: art);
        var player = content.CreatePlayer();
        player.Publish("lobby.page", LumenHostValue.FromString("home"));
        player.Publish("player.side", LumenHostValue.FromNumber(side));
        player.Advance();
        Assert.True(player.TryGetInstanceTransform("mascot", out var mascot));
        Assert.Equal(side == 1, mascot.X > 640);
        Assert.True(player.IsInstanceVisible("festival/lanterns"));
        Assert.True(player.TryGetInstanceTransform("festival/players", out var banner));
        Assert.Equal(1f, banner.M22);
        Assert.Equal(575f, banner.Y);
        Assert.Equal(side == 0, player.IsInstanceVisible("festival/standLeft"));
        Assert.Equal(side == 1, player.IsInstanceVisible("festival/standRight"));
        Assert.False(player.IsInstanceVisible("keys"));
        string[] artNames = ["bolt", "home", "find", "key", "wdb"];
        void CheckCentre()
        {
            Assert.True(player.TryGetInstanceTransform("buttons/b0", out var left));
            Assert.True(player.TryGetInstanceTransform("buttons/b4/hit", out var right));
            Assert.Equal(640f, (left.X + right.X + 4 * right.M11) / 2, 1);
        }
        CheckCentre();
        for (var tick = 0; tick < 8; tick++) player.Advance();
        for (var i = 0; i < 5; i++)
        {
            for (var tileIndex = 0; tileIndex < artNames.Length; tileIndex++)
            {
                var path = $"buttons/b{tileIndex}/";
                Assert.Equal(tileIndex == i, player.IsInstanceVisible(path + "i_" + artNames[tileIndex]));
                Assert.Equal(tileIndex == i, player.IsInstanceVisible(path + "expanded"));
                Assert.Equal(tileIndex != i, player.IsInstanceVisible(path + "choice"));
            }
            Assert.Equal(i > 0, player.IsInstanceVisible("leftArrow"));
            Assert.Equal(i < 4, player.IsInstanceVisible("rightArrow"));
            Assert.True(player.IsInstanceVisible($"buttons/b{i}/wide"));
            player.EmitFor(side + 1, "drum.hit", LumenHostValue.FromString("right"), LumenHostValue.FromString("ka"));
            player.Advance();
            CheckCentre();
            if (i < 4)
            {
                Assert.False(player.IsInstanceVisible("leftArrow"));
                Assert.False(player.IsInstanceVisible($"buttons/b{i + 1}/flash"));
                Assert.True(player.TryGetInstanceTransform($"buttons/b{i + 1}", out var moving));
                for (var tick = 1; tick < 8; tick++) player.Advance();
                Assert.True(player.TryGetInstanceTransform($"buttons/b{i + 1}", out var settled));
                Assert.True(settled.X < moving.X);
                Assert.False(player.IsInstanceVisible("rightArrow"));
                player.Advance();
                Assert.True(player.IsInstanceVisible($"buttons/b{i + 1}/flash"));
            }
        }
        // Past the last card the cursor wraps to the first: home has no Connection or Back controls of its own.
        Assert.False(player.IsInstanceVisible("conn"));
        Assert.False(player.IsInstanceVisible("backBtn"));
        Assert.False(player.IsInstanceVisible("leftArrow"));
        // A short synthetic track exercises the installed-motion path without game content.
        Assert.True(player.TryWriteScriptValue("entryMotion.start", 1d));
        foreach (var (key, values) in new Dictionary<string, double[]>
        {
            ["width"] = [0, 0.25, 1], ["border"] = [1, 0], ["travel"] = [0, -4, -11], ["opacity"] = [1, 0.5, 0]
        })
            for (var n = 0; n < values.Length; n++)
                Assert.True(player.TryWriteScriptValue($"entryMotion.{key}.{n}", values[n]));
        player.EmitFor(side + 1, "drum.hit", LumenHostValue.FromString("left"), LumenHostValue.FromString("ka"));
        for (var tick = 0; tick < 3; tick++) player.Advance();
        Assert.False(player.IsInstanceVisible("leftArrow"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("leftArrow"));
        Assert.True(player.TryGetInstanceTransform("leftArrow", out var arrow));
        Assert.True(player.TryGetInstanceTransform("buttons/b4", out var tile));
        Assert.Equal(tile.X - 12, arrow.X, 1);
        player.Advance();
        Assert.True(player.TryGetInstanceTransform("leftArrow", out var next));
        Assert.Equal(arrow.X - 7, next.X, 1);
        // Find a room keeps the festival: the cards fade out and the rooms' rows (here only the note) come in.
        player.Publish("lobby.page", LumenHostValue.FromString("rooms"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.True(player.IsInstanceVisible("mascot"));
        Assert.False(player.IsInstanceVisible("board"));
        Assert.True(player.IsInstanceVisible("buttons"));
        for (var tick = 0; tick < 10; tick++) player.Advance();
        Assert.False(player.IsInstanceVisible("buttons"));
        Assert.True(player.IsInstanceVisible("roomList/q0"));
        Assert.False(player.IsInstanceVisible("roomList/q0/pointer"));
        Assert.False(player.IsInstanceVisible("roomList/q1"));
        // A room with a password: the lock at its left; the cursor on it.
        player.Publish("rooms.count", LumenHostValue.FromNumber(1));
        player.PublishItem("rooms.name", 0, LumenHostValue.FromString(new string('W', 80)));
        player.PublishItem("rooms.locked", 0, LumenHostValue.FromBoolean(true));
        player.PublishItem("rooms.host", 0, LumenHostValue.FromString("Don"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("roomList/q0/lock"));
        Assert.True(player.IsInstanceVisible("roomList/q0/pointer"));
        Assert.False(player.IsInstanceVisible("roomList/q1"));
        // A room the player hosts, nobody else in it yet: still the festival, the code on its plaque, the three settings.
        player.Publish("lobby.page", LumenHostValue.FromString("room"));
        player.Publish("room.isHost", LumenHostValue.FromBoolean(true));
        player.Publish("room.code", LumenHostValue.FromString("ABC123"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.False(player.IsInstanceVisible("board"));
        Assert.True(player.IsInstanceVisible("codePlaque"));
        Assert.True(player.IsInstanceVisible("partnerNote"));
        Assert.True(player.IsInstanceVisible("setList/s2"));
        Assert.True(player.IsInstanceVisible("setList/s0/pointer"));
        Assert.False(player.IsInstanceVisible("setList/s3"));
        // The connection question: the entry's information board over the festival, its two answers in a row.
        player.Publish("lobby.page", LumenHostValue.FromString("warning"));
        player.Advance();
        Assert.True(player.IsInstanceVisible("festival"));
        Assert.True(player.IsInstanceVisible("infoDialog/a1"));
        Assert.False(player.IsInstanceVisible("infoDialog/a2"));
        Assert.True(player.IsInstanceVisible("infoDialog/a0/pointer"));
        Assert.False(player.IsInstanceVisible("board"));
        // A password: dani select's question box, OK carrying the arrow.
        player.Publish("lobby.page", LumenHostValue.FromString("prompt"));
        player.Publish("lobby.prompt", LumenHostValue.FromString("password"));
        player.Advance();
        Assert.False(player.IsInstanceVisible("infoDialog"));
        Assert.True(player.IsInstanceVisible("modal/fieldBox"));
        Assert.True(player.IsInstanceVisible("modal/ok/pointer"));
        Assert.False(player.IsInstanceVisible("modal/cancel/pointer"));
    }
}
