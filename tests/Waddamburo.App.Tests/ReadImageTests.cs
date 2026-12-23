using Waddamburo.App.Presentation;

namespace Waddamburo.App.Tests;

public sealed class ReadImageTests
{
    // 2x1, 8-bit palette: red, then half-transparent blue. An avatar saved this way (Paint.NET) ended the game.
    private const string PalettePng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAMAAADD/I+4AAAABlBMVEX/AAAAAP9sof2OAAAAAnRSTlP/gAgPs2oAAAALSURBVHicY2BgBAAABAACv3o/SgAAAABJRU5ErkJggg==";

    [Fact]
    public void APalettePngIsRead()
    {
        var image = read(Convert.FromBase64String(PalettePng), ".png");

        Assert.Equal((2u, 1u), (image.Width, image.Height));
        Assert.Equal<byte>([255, 0, 0, 255, 0, 0, 255, 128], image.Pixels);
    }

    [Theory]
    [InlineData(".png")]
    [InlineData(".svg")]
    public void AnUnreadablePictureIsDrawnAsNothing(string extension)
    {
        Assert.Equal<byte>([0, 0, 0, 0], read("<html>not a picture"u8.ToArray(), extension).Pixels);
        Assert.Equal<byte>([0, 0, 0, 0], SongTitleTextureCache.ReadImage(Path.Combine(Path.GetTempPath(), "missing" + extension), 1).Pixels);
    }

    private static Waddamburo.Platform.Sdl.Text.RgbaTextSurface read(byte[] bytes, string extension)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(path, bytes);
        try
        {
            return SongTitleTextureCache.ReadImage(path, 1);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
