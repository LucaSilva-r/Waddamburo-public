namespace Waddamburo.Skins.Green.Tests;

public sealed class SongSelectVoiceTests
{
    // Discord: the 東方Project folder (Green art 6) played no voice; VO_SELECT 18 is アイマス, 19 東方 (listened to in the bank).
    [Theory]
    [InlineData("S11100-1:5", 18)]
    [InlineData("S11100-1:6", 19)]
    [InlineData("ST8100-1:9", null)]
    [InlineData(null, null)]
    public void FeatureFoldersSpeakTheirName(string? art, int? cue) =>
        Assert.Equal(cue, Waddamburo.Skins.Green.Sound.FrontendSounds.FeatureVoice(art));
}
