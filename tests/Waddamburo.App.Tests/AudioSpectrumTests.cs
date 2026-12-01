using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.OsuLazer;

namespace Waddamburo.App.Tests;

public sealed class AudioSpectrumTests
{
    [Fact]
    public void LowFrequencySinePeaksInBassBands()
    {
        var spectrum = new AudioSpectrum(48_000);
        var samples = sineWave(48_000, 100f, AudioSpectrum.FftSize, amplitude: 0.8f);
        for (var i = 0; i < 12; i++)
            spectrum.Update(samples);

        Assert.True(spectrum.Bass > 0.35f, $"Expected strong bass, got {spectrum.Bass}.");
        Assert.True(spectrum.Energy > 0.05f, $"Expected non-zero energy, got {spectrum.Energy}.");
        var peakBand = indexOfMax(spectrum.Bands);
        Assert.InRange(peakBand, 0, 3);
    }

    [Fact]
    public void HighFrequencySinePeaksInUpperBands()
    {
        var spectrum = new AudioSpectrum(48_000);
        var samples = sineWave(48_000, 4_000f, AudioSpectrum.FftSize, amplitude: 0.8f);
        for (var i = 0; i < 12; i++)
            spectrum.Update(samples);

        var peakBand = indexOfMax(spectrum.Bands);
        Assert.InRange(peakBand, 10, AudioSpectrum.BandCount - 1);
    }

    [Fact]
    public void DecayConvergesToZero()
    {
        var spectrum = new AudioSpectrum(48_000);
        var samples = sineWave(48_000, 200f, AudioSpectrum.FftSize, amplitude: 0.8f);
        for (var i = 0; i < 10; i++)
            spectrum.Update(samples);
        Assert.True(spectrum.Energy > 0.05f);

        for (var i = 0; i < 120; i++)
            spectrum.Decay();

        Assert.Equal(0f, spectrum.Energy);
        Assert.Equal(0f, spectrum.Bass);
        foreach (var band in spectrum.Bands)
            Assert.Equal(0f, band);
    }

    [Fact]
    public void MixerSamplesMusicBusesOnly()
    {
        var format = new SdlAudioFormat(48_000, 2);
        var mixer = new AudioMixer(format);
        var mono = sineWave(48_000, 120f, 2048, amplitude: 0.7f);
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++)
            stereo[i * 2] = stereo[i * 2 + 1] = mono[i];
        var clip = new AudioClip(format, stereo);

        // MenuSound should not appear in SampleMusic.
        mixer.Play(clip, AudioBus.MenuSound, loop: false);
        var mixBuffer = new float[1024 * 2];
        mixer.Render(mixBuffer);
        var monitor = new float[AudioSpectrum.FftSize];
        Assert.False(mixer.SampleMusic(monitor));

        // Preview bus should appear in SampleMusic even when master volume is lowered.
        mixer.MasterVolume = 0.2f;
        mixer.Play(clip, AudioBus.Preview, loop: false);
        mixer.Render(mixBuffer);
        Assert.True(mixer.SampleMusic(monitor));
        Assert.Contains(monitor, static s => MathF.Abs(s) > 0.1f);
    }

    [Fact]
    public void OsuBackgroundParserAndCatalogProviderResolveBackgroundAsset()
    {
        const string osuText = """
            osu file format v14

            [Events]
            //Background and Video events
            0,0,"bg/cover.jpg",0,0
            Video,100,"pv.mp4"

            [TimingPoints]
            0,500,4,1,0,100,1,0
            """;
        Assert.Equal("bg/cover.jpg", OsuTaikoChartReader.Background(osuText));

        var audioHash = new string('a', 64);
        var bgHash = new string('b', 64);
        var chartHash = new string('c', 64);
        var snapshot = new OsuLazerSnapshot(1,
        [
            new OsuLazerBeatmapSet(
                Guid.NewGuid(),
                DeletePending: false,
                [new OsuLazerFile("audio.mp3", audioHash), new OsuLazerFile("bg/cover.jpg", bgHash)],
                [
                    new OsuLazerBeatmap(
                        Guid.NewGuid(), "Oni", "taiko", "Song", "Song", "Artist", "Artist", "Mapper",
                        "audio.mp3", 1000, chartHash, "md5", 5.0, Hidden: false)
                    {
                        BackgroundFilename = "bg/cover.jpg",
                    },
                ]),
        ]);

        var contribution = OsuLazerCatalogProvider.CreateContribution(snapshot);
        var song = Assert.Single(contribution.Songs);
        Assert.NotNull(song.BackgroundAsset);
        Assert.Equal($"file:{bgHash}", song.BackgroundAsset!.StableId);
    }

    private static float[] sineWave(int sampleRate, float hz, int length, float amplitude)
    {
        var samples = new float[length];
        for (var i = 0; i < length; i++)
            samples[i] = MathF.Sin(2f * MathF.PI * hz * i / sampleRate) * amplitude;
        return samples;
    }

    private static int indexOfMax(ReadOnlySpan<float> values)
    {
        var best = 0;
        for (var i = 1; i < values.Length; i++)
            if (values[i] > values[best])
                best = i;
        return best;
    }
}
