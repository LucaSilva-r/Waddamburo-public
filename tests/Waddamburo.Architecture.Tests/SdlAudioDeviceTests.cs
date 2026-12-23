using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.Architecture.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SdlAudioTestGroup
{
    public const string Name = "SDL audio";
}

[Collection(SdlAudioTestGroup.Name)]
public sealed class SdlAudioDeviceTests
{
    [Fact]
    public void PlaybackDeviceAcceptsAndClearsInterleavedFloatFrames()
    {
        using var device = new SdlAudioDevice();
        var samples = new float[256 * device.Format.Channels];

        device.Queue(samples);

        Assert.Equal(new SdlAudioFormat(48000, 2), device.Format);
        Assert.Equal(256UL, device.SubmittedFrames);
        Assert.Equal(256UL, device.QueuedFrames);
        Assert.False(string.IsNullOrWhiteSpace(device.Driver));
        Assert.True(device.HardwareBufferFrames > 0);
        device.Clear();
        Assert.Equal(0UL, device.QueuedFrames);
        device.Resume();
        device.Pause();
    }

    [Fact]
    public void DirectVoiceReplacesAndStopsItsSound()
    {
        using var device = new SdlAudioDevice();
        var voice = device.CreateDirectVoice();
        var samples = new float[4800 * device.Format.Channels];
        Array.Fill(samples, 0.1f);

        voice.Play(samples, 0.5f);
        Assert.True(voice.IsPlaying);
        voice.Play(samples, 0.5f); // over the paused device's unplayed first copy
        Assert.True(voice.IsPlaying);
        voice.Stop(0);
        Assert.False(voice.IsPlaying);
    }

    // Changing the audio output from a paused song: every sound stops, then the song is let go (unpaused).
    [Fact]
    public void ASongStoppedWhilePausedCanBeUnpaused()
    {
        using var device = new SdlAudioDevice();
        using var audio = new AudioEngine(device);
        var transport = audio.PlayTransport(new ScheduledAudioSource(new Silence(device.Format), TimeSpan.Zero, TimeSpan.Zero));
        Assert.True(SpinWait.SpinUntil(() => audio.GetPosition(transport) > TimeSpan.Zero, TimeSpan.FromSeconds(5)));
        audio.SetPaused(transport, true);
        var position = audio.GetPosition(transport);

        audio.Mixer.StopAll();
        audio.SetPaused(transport, false);

        Assert.Equal(position, audio.GetPosition(transport));
    }

    private sealed class Silence(SdlAudioFormat format) : IAudioStreamSource
    {
        public SdlAudioFormat Format => format;
        public bool IsCompleted => false;
        public Exception? Failure => null;

        public int Read(Span<float> interleavedDestination)
        {
            interleavedDestination.Clear();
            return interleavedDestination.Length;
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void QueueRequiresWholeFramesAndDisposedDeviceRejectsUse()
    {
        var device = new SdlAudioDevice();

        Assert.Throws<ArgumentException>(() => device.Queue(new float[3]));
        device.Dispose();
        device.Dispose();
        Assert.Throws<ObjectDisposedException>(() => device.Resume());
    }
}

public sealed class AudioBurstSnapTests
{
    [Theory]
    [InlineData(256, 240, 240)] // the Redmi 8's crackle: 256 against a 240-frame burst
    [InlineData(512, 240, 480)]
    [InlineData(64, 240, 240)]  // never below one burst
    [InlineData(256, 0, 256)]   // burst unknown (desktop): as asked
    [InlineData(256, 192, 192)]
    public void RequestedPeriodSnapsToWholeBursts(int requested, int burst, int expected) =>
        Assert.Equal(expected, Waddamburo.Platform.Sdl.PlatformInfo.SnapAudioFrames(requested, burst));
}
