using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class QuadTrimmerTests
{
    private const int Side = 256;

    // Alpha by pixel: a clear left half, a soft column between, a solid right half.
    private static byte[] halves(int side = Side)
    {
        var pixels = new byte[side * side * 4];
        for (var at = 0; at < side * side; at++)
            pixels[at * 4 + 3] = (byte)(at % side < side / 2 - 4 ? 0 : at % side < side / 2 ? 128 : 255);
        return pixels;
    }

    private static RenderQuad quad(uint texture, float x, float y, float width, float height, RenderColor? multiply = null, RenderBlend blend = RenderBlend.Normal) =>
        RenderQuad.FromRectangles(new(texture), new(x, y, width, height), RenderRectangle.Full, multiply ?? RenderColor.White, RenderColor.Transparent, blend: blend);

    private static double area(IEnumerable<RenderQuad> quads) =>
        quads.Sum(static q => Math.Abs((q.TopRight.X - q.TopLeft.X) * (double)(q.BottomLeft.Y - q.TopLeft.Y)));

    private static RenderQuad[] trim(RenderQuad[] quads, TextureCells? cells, RenderRectangle? region = null) =>
        new QuadTrimmer().Trim(quads, _ => cells, _ => region, stageOnly: true).ToArray();

    [Fact]
    public void ClearCellsAreNotDrawnAndTheRestStaysInPlace()
    {
        var cells = TextureCells.FromRgba8(halves(), Side, Side);
        var piece = Assert.Single(trim([quad(1, 0, 0, 1, 1)], cells));
        Assert.Equal((0.375f, 1f, 0.375f, 1f), (piece.TopLeft.X, piece.BottomRight.X, piece.TopLeft.U, piece.BottomRight.U));
        // Mirrored: the other side of the stage.
        var mirrored = quad(1, 0, 0, 1, 1);
        mirrored = mirrored with { TopLeft = mirrored.TopLeft with { X = 1 }, BottomLeft = mirrored.BottomLeft with { X = 1 },
            TopRight = mirrored.TopRight with { X = 0 }, BottomRight = mirrored.BottomRight with { X = 0 } };
        piece = Assert.Single(trim([mirrored], cells));
        Assert.Equal((0.625f, 0f), (piece.TopLeft.X, piece.BottomRight.X));
    }

    [Fact]
    public void WhatIsUnderSolidCellsIsNotDrawn()
    {
        var cells = TextureCells.FromRgba8(halves(), Side, Side);
        RenderQuad[] over(RenderQuad front) => trim([quad(1, 0.75f, 0.25f, 0.1f, 0.1f), quad(1, 0.1f, 0.25f, 0.1f, 0.1f), front], cells);
        Assert.Equal(2, over(quad(1, 0, 0, 1, 1)).Length); // the one on the right is covered
        Assert.Equal(3, over(quad(1, 0, 0, 1, 1, new(1, 1, 1, 0.9f))).Length);
        Assert.Equal(3, over(quad(1, 0, 0, 1, 1, blend: RenderBlend.Add)).Length);
        Assert.Equal(3, over(quad(1, 0, 0, 1, 1) with { MaskDepth = 1 }).Length); // it may show through a mask only
    }

    [Fact]
    public void AnAlphaOffsetOrATurnKeepsTheWholeQuad()
    {
        var cells = TextureCells.FromRgba8(halves(), Side, Side);
        var tinted = quad(1, 0, 0, 1, 1) with { AddColor = new(0, 0, 0, 0.5f) };
        Assert.Equal(tinted, Assert.Single(trim([tinted], cells)));
        var turned = quad(1, 0, 0, 1, 1) with { TopRight = new(0.9f, 0.1f, 1, 0), BottomRight = new(0.9f, 1.1f, 1, 1) };
        Assert.Equal(turned, Assert.Single(trim([turned], cells)));
    }

    [Fact]
    public void APrepassTextureIsDrawnWhereItHoldsAPicture()
    {
        var piece = Assert.Single(trim([quad(1, 0, 0, 0.5f, 1)], null, new(0.25f, 0.5f, 0.25f, 0.25f)));
        Assert.Equal((0.125f, 0.5f, 0.25f, 0.75f), (piece.TopLeft.X, piece.TopLeft.Y, piece.BottomRight.X, piece.BottomRight.Y));
        Assert.Equal((0.25f, 0.5f), (piece.TopLeft.U, piece.TopLeft.V));
    }

    // Read from the end points: never clear or solid where the decoded pixels are not.
    [NativeTextureFact]
    public void Bc7BlocksAreClearOrSolidOnlyWhenTheirPixelsAre()
    {
        var random = new Random(7);
        var pixels = halves();
        for (var at = 0; at < pixels.Length; at++)
            if (at % 4 != 3) pixels[at] = (byte)random.Next(256);
            else if (at / 4 / Side % 64 < 8) pixels[at] = (byte)random.Next(248, 256); // nearly solid rows
        var blocks = Bc7.Encode(pixels, Side, Side);
        var decoded = Bc7.Decode(blocks, Side, Side);
        var (clear, solid) = (0, 0);
        for (var block = 0; block < blocks.Length / 16; block++)
        {
            var alphas = Enumerable.Range(0, 16).Select(i => decoded[((block / 64 * 4 + i / 4) * Side + block % 64 * 4 + i % 4) * 4 + 3]).ToArray();
            var kind = Waddamburo.Formats.Nut.Bc7Opacity.Of(blocks.AsSpan(block * 16, 16));
            if ((kind & 1) != 0) { clear++; Assert.All(alphas, static alpha => Assert.Equal(0, alpha)); }
            if ((kind & 2) != 0) { solid++; Assert.All(alphas, static alpha => Assert.Equal(255, alpha)); }
        }
        Assert.InRange(clear, 900, 2048);
        Assert.InRange(solid, 1000, 2048);
    }

    [Fact]
    public void AreaDrawnNeverGrows()
    {
        var random = new Random(3);
        var pixels = new byte[Side * Side * 4];
        for (var at = 0; at < Side * Side; at++)
            pixels[at * 4 + 3] = (byte)(((at / Side / 32 * 7 + at % Side / 32 * 3) % 5) switch { 0 or 1 => 0, 2 => 90, _ => 255 });
        var cells = TextureCells.FromRgba8(pixels, Side, Side);
        for (var round = 0; round < 50; round++)
        {
            var quads = Enumerable.Range(0, 12).Select(_ => quad(1, random.NextSingle() - 0.3f, random.NextSingle() - 0.3f, random.NextSingle(), random.NextSingle())).ToArray();
            Assert.InRange(area(trim(quads, cells)), 0, area(quads) + 1e-4);
        }
    }
}
