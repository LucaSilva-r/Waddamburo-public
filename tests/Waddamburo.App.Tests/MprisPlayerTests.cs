using Tmds.DBus.Protocol;
using Waddamburo.App.Audio;

namespace Waddamburo.App.Tests;

public sealed class MprisPlayerTests
{
    /// <summary>The poll runs on a timer's thread, where an exception ends the game: a closed bus must not throw.</summary>
    [Fact]
    public void AClosedBusStopsTheMediaKeysNotTheGame()
    {
        var connection = new Connection("unix:path=/nonexistent");
        connection.Dispose();
        using var player = new MprisPlayer(new MenuJukebox(null!, static () => []), static () => null, connection);
        player.Poll();
    }
}
