using Waddamburo.Game.Gameplay;

namespace Waddamburo.Game.Tests;

public sealed class PlayOptionStepTests
{
    [Fact]
    public void OptionsStepWithinTheirRanges()
    {
        var options = TaikoPlayOptions.None;
        Assert.Equal(0, options.Step("speed", -1)!.Value.SpeedIndex); // stops at 1.0
        Assert.Equal(1.1, options.Step("speed", 1)!.Value.ScrollSpeed);
        var top = options with { SpeedIndex = TaikoPlayOptions.Speeds.Length - 1 };
        Assert.Equal(4.0, top.Step("speed", 1)!.Value.ScrollSpeed);
        Assert.True(options.Step("doron", 1)!.Value.Doron);
        Assert.True(options.Step("abekobe", -1)!.Value.Abekobe);
        Assert.True(options.Step("shinuchi", 1)!.Value.Shinuchi);
        Assert.Equal(TaikoRandom.Kimagure, options.Step("random", 1)!.Value.Random);
        Assert.Equal(TaikoRandom.Detarame, options.Step("random", -1)!.Value.Random);
        Assert.Equal(TaikoRandom.None, (options with { Random = TaikoRandom.Detarame }).Step("random", 1)!.Value.Random);
        Assert.Null(options.Step("hidden", 1));
    }
}
