using System.Runtime.InteropServices;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green;

/// <summary>Whole-image replacements shared by every archive slot with the same original pixels.</summary>
public sealed class GreenTextureOverrides(string root, Func<byte[], LumenTextureContent, LumenTextureContent> render)
{
    public string DirectoryPath { get; } = Path.Combine(root, "texture-overrides");

    /// <summary>The replacements' text per language (<see cref="Waddamburo.Game.Scenes.TranslationStrings"/>), drawn in its current language.</summary>
    public Waddamburo.Game.Scenes.TranslationStrings Strings { get; } = new(root);

    /// <summary>A replacement's name in the project (and in the strings files): <c>WxH/hash.override</c>.</summary>
    public string Key(LumenTextureContent source) => keyOf(path(source));

    private string keyOf(string file) => Path.GetRelativePath(DirectoryPath, file).Replace('\\', '/');

    private string folder(LumenTextureContent source) => Path.Combine(DirectoryPath, $"{source.Width}x{source.Height}");

    private string path(LumenTextureContent source)
    {
        var rgba = new LumenTextureContent(0, source.Width, source.Height, ImmutableCollectionsMarshal.AsImmutableArray(source.Pixels()));
        return Path.Combine(folder(source), $"{LumenMovieContent.Hash(rgba):x32}.override");
    }

    public Waddamburo.Game.Scenes.TextureTextComposition? Composition(LumenTextureContent source)
    {
        if (!Directory.Exists(folder(source))) return null;
        var file = path(source);
        if (!File.Exists(file)) return null;
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes is not [(byte)'{', ..])
                return new Waddamburo.Game.Scenes.TextureTextComposition { Background = bytes };
            var composition = Waddamburo.Game.Scenes.TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(bytes), source.Width, source.Height);
            Strings.Fill(composition, keyOf(file));
            return composition;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not read texture caption ({file}): {error.Message}");
            return null;
        }
    }

    public LumenTextureContent Resolve(LumenTextureContent source)
    {
        if (!Directory.Exists(folder(source))) return source;
        var file = path(source);
        if (!File.Exists(file)) return source;
        try { return Strings.Localize(keyOf(file), File.ReadAllBytes(file)) is { } localized ? render(localized, source) : source; }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Texture override ignored ({file}): {error.Message}");
            return source;
        }
    }

    public void Save(LumenTextureContent source, byte[]? replacement)
    {
        var file = path(source);
        if (replacement is null)
        {
            if (File.Exists(file)) File.Delete(file);
            Strings.Forget(keyOf(file));
            return;
        }
        render(replacement, source);
        // A composition's text goes to the current language's strings; the file keeps the layout.
        if (replacement is [(byte)'{', ..])
        {
            var composition = Waddamburo.Game.Scenes.TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(replacement), source.Width, source.Height);
            Strings.Store(composition, keyOf(file));
            replacement = composition.Encode();
        }
        Directory.CreateDirectory(folder(source));
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, replacement);
            File.Move(temporary, file, true);
        }
        finally { File.Delete(temporary); }
    }
}
