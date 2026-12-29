using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Scenes;

/// <summary>
/// A name board's name as host text (Latin and Japanese alike, in the game font) over the board's
/// <c>names</c> clip, where its kana glyphs would go: centred at (155, 45) in the clip, glyph rows 29-61
/// (measured on Green's player_name.lm, the same with and without a title).
/// </summary>
public static class NameText
{
    public const string Prefix = "name:";
    public const string RankedPrefix = "ranked-name:";

    /// <summary>
    /// The name's box in the names clip: 176x24, the player setup overlay's own box, so names are the same
    /// size everywhere (the boards show at about their authored scale; user-preferred over a fitted 187x26).
    /// </summary>
    public static readonly LumenNativeSurfacePlacement Box = new(155 - 88, 45 - 12, 176, 24);

    /// <summary>Leaves a gap after the rank and an inset from the rounded right edge; text keeps its height.</summary>
    public static readonly LumenNativeSurfacePlacement RankedBox = new(130, 33, 122, 24);

    public static LumenNativeSurfaceKey Key(string name, bool ranked = false) => new((ranked ? RankedPrefix : Prefix) + name);

    public static bool TryParse(LumenNativeSurfaceKey key, out string name) => TryParse(key, out name, out _);

    public static bool TryParse(LumenNativeSurfaceKey key, out string name, out bool ranked)
    {
        ranked = key.Value.StartsWith(RankedPrefix, StringComparison.Ordinal);
        name = ranked ? key.Value[RankedPrefix.Length..]
            : key.Value.StartsWith(Prefix, StringComparison.Ordinal) ? key.Value[Prefix.Length..] : "";
        return name.Length > 0;
    }

    /// <summary>Positions the title and player name after the board has applied its layout.</summary>
    public static void ShowBoard(LumenPlayer board, string path, string name, bool ranked = false)
    {
        // Centre the dynamic title in the upper strip without moving the plate or rank.
        board.SetInstanceOffset($"{path}/titlename", 0, 1);
        board.SetInstanceOverlay($"{path}/names", string.IsNullOrWhiteSpace(name) ? null : Key(name, ranked), ranked ? RankedBox : Box);
    }
}

/// <summary>
/// A play speed's text (1.3x) on Song Select's option board, drawn in place of Green's speed art as the
/// name tags' names are (white in a black outline, their box). Speed 1.0 keeps Green's ふつう: null.
/// </summary>
public static class SpeedText
{
    // A name tag's lettering (NameText.Box's proportions) centred on the label art, in
    // its clip's own coordinates (measured once, before any text covers it).
    public static LumenNativeSurfacePlacement LabelBox(LumenPlayer player, string clip)
    {
        // A third larger than a name tag: the board's pill is drawn smaller than the name boards.
        var (width, height) = (NameText.Box.Width * 1.3f, NameText.Box.Height * 1.3f);
        if (player.TryGetInstanceBounds(clip, out var bounds) && player.TryGetInstanceTransform(clip, out var transform)
            && transform.M11 != 0 && transform.M22 != 0)
            return new((bounds.X + bounds.Width / 2 - transform.X) / transform.M11 - width / 2,
                (bounds.Y + bounds.Height / 2 - transform.Y) / transform.M22 - height / 2, width, height);
        return new(-width / 2, -height / 2, width, height); // ponytail: centred on the clip when the art cannot be measured
    }

    public const string Prefix = "speed:";

    public static LumenNativeSurfaceKey? Key(int index, LumenNativeSurfacePlacement box) => index <= 0 ? null
        : new(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Prefix}{(int)Math.Round(box.Width)}x{(int)Math.Round(box.Height)}:{TaikoPlayOptions.SpeedText(index)}"));

    public static bool TryParse(LumenNativeSurfaceKey key, out int width, out int height, out string text)
    {
        (width, height, text) = (0, 0, "");
        if (!key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var rest = key.Value[Prefix.Length..];
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        var x = rest.IndexOf('x', StringComparison.Ordinal);
        return colon > x && x > 0 && int.TryParse(rest[..x], out width) && int.TryParse(rest[(x + 1)..colon], out height)
            && (text = rest[(colon + 1)..]).Length > 0;
    }
}
