using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Tests;

public sealed class EditorPlaybackTests
{
    private static readonly SdlAudioFormat Format = new(48000, 1);

    [Fact]
    public void SongAndSoundsAreSampleExactAcrossSeeks()
    {
        var pcm = new float[48000];
        for (var index = 0; index < pcm.Length; index++) pcm[index] = index / 100_000f;
        var playback = new EditorPlayback(Format);
        playback.SetSong(pcm);
        var click = new AudioClip(Format, [1f, 1f, 1f]);
        playback.SetSounds([new(0.1, click), new(0.5, click)]);

        var output = new float[4096];
        Assert.Equal(output.Length, playback.Read(output)); // stopped: silent, but running
        Assert.All(output, static sample => Assert.Equal(0, sample));

        playback.Play(0.08, 1);
        Assert.Equal(0.08, playback.PositionAt(TimeSpan.Zero), 6);
        playback.Read(output);
        const int sound = (int)(0.02 * 48000);
        Assert.Equal((0.08 * 48000 + 2000) / 100_000, output[2000], 5);
        Assert.Equal(1 + (0.08 * 48000 + sound + 1) / 100_000, output[sound + 1], 4);
        Assert.True(output[sound - 1] < 0.1 && output[sound + 3] < 0.1);
        // The change was asked for 4096 frames into the stream: until it is heard the cursor waits there.
        Assert.Equal(0.08, playback.PositionAt(TimeSpan.FromSeconds(4000 / 48000d)), 6);
        Assert.Equal(0.08 + 1000 / 48000d, playback.PositionAt(TimeSpan.FromSeconds(5096 / 48000d)), 6);

        // Half speed: a sound's place is twice as far away.
        playback.Play(0.49, 0.5);
        playback.Read(output);
        playback.Read(output);
        Assert.Equal(0.49 + 500 / 48000d / 2, playback.PositionAt(TimeSpan.FromSeconds((8192 + 500) / 48000d)), 6);

        playback.Play(-0.01, 1); // before the song: silent, then in time
        playback.Read(output);
        Assert.Equal(0, output[400], 5);
        Assert.Equal(520 / 100_000f, output[1000], 5);
    }
}
