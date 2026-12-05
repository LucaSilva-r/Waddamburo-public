using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Waddamburo.Formats.Text;

/// <summary>
/// A <see cref="TextStyle"/> as skins write it (text.json's styles, a movie.json text field's own settings):
/// <code>
/// { "font": "pop", "size": 64, "spacing": -6, "lineHeight": 1.1, "slant": 0.12,
///   "align": "center", "valign": "center", "fit": "squeeze", "vertical": false,
///   "maxLines": 2, "minSize": 24, "collapse": true,
///   "layers": [ { "grow": 17, "offset": [4, 5], "blur": 6, "color": "#000000b0" },
///               { "grow": 9, "color": "#e01818" },
///               { "color": ["#ffffff", "#c8c8d0"], "gradient": { "angle": 20, "from": 0.3, "to": 0.7, "over": "line" } } ] }
/// </code>
/// Colours are "#rrggbb" or "#rrggbbaa", or [top, ..., bottom] (2 to 16) for a gradient over each line; its colours sit
/// evenly between from and to, or where "gradient": { "stops": [0, 0.2, 1] } puts them (one per colour, 0..1 ascending). "color" outside the layers
/// sets the front layer's (the fill). Settings merge: a field's own over its style's over the defaults.
/// </summary>
public static class TextStyleJson
{
    /// <summary>The style keys (a text field may set any of them, besides its own rect, style, text and bind).</summary>
    public static readonly ImmutableHashSet<string> Keys =
        ["font", "size", "spacing", "lineHeight", "slant", "align", "valign", "fit", "vertical", "layers", "color",
            "maxLines", "minSize", "collapse"];

    /// <summary><paramref name="over"/>'s settings over <paramref name="under"/>'s (a new object; "color" applies last).</summary>
    public static JsonObject Merge(JsonObject under, JsonObject over)
    {
        var merged = (JsonObject)under.DeepClone();
        foreach (var (key, value) in over)
            if (Keys.Contains(key))
                merged[key] = value?.DeepClone();
        // New layers bring their own colours: a "color" from underneath does not repaint them.
        if (over.ContainsKey("layers") && !over.ContainsKey("color"))
            merged.Remove("color");
        return merged;
    }

    /// <summary>Reads a merged style. A mistake throws <see cref="FormatException"/> naming the setting.</summary>
    public static TextStyle Parse(JsonObject style)
    {
        foreach (var (key, _) in style)
            if (!Keys.Contains(key))
                throw new FormatException($"\"{key}\" is no text setting (one of {string.Join(", ", Keys.Order(StringComparer.Ordinal))}).");
        var layers = style["layers"] is JsonArray list
            ? list.Select((layer, index) => parseLayer(layer as JsonObject ?? throw new FormatException($"layers[{index}] is not an object."), index)).ToList()
            : [new TextLayer(Top: 0x000000ff, Bottom: 0x000000ff)];
        if (layers.Count is 0 or > 16)
            throw new FormatException("A text style has 1 to 16 layers.");
        if (style["color"] is { } fill)
        {
            var (top, bottom, stops) = colours(fill, "color", null);
            layers[^1] = layers[^1] with { Top = top, Bottom = bottom, Stops = stops };
        }
        var size = number(style, "size", 24);
        if (size is < 1 or > 512)
            throw new FormatException("\"size\" is 1 to 512.");
        return new TextStyle(
            style["font"]?.GetValue<string>() ?? "game",
            size,
            [.. layers],
            number(style, "spacing", 0),
            number(style, "lineHeight", 0),
            number(style, "slant", 0),
            align(style, "align", TextAlign.Start),
            align(style, "valign", TextAlign.Center),
            style["fit"]?.GetValue<string>() switch
            {
                null or "shrink" => TextFit.Shrink,
                "clip" => TextFit.Clip,
                "squeeze" => TextFit.Squeeze,
                "wrap" => TextFit.Wrap,
                "ellipsis" => TextFit.Ellipsis,
                var other => throw new FormatException($"\"fit\" is clip, shrink, squeeze, wrap or ellipsis, not \"{other}\"."),
            },
            style["vertical"]?.GetValue<bool>() ?? false,
            (int)number(style, "maxLines", 0),
            number(style, "minSize", 0),
            style["collapse"]?.GetValue<bool>() ?? true);
    }

