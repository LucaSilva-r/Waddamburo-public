using System.Collections.Immutable;

namespace Waddamburo.Formats.Text;

/// <summary>Where text sits along its line (start = left, or top when vertical), or across its lines.</summary>
public enum TextAlign { Start, Center, End }

/// <summary>What a text too big for its box does.</summary>
public enum TextFit
{
    /// <summary>Nothing: it runs out of the box.</summary>
    Clip,
    /// <summary>The whole font shrinks.</summary>
    Shrink,
    /// <summary>Squeezed along the line only (as the game's titles).</summary>
    Squeeze,
    /// <summary>Broken into lines, then shrunk if still too big.</summary>
    Wrap,
    /// <summary>One line, shrunk no smaller than <see cref="TextStyle.MinSize"/> (none: not at all), then cut with "…".</summary>
    Ellipsis,
}

/// <summary>A gradient colour (0xRRGGBBAA) at <see cref="At"/> (0..1 between the layer's From and To).</summary>
public readonly record struct GradientStop(float At, uint Rgba);

/// <summary>
/// One layer of a text's look: its shape grown outwards by <see cref="Grow"/> (0: the glyphs themselves), moved,
/// blurred, and painted from <see cref="Top"/> to <see cref="Bottom"/> (0xRRGGBBAA) along <see cref="Angle"/> degrees
/// (0: top to bottom, 90: left to right), <see cref="Top"/> up to <see cref="From"/> and <see cref="Bottom"/> from
/// <see cref="To"/> (0..1 across each line, or the whole text with <see cref="OverText"/>). A title with a shadow, a
/// black border, a red border and a white fill is four layers, back to front. With <see cref="Wrap"/> the shape grown is
/// not the text but the layers in front of it as placed (a border around a fake-3D highlight follows the highlight).
/// </summary>

public sealed record TextLayer(float Grow = 0, float OffsetX = 0, float OffsetY = 0, float Blur = 0,
    uint Top = 0xffffffff, uint Bottom = 0xffffffff, float Angle = 0, float From = 0, float To = 1, bool OverText = false,
    bool Wrap = false, ImmutableArray<GradientStop> Stops = default)
{
    // Stops: a gradient of more than two colours (empty: Top to Bottom). Each stop's At is 0..1 between From and To,
    // ascending; Top and Bottom are the first and last stop's colours.
    public static TextLayer Solid(uint rgba, float grow = 0) => new(grow, Top: rgba, Bottom: rgba);
}

/// <summary>
/// How a text looks and sits in its box. Lengths are in the box's own units (the movie's pixels).
/// <see cref="Font"/> names a font the host resolves (the skin's, or the game's).
/// </summary>
public sealed record TextStyle(
    string Font,
    float Size,
    ImmutableArray<TextLayer> Layers,
    float LetterSpacing = 0,
    float LineHeight = 0,
    float Slant = 0,
    TextAlign Align = TextAlign.Start,
    TextAlign VerticalAlign = TextAlign.Center,
    TextFit Fit = TextFit.Shrink,
    bool Vertical = false,
    int MaxLines = 0,
    float MinSize = 0,
    bool Collapse = true)
{
    // MaxLines: with Wrap, at most that many lines, the last cut with "…". MinSize: Shrink, Wrap and Ellipsis go no
    // smaller (what still does not fit is cut, or runs out with Shrink). Collapse: runs of spaces (tabs, full-width) are
    // one, none at a line's ends.

    /// <summary>How far the layers reach out of the text (grow + blur + offset): the renderer keeps the text that far in.</summary>
    public float Reach
    {
        get
        {
            // Front to back: a wrapping layer reaches past the layers in front of it.
            float front = 0, reach = 0;
            for (var i = Layers.IsDefault ? -1 : Layers.Length - 1; i >= 0; i--)
            {
                var layer = Layers[i];
                var shape = Math.Max(layer.Grow, 0) + Math.Max(Math.Abs(layer.OffsetX), Math.Abs(layer.OffsetY)) + (layer.Wrap ? front : 0);
                front = Math.Max(front, shape);
                reach = Math.Max(reach, shape + Math.Max(layer.Blur, 0));
            }
            return reach;
        }
    }
}

/// <summary>A change of font metrics at a UTF-8 byte offset within one laid-out string.</summary>
public readonly record struct TextFontRun(uint Start, float SizeRatio, string? FontPath);
