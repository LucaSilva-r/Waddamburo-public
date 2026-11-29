using System.Globalization;
using System.Text.Json;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Game.Scenes;

/// <summary>
/// A skin's colours (theme.json), one place for what every screen paints with:
/// <code>{ "format": 1, "colors": { "red": "#d6222b" }, "sets": { "course": { "easy": "#f08a2a", "oni": "#e0367a" } } }</code>
/// A colour may name another ("don": "red"). Members of a set are "set.member" (course.oni). Read into
/// <see cref="LumenTheme"/>, where scripts (Wd.color, Wd.tint) and layers ("tint") find them.
/// </summary>
public static class SkinTheme
{
    public const string FileName = "theme.json";

    /// <summary>The first root's theme.json that reads (a mistake: told, and the next root's) into <see cref="LumenTheme.Colours"/>.</summary>
    public static void Load(IEnumerable<string?> roots, Action<string>? problem = null)
    {
        foreach (var root in roots)
        {
            if (root is null || !File.Exists(Path.Combine(root, FileName)))
                continue;
            try
            {
                LumenTheme.Colours = Parse(File.ReadAllText(Path.Combine(root, FileName)));
                return;
            }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                problem?.Invoke($"{Path.Combine(root, FileName)}: {error.Message}");
            }
        }
        LumenTheme.Colours = new Dictionary<string, uint>();
    }

    /// <summary>A theme.json's colours by name (sets' members as set.member); a mistake throws <see cref="InvalidDataException"/>.</summary>
    public static IReadOnlyDictionary<string, uint> Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("colors", out var colours))
            foreach (var colour in colours.EnumerateObject())
                written[colour.Name] = colour.Value.GetString() ?? "";
        if (root.TryGetProperty("sets", out var sets))
            foreach (var set in sets.EnumerateObject())
                foreach (var member in set.Value.EnumerateObject())
                    written[$"{set.Name}.{member.Name}"] = member.Value.GetString() ?? "";
        var colours2 = new Dictionary<string, uint>(StringComparer.Ordinal);
        uint resolve(string name, string value, int depth)
        {
            if (value.Length == 7 && value[0] == '#' && uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                return hex;
            if (depth < 8 && written.TryGetValue(value, out var other))
                return resolve(value, other, depth + 1);
            throw new InvalidDataException($"\"{name}\": \"{value}\" is no \"#rrggbb\" nor another colour's name.");
        }
        foreach (var (name, value) in written)
            colours2[name] = resolve(name, value, 0);
        return colours2;
    }
}
