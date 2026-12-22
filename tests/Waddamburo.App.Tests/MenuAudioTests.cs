using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Tests;

public sealed class MenuAudioTests
{
    [Theory]
    [InlineData(AudioBus.Bgm, 0)]
    [InlineData(AudioBus.Voice, 0)]
    [InlineData(AudioBus.MenuSound, 0)]
    [InlineData(AudioBus.Coin, 1)]
    [InlineData(AudioBus.DrumHit, 1)]
    public void TheAttractVolumeLeavesCoinsAndThePlayersDrumsAlone(AudioBus bus, float expected)
    {
        var settings = new ArcadeSettings { AttractVolume = 0, MusicVolume = 100, VoiceVolume = 100, EffectsVolume = 100, DrumVolume = 100 };
        Assert.Equal(expected, MenuAudio.Gain(settings, MenuVolumeScope.Attract, bus));
    }
}
