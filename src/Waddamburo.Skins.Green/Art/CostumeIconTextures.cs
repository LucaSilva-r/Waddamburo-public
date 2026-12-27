using Waddamburo.Formats.Nut;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Skins.Green.Art;

/// <summary>
/// Costume picker icons (entry UpdateFillrect): Green's nutdata/S11100-1/appendable/NN/costume*_icon
/// NUTs, concatenated in set order so the texture index is the costume / head / body id (the counts
/// match the model files). Decoded and uploaded on first use.
/// </summary>
public sealed class CostumeIconTextures(SdlApplication application, NutData nutData, string dataRoot)
{
    // Entry ICONTYPE_COSTUME / _HEAD / _BODY icons, then the matching name plates.
    private static readonly string[] SetNames =
        ["costume_icon", "costume_head_icon", "costume_body_icon", "costume_name", "costume_head_name", "costume_body_name"];

    private readonly Dictionary<(int Type, int Id, bool Centred), RenderTextureId?> _icons = [];
    private RenderTextureId? _missing;
    // ponytail: Green's cabinet folder; other titles keep their icons under their own id.
    private readonly string[] _folders = Directory.Exists(Path.Combine(dataRoot, "nutdata", "S11100-1", "appendable"))
        ? [.. Directory.GetDirectories(Path.Combine(dataRoot, "nutdata", "S11100-1", "appendable")).Select(Path.GetFileName).Order(StringComparer.Ordinal)!]
        : [];

    public static LumenNativeSurfaceKey Key(int type, int id) => new($"costume-icon:{type}:{id}");

    /// <summary>
    /// An icon (sets 0-2) cut to its drawing and centred in a square: the icons' own images leave uneven clear margins
    /// (the entry's slots expect them), so a picker that centres its pictures takes this one.
    /// </summary>
    public static LumenNativeSurfaceKey Centred(int type, int id) => new($"costume-icon:{type}:{id}:c");

    /// <summary>Whether a surface is a costume icon (sets 0-2, pixel art; not the name plates).</summary>
    public static bool IsIcon(LumenNativeSurfaceKey key) =>
        key.Value.StartsWith("costume-icon:", StringComparison.Ordinal) && key.Value.Length > 14 && key.Value[13] is '0' or '1' or '2' && key.Value[14] == ':';

    /// <summary>The name plate of the same entry (sets 3-5).</summary>
    public static LumenNativeSurfaceKey NameKey(int type, int id) => Key(type + 3, id);

    /// <summary>
    /// How many costumes set <paramref name="type"/> (0 kigurumi, 1 head, 2 body) can show: an icon and a name plate each
    /// (Green has a body icon without its plate; an unresolved plate crashed the entry).
    /// </summary>
    public int Count(int type) => Math.Min(count(type), count(type + 3));

    private int count(int set) => _folders.Sum(folder => nutData.Textures($"S11100-1/appendable/{folder}/{SetNames[set]}/{SetNames[set]}.nut").Length);

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        // Every native surface asks (titles too, every frame): the prefix first, the split only for ours.
        if (!key.Value.StartsWith("costume-icon:", StringComparison.Ordinal))
            return null;
        var parts = key.Value.Split(':');
        if (parts.Length is not (3 or 4) || parts[0] != "costume-icon" || !int.TryParse(parts[1], out var type)
            || (uint)type >= (uint)SetNames.Length || !int.TryParse(parts[2], out var id) || id < 0
            || parts.Length == 4 && (parts[3] != "c" || type >= 3))
            return null;
        var centred = parts.Length == 4;
        // The id counts through the sets' NUTs, folder after folder.
        var index = id;
        foreach (var folder in _folders)
        {
            var path = $"S11100-1/appendable/{folder}/{SetNames[type]}/{SetNames[type]}.nut";
            var textures = nutData.Textures(path);
            if (index >= textures.Length)
            {
                index -= textures.Length;
                continue;
            }
            if (type >= 3)
                return nutData.Texture(path, index);
            // The icons (not the name plates) are pixel art: whole pixels, smoothed only in between, never upscaled.
            if (_icons.TryGetValue((type, id, centred), out var icon))
                return icon;
            var (sourceWidth, sourceHeight, source) = ((int)textures[index].Width, (int)textures[index].Height, NutTextureDecoder.DecodeRgba8(textures[index]));
            if (centred)
                (sourceWidth, sourceHeight, source) = Squared(sourceWidth, sourceHeight, source, minimumSide: 96);
            var (width, height, pixels) = PixelArt.Enlarge(sourceWidth, sourceHeight, source);
            return _icons[(type, id, centred)] = application.UploadRgba8((uint)width, (uint)height, pixels);
        }
        // Not in this Green (an account can wear a body with no name plate): nothing to see, rather than no surface at all.
        return _missing ??= application.UploadRgba8(1, 1, new byte[4]);
    }

    /// <summary>RGBA cut to its drawn pixels (alpha above 0) and centred in a clear square at least as large as its longer side.</summary>
    public static (int Width, int Height, byte[] Rgba) Squared(int width, int height, byte[] rgba, int minimumSide = 0)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (rgba[(y * width + x) * 4 + 3] != 0)
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        if (right < 0)
            return (width, height, rgba);
        var (drawnWidth, drawnHeight) = (right - left + 1, bottom - top + 1);
        var side = Math.Max(minimumSide, Math.Max(drawnWidth, drawnHeight));
        var (offsetX, offsetY) = ((side - drawnWidth) / 2, (side - drawnHeight) / 2);
        var square = new byte[side * side * 4];
        for (var y = 0; y < drawnHeight; y++)
            Array.Copy(rgba, ((top + y) * width + left) * 4, square, ((offsetY + y) * side + offsetX) * 4, drawnWidth * 4);
        return (side, side, square);
    }
}
