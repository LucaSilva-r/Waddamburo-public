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

    private readonly Dictionary<(int Type, int Id), RenderTextureId?> _icons = [];
    // ponytail: Green's cabinet folder; other titles keep their icons under their own id.
    private readonly string[] _folders = Directory.Exists(Path.Combine(dataRoot, "nutdata", "S11100-1", "appendable"))
        ? [.. Directory.GetDirectories(Path.Combine(dataRoot, "nutdata", "S11100-1", "appendable")).Select(Path.GetFileName).Order(StringComparer.Ordinal)!]
        : [];

    public static LumenNativeSurfaceKey Key(int type, int id) => new($"costume-icon:{type}:{id}");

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
        if (parts.Length != 3 || parts[0] != "costume-icon" || !int.TryParse(parts[1], out var type)
            || (uint)type >= (uint)SetNames.Length || !int.TryParse(parts[2], out var id) || id < 0)
            return null;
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
            if (_icons.TryGetValue((type, id), out var icon))
                return icon;
            var (width, height, pixels) = PixelArt.Enlarge(textures[index].Width, textures[index].Height,
                NutTextureDecoder.DecodeRgba8(textures[index]));
            return _icons[(type, id)] = application.UploadRgba8((uint)width, (uint)height, pixels);
        }
        return null;
    }
}
