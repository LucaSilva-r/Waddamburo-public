using Waddamburo.App.Presentation;

namespace Waddamburo.App.Tests;

/// <summary>Clear pixels by the art take its colour, so smoothing draws no dark ring round light art.</summary>
public sealed class SvgBleedTests
{
    [Fact]
    public void ClearNeighboursTakeTheArtsColourAndStayClear()
    {
        // 4 x 1: white opaque, then clear black pixels.
        byte[] rgba = [255, 240, 200, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        SvgTextures.Bleed(rgba, 4, 1);

        Assert.Equal([255, 240, 200, 0], rgba[4..8]);
        Assert.Equal([255, 240, 200, 0], rgba[8..12]);
        Assert.Equal([0, 0, 0, 0], rgba[12..16]); // Past two rings: untouched.
    }
}
