using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// SVG drawing through the native waddamburo_texture library (lunasvg): the one SVG renderer on every platform.
/// </summary>
public static partial class SvgRaster
{
    /// <summary>The document's own size; false when the bytes are not an SVG with one.</summary>
    public static bool Size(byte[] svg, out float width, out float height) =>
        size(svg, (uint)svg.Length, out width, out height) == 0;

    /// <summary>The drawing stretched to <paramref name="width"/> x <paramref name="height"/>, straight RGBA rows.</summary>
    public static byte[] Render(byte[] svg, int width, int height)
    {
        var rgba = new byte[checked(width * height * 4)];
        if (render(svg, (uint)svg.Length, (uint)width, (uint)height, rgba) != 0)
            throw new InvalidDataException("An SVG texture could not be drawn.");
        return rgba;
    }

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_svg_size")]
    private static partial int size(byte[] svg, uint length, out float width, out float height);

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_svg_render")]
    private static partial int render(byte[] svg, uint length, uint width, uint height, [Out] byte[] rgba);
}
