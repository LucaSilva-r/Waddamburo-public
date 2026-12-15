using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using Waddamburo.Formats;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Formats.IO;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Nut;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game;

/// <summary>Source-independent, CPU-owned content for one archive movie.</summary>
public sealed class LumenMovieContent
{
    private LumenMovieContent(
        string name,
        LmbMovieDefinition definition,
        ImmutableArray<LumenTextureContent> textures,
        ImmutableArray<ParseDiagnostic> diagnostics)
    {
        Name = name;
        Definition = definition;
        Textures = textures;
        Diagnostics = diagnostics;
    }

    public string Name { get; }

    public LmbMovieDefinition Definition { get; private set; }

    public ImmutableArray<LumenTextureContent> Textures { get; private set; }

    public ImmutableArray<ParseDiagnostic> Diagnostics { get; }

    /// <param name="movie">The movie in its archive.</param>
    /// <param name="limits">Parser limits (the defaults when null).</param>
    /// <param name="keepCompressed">BC1/BC3 textures (sizes multiples of 4) stay as their blocks for the GPU,
    /// slices of the archive's buffer (<see cref="LumenTextureContent.Blocks"/>, alive until uploaded): no decode,
    /// no copy, a quarter of the memory.
    /// <see cref="LumenTextureContent.Pixels"/> decodes one when pixels are needed.</param>
    public static LumenMovieContent Load(DdpMovieView movie, ParserLimits? limits = null, bool keepCompressed = false)
    {
        ArgumentNullException.ThrowIfNull(movie);
        var parserLimits = limits ?? ParserLimits.Default;
        var textures = ImmutableArray.CreateBuilder<LumenTextureContent>(movie.Textures.Length);
        foreach (var view in movie.Textures)
        {
            var pack = NutFile.Parse(view.Data, parserLimits);
            if (pack.Textures.Length != 1)
            {
                throw new FormatReadException(
                    $"Movie texture entry {view.Entry.Index} contains {pack.Textures.Length} NTP3 textures; the initial Green profile requires exactly one",
                    view.Entry.Offset);
            }
            textures.Add(LumenTextureContent.FromNut(view.Entry.Index - movie.Entry.TextureBegin, pack.Textures[0],
                keepCompressed, parserLimits));
        }

        var file = LmbFile.Parse(movie.Data, parserLimits);
        var semantic = LmbSemanticReader.Read(
            file,
            parserLimits,
            new LmbSemanticValidationContext(textures.Count));
        return new LumenMovieContent(
            movie.Entry.Name,
            // The raw records stay behind: kept movies held ~640k of them (and their bytes) for the GC to walk, unread.
            semantic.Value with { RawFile = null, UninterpretedRecords = [] },
            textures.MoveToImmutable(),
            semantic.Diagnostics);
    }

