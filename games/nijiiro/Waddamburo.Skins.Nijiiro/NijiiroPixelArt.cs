using Waddamburo.Formats.Lmb;
using Waddamburo.Game;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's pixel art, which nothing in the files marks: found by a scan of every V39.06 sheet for edges without
/// antialiasing, then checked by eye. Never upscaled, and drawn without filtering.
/// </summary>
public static class NijiiroPixelArt
{
    // The dress-up menu's seven icons, 88x88 in two columns; the rest of their sheet (clouds, frames, an arrow) is smooth.
    // ponytail: the whole sheet stays as it is; upscale around the icons if its clouds ever look soft at 4K.
    private const float IconsLeft = 132 / 2048f, IconsTop = 1668 / 2048f, IconSide = 88 / 2048f;

    /// <summary>Marks a movie's pixel art as it is read; <paramref name="movie"/>: its path, in the lumen folder or whole.</summary>
    public static void Mark(string movie, LumenMovieContent content)
    {
        movie = '/' + movie.Replace('\\', '/');
        var mario = movie.Contains("/019_mario/", StringComparison.OrdinalIgnoreCase);
        if (!mario && !movie.EndsWith("/entry/costume.nulm", StringComparison.OrdinalIgnoreCase))
            return;
        content.Replace(content.Definition with
        {
            Shapes = [.. content.Definition.Shapes.Select(shape => shape with
            {
                Geometry = [.. shape.Geometry.Select(geometry => geometry with { PixelArt = mario || icon(geometry) })],
            })],
        }, [.. content.Textures.Select(static texture => texture with { Upscalable = false })]);
    }

    private static bool icon(LmbShapeGeometry geometry) => !geometry.Vertices.IsEmpty
        && geometry.Vertices.Min(static vertex => vertex.U) >= IconsLeft && geometry.Vertices.Min(static vertex => vertex.V) >= IconsTop
        && geometry.Vertices.Max(static vertex => vertex.U) - geometry.Vertices.Min(static vertex => vertex.U) > IconSide * .9f;
}
