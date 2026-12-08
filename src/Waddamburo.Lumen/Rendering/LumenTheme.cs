using System.Globalization;

namespace Waddamburo.Lumen.Rendering;

/// <summary>
/// The skin's named colours (theme.json; Game/Scenes/SkinTheme): "red", and a set's members as "set.member"
/// ("course.oni", "genre.anime"). Scripts read them with Wd.color / Wd.tint, layers with "tint".
/// </summary>
public static class LumenTheme
{
    private static IReadOnlyDictionary<string, uint> s_colours = new Dictionary<string, uint>();

    /// <summary>Name to 0xRRGGBB.</summary>
    public static IReadOnlyDictionary<string, uint> Colours
    {
        get => s_colours;
        set
        {
            s_colours = value;
            Version++;
        }
    }

    /// <summary>Changes whenever <see cref="Colours"/> is set.</summary>
    public static int Version { get; private set; }

    /// <summary>A theme name, or "#rrggbb": its colour (0xRRGGBB); null when it is neither.</summary>
    public static uint? Find(string name) =>
        s_colours.TryGetValue(name, out var colour) ? colour
        : name.Length == 7 && name[0] == '#' && uint.TryParse(name.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex
        : null;
}
