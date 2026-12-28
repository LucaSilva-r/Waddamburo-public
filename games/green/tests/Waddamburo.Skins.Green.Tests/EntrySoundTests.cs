using Waddamburo.Game.Sound;
using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.Skins.Green.Tests;

public sealed class EntrySoundTests
{
    [Theory]
    [InlineData(0, "entry.don", "SE_COM#1")]
    [InlineData(1, "entry.don", "SE_COM#2")]
    [InlineData(0, "entry.ka", "SE_COM#4")]
    [InlineData(1, "entry.ka", "SE_COM#5")]
    public void EntryUsesEachDrumsOwnConfirmAndNavigationCues(int side, string name, string expected)
    {
        var cue = Assert.Single(new GreenSoundSet("sound").Describe(new SoundRequest(name, side)));
        Assert.Equal(expected, cue.Source.Label);
        Assert.Equal(SoundBus.Drum, cue.Bus);
    }
}
