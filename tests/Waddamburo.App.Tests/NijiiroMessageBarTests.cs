using Waddamburo.App.Frontends;

namespace Waddamburo.App.Tests;

public sealed class NijiiroMessageBarTests
{
    [Theory]
    [InlineData(false, 1921)] // the other copy follows once the first is at the left edge
    [InlineData(true, 2881)] // a message as wide as the screen: once its end is at the middle
    public void TheMessagesCopiesTakeTurns(bool wide, int follows)
    {
        float?[] at = [1920, null];
        for (var tick = 1; tick < follows; tick++)
            NijiiroIndicators.StepMessage(at, wide);
        Assert.Null(at[1]);
        NijiiroIndicators.StepMessage(at, wide);
        Assert.NotNull(at[1]);
        for (var tick = 0; tick < 20_000; tick++)
        {
            NijiiroIndicators.StepMessage(at, wide);
            Assert.Contains(at, static x => x is not null); // the bar never runs dry
        }
    }
}
