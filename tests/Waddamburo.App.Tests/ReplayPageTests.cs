using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Services.Scores;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Tests;

public sealed class ReplayPageTests
{
    private const string Id = "12345678-1234-4321-8765-123456789abc";
    private static readonly ScoreMovie.Play Online = new(1, "Player", 100, "none", "", "1 / 0 / 0", default, Guid.Parse(Id));

    [Fact]
    public void ConfiguredServerProvidesBothButtonAndDestination()
    {
        var server = ArcadeSettings.Parse("server = http://localhost:8000").Server;
        var row = new ScoreRow { PlayId = Guid.Parse(Id) };
        var id = ScoreMovie.ReplayId(server, row);
        Assert.Equal(row.PlayId, id);
        var page = ScoreMovie.ReplayPage(server, [LumenHostValue.FromString(Id)], [Online with { ReplayId = id }]);
        Assert.Equal($"http://localhost:8000/waddamburo/plays/{Id}", page?.AbsoluteUri);
        Assert.Null(ScoreMovie.ReplayId(server, row with { LocalOnly = true }));
        Assert.Null(ScoreMovie.ReplayId(null, row));
        Assert.Null(ScoreMovie.ReplayId(new Uri("file:///example"), row));
    }

    [Fact]
    public void OpensOnlyTheCanonicalPageForAListedOnlineReplay()
    {
        var id = LumenHostValue.FromString(Id.ToUpperInvariant());
        Assert.Equal($"https://taikonline.com/waddamburo/plays/{Id}", ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [id], [Online])?.AbsoluteUri);
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [id], []));
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [id], [Online with { ReplayId = null }]));
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [id, id], [Online]));
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [], [Online]));
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [LumenHostValue.FromNumber(1)], [Online]));
    }

    [Theory]
    [InlineData("https://example.org/")]
    [InlineData("//example.org/" + Id)]
    [InlineData(Id + "/../other")]
    [InlineData(Id + "?next=https://example.org")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("12345678-1234-4321-8765-123456789abd")]
    public void RejectsUrlsAndUnlistedIds(string value) =>
        Assert.Null(ScoreMovie.ReplayPage(ArcadeSettings.DefaultServer, [LumenHostValue.FromString(value)], [Online]));
}
