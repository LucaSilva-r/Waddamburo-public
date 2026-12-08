using System.Numerics;
// The editor's ImGui controls bind these by ref, so they stay fields.
#pragma warning disable CA1051
using Waddamburo.Formats.Text;
using System.Text;
using System.Text.Json.Nodes;

namespace Waddamburo.Game.Scenes;

/// <summary>Ordered text boxes and cover-up shapes in original texture pixels. Settings use the skin text field format.</summary>
public sealed class TextureTextComposition
{
    public enum BoxKind { Text, Rectangle, Ellipse }
    public enum ShapeFillType { Solid, Linear, Radial, Erase }

    public sealed class GradientStop
    {
        public float Offset;
        public uint Color = 0xffffffff;
    }

    public sealed class ShapeFill
    {
        public ShapeFillType Type = ShapeFillType.Solid;
        public uint Color = 0x000000ff;
        public float Angle;
        public float CenterX = .5f, CenterY = .5f, Radius = .5f;
        public List<GradientStop> Stops { get; } = [new() { Offset = 0, Color = 0x000000ff }, new() { Offset = 1, Color = 0xffffffff }];
    }

    public sealed class Box
    {
        public BoxKind Kind = BoxKind.Text;
        public bool IsShape => Kind != BoxKind.Text;
        public string Text = "";
        /// <summary>A text box's name in the translation strings (<see cref="TranslationStrings"/>); empty: none yet.</summary>
        public string Id = "";
        public bool RichText;
        public int Width, Height;
        public int Left, Top, Right, Bottom;
        public float CornerRadius;
        public float Blur;
        public ShapeFill Fill = new();
        public (int X, int Y, int Width, int Height) ContentArea
        {
            get
            {
                int x = Math.Clamp(Left, 0, Width - 1), y = Math.Clamp(Top, 0, Height - 1);
                return (x, y, Width - x - Math.Clamp(Right, 0, Width - x - 1),
                    Height - y - Math.Clamp(Bottom, 0, Height - y - 1));
            }
        }
        public Matrix3x2 Transform = Matrix3x2.Identity;
        public float X { get => Transform.M31; set => Transform.M31 = value; }
        public float Y { get => Transform.M32; set => Transform.M32 = value; }
        public JsonObject Settings = new();

        private static readonly string[] AppearanceKeys = ["layers", "color", "slant"];

        public void UseAppearance(string name)
        {
            Settings.Remove("appearance");
            Settings["appearanceStyle"] = name;
            foreach (var key in AppearanceKeys) Settings.Remove(key);
        }

        public JsonObject InheritedSettings()
        {
            var styles = SkinText.Current.Styles;
            var basis = styles.GetValueOrDefault((string?)Settings["style"] ?? "") ?? new JsonObject();
            if (Settings["appearanceStyle"] is not JsonValue reference || !styles.TryGetValue((string)reference!, out var appearance))
                return basis;
            var paint = new JsonObject();
            foreach (var key in AppearanceKeys)
                if (appearance[key] is { } value) paint[key] = value.DeepClone();
            return TextStyleJson.Merge(basis, paint);
        }

        internal void LinkSavedAppearance()
        {
            if (Settings["appearance"] is not JsonValue saved || !SkinText.Current.Styles.TryGetValue((string)saved!, out var named)) return;
            Settings["appearanceStyle"] = (string)saved!;
            Settings.Remove("appearance");
            // Earlier captions stored copies. Preserve any properties the author customized.
            foreach (var key in AppearanceKeys)
                if (JsonNode.DeepEquals(Settings[key], named[key])) Settings.Remove(key);
        }

        public (TextStyle Style, string? Font) Typography()
        {
            var (style, font) = SkinText.Current.Resolve(TextStyleJson.Merge(InheritedSettings(), Settings).ToJsonString(), 24, 'c', 0xffffff);
            if ((bool?)Settings["bold"] == true)
                style = style with { Layers = [.. style.Layers.Select(layer => layer with { Grow = Math.Min(256, layer.Grow + style.Size * .035f) })] };
            if ((bool?)Settings["italic"] == true) style = style with { Slant = style.Slant + .2f };
            return (style, font);
        }

        /// <summary>Maximum outline/shadow/blur reach across the base style and any rich-text runs, plus slant overhang.</summary>
        public float LayoutReach(TextStyle style)
        {
            float reach = style.Reach;
            float maxSlant = MathF.Abs(style.Slant) * style.Size;
            if (RichText && Text.Length > 0)
            {
                bool baseBold = (bool?)Settings["bold"] == true;
                bool baseItalic = (bool?)Settings["italic"] == true;
                var caption = new CompositionText(Text, true, SkinText.Current.Styles.ContainsKey);
                foreach (var (_, _, tags) in caption.Runs())
                {
                    var look = CompositionText.ResolveLook(tags, style, baseBold, baseItalic);
                    reach = MathF.Max(reach, look.Reach);
                    maxSlant = MathF.Max(maxSlant, MathF.Abs(look.Slant) * look.Size);
                }
            }
            return reach + maxSlant * .25f;
        }
    }

