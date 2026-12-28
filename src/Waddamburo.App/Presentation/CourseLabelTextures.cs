using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// A chart's name on Green's course boards (chart.art): a white patch over the board's baked course name with the name
/// in vertical black type, the layout of the Brazilian translation's course board overrides (104x584: patch 50 wide
/// at 26,70, text from its top, squeezed), 138 tall: the baked name ends above that and a tenth star starts 142 down.
/// Drawn at twice the board's size. Never evicted (a few names per song).
/// </summary>
internal sealed class CourseLabelTextures(SdlApplication application, string fontPath) : IDisposable
{
    private const string Prefix = "course-label:";
    // The song box's Oni column (the list's detail): its orange in place of the board's white.
    private const string DetailPrefix = "course-label-detail:";
    private const int Scale = 2;
    private const int MaxLetters = 12; // longer: the first 11 and an ellipsis

    /// <summary>The label's size in board pixels, from the top left of the script's clip (placed at 25,70 of the board art).</summary>
    public static readonly LumenNativeSurfacePlacement Placement = new(0, 0, 54, 138);

    public static LumenNativeSurfaceKey Key(string name, bool detail = false) => new((detail ? DetailPrefix : Prefix) + name);

    private readonly Dictionary<string, RenderTextureId> _uploaded = [];

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        var detail = key.Value.StartsWith(DetailPrefix, StringComparison.Ordinal);
        if (!detail && !key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        if (_uploaded.TryGetValue(key.Value, out var known))
            return known;
        var name = key.Value[(detail ? DetailPrefix : Prefix).Length..].Replace('[', '(').Replace(']', ')'); // ponytail: no rich-text escape
        // Squeezed past MaxLetters the type stops being legible (user, 2026-12-17: "Nanomachines" is the limit).
        var letters = System.Globalization.StringInfo.ParseCombiningCharacters(name); // where each letter starts
        if (letters.Length > MaxLetters)
            name = name[..letters[MaxLetters - 1]] + "…";
        int width = (int)Placement.Width * Scale, height = (int)Placement.Height * Scale;
        // As the translation's .override files are written (parsed from text: the reader takes numbers as floats).
        var text = JsonValue.Create($"[look=black][size={28 * Scale}]{name}[/size][/look]").ToJsonString();
        var layout = JsonNode.Parse($$$"""
            {"Boxes":[
              {"Kind":"rectangle","X":{{{Scale}}},"Y":0,"Width":{{{50 * Scale}}},"Height":{{{height}}},"Linear":[1,0,0,1],"Fill":{"Type":"solid","Color":"{{{(detail ? "#ffa218" : "#ffffff")}}}"}},
              {"Text":{{{text}}},"RichText":true,"Id":"t1","X":0,"Y":0,"Width":{{{width}}},"Height":{{{height}}},"Padding":[0,{{{5 * Scale}}},0,{{{5 * Scale}}}],
               "Linear":[1,0,0,1],"Settings":{"align":"left","valign":"center","vertical":true,"fit":"squeeze"}}]}
            """);
        var pixels = TextureOverrideRenderer.Render(TextureTextComposition.Read(layout, width, height), width, height, fontPath);
        return _uploaded[key.Value] = application.UploadRgba8((uint)width, (uint)height, pixels);
    }

    public void Dispose()
    {
        foreach (var texture in _uploaded.Values)
            application.ReleaseTexture(texture);
        _uploaded.Clear();
    }
}
