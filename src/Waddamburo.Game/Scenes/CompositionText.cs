using System.Globalization;
using System.Text;
using Waddamburo.Formats.Text;

namespace Waddamburo.Game.Scenes;

/// <summary>Visible text and its nested inline tags, indexed in UTF-16 for editing.</summary>
public sealed class CompositionText
{
    public string Text { get; private set; }
    private readonly List<string[]> _tags = [];

    public CompositionText(string source, bool marked, Func<string, bool> knownStyle)
    {
        var visible = new StringBuilder();
        string[] tags = [];
        for (int i = 0; i < source.Length; i++)
        {
            if (marked && source[i] == '[')
            {
                int end = source.IndexOf(']', i + 1);
                if (i + 1 < source.Length && source[i + 1] == '[') i++;
                else if (end > i)
                {
                    var token = source[(i + 1)..end];
                    if (tags.Length > 0 && token == "/" + kind(tags[^1]))
                    {
                        tags = tags[..^1];
                        i = end;
                        continue;
                    }
                    if (token.StartsWith("font=", StringComparison.Ordinal) || token.StartsWith("size=", StringComparison.Ordinal) && validSize(token[5..], out _) ||
                        token is "i" or "b" or "normalweight" or "upright" || token.StartsWith("look=", StringComparison.Ordinal) && knownStyle(token[5..]) || token.StartsWith("style=", StringComparison.Ordinal) && knownStyle(token[6..]) ||
                        token.StartsWith("color=#", StringComparison.Ordinal) && token.Length is 13 or 15 &&
                        uint.TryParse(token.AsSpan(7), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _))
                    {
                        tags = [.. tags, token];
                        i = end;
                        continue;
                    }
                }
            }
            visible.Append(source[i]);
            _tags.Add(tags);
        }
        Text = visible.ToString();
    }

