using ImGuiNET;

namespace Waddamburo.Editor;

/// <summary>A key with the modifiers held, as "Ctrl + Shift + O".</summary>
public readonly record struct KeyChord(ImGuiKey Key, bool Control = false, bool Shift = false, bool Alt = false)
{
    private static readonly Dictionary<ImGuiKey, string> Names = new()
    {
        [ImGuiKey.LeftArrow] = "Left", [ImGuiKey.RightArrow] = "Right", [ImGuiKey.UpArrow] = "Up", [ImGuiKey.DownArrow] = "Down",
        [ImGuiKey.PageUp] = "Page Up", [ImGuiKey.PageDown] = "Page Down", [ImGuiKey.Comma] = ",", [ImGuiKey.Period] = ".", [ImGuiKey.Slash] = "/",
        [ImGuiKey.Semicolon] = ";", [ImGuiKey.Apostrophe] = "'", [ImGuiKey.LeftBracket] = "[", [ImGuiKey.RightBracket] = "]", [ImGuiKey.Backslash] = "\\",
        [ImGuiKey.Minus] = "-", [ImGuiKey.Equal] = "=", [ImGuiKey.GraveAccent] = "`", [ImGuiKey.KeypadAdd] = "Keypad +", [ImGuiKey.KeypadSubtract] = "Keypad -",
        [ImGuiKey.KeypadEnter] = "Keypad Enter",
    };

    /// <summary>The keys that can be bound.</summary>
    public static readonly ImGuiKey[] All = [.. Enumerable.Range((int)ImGuiKey.Tab, ImGuiKey.KeypadEqual - ImGuiKey.Tab + 1).Select(static key => (ImGuiKey)key)
        .Where(static key => key is not (ImGuiKey.LeftCtrl or ImGuiKey.RightCtrl or ImGuiKey.LeftShift or ImGuiKey.RightShift or ImGuiKey.LeftAlt or ImGuiKey.RightAlt
            or ImGuiKey.LeftSuper or ImGuiKey.RightSuper or ImGuiKey.Menu))];

    private static readonly Dictionary<string, ImGuiKey> Keys = All.ToDictionary(name, StringComparer.OrdinalIgnoreCase);

    private static string name(ImGuiKey key) => Names.TryGetValue(key, out var name) ? name
        : key is >= ImGuiKey._0 and <= ImGuiKey._9 ? $"{key - ImGuiKey._0}"
        : key is >= ImGuiKey.A and <= ImGuiKey.Z ? $"{(char)('A' + (key - ImGuiKey.A))}"
        : key is >= ImGuiKey.F1 and <= ImGuiKey.F24 ? $"F{key - ImGuiKey.F1 + 1}"
        : key is >= ImGuiKey.Keypad0 and <= ImGuiKey.Keypad9 ? $"Keypad {key - ImGuiKey.Keypad0}" : key.ToString();

    public override string ToString() => $"{(Control ? "Ctrl + " : "")}{(Shift ? "Shift + " : "")}{(Alt ? "Alt + " : "")}{name(Key)}";

    public static KeyChord? Parse(string text)
    {
        var parts = text.Split(" + ", StringSplitOptions.TrimEntries);
        var held = parts.SkipLast(1).ToArray();
        if (!Keys.TryGetValue(parts[^1], out var key) || held.Any(static part => part is not ("Ctrl" or "Shift" or "Alt"))) return null;
        return new(key, held.Contains("Ctrl"), held.Contains("Shift"), held.Contains("Alt"));
    }
}