    public bool KeepOriginal;
    /// <summary>Optional custom background image (PNG or SVG bytes) composited beneath all boxes.</summary>
    public byte[]? Background;
    public List<Box> Boxes { get; } = [];

    public static string FormatColor(uint rgba) =>
        (rgba & 0xff) == 0xff
            ? $"#{(rgba >> 24) & 0xff:x2}{(rgba >> 16) & 0xff:x2}{(rgba >> 8) & 0xff:x2}"
            : $"#{(rgba >> 24) & 0xff:x2}{(rgba >> 16) & 0xff:x2}{(rgba >> 8) & 0xff:x2}{rgba & 0xff:x2}";

    private static uint parseColor(JsonNode? node, string name)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
            throw new InvalidDataException($"Expected a hex colour string for \"{name}\".");
        try { return TextStyleJson.Colour(text, name); }
        catch (FormatException error) { throw new InvalidDataException(error.Message, error); }
    }

    private static ShapeFill readFill(JsonObject? node)
    {
        var fill = new ShapeFill();
        if (node is null) return fill;
        fill.Type = ((string?)node["Type"])?.ToLowerInvariant() switch
        {
            null or "" or "solid" => ShapeFillType.Solid,
            "linear" => ShapeFillType.Linear,
            "radial" => ShapeFillType.Radial,
            "erase" or "mask" or "clear" => ShapeFillType.Erase,
            var other => throw new InvalidDataException($"Unknown shape fill type \"{other}\"."),
        };
        if (node["Color"] is { } solid) fill.Color = parseColor(solid, "Color");
        if (node["Angle"] is { } angle)
        {
            fill.Angle = (float)(TextStyleJson.Number(angle) ?? throw new InvalidDataException("Invalid gradient angle."));
        }
        if (node["CenterX"] is { } cx)
            fill.CenterX = (float)(TextStyleJson.Number(cx) ?? throw new InvalidDataException("Invalid radial center X."));
        if (node["CenterY"] is { } cy)
            fill.CenterY = (float)(TextStyleJson.Number(cy) ?? throw new InvalidDataException("Invalid radial center Y."));
        if (node["Radius"] is { } radius)
        {
            fill.Radius = (float)(TextStyleJson.Number(radius) ?? throw new InvalidDataException("Invalid radial radius."));
            if (fill.Radius <= 0) throw new InvalidDataException("Radial gradient radius must be positive.");
        }
        if (node["Stops"] is JsonArray stops)
        {
            if (stops.Count < 2) throw new InvalidDataException("Gradient requires at least two stops.");
            fill.Stops.Clear();
            foreach (var entry in stops)
            {
                if (entry is not JsonObject stop) throw new InvalidDataException("Invalid gradient stop.");
                float offset = (float)(TextStyleJson.Number(stop["Offset"]) ?? throw new InvalidDataException("Invalid gradient stop offset."));
                if (offset is < 0 or > 1) throw new InvalidDataException("Gradient stop offset must be between 0 and 1.");
                fill.Stops.Add(new GradientStop { Offset = offset, Color = parseColor(stop["Color"], "Color") });
            }
        }
        else if (fill.Type != ShapeFillType.Solid && node["Colors"] is JsonArray pair && pair.Count >= 2)
        {
            fill.Stops.Clear();
            for (int i = 0; i < pair.Count; i++)
                fill.Stops.Add(new GradientStop { Offset = (float)i / (pair.Count - 1), Color = parseColor(pair[i], "Colors") });
        }
        return fill;
    }

    private static JsonObject encodeFill(ShapeFill fill)
    {
        var obj = new JsonObject
        {
            ["Type"] = fill.Type switch
            {
                ShapeFillType.Linear => "linear",
                ShapeFillType.Radial => "radial",
                ShapeFillType.Erase => "erase",
                _ => "solid",
            }
        };
        if (fill.Type == ShapeFillType.Erase)
            return obj;
        if (fill.Type == ShapeFillType.Solid)
        {
            obj["Color"] = FormatColor(fill.Color);
        }
        else
        {
            if (fill.Type == ShapeFillType.Linear)
                obj["Angle"] = Math.Round(fill.Angle, 2);
            else
            {
                obj["CenterX"] = Math.Round(fill.CenterX, 4);
                obj["CenterY"] = Math.Round(fill.CenterY, 4);
                obj["Radius"] = Math.Round(fill.Radius, 4);
            }
            var stops = new JsonArray();
            foreach (var stop in fill.Stops)
                stops.Add((JsonNode)new JsonObject { ["Offset"] = Math.Round(stop.Offset, 4), ["Color"] = FormatColor(stop.Color) });
            obj["Stops"] = stops;
        }
        return obj;
    }

    public static TextureTextComposition Read(JsonNode? node, int width, int height)
    {
        var result = new TextureTextComposition();
        if (node is not JsonObject root) throw new InvalidDataException("Expected a text composition.");
        result.KeepOriginal = (bool?)root["KeepOriginal"] ?? false;
        if (root["Background"] is JsonValue bgValue && bgValue.TryGetValue<string>(out var bgBase64) && !string.IsNullOrEmpty(bgBase64))
        {
            try { result.Background = Convert.FromBase64String(bgBase64); }
            catch (FormatException error) { throw new InvalidDataException("Invalid background image data.", error); }
        }
        if (root[nameof(Boxes)] is not JsonArray boxes)
        {
            result.Boxes.Add(new Box { Text = (string?)root["Text"] ?? throw new InvalidDataException("Missing caption."),
                Width = width, Height = height, Settings = new JsonObject { ["style"] = (string?)root["Style"] ?? "" } });
            return result;
        }
        foreach (var item in boxes)
        {
            var kind = ((string?)item?["Kind"])?.ToLowerInvariant() switch
            {
                null or "" or "text" => BoxKind.Text,
                "rectangle" or "rect" or "box" => BoxKind.Rectangle,
                "ellipse" or "circle" => BoxKind.Ellipse,
                var other => throw new InvalidDataException($"Unknown composition box kind \"{other}\"."),
            };
            var box = new Box
            {
                Kind = kind,
                X = (float?)item?["X"] ?? 0,
                Y = (float?)item?["Y"] ?? 0,
                Width = (int?)item?["Width"] ?? width,
                Height = (int?)item?["Height"] ?? height,
                RichText = (bool?)item?["RichText"] ?? false,
                Text = (string?)item?["Text"] ?? "",
                Id = (string?)item?["Id"] ?? "",
                Settings = item?["Settings"]?.DeepClone() as JsonObject ?? new(),
                CornerRadius = Math.Max(0, (float)(TextStyleJson.Number(item?["CornerRadius"]) ?? 0)),
                Blur = Math.Clamp((float)(TextStyleJson.Number(item?["Blur"]) ?? 0), 0, 128),
            };
            if (kind != BoxKind.Text)
                box.Fill = readFill(item?["Fill"] as JsonObject);
            if (item?["Padding"] is JsonArray padding)
            {
                if (padding.Count != 4) throw new InvalidDataException("Expected four text box margins.");
                (box.Left, box.Top, box.Right, box.Bottom) =
                    ((int)padding[0]!, (int)padding[1]!, (int)padding[2]!, (int)padding[3]!);
            }
            if (item?["Linear"] is JsonArray linear)
            {
                if (linear.Count != 4) throw new InvalidDataException("Invalid text box transform.");
                box.Transform = new((float)linear[0]!, (float)linear[1]!, (float)linear[2]!, (float)linear[3]!, box.X, box.Y);
            }
            if (!float.IsFinite(box.Transform.GetDeterminant()) || !float.IsFinite(box.X) || !float.IsFinite(box.Y))
                throw new InvalidDataException("Invalid text box transform.");
            if (box.Width < 1 || box.Width > width || box.Height < 1 || box.Height > height)
                throw new InvalidDataException("Text box is outside the texture.");
            if (kind == BoxKind.Text)
                box.LinkSavedAppearance();
            result.Boxes.Add(box);
        }
        return result;
    }

    public byte[] Encode()
    {
        var boxes = new JsonArray();
        foreach (var box in Boxes)
        {
            if (box.IsShape)
            {
                var shape = new JsonObject
                {
                    ["Kind"] = box.Kind == BoxKind.Ellipse ? "ellipse" : "rectangle",
                    ["X"] = box.X,
                    ["Y"] = box.Y,
                    ["Width"] = box.Width,
                    ["Height"] = box.Height,
                    ["Linear"] = new JsonArray(box.Transform.M11, box.Transform.M12, box.Transform.M21, box.Transform.M22),
                    ["Fill"] = encodeFill(box.Fill),
                };
                if (box.Kind == BoxKind.Rectangle && box.CornerRadius > 0)
                    shape["CornerRadius"] = Math.Round(box.CornerRadius, 2);
                if (box.Blur > 0)
                    shape["Blur"] = Math.Round(box.Blur, 2);
                boxes.Add((JsonNode)shape);
            }
            else
            {
                var text = new JsonObject { ["Text"] = box.Text, ["RichText"] = box.RichText, ["X"] = box.X, ["Y"] = box.Y, ["Width"] = box.Width,
                    ["Padding"] = new JsonArray(box.Left, box.Top, box.Right, box.Bottom),
                    ["Linear"] = new JsonArray(box.Transform.M11, box.Transform.M12, box.Transform.M21, box.Transform.M22),
                    ["Height"] = box.Height, ["Settings"] = box.Settings.DeepClone() };
                if (box.Id.Length > 0) text["Id"] = box.Id;
                boxes.Add((JsonNode)text);
            }
        }
        var root = new JsonObject();
        if (KeepOriginal) root["KeepOriginal"] = true;
        if (Background is { Length: > 0 }) root["Background"] = Convert.ToBase64String(Background);
        root[nameof(Boxes)] = boxes;
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }
}
