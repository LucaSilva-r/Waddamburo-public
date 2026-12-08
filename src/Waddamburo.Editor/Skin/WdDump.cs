using System.Text.Json;
using System.Text.Json.Nodes;
using Waddamburo.Lumen.Provider;

namespace Waddamburo.Editor;

/// <summary>
/// Every name the engine gives movies (<see cref="WdNames"/>) as JSON: tools/vscode-waddamburo/wd-names.json, which the
/// VS Code extension completes and explains from (<c>--dump-wd=file</c> writes it; a test keeps the copy current).
/// </summary>
public static class WdDump
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Built as nodes, not serialized by reflection (the trimmed and AOT builds).
    public static string Json() => new JsonObject
    {
        ["version"] = WdNames.Version,
        ["names"] = new JsonArray([.. WdNames.All.Select(static name => (JsonNode)new JsonObject
        {
            ["name"] = name.Name,
            ["kind"] = name.Kind.ToString().ToLowerInvariant(),
            ["type"] = name.Type,
            ["scope"] = name.Scope,
            ["description"] = name.Description,
            ["sample"] = name.Sample,
        })]),
    }.ToJsonString(Options) + "\n";
}
