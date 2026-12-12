using Waddamburo.App.Flow.SongSelect;

namespace Waddamburo.App.Tests;

public sealed class ScoreNavigationTests
{
    [Fact]
    public void RimsAndArrowsVisitLinksInBothDirectionsAndSkipLocalPlays()
    {
        (int Row, bool Link)[] stops =
        [
            (-3, false), (-2, false), (-1, false),
            (0, false), (0, true), (1, false), (2, false), (2, true),
        ];
        for (var i = 0; i < stops.Length; i++)
        {
            var (row, link) = stops[i];
            foreach (var direction in new[] { -1, 1 })
                Assert.Equal(stops[Math.Clamp(i + direction, 0, stops.Length - 1)],
                    ScoreListOverlay.Move(row, link, direction, 3, index => index != 1));
        }
    }

    [Fact]
    public void EmptyBoardStopsOnTheChart()
    {
        Assert.Equal((-1, false), ScoreListOverlay.Move(-1, false, 1, 0, _ => false));
    }
}
