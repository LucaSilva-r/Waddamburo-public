using Waddamburo.Game;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

/// <summary>What a start makes hundreds of: each made once, and the same as the long way round.</summary>
public sealed class LaunchMemoryTests
{
    [Theory]
    [InlineData(5, 3, 9, 6)]
    [InlineData(0, 0, 4, 4)]
    [InlineData(13, 15, 3, 1)]
    [InlineData(0, 0, 32, 16)]
    public void APieceOfASheetIsWhatTheWholeSheetShowsThere(int left, int top, int width, int height)
    {
        if (!Bc7.Available)
            return;
        const int Wide = 32, High = 16;
        var pixels = new byte[Wide * High * 4];
        new Random(1).NextBytes(pixels);
        LumenTextureContent.Bc7Decoder = static (blocks, wide, high) => Bc7.Decode(blocks.Span, wide, high);
        var blocks = new LumenTextureContent(0, Wide, High, []) { Bc7 = Bc7.Encode(pixels, Wide, High) };
        foreach (var sheet in (LumenTextureContent[])[blocks, new(0, Wide, High, [.. pixels])])
        {
            var whole = sheet.Pixels();
            var expected = Enumerable.Range(top, height).SelectMany(row => whole.AsSpan((row * Wide + left) * 4, width * 4).ToArray());
            Assert.Equal(expected, sheet.Piece(left, top, width, height));
        }
    }

    [Fact]
    public void ASoundIsPannedDelayedAndScaledInOneCopy()
    {
        var clip = new AudioClip(new SdlAudioFormat(1000, 2), [0.5f, 0.25f, 1f, 0f], new AudioLoopRegion(0, 2));
        Assert.Same(clip, clip.Shaped(0, 0, TimeSpan.Zero, 1));
        Assert.Equal([0.25f, 0.125f, 0.5f, 0f], clip.Shaped(0, 0, TimeSpan.Zero, 0.5f).Samples.ToArray());

        var shaped = clip.Shaped(0, -90, TimeSpan.FromMilliseconds(1), 0.5f);
        Assert.Equal(new AudioLoopRegion(1, 3), shaped.LoopRegion);
        Assert.Equal(-90, shaped.Pan);
        // silence, then the channels' mean on the left, +3 dB
        float[] expected = [0, 0, 0.375f * 0.5f * MathF.Sqrt(2), 0, 0.5f * 0.5f * MathF.Sqrt(2), 0];
        foreach (var (wanted, sample) in expected.Zip(shaped.Samples.ToArray()))
            Assert.Equal(wanted, sample, 1e-5f);
        Assert.Equal(2, clip.Shaped(-1200, 0, TimeSpan.Zero, 1).FrameCount / clip.FrameCount); // an octave down: twice as long
    }
}
