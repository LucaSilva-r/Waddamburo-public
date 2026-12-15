using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waddamburo.Formats.Package;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor;

/// <summary>
/// Everything wrong or doubtful in a skin, for the editor's Problems tab and <c>--lint-skin</c> (CI on a skin's
/// repository): skin.json, scenes.json (as the engine reads it), each screen's packages, each package's movie.json,
/// textures and scripts (compile errors, names the engine does not give), unused assets, preview scenarios.
/// An error breaks something in the game; a warning is worth a look.
/// </summary>
public static class SkinLint
{
    public enum Level { Error, Warning }

    /// <param name="Level">Severity of the finding.</param>
    /// <param name="File">The file, from the skin's folder ("entry/entry/scripts/main.as").</param>
    /// <param name="Line">Line of the finding in the file.</param>
    /// <param name="Column">Column of the finding on that line.</param>
    /// <param name="Text">Diagnostic message displayed by the editor.</param>
    /// <param name="Package">The package it belongs to, when one ("entry/entry"): the editor opens it.</param>
    public sealed record Problem(Level Level, string File, int Line, int Column, string Text, string? Package = null);

    public static IReadOnlyList<Problem> Check(string root)
    {
        var found = new List<Problem>();
        string relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
        // skin.json: the skin's name and the contract it was made for.
        var manifest = Path.Combine(root, "skin.json");
        if (!File.Exists(manifest))
            found.Add(new(Level.Error, "skin.json", 0, 0, "No skin.json: the skin has no name, author, version or contract."));
        else
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(manifest)) as JsonObject ?? throw new JsonException("Expected a skin object.");
                foreach (var field in (string[])["name", "author", "version"])
                    if (node[field] is null)
                        found.Add(new(Level.Warning, "skin.json", 0, 0, $"skin.json has no \"{field}\"."));
                var info = SkinInfo.Read(root);
                if (info?.Contract != Waddamburo.Lumen.Provider.WdNames.Contract)
                    found.Add(new(Level.Error, "skin.json", 0, 0, info is null ? "Missing or invalid skin manifest contract."
                        : $"Skin made for contract {info.Contract}, this Waddamburo is {Waddamburo.Lumen.Provider.WdNames.Contract}."));
                SkinOption.Parse(node["settings"]);
            }
            catch (InvalidDataException error)
            {
                found.Add(new(Level.Error, "skin.json", 0, 0, $"The game ignores the skin's settings: {error.Message}"));
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                found.Add(new(Level.Error, "skin.json", 0, 0, $"skin.json does not read: {error.Message}"));
            }
        // scenes.json, as the engine reads it; then every package a screen names.
        SkinScenes? scenes = null;
        if (File.Exists(Path.Combine(root, SkinScenes.FileName)))
            try
            {
                scenes = SkinScenes.Parse(File.ReadAllText(Path.Combine(root, SkinScenes.FileName)));
            }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                found.Add(new(Level.Error, SkinScenes.FileName, 0, 0, $"The game ignores scenes.json: {error.Message}"));
            }
        // text.json: its fonts and styles, as the engine reads them.
        var text = SkinText.Empty;
        if (File.Exists(Path.Combine(root, SkinText.FileName)))
            try
            {
                text = SkinText.Parse(File.ReadAllText(Path.Combine(root, SkinText.FileName)), root);
                foreach (var (name, file) in text.Fonts)
                    if (!File.Exists(file))
                        found.Add(new(Level.Error, SkinText.FileName, 0, 0, $"Font \"{name}\": {relative(file)} is missing (its styles use the game's font)."));
            }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                found.Add(new(Level.Error, SkinText.FileName, 0, 0, $"The game ignores text.json: {error.Message}"));
            }
        // theme.json: its colours, as the engine reads them.
        IReadOnlyDictionary<string, uint> theme = new Dictionary<string, uint>();
        if (File.Exists(Path.Combine(root, SkinTheme.FileName)))
            try
            {
                theme = SkinTheme.Parse(File.ReadAllText(Path.Combine(root, SkinTheme.FileName)));
            }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                found.Add(new(Level.Error, SkinTheme.FileName, 0, 0, $"The game ignores theme.json: {error.Message}"));
            }
        var packages = Directory.EnumerateFiles(root, MoviePackage.FileName, SearchOption.AllDirectories)
            .Select(file => relative(Path.GetDirectoryName(file)!)).Where(static folder => !folder.StartsWith('.')).ToHashSet(StringComparer.Ordinal);
        foreach (var key in scenes?.Keys ?? [])
            foreach (var layer in scenes!.Layers(key)!)
                if (!packages.Contains(layer.Movie) && !File.Exists(Path.Combine(InstalledSkins.Bundled, layer.Movie, MoviePackage.FileName)))
                    found.Add(new(Level.Warning, SkinScenes.FileName, 0, 0, $"{key}: {layer.Movie} has no package (the game shows a label there).", layer.Movie));
        foreach (var package in packages.Order(StringComparer.Ordinal))
            checkPackage(root, package, found, text, theme);
        // Preview scenarios: names the engine gives, values that read.
        var previews = Path.Combine(root, PreviewScenario.Folder);
        if (Directory.Exists(previews))
            foreach (var file in Directory.EnumerateFiles(previews, "*.json"))
            {
                var screen = Path.GetFileNameWithoutExtension(file);
                if (!SkinScenes.Screens.ContainsKey(screen))
                    found.Add(new(Level.Warning, relative(file), 0, 0, $"\"{screen}\" is no screen: these scenarios are never used."));
                foreach (var problem in PreviewScenario.Load(root, screen).Problems)
                    found.Add(new(Level.Warning, relative(file), 0, 0, problem));
            }
        checkShaders(root, found);
        return found;
    }

    private static void checkPackage(string root, string package, List<Problem> found, SkinText text, IReadOnlyDictionary<string, uint> theme)
    {
        var folder = Path.Combine(root, package);
        var movie = $"{package}/{MoviePackage.FileName}";
        MovieDocument document;
        try
        {
            document = new MovieDocument(folder);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException or IOException)
        {
            found.Add(new(Level.Error, movie, 0, 0, $"movie.json does not read: {error.Message}", package));
            return;
        }
        // Assembled as the game does: what breaks it, and the scripts left out because they do not compile.
        var scriptErrors = new List<ActionScriptException>();
        try
        {
            var parts = MovieParts.FolderOf(folder);
            MoviePackage.Assemble(MovieParts.Resolve(document.Text, () => parts is null ? null : File.ReadAllText(Path.Combine(parts, MoviePackage.FileName))),
                file => System.Text.Encoding.UTF8.GetString(file.StartsWith(MovieParts.Prefix, StringComparison.Ordinal)
                    ? File.ReadAllBytes(Path.Combine(parts!, file[MovieParts.Prefix.Length..])) : document.ReadFile(file)).TrimStart('\uFEFF'), scriptErrors);
        }
        catch (Exception error) when (error is FormatException or InvalidDataException or JsonException or IOException or KeyNotFoundException)
        {
            found.Add(new(Level.Error, movie, 0, 0, $"The movie does not assemble: {error.Message}", package));
        }
        foreach (var error in scriptErrors)
            found.Add(new(Level.Error, $"{package}/{error.File}", error.Line, error.Column, $"Does not compile (left out of the movie): {error.Problem}", package));
        foreach (var mistake in document.ProviderMistakes())
            found.Add(new(Level.Error, $"{package}/{mistake.File}", mistake.Line, mistake.Column,
                $"\"{mistake.Name}\" is no name the engine gives (Wd): the movie never hears of it.", package));
        if (document.Root["textures"] is JsonObject textures)
            foreach (var (name, path) in textures)
                if (path?.GetValue<string>() is not { } file)
                    continue;
                else if (!File.Exists(Path.Combine(folder, file)))
                    found.Add(new(Level.Error, movie, 0, 0, $"Texture \"{name}\": {file} is missing.", package));
                else if (file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && softEdgeCut(Path.Combine(folder, file)))
                    found.Add(new(Level.Warning, $"{package}/{file}", 0, 0,
                        $"Texture \"{name}\": the art touches the edge of its image, so its smoothed edge is cut off (a flat side where a curve meets the edge). Leave two clear pixels (at the SVG's own width and height) inside its viewBox.", package));
        // Text fields: a style text.json has, a bind to a state the engine gives.
        if (document.Root["texts"] is JsonObject fields)
            foreach (var (name, field) in fields)
            {
                if (field?["style"]?.GetValueKind() == JsonValueKind.String && field["style"]!.GetValue<string>() is var style && !text.Styles.ContainsKey(style))
                    found.Add(new(Level.Warning, movie, 0, 0, $"Text \"{name}\": no style \"{style}\" in text.json (it is drawn in its own settings).", package));
                if (field?["bind"]?.GetValueKind() == JsonValueKind.String && field["bind"]!.GetValue<string>() is var bind
                    && Waddamburo.Lumen.Provider.WdNames.Find(wdName(bind)) is not { Kind: Waddamburo.Lumen.Provider.WdKind.State })
                    found.Add(new(Level.Error, movie, 0, 0, $"Text \"{name}\": \"{bind}\" is no state the engine gives (Wd): the field is never filled.", package));
            }
        // Layers' "show" and "tint", sprites' "on": names the engine gives, colours the theme has.
        if (document.Root["sprites"] is JsonObject sprites)
            foreach (var (spriteName, sprite) in sprites)
            {
                if (sprite?["on"] is JsonObject ons)
                    foreach (var (name, _) in ons)
                        if (Waddamburo.Lumen.Provider.WdNames.Find(wdName(name)) is not { Kind: Waddamburo.Lumen.Provider.WdKind.State or Waddamburo.Lumen.Provider.WdKind.Event })
                            found.Add(new(Level.Error, movie, 0, 0, $"Sprite \"{spriteName}\" on: \"{name}\" is no state or event the engine gives (Wd).", package));
                foreach (var layer in sprite?["layers"] as JsonArray ?? [])
                {
                    var show = layer?["show"] switch
                    {
                        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>().TrimStart('!'),
                        JsonObject only when only.Count == 1 => only.First().Key.TrimStart('!'),
                        _ => null,
                    };
                    if (show is not null && Waddamburo.Lumen.Provider.WdNames.Find(wdName(show)) is not { Kind: Waddamburo.Lumen.Provider.WdKind.State })
                        found.Add(new(Level.Error, movie, 0, 0, $"Sprite \"{spriteName}\": show \"{show}\" is no state the engine gives (Wd).", package));
                    if (layer?["tint"]?.GetValueKind() == JsonValueKind.String && layer["tint"]!.GetValue<string>() is var tint)
                    {
                        var open = tint.IndexOf('{');
                        var close = open < 0 ? -1 : tint.IndexOf('}', open);
                        if (close > open && Waddamburo.Lumen.Provider.WdNames.Find(wdName(tint[(open + 1)..close])) is not { Kind: Waddamburo.Lumen.Provider.WdKind.State })
                            found.Add(new(Level.Error, movie, 0, 0, $"Sprite \"{spriteName}\": tint \"{tint}\" fills in no state the engine gives (Wd).", package));
                        else if (open < 0 && !theme.ContainsKey(tint) && !(tint.Length == 7 && tint[0] == '#'))
                            found.Add(new(Level.Warning, movie, 0, 0, $"Sprite \"{spriteName}\": tint \"{tint}\" is no colour of theme.json.", package));
                    }
                }
            }
        // ponytail: the parts package's entries are used by other movies, not its own; a skin-wide "unused part" check later.
        foreach (var (group, name) in package == MovieParts.FolderName ? [] : document.Unused())
            found.Add(new(Level.Warning, movie, 0, 0, $"Unused {group[..^1]} \"{name}\".", package));
    }

    // An SVG whose soft (anti-aliased) edge reaches its image's border: drawn at its own size, a border pixel is partly
    // clear. Art filling the image (opaque border) and art clear of it (empty border) are fine.
    private static bool softEdgeCut(string file)
    {
        var svg = File.ReadAllBytes(file);
        float w, h;
        try
        {
            if (!Waddamburo.Platform.Sdl.Rendering.SvgRaster.Size(svg, out w, out h))
                return false;
        }
        catch (DllNotFoundException)
        {
            return false; // No native SVG drawer here (a test host): the check is skipped.
        }
        int width = (int)MathF.Ceiling(w), height = (int)MathF.Ceiling(h);
        if (width > 4096 || height > 4096)
            return false;
        var rgba = Waddamburo.Platform.Sdl.Rendering.SvgRaster.Render(svg, width, height);
        // A cut edge: partly clear on the border, nearly solid two pixels in (a smoothed edge is that steep; a wash or a
        // glow fading off the image is not).
        int alpha(int x, int y) => rgba[(y * width + x) * 4 + 3];
        bool cut(int x, int y, int inX, int inY) => alpha(x, y) is > 16 and < 240 && alpha(inX, inY) - alpha(x, y) >= 96;
        if (width < 3 || height < 3)
            return false;
        for (var x = 0; x < width; x++)
            if (cut(x, 0, x, 2) || cut(x, height - 1, x, height - 3))
                return true;
        for (var y = 0; y < height; y++)
            if (cut(0, y, 2, y) || cut(width - 1, y, width - 3, y))
                return true;
        return false;
    }

    private static void checkShaders(string root, List<Problem> found)
    {
        var shadersDir = Path.Combine(root, "shaders");
        if (!Directory.Exists(shadersDir))
            return;
        var compiledDir = Path.Combine(shadersDir, "compiled");
        string[] requiredTokens = ["spirv", "glsl", "essl", "metal"];
        foreach (var file in Directory.EnumerateFiles(shadersDir, "*.slang", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var srcStamp = File.GetLastWriteTimeUtc(file);
            var missingOrStale = requiredTokens.Where(token =>
            {
                var bin = Path.Combine(compiledDir, $"{name}.{token}.bin");
                return !File.Exists(bin) || File.GetLastWriteTimeUtc(bin) < srcStamp;
            }).ToArray();
            if (missingOrStale.Length > 0)
                found.Add(new(Level.Warning, rel, 0, 0,
                    $"Shader \"{name}\" has missing or stale compiled binaries ({string.Join(", ", missingOrStale)}). Run --compile-shaders."));
        }
    }

    /// <summary>
    /// The skin as one zip to share (its folder, without the editor's caches and version control), beside the folder:
    /// &lt;name&gt;-&lt;version&gt;.zip. Returns its path.
    /// </summary>
    public static string Export(string root)
    {
        if (Directory.Exists(Path.Combine(root, "shaders"))
            && Waddamburo.Platform.Sdl.Shaders.SkinShaderCompiler.FindSlangc() is { } slangc)
        {
            foreach (var (shaderName, result) in Waddamburo.Platform.Sdl.Shaders.SkinShaderCompiler.CompileSkinDirectory(root, slangc))
                if (!result.Succeeded)
                    Console.Error.WriteLine($"Skin export: shader '{shaderName}' failed to compile:\n{result.Error}");
        }
        var name = Path.GetFileName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        var version = "";
        try
        {
            var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "skin.json")))!.AsObject();
            name = manifest["name"]?.GetValue<string>() ?? name;
            version = manifest["version"]?.GetValue<string>() is { } number ? "-" + number : "";
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException) { }
        var safe = string.Concat(name.Select(static letter => Path.GetInvalidFileNameChars().Contains(letter) || letter == ' ' ? '-' : letter));
        var zip = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar))!, $"{safe}{version}.zip");
        File.Delete(zip);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var entry = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (entry.Split('/').Any(static part => part.StartsWith('.')))
                continue;
            archive.CreateEntryFromFile(file, entry, CompressionLevel.Optimal);
        }
        return zip;
    }

    // "result.score@2" -> "result.score".
    private static string wdName(string name) => name.Length > 2 && name[^2] == '@' ? name[..^2] : name;
}
