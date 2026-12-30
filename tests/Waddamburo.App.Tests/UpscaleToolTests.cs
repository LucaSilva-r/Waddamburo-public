using System.Security.Cryptography;
using Waddamburo.App.Presentation;

namespace Waddamburo.App.Tests;

public sealed class UpscaleToolTests
{
    // The network's drift is taken back out (a flat colour ends as it was), a cut-out's edge is steep, a flat
    // translucent area stays.
    [Fact]
    public void ADoubledTextureKeepsItsColoursAndItsTransparency()
    {
        var original = new byte[4 * 4 * 4];
        for (var at = 0; at < original.Length; at += 4)
            (original[at], original[at + 1], original[at + 2], original[at + 3]) = (250, 128, 60, (byte)(at / 4 % 4 < 2 ? 0 : 200));
        var made = new byte[8 * 8 * 4];
        for (var at = 0; at < made.Length; at += 4)
            (made[at], made[at + 1], made[at + 2], made[at + 3]) = (255, 131, 61, 255);
        UpscaleTool.Finish2x(original, 4, 4, made);
        for (var at = 0; at < made.Length; at += 4)
            Assert.Equal((250, 128, 60), (made[at], made[at + 1], made[at + 2]));
        Assert.Equal([0, 0, 0, 0, 200, 200, 200, 200], Enumerable.Range(0, 8).Select(x => (int)made[(3 * 8 + x) * 4 + 3]));
    }

    // Nijiiro's 1080p art is kept at 2x and shown at two thirds of the 720p art's factor, not at all up to 1080p; the
    // names of the 3x ones (the players' caches) stay as they were; an empty sheet stays empty.
    [NativeTextureFact]
    public void ArtMadeFor1080LinesIsUpscaledTwice()
    {
        var cache = Directory.CreateTempSubdirectory("waddamburo-upscale").FullName;
        try
        {
            using var tool = UpscaleTool.Find(cache, adopt: false)!;
            var pixels = new byte[16 * 16 * 4]; // white over grey
            pixels.AsSpan().Fill(255);
            for (var at = pixels.Length / 2; at < pixels.Length; at += 4)
                pixels[at] = pixels[at + 1] = pixels[at + 2] = 90;
            var source = new UpscaleSource(16, 16, pixels, Factor: 2);
            tool.Upscale(source, 1);
            var key = UpscaleTool.Key(source);
            Assert.Equal((32u, 32u), (tool.Load(key)!.Value.Width, tool.Load(key)!.Value.Height));
            tool.Scale = 2; // 1440 lines
            Assert.Equal(24u, tool.Load(key)!.Value.Width);
            Assert.True(tool.Enlarges(2));
            tool.Scale = 1.5; // 1080
            Assert.False(tool.Enlarges(2));
            Assert.True(tool.Enlarges(3));

            byte[] named = [16, 0, 0, 0, 16, 0, 0, 0, .. pixels];
            Assert.Equal(Convert.ToHexString(SHA256.HashData(named))[..32] + ".bc7", UpscaleTool.Key(source with { Factor = 3 }));

            var empty = new UpscaleSource(32, 32, new byte[32 * 32 * 4], Factor: 2);
            tool.Upscale(empty, 1);
            tool.Scale = 3;
            var blocks = tool.Load(UpscaleTool.Key(empty))!.Value;
            Assert.All(Waddamburo.Platform.Sdl.Rendering.Bc7.Decode(blocks.Bc7.Span, 64, 64), static value => Assert.Equal(0, value));
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    // An icon is never upscaled while its movie loads (minutes on a Pentium, the game standing still): it is shown as it
    // is, and enlarged the next time.
    [NativeTextureFact]
    public void AnIconIsEnlargedInTheBackground()
    {
        var cache = Directory.CreateTempSubdirectory("waddamburo-upscale").FullName;
        try
        {
            using var tool = UpscaleTool.Find(cache, adopt: false)!;
            var icon = new Waddamburo.Game.LumenTextureContent(0, 16, 16, [.. Enumerable.Repeat((byte)200, 16 * 16 * 4)]) { UpscaleFactor = 3 };
            tool.Scale = 1;
            Assert.Same(icon, tool.Enlarged(icon, bc7: true));
            tool.Scale = 1.5;
            Assert.Same(icon, tool.Enlarged(icon, bc7: true));
            Assert.True(SpinWait.SpinUntil(() => tool.Load(UpscaleTool.Key(new UpscaleSource(icon))) is not null, TimeSpan.FromSeconds(30)));
            Assert.Equal((24, 24, false), tool.Enlarged(icon, bc7: true) is var made ? (made.Width, made.Height, made.Upscalable) : default);
            // A game texture brings its own blocks' transparency map: the larger picture needs one of its size.
            var mapped = tool.ApplyCached(icon with { Opacity = new byte[4] }, UpscaleTool.Key(new UpscaleSource(icon)), bc7: true);
            Assert.Equal((6 * 6 + 3) / 4, mapped.Opacity.Length);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }
}
