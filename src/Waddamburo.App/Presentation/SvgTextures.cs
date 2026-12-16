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
            return (width, height, render(svg, width, height));
        // Probe at a small size first when the document's own size is small; large drawings rasterize straight at target.
        if (ownWidth <= 256 && ownHeight <= 256)
        {
            var own = render(svg, ownWidth, ownHeight);
            if (flat(own))
                return (ownWidth, ownHeight, own);
        }
        return (width, height, render(svg, width, height));
    }

    private static byte[] render(byte[] svg, int width, int height) => Bleed(SvgRaster.Render(svg, width, height), width, height);

    /// <summary>
    /// Gives clear pixels next to the art the colour of their drawn neighbours (alpha stays 0): a smoothed texture blends
    /// a clear pixel's colour into the edge, and a clear black one drew a dark ring round light art.
    /// </summary>
    public static byte[] Bleed(byte[] rgba, int width, int height)
    {
        // ponytail: two rings are enough for linear filtering (no mipmaps); more if mipmaps come.
        for (var pass = 0; pass < 2; pass++)
        {
            var source = (byte[])rgba.Clone();
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var at = (y * width + x) * 4;
                    if (source[at + 3] != 0 || (pass > 0 && (source[at] | source[at + 1] | source[at + 2]) != 0))
                        continue;
                    int r = 0, g = 0, b = 0, count = 0;
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                                continue;
                            var near = (ny * width + nx) * 4;
                            if (source[near + 3] == 0 && (pass == 0 || (source[near] | source[near + 1] | source[near + 2]) == 0))
                                continue;
                            (r, g, b, count) = (r + source[near], g + source[near + 1], b + source[near + 2], count + 1);
                        }
                    if (count > 0)
                        (rgba[at], rgba[at + 1], rgba[at + 2]) = ((byte)(r / count), (byte)(g / count), (byte)(b / count));
                }
        }
        return rgba;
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
        return (width, height, render(svg, width, height));
    }
}
