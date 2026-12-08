using Waddamburo.Game.Scores;

namespace Waddamburo.Game.Tests;

public sealed class LocalRoomTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static OnlineSession session() => new(new HttpClient { BaseAddress = new Uri("http://127.0.0.1/") });

    [Fact]
    public async Task TwoGamesOnOneMachineMeetWithoutAServerAndTalk()
    {
        await using var host = session();
        await using var guest = session();
        Assert.True(await host.LocalAsync(new ScoreProfile(0, "Don"), host: true));
        // A second host on the same machine is refused: the port is taken.
        await using (var second = session())
            Assert.False(await second.LocalAsync(new ScoreProfile(0, "Other"), host: true));
        Assert.True(await guest.LocalAsync(new ScoreProfile(0, "Katsu"), host: false));

        var deadline = DateTime.UtcNow + Wait;
        while (!(host.Link.State == PeerLinkState.Direct && guest.Link.State == PeerLinkState.Direct))
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out connecting.");
            await Task.Delay(20);
        }
        Assert.Equal("Katsu", host.Partner?.Name);
        Assert.Equal("Don", guest.Partner?.Name);
        Assert.True(host.IsHost);
        Assert.False(guest.IsHost);

        guest.Messages.Send(static writer => writer.WriteString("kind", "hello"));
        System.Text.Json.JsonElement message = default;
        while (!host.Messages.TryTake(out message))
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out on the message.");
            guest.Pump();
            host.Pump();
            await Task.Delay(20);
        }
        Assert.Equal("hello", RoomMessages.KindOf(message));
    }

    [Fact]
    public async Task JoiningWithNoLocalRoomFails()
    {
        await using var guest = session();
        Assert.False(await guest.LocalAsync(new ScoreProfile(0, "Katsu"), host: false));
    }
}
