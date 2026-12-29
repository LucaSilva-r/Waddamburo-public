using Waddamburo.App.Tools;
using Waddamburo.Platform.Sdl.Media;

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

    [Fact]
    public void AnEndedPreviewIsNotStartedAgainUntilTheScreenGoes()
    {
        using var output = new SilentOutput();
        using var engine = new AudioEngine(output);
        using var player = new NijiiroAudioPlayer("/nowhere", engine);
        // What the song select's script does each frame: nothing plays, so it starts the preview. (A missing bank counts as
        // playing only while it opens: asked until seen.)
        bool started() => SpinWait.SpinUntil(() =>
        {
            player.PlayBgmSongSelect("song_test");
            return player.IsPlayingBgm();
        }, 200);

        Assert.True(started());
        player.EndMusic();
        Assert.False(started());
        player.StopAll();
        Assert.True(started());
    }

    private sealed class SilentOutput : IPullAudioOutput
    {
        public SdlAudioFormat Format => new(48000, 2);
        public SdlAudioFormat HardwareFormat => Format;
        public int HardwareBufferFrames => 0;
        public string Driver => "Test";
        public ulong SubmittedFrames => 0;
        public ulong QueuedFrames => 0;
        public Exception? Failure => null;
        public void Start(Action<Span<float>> render) { }
        public void Dispose() { }
    }
}
