using System.Text.Json.Nodes;

namespace Waddamburo.Formats.Package;

/// <summary>
/// A skin's shared parts: the skin's <c>parts/</c> folder is an ordinary movie package whose shapes, text fields
/// and sprites any other movie of the skin places as <c>"character": "parts:name"</c>. <see cref="Resolve"/> copies
/// every part a movie uses (and the parts, textures and scripts those use) into the movie's own JSON under the same
/// "parts:" names, so the assembler, renderer and scripts see one ordinary movie. File paths of copied textures and
/// scripts keep a "parts:" prefix: the loader reads them from the parts folder. A part only a script attaches
/// (attachMovie("parts:button", ...)) is named in the movie's <c>"uses"</c> list. A part sprite with an export brings
/// the parts' <c>"classes"</c> (widget classes registered on "parts:" exports) into the movie's classes.
/// </summary>
public static class MovieParts
{
    public const string Prefix = "parts:";

    /// <summary>The parts package's folder name in a skin.</summary>
    public const string FolderName = "parts";

    private static readonly string[] Groups = ["shapes", "texts", "sprites"];

    /// <summary>
    /// The movie's JSON with its parts copied in; <paramref name="json"/> itself when it uses none.
    /// </summary>
    /// <param name="json">The movie's movie.json.</param>
    /// <param name="partsJson">The parts package's movie.json, null when the skin has none (asked only when needed).</param>
    public static string Resolve(string json, Func<string?> partsJson)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(partsJson);
        if (!json.Contains($"\"{Prefix}", StringComparison.Ordinal) && !json.Contains("\"uses\"", StringComparison.Ordinal))
            return json;
        var movie = JsonNode.Parse(json, documentOptions: MoviePackage.ReadOptions)!.AsObject();
        var uses = movie["uses"]?.AsArray().Select(static name => name?.GetValue<string>()).OfType<string>().ToArray() ?? [];
        movie.Remove("uses");
        if (uses.FirstOrDefault(static name => !name.StartsWith(Prefix, StringComparison.Ordinal)) is { } plain)
            throw new FormatException($"{MoviePackage.FileName}: \"uses\" names parts as \"{Prefix}name\", not \"{plain}\".");
        var wanted = new Queue<string>(Used(movie).Where(static name => name.StartsWith(Prefix, StringComparison.Ordinal)).Concat(uses));
        if (wanted.Count == 0)
            return json;
        var partsText = partsJson() ?? throw new FormatException(
            $"{MoviePackage.FileName}: places \"{wanted.Peek()}\" but the skin has no {FolderName}/{MoviePackage.FileName}.");
        var parts = JsonNode.Parse(partsText, documentOptions: MoviePackage.ReadOptions)!.AsObject();

        var copied = new HashSet<string>(StringComparer.Ordinal);
        var classes = false;
        while (wanted.TryDequeue(out var name))
        {
            if (!copied.Add(name))
                continue;
            var own = name[Prefix.Length..];
            var group = Groups.FirstOrDefault(group => parts[group]?[own] is not null)
                ?? throw new FormatException($"{MoviePackage.FileName}: no part is named \"{own}\".");
            var entry = parts[group]![own]!.DeepClone().AsObject();
            if (group == "shapes" && entry["texture"]?.GetValue<string>() is { } texture)
            {
                var file = parts["textures"]?[texture]?.GetValue<string>()
                    ?? throw new FormatException($"{FolderName}: shape \"{own}\" uses a texture that is not listed: \"{texture}\".");
                entry["texture"] = Prefix + texture;
                ((movie["textures"] ??= new JsonObject()).AsObject())[Prefix + texture] = Prefix + file;
            }
            if (group == "sprites")
            {
                foreach (var layer in entry["layers"]?.AsArray() ?? [])
                    if (layer?["character"]?.GetValue<string>() is { } inner)
                    {
                        layer["character"] = Prefix + inner;
                        wanted.Enqueue(Prefix + inner);
                    }
                classes |= entry["export"] is not null;
                if (entry["scripts"] is JsonObject scripts)
                    foreach (var (frame, path) in scripts.ToArray())
                        scripts[frame] = Prefix + path!.GetValue<string>();
            }
            ((movie[group] ??= new JsonObject()).AsObject())[name] = entry;
        }
        if (classes && parts["classes"] is JsonArray partClasses)
        {
            var own = (movie["classes"] ??= new JsonArray()).AsArray();
            foreach (var file in partClasses)
                own.Add((JsonNode)(Prefix + file!.GetValue<string>())); // the node overload: Add<T> is not trim-safe
        }
        return movie.ToJsonString();
    }

    private static IEnumerable<string> Used(JsonObject movie) =>
        (movie["sprites"]?.AsObject() ?? []).SelectMany(static sprite => sprite.Value?["layers"]?.AsArray() ?? [])
            .Select(static layer => layer?["character"]?.GetValue<string>()).OfType<string>();

    /// <summary>The parts folder of the skin a package folder is in (the nearest folder above with skin.json), or null.</summary>
    public static string? FolderOf(string packageDirectory)
    {
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(packageDirectory)); folder is not null; folder = Path.GetDirectoryName(folder))
            if (File.Exists(Path.Combine(folder, "skin.json")))
            {
                var parts = Path.Combine(folder, FolderName);
                return Path.GetFullPath(packageDirectory) == parts || !Directory.Exists(parts) ? null : parts;
            }
        return null;
    }
}
