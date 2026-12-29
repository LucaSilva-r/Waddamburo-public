using Waddamburo.Skins.Green.Art;

namespace Waddamburo.Skins.Green.Tests;

public sealed class CostumeIconSquareTests
{
    [Fact]
    public void PaddingPreservesTheDrawingAtNativeSize()
    {
        var rgba = new byte[3 * 3 * 4];
        rgba[3] = 255;
        var (width, height, square) = CostumeIconTextures.Squared(3, 3, rgba, minimumSide: 5);
        Assert.Equal((5, 5), (width, height));
        Assert.Equal(255, square[(2 * width + 2) * 4 + 3]);
        Assert.Single(square, value => value != 0);
    }

    [Fact]
    public void CutsToTheDrawingAndCentresItInASquare()
    {
        // 6x4, drawn 2x1 at (0, 2): a clear margin to the right and above.
        var rgba = new byte[6 * 4 * 4];
        rgba[(2 * 6 + 0) * 4 + 3] = rgba[(2 * 6 + 1) * 4 + 3] = 255;
        var (width, height, square) = CostumeIconTextures.Squared(6, 4, rgba);
        Assert.Equal((2, 2), (width, height));
        Assert.Equal([255, 255, 0, 0], [square[3], square[7], square[11], square[15]]); // one row in two: the top one (centred down)
        Assert.Equal((6, 4), CostumeIconTextures.Squared(6, 4, new byte[6 * 4 * 4]) is var (w, h, _) ? (w, h) : default); // nothing drawn: as it was
    }
}
