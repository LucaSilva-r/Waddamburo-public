using System.Text.Json;

namespace Waddamburo.Game.Scenes;

/// <summary>Identity and movie contract declared by a skin folder.</summary>
public sealed record SkinInfo(string? Name, string? Author, string? Version, int Contract)
{
    public static SkinInfo? Read(string folder)
    {
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "skin.json")));
            var node = manifest.RootElement;
            string? field(string key) => node.TryGetProperty(key, out var value) ? value.GetString() : null;
            return node.TryGetProperty("contract", out var contract) && contract.TryGetInt32(out var number)
                ? new(field("name"), field("author"), field("version"), number) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
