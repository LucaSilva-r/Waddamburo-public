using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class UnfilteredArtTests
{
    private static RenderQuad quad(float left, float top, float right, float bottom) => RenderQuad.FromRectangles(new RenderTextureId(1),
        new RenderRectangle(0, 0, 0.1f, 0.1f), new RenderRectangle(left / 2048, top / 1024, (right - left) / 2048, (bottom - top) / 1024),
        new RenderColor(1, 1, 1, 1), new RenderColor(0, 0, 0, 0));

    [Theory]
    [InlineData(4.5f, 0.5f, 133.5f, 129.5f, 4, 0, 134, 130)] // the loader's inset: undone
    [InlineData(133.5f, 0.5f, 4.5f, 129.5f, 134, 0, 4, 130)] // mirrored
    [InlineData(4, 8, 134, 138, 4, 8, 134, 138)] // whole already
    [InlineData(0.5f, 0.5f, 2047.5f, 1023.5f, 0, 0, 2048, 1024)] // the whole texture
    [InlineData(4.25f, 8, 5, 9, 4.25f, 8, 5, 9)] // a cut of something else: left alone
    public void ASpriteIsReadToItsTexelsEdges(float left, float top, float right, float bottom, float toLeft, float toTop, float toRight, float toBottom)
    {
        var moved = RenderDevice.OnTexels(quad(left, top, right, bottom), (2048, 1024));
        Assert.Equal(toLeft, moved.TopLeft.U * 2048, 2);
        Assert.Equal(toTop, moved.TopLeft.V * 1024, 2);
        Assert.Equal(toRight, moved.BottomRight.U * 2048, 2);
        Assert.Equal(toBottom, moved.BottomRight.V * 1024, 2);
        Assert.Equal((moved.BottomRight.U, moved.TopLeft.V), (moved.TopRight.U, moved.TopRight.V));
        Assert.Equal((moved.TopLeft.U, moved.BottomRight.V), (moved.BottomLeft.U, moved.BottomLeft.V));
    }
}
