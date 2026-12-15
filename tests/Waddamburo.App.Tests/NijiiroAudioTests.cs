using Waddamburo.App.Tools;

namespace Waddamburo.App.Tests;

public sealed class NijiiroAudioTests
{
    [Theory]
    [InlineData("se_neiro_example", true, false)]
    [InlineData("SE_NEIRO_EXAMPLE", true, false)]
    [InlineData("se_neiro_example", false, false)]
    [InlineData("se_other", true, true)]
    [InlineData("se_other", false, false)]
    public void DrumPreviewsPlayOncePerScriptRequest(string bank, bool loop, bool expected) =>
        Assert.Equal(expected, NijiiroAudioPlayer.LoopEffect(bank, loop));
}
