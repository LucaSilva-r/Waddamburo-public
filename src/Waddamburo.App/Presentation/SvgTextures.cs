using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// SVG textures of movie packages (docs/development/free-movies.md): drawn once, when the package loads,
/// at the document's own size times the package's texture scale. lunasvg on every platform (<see cref="SvgRaster"/>).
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
        if (!SvgRaster.Size(svg, out var documentWidth, out var documentHeight))
            return null;
        var ownWidth = (int)MathF.Ceiling(documentWidth);
        var ownHeight = (int)MathF.Ceiling(documentHeight);
        if (ownWidth > MaxSide || ownHeight > MaxSide)
            throw new InvalidDataException($"An SVG texture of {ownWidth} x {ownHeight} is too large ({MaxSide} at most).");
        if (ownWidth == width && ownHeight == height)
            return (width, height, SvgRaster.Render(svg, width, height));
        // Probe at a small size first when the document's own size is small; large drawings rasterize straight at target.
        if (ownWidth <= 256 && ownHeight <= 256)
        {
            var own = SvgRaster.Render(svg, ownWidth, ownHeight);
            if (flat(own))
                return (ownWidth, ownHeight, own);
        }
        return (width, height, SvgRaster.Render(svg, width, height));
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
        if (!SvgRaster.Size(svg, out var documentWidth, out var documentHeight))
            return null;
        var width = (int)MathF.Ceiling(documentWidth * scale);
        var height = (int)MathF.Ceiling(documentHeight * scale);
        if (width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"An SVG texture of {width} x {height} is too large ({MaxSide} at most).");
        return (width, height, SvgRaster.Render(svg, width, height));
    }
}
