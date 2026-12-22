using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Waddamburo.Game.Scenes;

/// <summary>
/// One setting a skin declares in skin.json's "settings", shown on its own settings page and read by its scripts with
/// <c>Wd.setting("key")</c>:
/// <code>"settings": [
///   { "key": "clock", "label": "Show the clock", "type": "toggle", "default": true, "hint": "..." },
///   { "key": "accent", "label": "Accent", "type": "choice", "choices": ["red", "blue"], "default": "red" },
///   { "key": "dim", "label": "Lane dim", "type": "number", "min": 0, "max": 100, "step": 10, "default": 50, "unit": "%" }
/// ]</code>
/// A toggle reads as a bool, a number as a number, a choice as its text.
/// </summary>
public sealed record SkinOption(string Key, string Label, string Type, JsonNode Default, string Hint,
    string[] Choices, double Minimum, double Maximum, double Step, string Unit)
{
    /// <summary>skin.json's settings (none when it has none); a mistake throws <see cref="InvalidDataException"/>.</summary>
    public static SkinOption[] Parse(JsonNode? settings)
    {
        if (settings is null) return [];
        if (settings is not JsonArray list) throw new InvalidDataException("\"settings\" is a list.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. list.Select((node, index) =>
        {
            var where = $"settings[{index}]";
            if (node is not JsonObject entry) throw new InvalidDataException($"{where} is an object.");
            string text(string field, string? fallback = null) => entry[field] is JsonValue value && value.TryGetValue<string>(out var s) ? s
                : fallback ?? throw new InvalidDataException($"{where} has no \"{field}\".");
            double number(string field, double fallback) => entry[field] is JsonValue value && value.TryGetValue<double>(out var n) ? n : fallback;
            var key = text("key");
            if (!seen.Add(key)) throw new InvalidDataException($"{where}: \"{key}\" twice.");
            var type = text("type");
            var choices = entry["choices"] is JsonArray array ? array.Select(static c => c?.GetValue<string>() ?? "").ToArray() : [];
            JsonNode fallback = type switch
            {
                "toggle" => JsonValue.Create(false),
                "number" => JsonValue.Create(number("min", 0)),
                "choice" when choices.Length > 0 => JsonValue.Create(choices[0]),
                "choice" => throw new InvalidDataException($"{where}: a choice needs \"choices\"."),
                _ => throw new InvalidDataException($"{where}: \"type\" is toggle, choice or number, not \"{type}\"."),
            };
            var option = new SkinOption(key, text("label", key), type, fallback, text("hint", ""), choices,
                number("min", 0), number("max", 100), Math.Max(number("step", 1), 1e-9), text("unit", ""));
            return entry["default"] is { } given ? option with { Default = option.Valid(given) ?? throw new InvalidDataException($"{where}: bad \"default\".") } : option;
        })];
    }

    /// <summary>The value as this option takes it (a number clamped to its range), or null when it is no value of it.</summary>
    public JsonNode? Valid(JsonNode? value) => (Type, value) switch
    {
        ("toggle", JsonValue v) when v.TryGetValue<bool>(out var b) => JsonValue.Create(b),
        ("number", JsonValue v) when v.TryGetValue<double>(out var n) => JsonValue.Create(Math.Clamp(n, Minimum, Maximum)),
        ("choice", JsonValue v) when v.TryGetValue<string>(out var s) && Choices.Contains(s) => JsonValue.Create(s),
        _ => null,
    };

    /// <summary>One step left (negative) or right from <paramref name="value"/>: a toggle flips, a choice and a number move within their range.</summary>
    public JsonNode Stepped(JsonNode value, int step) => Type switch
    {
        "toggle" => JsonValue.Create(!value.GetValue<bool>()),
        "number" => JsonValue.Create(Math.Clamp(Math.Round((value.GetValue<double>() + Math.Sign(step) * Step) / Step) * Step, Minimum, Maximum)),
        _ => JsonValue.Create(Choices[Math.Clamp(Array.IndexOf(Choices, value.GetValue<string>()) + Math.Sign(step), 0, Choices.Length - 1)]),
    };

    /// <summary>The value as the settings page shows it.</summary>
    public string Show(JsonNode value) => Type switch
    {
        "toggle" => value.GetValue<bool>() ? "On" : "Off",
        "number" => value.GetValue<double>().ToString("0.###", CultureInfo.InvariantCulture) + Unit,
        _ => value.GetValue<string>(),
    };
}

/// <summary>
/// The active skin's settings: what its skin.json declares and the player's values, kept in
/// <c>skin_settings/&lt;skin folder&gt;.json</c> beside config.cfg (a skin's update never touches them).
/// </summary>
public sealed class SkinSettings(string name, SkinOption[] options, string? file)
{
    public static readonly SkinSettings None = new("", [], null);

    private readonly Dictionary<string, JsonNode> _values = new(StringComparer.Ordinal);

    /// <summary>The skin's name (its settings page's title).</summary>
    public string Name => name;

    public IReadOnlyList<SkinOption> Options => options;

    /// <summary>The first root with a skin.json that reads: its settings with the values saved for it under <paramref name="home"/>.</summary>
    public static SkinSettings Load(IEnumerable<string?> roots, string? home, Action<string>? problem = null)
    {
        foreach (var root in roots)
        {
            var manifest = root is null ? null : Path.Combine(root, "skin.json");
            if (manifest is null || !File.Exists(manifest))
                continue;
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(manifest), documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var options = SkinOption.Parse(node?["settings"]);
                var file = home is null ? null : Path.Combine(home, "skin_settings", Path.GetFileName(Path.TrimEndingDirectorySeparator(root!)) + ".json");
                var settings = new SkinSettings(node?["name"]?.GetValue<string>() ?? Path.GetFileName(root!), options, file);
                settings.read();
                return settings;
            }
            catch (Exception error) when (error is InvalidDataException or JsonException or InvalidOperationException or FormatException)
            {
                problem?.Invoke($"{manifest}: {error.Message}");
                return None;
            }
        }
        return None;
    }

    /// <summary>The option's value (its default when none is saved), or null when the skin has no such option.</summary>
    public JsonNode? Get(string key)
    {
        // Read every frame ("screen"): a loop, no closure.
        foreach (var option in options)
            if (option.Key == key)
                return _values.GetValueOrDefault(key) ?? option.Default;
        return null;
    }

    /// <summary>Sets and saves the option's value.</summary>
    public void Set(SkinOption option, JsonNode value)
    {
        _values[option.Key] = option.Valid(value) ?? option.Default;
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var json = new JsonObject();
            foreach (var (key, saved) in _values) json[key] = saved.DeepClone();
            File.WriteAllText(file, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Skin settings not saved ({file}): {error.Message}");
        }
    }

    // A saved value the skin no longer declares, or no longer takes, is left out (its default shows).
    private void read()
    {
        if (file is null || !File.Exists(file)) return;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject saved) return;
            foreach (var option in options)
                if (option.Valid(saved[option.Key]) is { } value)
                    _values[option.Key] = value;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Skin settings ignored ({file}): {error.Message}");
        }
    }
}
