using System.Numerics;
using Waddamburo.Formats.Text;
using System.Text;
using System.Text.Json.Nodes;

namespace Waddamburo.Game.Scenes;

/// <summary>Ordered text boxes in original texture pixels. Settings use the skin text field format.</summary>
public sealed class TextureTextComposition
{
    public sealed class Box
    {
        public string Text = "";
        public bool RichText;
        public int Width, Height;
        public int Left, Top, Right, Bottom;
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
    }

    public List<Box> Boxes { get; } = [];

    public static TextureTextComposition Read(JsonNode? node, int width, int height)
    {
        var result = new TextureTextComposition();
        if (node is not JsonObject root) throw new InvalidDataException("Expected a text composition.");
        if (root["Boxes"] is not JsonArray boxes)
        {
            result.Boxes.Add(new Box { Text = (string?)root["Text"] ?? throw new InvalidDataException("Missing caption."),
                Width = width, Height = height, Settings = new JsonObject { ["style"] = (string?)root["Style"] ?? "" } });
            return result;
        }
        foreach (var item in boxes)
        {
            var box = new Box { X = (float?)item?["X"] ?? 0, Y = (float?)item?["Y"] ?? 0,
                Width = (int?)item?["Width"] ?? width, Height = (int?)item?["Height"] ?? height,
                RichText = (bool?)item?["RichText"] ?? false, Text = (string?)item?["Text"] ?? "", Settings = item?["Settings"]?.DeepClone() as JsonObject ?? new() };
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
            box.LinkSavedAppearance();
            result.Boxes.Add(box);
        }
        return result;
    }

    public byte[] Encode()
    {
        var boxes = new JsonArray();
        foreach (var box in Boxes)
            boxes.Add(new JsonObject { ["Text"] = box.Text, ["RichText"] = box.RichText, ["X"] = box.X, ["Y"] = box.Y, ["Width"] = box.Width,
                ["Padding"] = new JsonArray(box.Left, box.Top, box.Right, box.Bottom),
                ["Linear"] = new JsonArray(box.Transform.M11, box.Transform.M12, box.Transform.M21, box.Transform.M22),
                ["Height"] = box.Height, ["Settings"] = box.Settings.DeepClone() });
        return Encoding.UTF8.GetBytes(new JsonObject { ["Boxes"] = boxes }.ToJsonString());
    }
}
