namespace Waddamburo.Skins.Green.Art;

/// <summary>
/// Pixel art in the game's data, which nothing in the files marks: NTP3 headers carry no filter field and
/// every Lumen bitmap fill is Flash's smoothed kind (0x40/0x41, never 0x42/0x43), so it is listed here by
/// hand (checked in the viewer). It is never AI-upscaled; it is enlarged by whole pixels instead (nearest
/// neighbour), and the renderer's bilinear filter only smooths what is left between pixels ("sharp bilinear").
/// </summary>
public static class PixelArt
{
    // The Super Mario Bros. gameplay skin: all of it.
    private static readonly string[] Archives = ["enso_mario"];

    // Enlarged at most this far, and to at most this many pixels on the long side (uploaded as RGBA): a
    // screen-wide 1280 strip gets x3, a 4K screen's own scale.
    private const int MaxFactor = 4, MaxSide = 4096;

    // Single textures of other movies, by index and size (checked in the viewer): the entry's dress-up menu icons (Don,
    // hangers, hat and shirt, kigurumi, question mark), AI-upscaled into blobs (reported by the user).
    private static readonly (string Movie, (int Index, int Width, int Height)[] Textures)[] Single =
    [
        ("entry.lm", [(322, 96, 96), (323, 80, 80), (324, 80, 80), (325, 80, 80), (326, 80, 80), (344, 80, 80), (345, 80, 80)]),
    ];

    /// <summary>
    /// A movie's pixel-art textures (<see cref="Single"/>) enlarged by whole pixels and kept from the upscaler; the
    /// rest of the movie as it is. <paramref name="made"/> hears each new one.
    /// </summary>
    public static void EnlargeSingle(Waddamburo.Game.LumenMovieContent content, Action<byte[]> made)
    {
        foreach (var (movie, textures) in Single)
        {
            if (content.Name != movie && !content.Name.EndsWith("/" + movie, StringComparison.Ordinal))
                continue;
            content.ReplaceTextures((texture, index) =>
            {
                if (!textures.Contains((index, texture.Width, texture.Height)))
                    return texture;
                var (width, height, enlarged) = Enlarge(texture.Width, texture.Height, texture.Pixels());
                made(enlarged);
                return new Waddamburo.Game.LumenTextureContent(texture.Index, width, height,
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(enlarged)) { Upscalable = false };
            });
        }
    }

    /// <summary>Whether a Lumen archive (e.g. "enso_mario/packeddata.ddp") is pixel art.</summary>
    public static bool IsArchive(string archiveId) =>
        Archives.Any(name => archiveId.Replace('\\', '/').Split('/')[0].Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every texture of a movie enlarged by whole pixels; <paramref name="made"/> hears each new one.</summary>
    public static void Enlarge(Waddamburo.Game.LumenMovieContent content, Action<byte[]> made)
    {
        content.DecodeAll();
        content.ReplaceTextures((texture, _) =>
        {
            if (System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(texture.Rgba8) is not { Length: > 0 } pixels)
                return texture;
            var (width, height, enlarged) = Enlarge(texture.Width, texture.Height, pixels);
            made(enlarged);
            return texture with { Width = width, Height = height, Rgba8 = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(enlarged) };
        });
    }

    /// <summary>The pixels enlarged by a whole factor (nearest neighbour); the same array when no factor above 1 fits.</summary>
    public static (int Width, int Height, byte[] Rgba) Enlarge(int width, int height, byte[] rgba)
    {
        var factor = Math.Min(MaxFactor, MaxSide / Math.Max(1, Math.Max(width, height)));
        if (factor < 2)
            return (width, height, rgba);
        var (outWidth, outHeight) = (width * factor, height * factor);
        var output = new byte[outWidth * outHeight * 4];
        for (var y = 0; y < outHeight; y++)
        {
            var source = (y / factor) * width * 4;
            var target = y * outWidth * 4;
            for (var x = 0; x < outWidth; x++)
                rgba.AsSpan(source + x / factor * 4, 4).CopyTo(output.AsSpan(target + x * 4));
        }
        return (outWidth, outHeight, output);
    }
}
