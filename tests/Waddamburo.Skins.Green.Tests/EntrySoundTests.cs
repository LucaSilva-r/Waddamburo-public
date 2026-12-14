using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.Skins.Green.Tests;

public sealed class EntrySoundTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(0, 1, 4)]
    [InlineData(1, 1, 5)]
    [InlineData(2, 0, null)]
    [InlineData(0, 2, null)]
    public void EntryUsesEachDrumsOwnConfirmAndNavigationCues(int side, int hitKind, int? expected) =>
        Assert.Equal(expected, FrontendSounds.EntryDrumCue(side, hitKind));
}
