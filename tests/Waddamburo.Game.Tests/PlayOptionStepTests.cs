using Waddamburo.Catalog;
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

    [Fact]
    public void OptionsSetToAValueStayWithinTheirRanges()
    {
        var options = TaikoPlayOptions.None;
        Assert.Equal(4.0, options.Set("speed", 99)!.Value.ScrollSpeed);
        Assert.Equal(-5, options.Set("position", -9)!.Value.NotePosition);
        Assert.Equal(TaikoRandom.Detarame, options.Set("random", 2)!.Value.Random);
        Assert.True(options.Set("skip", 1)!.Value.SongSkip);
        Assert.False((options with { VoiceOff = true }).Set("voiceOff", 0)!.Value.VoiceOff);
        Assert.Null(options.Set("hidden", 1));
    }

    [Theory]
    [InlineData(TaikoCourse.Easy, false, true)]
    [InlineData(TaikoCourse.Easy, true, false)] // its other drum skips the song
    [InlineData(TaikoCourse.Normal, false, false)]
    public void TheHelpingHandIsForEasyWithoutTheSongSkip(TaikoCourse course, bool songSkip, bool on)
    {
        var key = new SongKey(SongSourceKind.Nijiiro, "a");
        var song = new SongDescriptor(key, new SongTitle("A"), null, [new SongChartDescriptor(new ChartKey(key, "easy"), "Easy",
            new CatalogAssetKey(new CatalogProviderId("nijiiro"), "easy"), TaikoCourse.Easy, 1)]) { HelpingHand = true };
        Assert.Equal(on, song.HelpingHandOn(course, songSkip));
    }
}
