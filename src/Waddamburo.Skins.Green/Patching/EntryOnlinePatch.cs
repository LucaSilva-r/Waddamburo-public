using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Waddamburo.Formats;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Package;
using System.Text.Json.Nodes;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>
/// Adds an Online board to the entry's mode select, patched in memory (the user's movie is never written). The
/// movie has four board clips (BOARD_MAX 4: game, AI battle, dress-up, shop) and the training board's art (label
/// 特訓, MODE_BURST), which the game never lists: it is copied as label "online", its art drawn as text. A fifth clip
/// <c>board4</c> is placed as a copy of <c>board3</c>; our entry script lists it.
/// </summary>
public static class EntryOnlinePatch
{
    private const string Movie = "entry.lm";

    // The board's parts with a frame per mode (name, name under the cursor, explanation; namegray is the shop's alone):
    // their 特訓 frames are copied as "online", the name and explanation art drawn as text. ponytail: Green's ids.
    private static readonly (uint Sprite, string Style)[] Parts = [(716, "name"), (731, "nameon"), (767, "explain")];

    private static bool Japanese => Waddamburo.Game.SongSelect.SongSelectCatalogView.Japanese;

    // The game's look: white on a brown rim (the cursor's: a black rim), the explanation black.
    private static JsonObject text(string part) => part switch
    {
        "explain" => new()
        {
            ["text"] = Japanese ? "ほかのプレイヤーと\nオンラインで\nいっしょにあそぼう!" : "Play together\nwith others\nonline!",
            ["vertical"] = true, ["size"] = 26, ["fit"] = "shrink", ["lineHeight"] = 1.1,
            ["layers"] = new JsonArray(new JsonObject { ["color"] = "#000000" }),
        },
        _ => new()
        {
            ["text"] = Japanese ? "オンライン" : "ONLINE",
            ["vertical"] = true, ["size"] = 44, ["fit"] = "shrink",
            ["layers"] = new JsonArray(
                new JsonObject { ["grow"] = 6, ["color"] = part == "nameon" ? "#000000" : "#5a3214" },
                new JsonObject { ["color"] = "#ffffff" }),
        },
    };

    // A legacy fifth-board edit leaves the name clips and explanation referring to different labels.
    // Avoid layering two mode selectors. Only use a compatible backup, before texture overrides run.
    internal static void RestoreOriginal(LumenMovieContent content, string backup)
    {
        if (content.Name != "entry/entry.lm" || !File.Exists(backup))
            return;
        var current = new LumenMovieEditor(content);
        if (!Parts.All(part => current.IsSprite(part.Sprite)
            && current.Labels(part.Sprite).Contains(part.Style == "explain" ? "特訓" : "SetIndicator")))
            return;
        try
        {
            if (new FileInfo(backup).Length > ParserLimits.Default.MaxFileBytes)
                throw new InvalidDataException("Entry backup exceeds the archive size limit.");
            var archive = DdpArchive.Open(File.ReadAllBytes(backup));
            var original = LumenMovieContent.Load(archive.OpenMovie(content.Name),
                keepCompressed: content.Textures.Any(texture => !texture.Blocks.IsEmpty));
            var editor = new LumenMovieEditor(original);
            if (!Parts.All(part => editor.IsSprite(part.Sprite) && editor.Labels(part.Sprite).Contains("特訓")))
                throw new InvalidDataException("Entry backup lacks the original mode labels.");
            content.Replace(original.Definition, original.Textures);
            Console.WriteLine("Entry: using packeddata.orig.ddp for the modified mode menu.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidDataException or FormatException or KeyNotFoundException)
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: cannot use entry backup: {exception.Message}");
        }
    }

    /// <summary>Patches entry movie <paramref name="content"/> (no-op for other movies).</summary>
    public static void Apply(LumenMovieContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Name != Movie && !content.Name.EndsWith("/" + Movie, StringComparison.Ordinal))
            return;
        var editor = new LumenMovieEditor(content);
        if (!editor.AddPlacementCopy("board3", "board4"))
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no board3; no Online board.");
            return;
        }
        foreach (var (sprite, style) in Parts)
        {
            if (!editor.IsSprite(sprite) || !editor.Labels(sprite).Contains("特訓"))
            {
                Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} sprite {sprite} has no 特訓 frame; no Online board.");
                return;
            }
            // The tall art is the vertical text; the rest of the training frame (its BanaCoin badge) goes.
            editor.CloneLabel(sprite, "特訓", "online", texture => editor.TextureSize(texture) is var (width, height) && height > width * 2
                ? new TextureRule.Text(text(style)) : new TextureRule.Hide());
        }
        editor.Commit();
    }
}
