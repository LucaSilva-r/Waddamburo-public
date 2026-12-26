using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Waddamburo.Game;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's art in our own movie packages (skins/nijiiro/online, its shared parts), read from the player's installation:
/// skins/nijiiro/art.json names the shape of an installed movie each package texture stands for
/// (<c>"textures/coin.svg": "result/result_reward#79"</c>, a part of it <c>"...#79@x,y,width,height"</c> in its pixels).
/// A sliced board with a pattern is an object: <c>{ "frame": "parts/textures/plate.svg", "art": "...", "inset": 6, "slice": 20, "repeat": true }</c>,
/// our frame (from skins/nijiiro) over the art, which is never stretched: cropped to the board, and on a larger one repeated
/// (the art cut to one period of its pattern) or scaled up evenly; inset and slice in units.
/// <c>{ "art": "...", "sharp": true }</c> is a small picture shown larger than the game does: <see cref="Sharpen"/> enlarges it.
/// A texture it does not name, or a shape this release lacks, keeps the package's own drawing.
/// </summary>
public sealed class NijiiroArtwork
{
    private const string FileName = "art.json";
    private const float UnitsPerPixel = 720f / 1080; // Nijiiro's art is made for 1080 lines, our packages for 720
    private readonly string _lumen;
    private readonly string _skin;
    private readonly IReadOnlyDictionary<string, Art> _shapes;
    private readonly ConcurrentDictionary<string, Lazy<LumenMovieContent?>> _movies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LumenTextureContent?> _cut = new(StringComparer.Ordinal);

    /// <param name="skin">skins/nijiiro.</param>
    /// <param name="lumen">The installation's lumen folder.</param>
    public NijiiroArtwork(string skin, string lumen)
    {
        (_skin, _lumen) = (skin, lumen);
        var file = Path.Combine(skin, FileName);
        _shapes = File.Exists(file) ? Read(File.ReadAllText(file)) : new Dictionary<string, Art>();
    }

    /// <summary>art.json's names (comments and a trailing comma allowed).</summary>
    public static IReadOnlyDictionary<string, Art> Read(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document.RootElement.EnumerateObject().ToDictionary(static entry => entry.Name, static entry => entry.Value.ValueKind == JsonValueKind.Object
            ? entry.Value.TryGetProperty("frame", out var frame)
                ? new Art(entry.Value.GetProperty("art").GetString() ?? "", frame.GetString(),
                    entry.Value.GetProperty("inset").GetSingle(), entry.Value.GetProperty("slice").GetSingle(), flag(entry.Value, "repeat"))
                : new Art(entry.Value.GetProperty("art").GetString() ?? "", Sharp: flag(entry.Value, "sharp"))
            : new Art(entry.Value.GetString() ?? ""), StringComparer.Ordinal);
    }

    private static bool flag(JsonElement entry, string name) => entry.TryGetProperty(name, out var value) && value.GetBoolean();

    /// <summary>
    /// A texture's art: the installed shape, and for a board its frame's file, the art's inset, the frame's slices and
    /// whether it repeats; for a small picture whether it is enlarged.
    /// </summary>
    public sealed record Art(string Shape, string? Frame = null, float Inset = 0, float Slice = 0, bool Repeats = false, bool Sharp = false);

    /// <summary>Enlarges a small picture without blurring it (the game's upscaler); null: shown as it is.</summary>
    public Func<LumenTextureContent, LumenTextureContent>? Sharpen { get; init; }

    /// <summary>A package texture's art (its file in the package, a shared part's with the "parts:" prefix), or null.</summary>
    public LumenTextureContent? Texture(string file, int index)
    {
        if (file.StartsWith("parts:", StringComparison.Ordinal))
            file = file["parts:".Length..];
        if (!_shapes.TryGetValue(file, out var named) || _cut.GetOrAdd(named.Shape, cut) is not { } art)
            return null;
        if (named.Sharp && Sharpen is not null)
            art = Sharpen(art with { UpscaleFactor = 3 });
        return named.Frame is null ? art with { Index = index } : new LumenTextureContent(index, 0, 0, [])
        {
            Svg = File.ReadAllBytes(Path.Combine(_skin, named.Frame)),
            Under = new(art, art.Width * UnitsPerPixel, art.Height * UnitsPerPixel, named.Inset, named.Slice, named.Repeats),
        };
    }

    private LumenTextureContent? cut(string name)
    {
        if (Parse(name) is not var (movie, shape, part) || _movies.GetOrAdd(movie, path => new(() => load(path))).Value is not { } content
            || content.Definition.Shapes.FirstOrDefault(known => known.CharacterId == shape) is not { Geometry: [var first, ..] } found
            || first.TextureIndex >= content.Textures.Length)
            return null;
        var texture = content.Textures[(int)first.TextureIndex];
        var corners = found.Geometry.Where(geometry => geometry.TextureIndex == first.TextureIndex).SelectMany(static geometry => geometry.Vertices).ToArray();
        var left = (int)MathF.Round(corners.Min(static corner => corner.U) * texture.Width);
        var top = (int)MathF.Round(corners.Min(static corner => corner.V) * texture.Height);
        var width = (int)MathF.Round(corners.Max(static corner => corner.U) * texture.Width) - left;
        var height = (int)MathF.Round(corners.Max(static corner => corner.V) * texture.Height) - top;
        if (part is var (x, y, w, h))
            (left, top, width, height) = (left + x, top + y, Math.Min(w, width - x), Math.Min(h, height - y));
        if (left < 0 || top < 0 || width <= 0 || height <= 0 || left + width > texture.Width || top + height > texture.Height)
            return null;
        var sheet = texture.Pixels();
        var rgba = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
            sheet.AsSpan(((top + row) * texture.Width + left) * 4, width * 4).CopyTo(rgba.AsSpan(row * width * 4));
        return new LumenTextureContent(0, width, height, ImmutableCollectionsMarshal.AsImmutableArray(rgba)) { UpscaleFactor = 2 };
    }

    /// <summary>"movie#shape" or "movie#shape@x,y,width,height"; null: neither.</summary>
    public static (string Movie, uint Shape, (int X, int Y, int Width, int Height)? Part)? Parse(string name)
    {
        if (name.Split('#') is not [{ Length: > 0 } movie, var rest] || rest.Split('@') is not [var id, .. var area] || area.Length > 1
            || !uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var shape))
            return null;
        if (area.Length == 0)
            return (movie, shape, null);
        var numbers = area[0].Split(',').Select(static text => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1).ToArray();
        return numbers is [>= 0 and var x, >= 0 and var y, > 0 and var width, > 0 and var height] ? (movie, shape, (x, y, width, height)) : null;
    }

    private LumenMovieContent? load(string movie)
    {
        try
        {
            return LumenMovieContent.LoadNulm(Path.Combine(_lumen, "000_default", movie + ".nulm"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or InvalidDataException)
        {
            return null; // Optional art: the package has its own.
        }
    }
}
