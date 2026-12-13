using System.Net;
using Waddamburo.App.Online;
using Waddamburo.Game.Flow;
using Waddamburo.Catalog;

namespace Waddamburo.App.Tests;

public sealed class LastFmTests
{
    [Theory]
    [InlineData(LastFmScrobbleMode.Off, true, 60, 60, false)]
    [InlineData(LastFmScrobbleMode.Clears, false, 60, 60, false)]
    [InlineData(LastFmScrobbleMode.Clears, true, 60, 30, true)]
    [InlineData(LastFmScrobbleMode.Results, false, 60, 30, true)]
    [InlineData(LastFmScrobbleMode.Results, true, 30, 30, false)]
    [InlineData(LastFmScrobbleMode.Results, true, 61, 30, false)]
    [InlineData(LastFmScrobbleMode.Results, true, 600, 239, false)]
    [InlineData(LastFmScrobbleMode.Results, true, 600, 240, true)]
    public void FollowsTheSelectedModeAndListeningThreshold(LastFmScrobbleMode mode, bool clear,
        int duration, int listened, bool qualifying) =>
        Assert.Equal(qualifying, LastFm.Qualifies(mode, clear, TimeSpan.FromSeconds(duration), TimeSpan.FromSeconds(listened)));

    [Fact]
    public async Task LinkedAccountSurvivesRestartAndRevocationRequiresRelinking()
    {
        using var handler = new LastFmHandler(
            """{"api_key":"example-key","token":"example"}""",
            """{"error":14}""",
            """{"session":{"name":"listener","key":"session-key"}}""",
            """{"error":9}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.org/") };
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using (var linking = new LastFm(folder.FullName, new LastFmClient(new HttpClient(handler, false) { BaseAddress = http.BaseAddress }), 42))
            {
                linking.BeginLink();
                await settle(linking);
                Assert.True(linking.AwaitingApproval);
                linking.FinishLink();
                await settle(linking);
                Assert.True(linking.AwaitingApproval);
                linking.FinishLink();
                await settle(linking);
                Assert.Equal("listener", linking.Account);
            }

            using var restored = new LastFm(folder.FullName, new LastFmClient(new HttpClient(handler, false) { BaseAddress = http.BaseAddress }), 42);
            var key = new SongKey(SongSourceKind.Stock, "example");
            var song = new SongDescriptor(key, new SongTitle("Example"), "Artist",
                [new SongChartDescriptor(new ChartKey(key, "chart"), "chart", new CatalogAssetKey(new("test"), "asset"))]);
            var play = Assert.IsType<LastFm.Play>(restored.BeginPlay(song, DateTimeOffset.UnixEpoch));
            restored.FinishPlay(play, LastFmScrobbleMode.Results, false, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (restored.Account is not null)
            {
                restored.Update(static _ => true);
                await Task.Delay(1, timeout.Token);
            }
            Assert.Equal("lastfm.expired", restored.Status);
            using var restarted = new LastFm(folder.FullName, new LastFmClient(new HttpClient(handler, false) { BaseAddress = http.BaseAddress }), 42);
            Assert.Null(restarted.Account);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        static async Task settle(LastFm linking)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (linking.Busy)
            {
                linking.Update(static _ => true);
                await Task.Delay(1, timeout.Token);
            }
        }
    }

    [Fact]
    public async Task RoutesLinkingAndScrobblesThroughTaikOnline()
    {
        using var handler = new LastFmHandler(
            """{"api_key":"example-key","token":"token +&"}""",
            """{"session":{"name":"listener","key":"session-key"}}""",
            """{"scrobbles":{"@attr":{"accepted":1,"ignored":0}}}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.org/") };
        using var client = new LastFmClient(http);
        var token = await client.RequestToken(CancellationToken.None);
        var approval = client.AuthorizationPage(token);
        Assert.Equal("www.last.fm", approval.Host);
        Assert.Equal(token, fields(approval.Query.TrimStart('?'))["token"]);
        var session = await client.GetSession(token, CancellationToken.None);
        Assert.Equal("listener", session.Name);
        await client.Scrobble(session, "Artist & Co.", "曲 + A", DateTimeOffset.FromUnixTimeSeconds(1700000000),
            TimeSpan.FromSeconds(105), CancellationToken.None);

        Assert.Collection(handler.Calls,
            request =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("/api/wdb/lastfm/start", request.Path);
            },
            request =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("/api/wdb/lastfm/finish", request.Path);
                Assert.Equal("token +&", request.Fields["token"]);
            },
            request =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("/api/wdb/lastfm/scrobble", request.Path);
                Assert.Equal("曲 + A", request.Fields["track"]);
                Assert.Equal("Artist & Co.", request.Fields["artist"]);
                Assert.Equal("1700000000", request.Fields["timestamp"]);
            });
    }

    [Fact]
    public async Task DoesNotCountAnIgnoredScrobbleAsAccepted()
    {
        using var handler = new LastFmHandler("""{"scrobbles":{"@attr":{"accepted":0,"ignored":1}}}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.org/") };
        using var client = new LastFmClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.Scrobble(new("listener", "session-key"),
            "Example artist", "Example track", DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(2),
            CancellationToken.None));
        Assert.Single(handler.Calls);
    }

    private static Dictionary<string, string> fields(string form) => form.Split('&')
        .Select(static field => field.Split('=', 2))
        .ToDictionary(static pair => WebUtility.UrlDecode(pair[0]), static pair => WebUtility.UrlDecode(pair[1]));

    private sealed class LastFmHandler(params string[] replies) : HttpMessageHandler
    {
        public readonly List<(HttpMethod Method, string Path, Dictionary<string, string> Fields)> Calls = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("example.org", request.RequestUri!.Host);
            var form = request.Content is { } content ? await content.ReadAsStringAsync(cancellationToken)
                : request.RequestUri.Query.TrimStart('?');
            var reply = replies[Calls.Count];
            Calls.Add((request.Method, request.RequestUri.AbsolutePath, form.Length == 0 ? [] : fields(form)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply) };
        }
    }
}
