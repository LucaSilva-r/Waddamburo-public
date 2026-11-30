using System.Runtime.InteropServices;
using SkiaSharp;
using Svg.Skia;

namespace Waddamburo.App.Presentation;

/// <summary>
/// SVG textures of movie packages (docs/development/free-movies.md): drawn once, when the package loads,
/// at the document's own size times the package's texture scale.
/// </summary>
internal static class SvgTextures
{
    private const int MaxSide = 8192;

    /// <summary>
    /// The drawing at <paramref name="width"/> x <paramref name="height"/> pixels (the size a shape shows it at); a drawing
    /// of one flat colour (a background, a bar) stays tiny, as it looks the same at any size.
    /// </summary>
    public static (int Width, int Height, byte[] Rgba)? DecodeAt(byte[] svg, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"An SVG texture of {width} x {height} is too large ({MaxSide} at most).");
        using var document = new SKSvg();
        using var stream = new MemoryStream(svg);
        if (document.Load(stream) is not { } picture || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
            return null;
        var ownWidth = (int)MathF.Ceiling(picture.CullRect.Width);
        var ownHeight = (int)MathF.Ceiling(picture.CullRect.Height);
        if (ownWidth > MaxSide || ownHeight > MaxSide)
            throw new InvalidDataException($"An SVG texture of {ownWidth} x {ownHeight} is too large ({MaxSide} at most).");
        if (ownWidth == width && ownHeight == height)
            return rasterize(picture, width, height);
        // Probe at a small size first when the document's own size is small; large drawings rasterize straight at target.
        if (ownWidth <= 256 && ownHeight <= 256)
        {
            var own = rasterize(picture, ownWidth, ownHeight);
            if (flat(own.Rgba))
                return own;
        }
        return rasterize(picture, width, height);
    }

    // Draw directly into a pinned managed byte[] so Skia never allocates large native SKBitmap buffers
    // (which fragment glibc per-thread malloc arenas on Linux) and we avoid a redundant bitmap.Bytes copy.
    private static (int Width, int Height, byte[] Rgba) rasterize(SKPicture picture, int width, int height)
    {
        var rgba = new byte[checked(width * height * 4)];
        var pin = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var surface = SKSurface.Create(info, pin.AddrOfPinnedObject(), width * 4);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(width / picture.CullRect.Width, height / picture.CullRect.Height);
            canvas.Translate(-picture.CullRect.Left, -picture.CullRect.Top);
            canvas.DrawPicture(picture);
        }
        finally
        {
            pin.Free();
        }
        return (width, height, rgba);
    }

    private static bool flat(byte[] rgba)
    {
        var first = BitConverter.ToUInt32(rgba, 0);
        for (var index = 4; index < rgba.Length; index += 4)
            if (BitConverter.ToUInt32(rgba, index) != first)
                return false;
        return true;
    }

    /// <summary>The drawing as straight RGBA rows; null when the bytes are not an SVG with a size.</summary>
    public static (int Width, int Height, byte[] Rgba)? Decode(byte[] svg, float scale = 1)
    {
        using var document = new SKSvg();
        using var stream = new MemoryStream(svg);
        if (document.Load(stream) is not { } picture || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
            return null;
        var width = (int)MathF.Ceiling(picture.CullRect.Width * scale);
        var height = (int)MathF.Ceiling(picture.CullRect.Height * scale);
        if (width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"An SVG texture of {width} x {height} is too large ({MaxSide} at most).");
        return rasterize(picture, width, height);
    }
}