    /// <summary>
    /// A movie package (a folder with movie.json and its PNG textures; docs/development/free-movies.md),
    /// loaded into the same content an archive movie gives.
    /// </summary>
    /// <param name="directory">The package folder; its name is the movie's.</param>
    /// <param name="decodeImage">Decodes a PNG file's bytes to straight RGBA rows; null when it cannot.</param>
    /// <param name="limits">Parser limits (the defaults when null).</param>
    /// <param name="scriptErrors">Given: scripts with errors are left out and reported here (see MoviePackage.Assemble).</param>
    /// <param name="movieJson">Optional working JSON for an unsaved editor preview.</param>
    /// <param name="readFile">Optional working asset reader; receives validated package-relative paths.</param>
    /// <param name="decodeSized">
    /// Given: an SVG texture is drawn for the size its shapes show it at (decodeSized(file, width, height), in pixels:
    /// the shape's units times <paramref name="pixelsPerUnit"/>), one texture per size it is shown at (there are no
    /// mipmaps: one drawing shown much smaller than it was drawn aliases). Null: every texture at its own size.
    /// </param>
    /// <param name="pixelsPerUnit">How many pixels a shape unit gets when SVG textures are drawn for their size.</param>
    public static LumenMovieContent LoadPackage(string directory,
        Func<byte[], (int Width, int Height, byte[] Rgba)?> decodeImage, ParserLimits? limits = null,
        ICollection<Formats.Package.ActionScriptException>? scriptErrors = null, string? movieJson = null,
        Func<string, byte[]>? readFile = null,
        Func<byte[], int, int, (int Width, int Height, byte[] Rgba)?>? decodeSized = null, float pixelsPerUnit = 2)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(decodeImage);
        var parserLimits = limits ?? ParserLimits.Default;
        var root = Path.GetFullPath(directory);
        var json = movieJson ?? File.ReadAllText(Path.Combine(root, Formats.Package.MoviePackage.FileName));
        // The skin's shared parts ("parts:name") are copied in; their files are read from the parts folder.
        var parts = Formats.Package.MovieParts.FolderOf(root);
        json = Formats.Package.MovieParts.Resolve(json, () => parts is null ? null
            : File.ReadAllText(Path.Combine(parts, Formats.Package.MoviePackage.FileName)));
        var shownAt = new Dictionary<string, (float Width, float Height)>(StringComparer.Ordinal);
        if (decodeSized is not null)
            json = sizeSvgTextures(json, shownAt);
        var assembled = Formats.Package.MoviePackage.Assemble(json, readScript, scriptErrors);
        string readScript(string file)
        {
            using var stream = new MemoryStream(read(file));
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        byte[] read(string file)
        {
            if (file.StartsWith(Formats.Package.MovieParts.Prefix, StringComparison.Ordinal))
            {
                var part = inside(file[Formats.Package.MovieParts.Prefix.Length..], parts!);
                return new FileInfo(part).Length > parserLimits.MaxFileBytes
                    ? throw new InvalidDataException($"Movie parts '{parts}': file is too large: {file}") : File.ReadAllBytes(part);
            }
            var path = inside(file, root);
            if (readFile is null && new FileInfo(path).Length > parserLimits.MaxFileBytes)
                throw new InvalidDataException($"Movie package '{root}': file is too large: {file}");
            var bytes = readFile is null ? File.ReadAllBytes(path) : readFile(file);
            if (bytes.LongLength > parserLimits.MaxFileBytes)
                throw new InvalidDataException($"Movie package '{root}': file is too large: {file}");
            return bytes;
        }
        // A shared package is untrusted: its files stay inside its folder.
        static string inside(string file, string folder)
        {
            var path = Path.GetFullPath(file, folder);
            return path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path
                : throw new InvalidDataException($"Movie package '{folder}': a file path leaves the package: {file}");
        }
        var textures = ImmutableArray.CreateBuilder<LumenTextureContent>(assembled.TextureFiles.Length);
        var textureNames = decodeSized is null ? [] : textureNamesOf(json);
        var margins = new Dictionary<int, (float U, float V)>();
        foreach (var file in assembled.TextureFiles)
        {
            var bytes = read(file);
            var svg = file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
            // An SVG gets a clear margin, so its edge stays smooth where its art touches the edge of the image.
            (float U, float V) margin = default;
            if (svg && PadSvg(bytes) is { } padded)
                (bytes, margin, margins[textures.Count]) = (padded.Svg, padded.Margin, padded.Margin);
            var sized = decodeSized is not null && svg
                && textures.Count < textureNames.Length && shownAt.TryGetValue(textureNames[textures.Count], out var shown)
                ? (shown.Width / (1 - 2 * margin.U), shown.Height / (1 - 2 * margin.V)) : ((float Width, float Height)?)null;
            var image = (sized is { } units
                    ? decodeSized!(bytes, SvgPixels(units.Width, pixelsPerUnit), SvgPixels(units.Height, pixelsPerUnit))
                    : null)
                ?? decodeImage(bytes)
                ?? throw new InvalidDataException($"Movie package '{root}': texture is not a readable PNG: {file}");
            // A package's art is drawn for this engine (an SVG at twice its shown size): the upscaler bends its lines.
            textures.Add(new LumenTextureContent(textures.Count, image.Width, image.Height,
                ImmutableCollectionsMarshal.AsImmutableArray(image.Rgba))
            {
                Upscalable = false, Svg = sized is null ? null : bytes, ShownUnits = sized ?? default,
            });
        }
        var semantic = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb, parserLimits), parserLimits,
            new LmbSemanticValidationContext(textures.Count));
        var name = Path.GetFileName(root);
        return new LumenMovieContent($"{name}/{name}.lm", semantic.Value with { RawFile = null, UninterpretedRecords = [] }, textures.MoveToImmutable(), semantic.Diagnostics)
        {
            PackageDirectory = directory,
            ClipAnchors = assembled.Anchors.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => Lumen.Rendering.LumenStage.Parse(each.Anchor)),
            TextureMargins = margins,
            ShapeSlices = assembled.Slices.ToDictionary(static each => each.Shape, static each => (each.Left, each.Top, each.Right, each.Bottom)),
            Layouts = assembled.Layouts.ToDictionary(static each => each.Sprite, static each => each.Layout),
            Items = assembled.Items.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Item),
            Shows = assembled.Shows.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Show),
            Ons = assembled.Ons.ToDictionary(static each => each.Sprite, static each => each.On),
            Tints = assembled.Tints.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Tint),
            Wheels = assembled.Wheels.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Wheel),
        };
    }

    /// <summary>A movie that shows nothing and answers nothing: the stand-in for one that exists nowhere.</summary>
    public static LumenMovieContent Empty(string name)
    {
        var assembled = Formats.Package.MoviePackage.Assemble("""{ "format": 1, "root": "main", "sprites": { "main": { "frames": 1 } } }""");
        var semantic = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        return new LumenMovieContent(name, semantic.Value, [], semantic.Diagnostics) { IsStandIn = true };
    }

    /// <summary>
    /// A movie of ours that does not exist yet, on a frontend that never shows the game's: a small yellow label naming the
    /// slot, so it is plain what is missing. Takes every call like <see cref="Empty"/>.
    /// </summary>
    // An SVG drawn for its size is at most this many pixels a side (a stage-wide ring at 3 pixels a unit is not).
    private const int MaxSvgSide = 2048;

    /// <summary>The pixels an SVG shown <paramref name="units"/> long is drawn with, at this many pixels a unit.</summary>
    public static int SvgPixels(float units, float pixelsPerUnit) => (int)Math.Clamp(MathF.Ceiling(units * pixelsPerUnit), 1, MaxSvgSide);

    // Clear pixels around an SVG's art at the size it says it is drawn at (its width and height).
    private const float SvgMarginPixels = 2;

    /// <summary>
    /// The SVG with a clear margin around its view box (two pixels at its own size, as many units at any other), and
    /// that margin as a fraction of the new image. Art that touches the image's edge (a ring's stroke) otherwise ends
    /// in a hard line where the quad does: its smoothing is cut off. The player widens the drawn quads by the margin
    /// (LumenPlayer.TextureMargins), so shapes keep their size and bounds. Null when the SVG has no view box.
    /// </summary>
    public static (byte[] Svg, (float U, float V) Margin)? PadSvg(byte[] svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        var text = System.Text.Encoding.UTF8.GetString(svg);
        var tag = System.Text.RegularExpressions.Regex.Match(text, "<svg\\b[^>]*>");
        var box = System.Text.RegularExpressions.Regex.Match(tag.Value, "viewBox=\"([^\"]*)\"");
        var numbers = box.Success ? box.Groups[1].Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries) : [];
        if (numbers.Length != 4 || !numbers.All(static n => float.TryParse(n, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
            return null;
        var (x, y, w, h) = (parse(numbers[0]), parse(numbers[1]), parse(numbers[2]), parse(numbers[3]));
        if (w <= 0 || h <= 0)
            return null;
        float? attribute(string name) => System.Text.RegularExpressions.Regex.Match(tag.Value, $"\\s{name}=\"([0-9.]+)(px)?\"") is { Success: true } found ? parse(found.Groups[1].Value) : null;
        var (width, height) = (attribute("width") ?? w, attribute("height") ?? h);
        var (mx, my) = (SvgMarginPixels * w / width, SvgMarginPixels * h / height);
        var padded = System.Text.RegularExpressions.Regex.Replace(tag.Value, "\\s(viewBox|width|height)=\"[^\"]*\"", "");
        padded = padded.Insert(4, FormattableString.Invariant(
            $" viewBox=\"{x - mx} {y - my} {w + 2 * mx} {h + 2 * my}\" width=\"{width + 2 * SvgMarginPixels}\" height=\"{height + 2 * SvgMarginPixels}\""));
        var result = text[..tag.Index] + padded + text[(tag.Index + tag.Length)..];
        return (System.Text.Encoding.UTF8.GetBytes(result), (mx / (w + 2 * mx), my / (h + 2 * my)));

        static float parse(string value) => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    // movie.json with each SVG texture shown at more than one size split into one texture per size ("dot@26x26"),
    // the shapes pointed at theirs; shownAt gets each SVG texture's size in units (a shape's rect).
    private static string sizeSvgTextures(string json, Dictionary<string, (float Width, float Height)> shownAt)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (root?["textures"] is not System.Text.Json.Nodes.JsonObject textures || root["shapes"] is not System.Text.Json.Nodes.JsonObject shapes)
            return json;
        var uses = new Dictionary<string, List<(System.Text.Json.Nodes.JsonObject Shape, float Width, float Height)>>(StringComparer.Ordinal);
        foreach (var (_, node) in shapes)
            if (node is System.Text.Json.Nodes.JsonObject shape && shape["texture"]?.GetValueKind() == System.Text.Json.JsonValueKind.String
                && shape["rect"] is System.Text.Json.Nodes.JsonArray { Count: 4 } rect
                && textures[shape["texture"]!.GetValue<string>()]?.GetValueKind() == System.Text.Json.JsonValueKind.String
                && textures[shape["texture"]!.GetValue<string>()]!.GetValue<string>().EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var name = shape["texture"]!.GetValue<string>();
                (uses.TryGetValue(name, out var list) ? list : uses[name] = []).Add((shape, MathF.Abs(rect[2]!.GetValue<float>()), MathF.Abs(rect[3]!.GetValue<float>())));
            }
        foreach (var (name, list) in uses)
        {
            var sizes = list.Select(static use => (use.Width, use.Height)).Distinct().ToArray();
            shownAt[name] = sizes[0];
            foreach (var size in sizes.Skip(1))
            {
                var sized = FormattableString.Invariant($"{name}@{size.Width}x{size.Height}");
                textures[sized] = textures[name]!.DeepClone();
                shownAt[sized] = size;
                foreach (var use in list.Where(use => (use.Width, use.Height) == size))
                    use.Shape["texture"] = sized;
            }
        }
        return root.ToJsonString();
    }

    // The texture names of movie.json in texture-index order (the assembler's).
    private static string[] textureNamesOf(string json) =>
        System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })
            ?["textures"] is System.Text.Json.Nodes.JsonObject textures ? [.. textures.Select(static entry => entry.Key)] : [];

    public static LumenMovieContent Placeholder(string name, string label)
    {
        var assembled = Formats.Package.MoviePackage.Assemble("""
            { "format": 2, "root": "main",
              "texts": { "label": { "rect": [0, 0, 600, 24], "size": 18, "align": "left", "color": "#ffd23c" } },
              "sprites": { "main": { "frames": 1,
                "layers": [{ "character": "label", "name": "label", "keys": [{ "frame": 0, "x": 8, "y": 8 }] }],
                "scripts": { "0": "label.as" } } } }
            """, _ => $"label.text = \"missing: {label.Replace("\\", "/").Replace("\"", "'")}\";\nstop();");
        var semantic = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        return new LumenMovieContent(name, semantic.Value, [], semantic.Diagnostics) { IsStandIn = true };
    }

    /// <summary>Wraps a standalone NUT texture pack so the movie editor can inspect and override its textures.</summary>
    public static LumenMovieContent FromNutPack(string name, NutFile nut)
    {
        ArgumentNullException.ThrowIfNull(nut);
        var assembled = Formats.Package.MoviePackage.Assemble("""
            { "format": 2, "root": "main",
              "sprites": { "main": { "frames": 1, "layers": [] } } }
            """, _ => "");
        var semantic = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        var textures = ImmutableArray.CreateBuilder<LumenTextureContent>(nut.Textures.Length);
        for (int i = 0; i < nut.Textures.Length; i++)
            textures.Add(LumenTextureContent.FromNut(i, nut.Textures[i], false));
        return new LumenMovieContent(name, semantic.Value, textures.MoveToImmutable(), semantic.Diagnostics) { IsStandIn = true };
    }

    /// <summary>Whether the movie has semantic errors (it would not load), without decoding its textures.</summary>
    public static bool HasErrors(DdpMovieView movie, ParserLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(movie);
        var parserLimits = limits ?? ParserLimits.Default;
        return LmbSemanticReader.Read(LmbFile.Parse(movie.Data, parserLimits), parserLimits,
                new LmbSemanticValidationContext(movie.Textures.Length))
            .Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    public LumenPlayer CreatePlayer(
        float stageWidth = 1280,
        float stageHeight = 720,
        ILumenHostBinding? hostBinding = null,
        Func<string, LumenLoadedMovie?>? movieLoader = null,
        Action<LumenPlayer>? beforeFirstFrame = null) =>
        new(Definition, stageWidth, stageHeight, hostBinding: hostBinding, movieLoader: movieLoader, beforeFirstFrame: beforeFirstFrame) { Name = Name, StandIn = IsStandIn, ClipAnchors = ClipAnchors, ShapeSlices = ShapeSlices, TextureMargins = TextureMargins, Layouts = Layouts, Items = Items,
            Shows = Shows, Ons = Ons, Tints = Tints, Wheels = Wheels };

    /// <summary>A package's clips anchored to a stage edge (by sprite id and depth; MoviePackage.Assembled.Anchors).</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), Lumen.Rendering.LumenAnchor>? ClipAnchors { get; private init; }

    /// <summary>The package folder this movie was read from; null for an archive's movie.</summary>
    public string? PackageDirectory { get; private init; }

    /// <summary>A package's 9-sliced shapes (by character id; MoviePackage.Assembled.Slices).</summary>
    public IReadOnlyDictionary<uint, (float Left, float Top, float Right, float Bottom)>? ShapeSlices { get; private init; }

    /// <summary>The clear margin of a package's SVG textures (PadSvg), as a fraction of the texture, by texture index.</summary>
    public IReadOnlyDictionary<int, (float U, float V)>? TextureMargins { get; private init; }

    /// <summary>A package's layers sized by their row or fitted to the stage (MoviePackage.Assembled.Items).</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), Waddamburo.Formats.Package.MovieItem>? Items { get; private init; }

    /// <summary>A package's sprites that lay their children out (MoviePackage.Assembled.Layouts).</summary>
    public IReadOnlyDictionary<uint, Waddamburo.Formats.Package.MovieLayout>? Layouts { get; private init; }

    /// <summary>A package's layers shown by a Wd state, and sprites that jump on one (MoviePackage.Assembled.Shows, Ons).</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), Waddamburo.Formats.Package.MovieShow>? Shows { get; private init; }
    public IReadOnlyDictionary<uint, System.Collections.Immutable.ImmutableArray<Waddamburo.Formats.Package.MovieOn>>? Ons { get; private init; }
    public IReadOnlyDictionary<(uint Sprite, long Depth), string>? Tints { get; private init; }
    public IReadOnlyDictionary<(uint Sprite, long Depth), Waddamburo.Formats.Package.MovieWheel>? Wheels { get; private init; }

    /// <summary>Made by <see cref="Empty"/>: its players accept any callback.</summary>
    public bool IsStandIn { get; private init; }

    /// <summary>Replaces textures before upload (upscaled copies; UVs are normalised, so any size fits).</summary>
    public void ReplaceTextures(Func<LumenTextureContent, int, LumenTextureContent> replace)
    {
        ArgumentNullException.ThrowIfNull(replace);
        Textures = [.. Textures.Select(replace)];
        _hashes = null;
        _tiled = null;
    }

    /// <summary>A patched definition and texture set (see Patching.LumenMovieEditor), before upload.</summary>
    public void Replace(LmbMovieDefinition definition, ImmutableArray<LumenTextureContent> textures)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        Textures = textures;
        _hashes = null;
        _tiled = null;
    }

    /// <summary>Releases decoded pixels after a renderer has uploaded every texture.</summary>
    public void ReleaseDecodedTexturePixels() =>
        Textures = [.. Textures.Select(static texture => texture with { Rgba8 = [], Bc7 = default, Blocks = default })];

    /// <summary>Every texture as RGBA pixels (a patch that edits pixels needs them all).</summary>
    public void DecodeAll() =>
        Textures = [.. Textures.Select(static texture => texture.Blocks.IsEmpty ? texture
            : texture with { Rgba8 = ImmutableCollectionsMarshal.AsImmutableArray(texture.Pixels()), Blocks = default })];

    private UInt128[]? _hashes;
    private bool[]? _tiled;

    /// <summary>
    /// Whether a shape draws this texture tiled (UVs past 0..1): it must keep a texture of its own (an atlas page would
    /// tile its neighbours in). From the definition as it is now (after patches).
    /// </summary>
    public bool TextureTiles(int index)
    {
        if (_tiled is null)
        {
            var tiled = new bool[Textures.Length];
            foreach (var shape in Definition.Shapes)
                foreach (var geometry in shape.Geometry)
                    if (geometry.TextureIndex < tiled.Length && geometry.Vertices.Any(static vertex =>
                            vertex.U is < -0.001f or > 1.001f || vertex.V is < -0.001f or > 1.001f))
                        tiled[geometry.TextureIndex] = true;
            _tiled = tiled;
        }
        return (uint)index < (uint)_tiled.Length && _tiled[index];
    }

    /// <summary>
    /// Hashes every texture as it will be uploaded (after patches and upscales; a later change forgets them): the
    /// renderer shares one GPU texture between movies with the same picture (the game's packages repeat ~44% of
    /// theirs). Kept through <see cref="ReleaseDecodedTexturePixels"/>.
    /// </summary>
    public void HashTextures() => _hashes ??= [.. Textures.Select(Hash)];

    /// <summary>A texture's hash (<see cref="HashTextures"/>, hashed now if not yet; never zero).</summary>
    public UInt128 TextureHash(int index)
    {
        HashTextures();
        return _hashes![index];
    }

    // ponytail: own 2x64-bit multiply-rotate hash (no hashing package referenced); not for hostile input, fine for
    // telling ~11k game textures apart.
    public static UInt128 Hash(LumenTextureContent texture)
    {
        var kind = !texture.Bc7.IsEmpty ? 1UL : !texture.Blocks.IsEmpty ? 2UL + (ulong)texture.BlockFormat : 8UL;
        var data = kind == 1 ? texture.Bc7.Span : kind == 8 ? texture.Rgba8.AsSpan() : texture.Blocks.Span;
        const ulong p1 = 0x9E3779B97F4A7C15, p2 = 0xC2B2AE3D27D4EB4F;
        ulong a = p1 ^ ((ulong)(uint)texture.Width << 32 | (uint)texture.Height), b = p2 ^ (kind << 56 | (ulong)(uint)data.Length);
        var words = MemoryMarshal.Cast<byte, ulong>(data);
        foreach (var word in words)
        {
            a = BitOperations.RotateLeft(a ^ word, 31) * p1;
            b = BitOperations.RotateLeft(b + word, 27) * p2;
        }
        foreach (var tail in data[(words.Length * 8)..])
            (a, b) = ((a ^ tail) * p1, (b + tail) * p2);
        a ^= BitOperations.RotateLeft(b, 17); b ^= a >> 29; a *= p2; b *= p1; a ^= a >> 32; b ^= b >> 32;
        return new UInt128(a, b) | 1;
    }
}

