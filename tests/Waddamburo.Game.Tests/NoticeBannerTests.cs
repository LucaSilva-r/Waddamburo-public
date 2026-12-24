using System.Net;
using System.Text;
using Waddamburo.Services.Online;

namespace Waddamburo.Game.Tests;

public sealed class NoticeBannerTests
{
    private sealed class Answer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    private static async Task<ServerNotice?> banner(string json)
    {
        using var http = new HttpClient(new Answer(json)) { BaseAddress = new Uri("https://taikonline.test/") };
        return (await new NoticeClient(http).NoticesAsync()).Banner;
    }

    [Fact]
    public async Task TheBannerRunsUntilItEndsAndStaysOffTheBoard()
    {
        var board = new NoticeBoard();
        board.SetBanner(await banner("""{"notices":[],"banner":{"id":"7","message":"Winter event on now","severity":"info","ends_at":null}}"""));
        Assert.Equal("Winter event on now", board.Banner);
        Assert.Empty(board.Current);
        board.End("6"); // another notice's end
        Assert.NotNull(board.Banner);
        board.End("7");
        Assert.Null(board.Banner);

        board.SetBanner(await banner("""{"notices":[],"banner":{"id":"8","message":"Over","severity":"info","ends_at":"2026-01-01T00:00:00Z"}}"""));
        Assert.Null(board.Banner);
        board.SetBanner(await banner("""{"notices":[]}""")); // an older server
        Assert.Null(board.Banner);
    }
}