    private static bool validSize(string value, out float size) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out size) && size is >= 1 and <= 512;

    public string[] TagsAt(int index) => index >= 0 && index < _tags.Count ? _tags[index] : [];

    public TextFontRun[] FontRuns(TextStyle basis, string defaultFontPath)
    {
        List<TextFontRun> result = [];
        uint start = 0;
        foreach (var (offset, length, tags) in Runs())
        {
            var look = ResolveLook(tags, basis);
            string? path = look.Font == basis.Font ? null : SkinText.Current.Fonts.GetValueOrDefault(look.Font);
            if (look.Font != basis.Font && !File.Exists(path)) path = defaultFontPath;
            var ratio = look.Size / basis.Size;
            if (result.Count == 0 || result[^1].SizeRatio != ratio || result[^1].FontPath != path)
                result.Add(new(start, ratio, path));
            start += (uint)Encoding.UTF8.GetByteCount(Text.AsSpan(offset, length));
        }
        return result.Count == 1 && result[0].SizeRatio == 1 && result[0].FontPath is null ? [] : [.. result];
    }

    private static string kind(string tag) => tag.Split('=', 2)[0];

    public IEnumerable<(int Start, int Length, string[] Tags)> Runs()
    {
        for (int start = 0; start < Text.Length;)
        {
            int end = start + 1;
            while (end < Text.Length && _tags[start].AsSpan().SequenceEqual(_tags[end])) end++;
            yield return (start, end - start, _tags[start]);
            start = end;
        }
    }

    public static TextStyle ResolveLook(string[] tags, TextStyle initial, bool baseBold = false, bool baseItalic = false)
    {
        var look = initial;
        foreach (var token in tags)
        {
            var assignment = token.Split('=', 2);
            if (assignment is ["font", var font]) look = look with { Font = font };
            else if (assignment is ["size", var size] && validSize(size, out float px)) look = look with { Size = px };
            else if (token == "upright" && baseItalic) look = look with { Slant = look.Slant - .2f };
            else if (token == "normalweight" && baseBold) look = look with { Layers = [.. look.Layers.Select(layer => layer with { Grow = Math.Max(0, layer.Grow - initial.Size * .035f) })] };
            else if (token == "i" && !baseItalic)
                look = look with { Slant = look.Slant + .2f };
            else if (token == "b" && !baseBold)
                look = look with { Layers = [.. look.Layers.Select(layer => layer with { Grow = Math.Min(256, layer.Grow + look.Size * .035f) })] };
            else if (assignment is ["color", var hex] && hex.StartsWith('#') && hex.Length is 7 or 9 &&
                uint.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgba))
            {
                if (hex.Length == 7) rgba = rgba << 8 | 255;
                look = look with { Layers = look.Layers.SetItem(look.Layers.Length - 1, look.Layers[^1] with { Top = rgba, Bottom = rgba, Stops = default }) };
            }
            else if (assignment is ["style" or "look", var name])
            {
                var named = SkinText.Current.Resolve(new System.Text.Json.Nodes.JsonObject { ["style"] = name }.ToJsonString(),
                    initial.Size, 'c', 0xffffff).Style;
                if (assignment[0] == "look")
                {
                    look = look with { Layers = named.Layers, Slant = named.Slant };
                    continue;
                }
                var fill = named.Layers[^1];
                look = look with { Slant = named.Slant, Layers = look.Layers.SetItem(look.Layers.Length - 1,
                    look.Layers[^1] with { Top = fill.Top, Bottom = fill.Bottom, Angle = fill.Angle,
                        From = fill.From, To = fill.To, OverText = fill.OverText, Stops = fill.Stops }) };
            }
        }
        return look;
    }

    private bool allTagged(int start, int end, string tag) =>
        start < end && _tags.GetRange(start, end - start).TrueForAll(tags => tags.Contains(tag));

    public void Format(int start, int end, string? tag)
    {
        bool toggleOff = tag is "i" or "b" or "normalweight" or "upright" && allTagged(start, end, tag);
        for (int i = start; i < end; i++)
        {
            if (tag is null)
            {
                _tags[i] = [];
                continue;
            }
            var keep = _tags[i].Where(old => kind(old) != kind(tag) && (tag, old) is not ("b", "normalweight") and not ("normalweight", "b") and not ("i", "upright") and not ("upright", "i"));
            _tags[i] = toggleOff ? [.. keep] : [.. keep, tag];
        }
    }

    public void Edit(string next, int cursor)
    {
        // Start the suffix at the post-edit caret so repeated letters retain the formatting of
        // their actual neighbours (typing an extra "a" into "aaa", for example).
        int suffix = 0, prefix = 0;
        while (suffix < Text.Length && suffix < next.Length - cursor && Text[^(suffix + 1)] == next[^(suffix + 1)]) suffix++;
        while (prefix < Text.Length - suffix && prefix < next.Length - suffix && Text[prefix] == next[prefix]) prefix++;
        int removed = Text.Length - prefix - suffix;
        var inherit = _tags.Count == 0 ? [] : _tags[removed > 0 ? prefix : Math.Max(0, prefix - 1)];
        _tags.RemoveRange(prefix, removed);
        _tags.InsertRange(prefix, Enumerable.Repeat(inherit, next.Length - prefix - suffix));
        Text = next;
    }

    public string Encode()
    {
        var result = new StringBuilder();
        string[] previous = [];
        void transition(string[] next)
        {
            int shared = 0;
            while (shared < next.Length && shared < previous.Length && previous[shared] == next[shared]) shared++;
            for (int i = previous.Length - 1; i >= shared; i--) result.Append("[/").Append(kind(previous[i])).Append(']');
            for (int i = shared; i < next.Length; i++) result.Append('[').Append(next[i]).Append(']');
            previous = next;
        }
        foreach (var (start, length, tags) in Runs())
        {
            transition(tags);
            result.Append(Text.Substring(start, length).Replace("[", "[[", StringComparison.Ordinal));
        }
        transition([]);
        return result.ToString();
    }
}