    /// <summary>
    /// A JSON number, whatever it was made from (read from text, or set from code as an int, a float or a double: a
    /// JsonValue made from code converts only to its own type); null when it is no number.
    /// </summary>
    public static double? Number(JsonNode? node) => node is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    /// <summary>"#rrggbb" or "#rrggbbaa" as 0xRRGGBBAA.</summary>
    public static uint Colour(string text, string what)
    {
        if (text.Length is 7 or 9 && text[0] == '#' && uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return text.Length == 7 ? value << 8 | 0xff : value;
        throw new FormatException($"\"{what}\" needs a colour like \"#ffcc00\" or \"#ffcc0080\", not \"{text}\".");
    }

    private static TextLayer parseLayer(JsonObject layer, int index)
    {
        foreach (var (key, _) in layer)
            if (key is not ("grow" or "offset" or "blur" or "color" or "gradient" or "wrap"))
                throw new FormatException($"layers[{index}]: \"{key}\" is no layer setting (grow, offset, blur, color, gradient, wrap).");
        float x = 0, y = 0;
        if (layer["offset"] is JsonArray { Count: 2 } offset && Number(offset[0]) is { } ox && Number(offset[1]) is { } oy)
            (x, y) = ((float)ox, (float)oy);
        else if (layer["offset"] is not null)
            throw new FormatException($"layers[{index}]: \"offset\" is [x, y].");
        var (top, bottom, stops) = layer["color"] is { } colour
            ? colours(colour, $"layers[{index}].color", (layer["gradient"] as JsonObject)?["stops"]) : (0xffffffffu, 0xffffffffu, default);
        var grow = number(layer, "grow", 0);
        var blur = number(layer, "blur", 0);
        if (grow is < 0 or > 128 || blur is < 0 or > 128)
            throw new FormatException($"layers[{index}]: \"grow\" and \"blur\" are 0 to 128.");
        // "gradient": { "angle": 0, "from": 0, "to": 1, "over": "line" | "text" } (how a [top, bottom] colour runs).
        float angle = 0, from = 0, to = 1;
        var overText = false;
        if (layer["gradient"] is JsonObject gradient)
        {
            foreach (var (key, _) in gradient)
                if (key is not ("angle" or "from" or "to" or "over" or "stops"))
                    throw new FormatException($"layers[{index}].gradient: \"{key}\" is no gradient setting (angle, from, to, over, stops).");
            angle = number(gradient, "angle", 0);
            from = number(gradient, "from", 0);
            to = number(gradient, "to", 1);
            if (from is < 0 or > 1 || to is < 0 or > 1)
                throw new FormatException($"layers[{index}].gradient: \"from\" and \"to\" are 0 to 1.");
            overText = gradient["over"]?.GetValue<string>() switch
            {
                null or "line" => false,
                "text" => true,
                var other => throw new FormatException($"layers[{index}].gradient: \"over\" is line or text, not \"{other}\"."),
            };
        }
        else if (layer["gradient"] is not null)
            throw new FormatException($"layers[{index}]: \"gradient\" is an object (angle, from, to, over).");
        // "wrap": true grows the layers in front of this one (as placed) instead of the text.
        var wrap = layer["wrap"] switch
        {
            null => false,
            JsonValue flag when flag.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => flag.GetValue<bool>(),
            _ => throw new FormatException($"layers[{index}]: \"wrap\" is true or false."),
        };
        return new TextLayer(grow, x, y, blur, top, bottom, angle, from, to, overText, wrap, stops);
    }

    // A colour, or [top, ..., bottom]: more than two colours (or placed "stops") give the stops, else none.
    private static (uint Top, uint Bottom, ImmutableArray<GradientStop> Stops) colours(JsonNode node, string what, JsonNode? placed)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return (Colour(text, what), Colour(text, what), default);
        if (node is not JsonArray { Count: >= 2 and <= 16 } list)
            throw new FormatException($"\"{what}\" is a colour or [top, ..., bottom] (2 to 16 colours).");
        var rgba = list.Select(each => Colour(each?.GetValue<string>() ?? "", what)).ToArray();
        if (placed is null && rgba.Length == 2)
            return (rgba[0], rgba[1], default);
        float[] at;
        if (placed is null)
            at = [.. Enumerable.Range(0, rgba.Length).Select(i => (float)i / (rgba.Length - 1))];
        else if (placed is JsonArray positions && positions.Count == rgba.Length && positions.All(each => Number(each) is >= 0 and <= 1))
            at = [.. positions.Select(each => (float)Number(each)!.Value)];
        else
            throw new FormatException($"\"{what}\": gradient \"stops\" are one number (0 to 1) per colour.");
        for (var i = 1; i < at.Length; i++)
            if (at[i] < at[i - 1])
                throw new FormatException($"\"{what}\": gradient \"stops\" go up (0 to 1).");
        return (rgba[0], rgba[^1], [.. at.Zip(rgba, static (a, c) => new GradientStop(a, c))]);
    }

    private static float number(JsonObject node, string key, float otherwise) => node[key] is null ? otherwise
        : Number(node[key]) is { } number ? (float)number : throw new FormatException($"\"{key}\" is a number.");

    private static TextAlign align(JsonObject node, string key, TextAlign otherwise) => node[key]?.GetValue<string>() switch
    {
        null => otherwise,
        "left" or "top" or "start" => TextAlign.Start,
        "center" or "middle" => TextAlign.Center,
        "right" or "bottom" or "end" => TextAlign.End,
        var other => throw new FormatException($"\"{key}\" is left/top, center or right/bottom, not \"{other}\"."),
    };
}