/// <summary>The GPU block formats a game texture can stay in (NTP3's own).</summary>
public enum LumenBlockFormat { Bc1, Bc3 }

public sealed record LumenTextureContent(
    int Index,
    int Width,
    int Height,
    ImmutableArray<byte> Rgba8)
{
    /// <summary>
    /// BC7 blocks (one byte per pixel) given in place of <see cref="Rgba8"/> (an upscaled copy from
    /// the cache); empty when the texture is RGBA.
    /// </summary>
    public ReadOnlyMemory<byte> Bc7 { get; init; }

    /// <summary>False for a package's own art (drawn sharp for this engine): never queued for upscaling.</summary>
    public bool Upscalable { get; init; } = true;

    /// <summary>
    /// A package SVG drawn for the size its shapes show it at: the drawing, and that size in units. The host draws it
    /// again when the screen's pixels per unit change (a resized window); null for any other texture.
    /// </summary>
    public byte[]? Svg { get; init; }

    public (float Width, float Height) ShownUnits { get; init; }

    /// <summary>
    /// The texture's own BC1/BC3 blocks, kept in place of <see cref="Rgba8"/> (a slice of its archive's buffer: hold
    /// a copy, not this, past the upload); empty otherwise.
    /// </summary>
    public ReadOnlyMemory<byte> Blocks { get; init; }

    /// <summary>The format of <see cref="Blocks"/>.</summary>
    public LumenBlockFormat BlockFormat { get; init; }

    /// <summary>The upscale cache's name for this texture, when already known (it travels to the upload).</summary>
    public string? UpscaleKey { get; init; }

    /// <summary>
    /// One NUT texture: its BC1/BC3 blocks as they are when <paramref name="keepCompressed"/> (and whole blocks),
    /// RGBA otherwise. Movies' textures and the game's nutdata art alike.
    /// </summary>
    public static LumenTextureContent FromNut(int index, NutTexture texture, bool keepCompressed, ParserLimits? limits = null)
    {
        if (keepCompressed && texture.Format is NutPixelFormat.Bc1 or NutPixelFormat.Bc3
            && texture.Width % 4 == 0 && texture.Height % 4 == 0)
        {
            var format = texture.Format == NutPixelFormat.Bc1 ? LumenBlockFormat.Bc1 : LumenBlockFormat.Bc3;
            var length = texture.Width / 4 * (texture.Height / 4) * (format == LumenBlockFormat.Bc1 ? 8 : 16);
            if (texture.Data.Length >= length)
                return new LumenTextureContent(index, texture.Width, texture.Height, [])
                    { Blocks = texture.Data[..length], BlockFormat = format };
        }
        return new LumenTextureContent(index, texture.Width, texture.Height,
            ImmutableCollectionsMarshal.AsImmutableArray(NutTextureDecoder.DecodeRgba8(texture, limits ?? ParserLimits.Default)));
    }

    /// <summary>Decodes BC7 blocks to RGBA (the renderer's native library; set by the game).</summary>
    public static Func<ReadOnlyMemory<byte>, int, int, byte[]>? Bc7Decoder { get; set; }

    /// <summary>
    /// The texture's RGBA pixels: <see cref="Rgba8"/> itself, or decoded (a new array) from <see cref="Blocks"/> or
    /// from <see cref="Bc7"/> (an upscale, at its own size).
    /// </summary>
    public byte[] Pixels()
    {
        if (!Rgba8.IsDefaultOrEmpty)
            return ImmutableCollectionsMarshal.AsArray(Rgba8)!;
        if (!Bc7.IsEmpty && Bc7Decoder is { } decode)
            return decode(Bc7, Width, Height);
        if (Blocks.IsEmpty)
            throw new InvalidOperationException($"Texture {Index} has no pixels to decode.");
        return BlockFormat == LumenBlockFormat.Bc1
            ? BlockCompressionDecoder.DecodeBc1(Blocks.Span, Width, Height)
            : BlockCompressionDecoder.DecodeBc3(Blocks.Span, Width, Height);
    }
}
