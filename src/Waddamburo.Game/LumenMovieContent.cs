using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Waddamburo.Formats;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Formats.IO;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Nut;
using Waddamburo.Formats.Package;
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

    /// <summary>The same movie (textures shared) with another definition: a rescripted one (MovieRescript).</summary>
    public LumenMovieContent WithDefinition(LmbMovieDefinition definition) => new(Name, definition, Textures, Diagnostics);

    /// <summary>This movie with others in its clips for good (<see cref="MovieMerge"/>), their textures after its own.</summary>
    /// <param name="children">Each movie and the clips it goes into.</param>
    public LumenMovieContent WithMovies(params IEnumerable<(LumenMovieContent Movie, string[] Clips)> children)
    {
        var (definition, textures) = (Definition, Textures);
        foreach (var (movie, clips) in children)
        {
            definition = MovieMerge.Mount(definition, clips, movie.Definition, textures.Length);
            textures = [.. textures, .. movie.Textures];
        }
        return new(Name, definition, textures, Diagnostics);
    }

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

        // The movie keeps a copy of its own LMB bytes: its records slice what they parse, and a slice of the
        // archive would keep the whole archive (textures and other movies) alive as long as the movie.
        var file = LmbFile.Parse(movie.Data.ToArray(), parserLimits);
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
    /// A loose x64 Lumen movie (<c>*.nulm</c>) with its companion <c>*.nutexb</c> texture array (if present).
    /// </summary>
    public static LumenMovieContent LoadNulm(string nulmPath, ParserLimits? limits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nulmPath);
        var parserLimits = limits ?? ParserLimits.Default;
        var fullPath = Path.GetFullPath(nulmPath);
        var nulmLength = new FileInfo(fullPath).Length;
        if (nulmLength > parserLimits.MaxFileBytes)
            throw new FormatLimitException(nameof(ParserLimits.MaxFileBytes), nulmLength, parserLimits.MaxFileBytes, 0);
        var nulmBytes = File.ReadAllBytes(fullPath);

        var textures = ImmutableArray.CreateBuilder<LumenTextureContent>();
        var nutexbPath = NutexbOf(fullPath);
        if (File.Exists(nutexbPath))
        {
            var nutexbLength = new FileInfo(nutexbPath).Length;
            if (nutexbLength > parserLimits.MaxFileBytes)
                throw new FormatLimitException(nameof(ParserLimits.MaxFileBytes), nutexbLength, parserLimits.MaxFileBytes, 0);
            var nutexb = NutexbFile.Parse(MappedBytes.Read(nutexbPath), parserLimits);
            foreach (var layer in nutexb.Layers)
            {
                textures.Add(new LumenTextureContent(layer.Index, layer.Width, layer.Height, [])
                {
                    Bc7 = layer.Data,
                    Astc = layer.Format == NutexbFile.FormatAstc,
                    // (made here, on the loading thread: the upload is on the one that draws)
                    Opacity = layer.Format == NutexbFile.FormatBc7 ? Bc7Opacity.Map(layer.Data.Span) : layer.Opacity,
                    UpscaleFactor = 2,
                });
            }
        }

        var file = LmbFile.Parse(nulmBytes, parserLimits);
        var semantic = LmbSemanticReader.Read(
            file,
            parserLimits,
            new LmbSemanticValidationContext(textures.Count));
        var texArray = textures.ToImmutable();
        var read = semantic.Value with { RawFile = null, UninterpretedRecords = [] };
        if (Path.GetFileName(fullPath) == "onp_all.nulm" && texArray is [{ Width: 2048, Height: 2048 } sheet] && hasEnglishColumn(sheet.Bc7))
            read = EnglishNoteWords(read);
        var inset = insetNulmAtlasUvs(read, texArray);
        var definition = dedupeNulmActions(placeNulmTexts(inset, nulmFonts(semantic.Value)));
        return new LumenMovieContent(
            Path.GetFileNameWithoutExtension(fullPath),
            definition,
            texArray,
            semantic.Diagnostics);
    }

    /// <summary>
    /// The art of a loose movie: its own .nutexb, unless the data has a newer sheet for it in textures/&lt;folder&gt;/ beside
    /// lumen/. The lane's notes do (textures/onpu/onp_all): the one by the movie is an older drawing with drop shadows.
    /// </summary>
    public static string NutexbOf(string nulmPath)
    {
        var name = Path.GetFileNameWithoutExtension(nulmPath) + ".nutexb";
        var folder = Path.GetDirectoryName(nulmPath)!;
        for (var root = folder; root is not null; root = Path.GetDirectoryName(root))
            if (Path.GetFileName(root).Equals("lumen", StringComparison.OrdinalIgnoreCase)
                && Path.Combine(Path.GetDirectoryName(root)!, "textures", Path.GetFileName(folder), name) is var newer && File.Exists(newer))
                return newer;
        return Path.Combine(folder, name);
    }

    // onp_all's English words: the shape -> its row on the newer sheet, and how far off centre the movie places it.
    private static readonly Dictionary<uint, (int Row, float Nudge)> EnglishNoteRows = new()
    {
        [37] = (0, 4), [39] = (1, 0), [41] = (1, 0), // Don, Do, Do
        [43] = (4, 0), [45] = (4, 0), // Ka, Ka
        [47] = (2, 3), [49] = (5, 0), // DON, KA
        [51] = (9, 0), [53] = (10, 0), // Balloon, Party Popper
        [55] = (3, 0), [57] = (6, 0), // DON(Both), KA(Both)
        [204] = (7, 0), [225] = (8, 0), // Drum Roll!, DRUM ROLL!
    };

    /// <summary>
    /// The notes' sheet of version 39 has its English words elsewhere, where the movie does not point (their old places
    /// are blank): a column of words centred at x 1920, one every 50 px. Each word's quad keeps its centre and reads its row.
    /// </summary>
    public static LmbMovieDefinition EnglishNoteWords(LmbMovieDefinition definition) => definition with
    {
        Shapes = [.. definition.Shapes.Select(static shape => !EnglishNoteRows.TryGetValue(shape.CharacterId, out var word) ? shape
            : shape with { Geometry = [.. shape.Geometry.Select(quad => onRow(quad, word.Row, word.Nudge))] })],
    };

    // Whether that column has art: its first word's blocks (4x4 pixels, 16 bytes) differ. Older sheets are blank there.
    private static bool hasEnglishColumn(ReadOnlyMemory<byte> bc7)
    {
        const int row = 24 / 4 * (2048 / 4), from = (row + 1888 / 4) * 16;
        return bc7.Length >= from + 256 && !bc7.Span.Slice(from, 240).SequenceEqual(bc7.Span.Slice(from + 16, 240));
    }

    private static LmbShapeGeometry onRow(LmbShapeGeometry quad, int row, float nudge)
    {
        const float sheet = 2048, half = 104; // the widest word, DRUM ROLL!, is 205 wide; the movie's quads are 196
        var (left, right) = (quad.Vertices.Min(static vertex => vertex.X), quad.Vertices.Max(static vertex => vertex.X));
        var (top, bottom) = (quad.Vertices.Min(static vertex => vertex.Y), quad.Vertices.Max(static vertex => vertex.Y));
        var (x, y) = ((left + right) / 2, (top + bottom) / 2);
        return quad with
        {
            Vertices = [.. quad.Vertices.Select(vertex =>
            {
                var side = vertex.X < x ? -half : half;
                return new LmbVertex(x + nudge + side, vertex.Y, (1920 + side) / sheet, (50 * row + 24 + vertex.Y - y) / sheet);
            })],
        };
    }

    // Nijiiro's exporter repeats a frame's action hundreds of times (225 stops on a gauge glow's first frame): with every
    // glow on stage that overflows the player's pending-action limit and drops them. Its actions are stop / goto / play
    // only, so a repeat within a frame is a no-op: each is kept once (and the frame's command count follows).
    private static LmbMovieDefinition dedupeNulmActions(LmbMovieDefinition definition) => definition with
    {
        Sprites = [.. definition.Sprites.Select(static sprite =>
        {
            if (!sprite.Timeline.Any(static command => command.Kind == LmbCommandKind.DoAction))
                return sprite;
            var timeline = new List<LmbTimelineCommand>(sprite.Timeline.Length);
            var seen = new HashSet<uint>();
            var frameAt = -1;
            foreach (var command in sprite.Timeline)
            {
                if (command.Kind == LmbCommandKind.ShowFrame)
                {
                    seen.Clear();
                    frameAt = timeline.Count;
                }
                else if (command.Kind == LmbCommandKind.DoAction && !seen.Add(command.ActionIndex))
                    continue;
                timeline.Add(command);
                if (frameAt >= 0 && command.Kind != LmbCommandKind.ShowFrame)
                    timeline[frameAt] = timeline[frameAt] with { DeclaredCommandCount = (uint)(timeline.Count - frameAt - 1) };
            }
            return sprite with { Timeline = [.. timeline] };
        })],
    };

    // The movie's font table (tag 0x000A: a count, then five words per font: its index, its name's string, three unknown).
    // A field's word 3 is the index; the name is the game's font, "0" to "4".
    private static Dictionary<uint, string> nulmFonts(LmbMovieDefinition definition)
    {
        var fonts = new Dictionary<uint, string>();
        foreach (var record in definition.UninterpretedRecords)
        {
            if (record.Tag != LmbTags.FontTable)
                continue;
            for (var at = 4; at + 20 <= record.Payload.Length; at += 20)
                if (word(record, at + 4) is var name && name < definition.Strings.Length)
                    fonts[word(record, at)] = definition.Strings[(int)name].Value;
        }
        return fonts;

        uint word(LmbRecord record, int at) => definition.RawFile is { IsLittleEndian: true }
            ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(record.Payload.Span[at..])
            : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(record.Payload.Span[at..]);
    }

    // One of the game's fonts, in font sizes. Ink: how far below its box's centre the text comes out. The game centres a
    // line by its full-width space, 50 pixels tall in every font, but draws the letters from the top of that line, and
    // each font's letters sit elsewhere in their cell: (the letters' centre - 25) / the font's size, measured on "H" and
    // "国" in font/jp_*.nutexb. Ours are centred on the same two letters, so their box moves by it. The game moves the
    // other languages' fonts to where the Japanese one is (within a pixel), so one number per font does.
    // Line: the height the game counts for a line, and Pitch for each further one (fontSize in font/jp_*.xml).
    // Min: the size (not in font sizes) a text too big for its box shrinks to at most.
    private readonly record struct GameFont(string Name, float Ink, float Line, float Pitch, float Min);

    private static GameFont gameFont(string? font) => font switch
    {
        "0" => new("64", 18.5f / 64, 50f / 64, 92f / 64, 20),  // jp_64, the brush
        "2" => new("32_EB", -2.5f / 32, 50f / 32, 53f / 32, 16),  // jp_32_EB
        "3" => new("32_B", -2.5f / 32, 50f / 32, 53f / 32, 16),  // jp_32_B
        "4" => new("32_DB", -4.5f / 32, 50f / 32, 53f / 32, 16),  // jp_32_DB
        _ => new("30", -4.5f / 30, 50f / 30, 53f / 30, 12),    // "1", jp_30: the game's default too
    };

    // A Nijiiro text field's word 15 is its outline width (names 3, plain labels 0); the outline is black (the record
    // holds no colour for it). Each outlined field gets its own HTML with the settings the styled text renderer reads.
    private static LmbMovieDefinition placeNulmTexts(LmbMovieDefinition definition, Dictionary<uint, string> fonts)
    {
        if (definition.Texts.IsDefaultOrEmpty)
            return definition;
        var strings = definition.Strings.ToBuilder();
        var bounds = definition.Bounds.ToBuilder();
        var texts = definition.Texts.ToBuilder();
        for (var i = 0; i < texts.Count; i++)
        {
            var field = texts[i];
            var font = gameFont(field.Words.Length > 3 ? fonts.GetValueOrDefault(field.Words[3]) : null);
            var shift = font.Ink * field.FontSize;
            if (field.BoundsIndex < bounds.Count && bounds[(int)field.BoundsIndex] is var box)
            {
                bounds.Add(box with { Top = box.Top + shift, Bottom = box.Bottom + shift });
                field = field with { BoundsIndex = (uint)(bounds.Count - 1) };
            }
            if (field.HtmlStringIndex < strings.Count)
            {
                var html = strings[(int)field.HtmlStringIndex].Value;
                // Plain Nijiiro fields carry their fill in the colour pool (word 4). Supply it before
                // deriving the outline so the text surface and its layers use the same fill.
                if (!html.Contains("color=", StringComparison.OrdinalIgnoreCase)
                    && field.Words.Length > 4 && field.Words[4] < definition.ColorTransforms.Length
                    && definition.ColorTransforms[(int)field.Words[4]] is
                        { Red: >= 0 and <= 255, Green: >= 0 and <= 255, Blue: >= 0 and <= 255 } colour)
                    html = $"<font color=\"#{colour.Red:x2}{colour.Green:x2}{colour.Blue:x2}\">{html}</font>";
                // How the text shrinks when it is too big (GameTextFit): the box is already moved for the full size.
                var layers = "";
                var stroke = field.Words.Length > 15 ? BitConverter.UInt32BitsToSingle(field.Words[15]) : 0;
                if (stroke > 0)
                {
                    var fill = Waddamburo.Lumen.Rendering.LumenTextSurface.Colour(html);
                    // The record has no outline colour: the game outlines dark text white and light text black (entry's
                    // black １人プレイ, white 太鼓をたたいてスタート). ponytail: by brightness, unless a script sets it.
                    var luma = ((fill >> 16) & 0xff) * 299 + ((fill >> 8) & 0xff) * 587 + (fill & 0xff) * 114;
                    var border = luma < 128_000 ? "#ffffff" : "#000000";
                    layers = string.Create(CultureInfo.InvariantCulture,
                        $$""","layers":[{"grow":{{stroke}},"color":"{{border}}"},{"color":"#{{fill:x6}}"}]""");
                }
                var settings = string.Create(CultureInfo.InvariantCulture,
                    $$"""<!--wd {"fit":"squeeze","gameFit":[{{font.Line}},{{font.Pitch}},{{font.Min}},{{font.Ink}},{{shift}}],"gameFont":"{{font.Name}}"{{layers}}}-->""");
                // Word 8's low half is the field's alignment, Flash's numbering (0 left, 1 right, 2 centre).
                var align = field.Words.Length > 8 ? (field.Words[8] & 0xffff) switch { 1 => "right", 2 => "center", _ => null } : null;
                if (align is not null && !html.Contains("align=", StringComparison.OrdinalIgnoreCase))
                    html = $"<p align=\"{align}\">{html}</p>";
                strings.Add(new LmbString(strings.Count, html + settings, -1));
                field = field with { HtmlStringIndex = (uint)(strings.Count - 1) };
            }
            texts[i] = field;
        }
        return definition with { Strings = strings.ToImmutable(), Bounds = bounds.ToImmutable(), Texts = texts.ToImmutable() };
    }

    // Nijiiro .nutexb atlases surround each sub-sprite with a transparent-black gutter, while .nulm UVs sit on exact
    // integer texel edges (e.g. 4.0 / 2048.0). Insetting sub-rect UVs inward by 0.5 texel keeps bilinear filtering on
    // texel centers and eliminates 1 px dark seams between 9-slice / mirrored board pieces.
    private static LmbMovieDefinition insetNulmAtlasUvs(LmbMovieDefinition definition, ImmutableArray<LumenTextureContent> textures)
    {
        if (textures.IsEmpty || definition.Shapes.IsEmpty)
            return definition;

        var shapes = ImmutableArray.CreateBuilder<LmbShapeDefinition>(definition.Shapes.Length);
        var anyChanged = false;
        foreach (var shape in definition.Shapes)
        {
            if (shape.Geometry.IsEmpty)
            {
                shapes.Add(shape);
                continue;
            }
            var geometries = ImmutableArray.CreateBuilder<LmbShapeGeometry>(shape.Geometry.Length);
            var shapeChanged = false;
            foreach (var geom in shape.Geometry)
            {
                if (geom.Vertices.Length < 3 || geom.TextureIndex >= (uint)textures.Length)
                {
                    geometries.Add(geom);
                    continue;
                }
                var tex = textures[(int)geom.TextureIndex];
                if (tex.Width <= 0 || tex.Height <= 0)
                {
                    geometries.Add(geom);
                    continue;
                }
                float minU = float.PositiveInfinity, maxU = float.NegativeInfinity;
                float minV = float.PositiveInfinity, maxV = float.NegativeInfinity;
                foreach (var v in geom.Vertices)
                {
                    if (v.U < minU) minU = v.U;
                    if (v.U > maxU) maxU = v.U;
                    if (v.V < minV) minV = v.V;
                    if (v.V > maxV) maxV = v.V;
                }
                // Skip tiling/wrapping UVs outside [0, 1].
                if (minU < 0f || maxU > 1f || minV < 0f || maxV > 1f)
                {
                    geometries.Add(geom);
                    continue;
                }
                var halfU = 0.5f / tex.Width;
                var halfV = 0.5f / tex.Height;
                var insetU = (maxU - minU) > halfU * 2.01f;
                var insetV = (maxV - minV) > halfV * 2.01f;
                if (!insetU && !insetV)
                {
                    geometries.Add(geom);
                    continue;
                }
                var epsU = halfU * 0.25f;
                var epsV = halfV * 0.25f;
                var verts = ImmutableArray.CreateBuilder<LmbVertex>(geom.Vertices.Length);
                foreach (var v in geom.Vertices)
                {
                    var u = v.U;
                    var tv = v.V;
                    if (insetU)
                    {
                        if (MathF.Abs(u - minU) <= epsU) u += halfU;
                        else if (MathF.Abs(u - maxU) <= epsU) u -= halfU;
                    }
                    if (insetV)
                    {
                        if (MathF.Abs(tv - minV) <= epsV) tv += halfV;
                        else if (MathF.Abs(tv - maxV) <= epsV) tv -= halfV;
                    }
                    verts.Add(v with { U = u, V = tv });
                }
                geometries.Add(geom with { Vertices = verts.MoveToImmutable() });
                shapeChanged = true;
                anyChanged = true;
            }
            shapes.Add(shapeChanged ? shape with { Geometry = geometries.MoveToImmutable() } : shape);
        }
        return anyChanged ? definition with { Shapes = shapes.MoveToImmutable() } : definition;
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
    /// <param name="resolveTexture">Given: the texture to use for a file of the package (and its index), as one the player's install has; null: the package's own file.</param>
    /// <param name="partsFolder">Given: the shared parts to use in place of the package's own skin's (another skin's look on its movies).</param>
    /// <param name="gameFontSheet">Given: the fields are drawn in this font of the installed game's (GameGlyphs), where it has their letters.</param>
    public static LumenMovieContent LoadPackage(string directory,
        Func<byte[], (int Width, int Height, byte[] Rgba)?> decodeImage, ParserLimits? limits = null,
        ICollection<Formats.Package.ActionScriptException>? scriptErrors = null, string? movieJson = null,
        Func<string, byte[]>? readFile = null,
        Func<byte[], int, int, (int Width, int Height, byte[] Rgba)?>? decodeSized = null, float pixelsPerUnit = 2,
        Func<string, int, LumenTextureContent?>? resolveTexture = null, string? partsFolder = null, string? gameFontSheet = null)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(decodeImage);
        var parserLimits = limits ?? ParserLimits.Default;
        var root = Path.GetFullPath(directory);
        var json = movieJson ?? File.ReadAllText(Path.Combine(root, Formats.Package.MoviePackage.FileName));
        // The skin's shared parts ("parts:name") are copied in; their files are read from the parts folder.
        var parts = partsFolder ?? Formats.Package.MovieParts.FolderOf(root);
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
            // Both the long way: Windows gives %TEMP% as C:\Users\LONGNA~1 for a long user name, and only the file's was
            // written out, so every part seemed to be somewhere else.
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            var path = Path.GetFullPath(file, folder);
            return path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path
                : throw new InvalidDataException($"Movie package '{folder}': a file path leaves the package: {file}");
        }
        var textures = ImmutableArray.CreateBuilder<LumenTextureContent>(assembled.TextureFiles.Length);
        var boards = new Dictionary<uint, LumenBoardPicture>();
        var textureNames = decodeSized is null ? [] : textureNamesOf(json);
        foreach (var file in assembled.TextureFiles)
        {
            HangWatch.At(file);
            var installed = resolveTexture?.Invoke(file, textures.Count);
            if (installed is { Under: null })
            {
                textures.Add(installed);
                continue;
            }
            if (installed is { Under: { } picture })
                boards.Add((uint)textures.Count, picture);
            var bytes = installed?.Svg ?? read(file);
            var sized = decodeSized is not null && file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                && textures.Count < textureNames.Length && shownAt.TryGetValue(textureNames[textures.Count], out var shown)
                ? shown : ((float Width, float Height)?)null;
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
        // The boards' pictures come after the package's own textures, one each however many frames lie over it.
        var pictures = new Dictionary<LumenTextureContent, uint>(ReferenceEqualityComparer.Instance);
        foreach (var board in boards.Values)
            if (pictures.TryAdd(board.Texture, (uint)textures.Count))
                textures.Add(board.Texture with { Index = textures.Count });
        var semantic = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb, parserLimits), parserLimits,
            new LmbSemanticValidationContext(textures.Count));
        var boardShapes = semantic.Value.Shapes.Where(static shape => !shape.Geometry.IsEmpty)
            .Select(shape => (Id: shape.CharacterId, Board: boards.GetValueOrDefault(shape.Geometry[0].TextureIndex)))
            .Where(static shape => shape.Board is not null).ToDictionary(static shape => shape.Id, static shape => shape.Board!);
        var name = Path.GetFileName(root);
        var definition = semantic.Value with { RawFile = null, UninterpretedRecords = [] };
        if (gameFontSheet is not null)
            definition = definition with { Strings = [.. definition.Strings.Select(text => text with
                { Value = text.Value.Replace("<!--wd {", $$"""<!--wd {"gameFont":"{{gameFontSheet}}",""", StringComparison.Ordinal) })] };
        return new LumenMovieContent($"{name}/{name}.lm", definition, textures.ToImmutable(), semantic.Diagnostics)
        {
            PackageDirectory = directory,
            ClipAnchors = assembled.Anchors.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => Lumen.Rendering.LumenStage.Parse(each.Anchor)),
            ShapeSlices = assembled.Slices.ToDictionary(static each => each.Shape, each => boardShapes.TryGetValue(each.Shape, out var board)
                ? (board.Slice, board.Slice, board.Slice, board.Slice) : (each.Left, each.Top, each.Right, each.Bottom)),
            ShapeFills = boardShapes.ToDictionary(static each => each.Key,
                each => new LumenPlayer.ShapeFill(pictures[each.Value.Texture], each.Value.Width, each.Value.Height, each.Value.Inset, each.Value.Repeats)),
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
        new(Definition, stageWidth, stageHeight, hostBinding: hostBinding, movieLoader: movieLoader, beforeFirstFrame: beforeFirstFrame) { Name = Name, StandIn = IsStandIn, ClipAnchors = ClipAnchors, ShapeSlices = ShapeSlices, ShapeFills = ShapeFills, Layouts = Layouts, Items = Items,
            Shows = Shows, Ons = Ons, Tints = Tints, Wheels = Wheels };

    /// <summary>A package's clips anchored to a stage edge (by sprite id and depth; MoviePackage.Assembled.Anchors).</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), Lumen.Rendering.LumenAnchor>? ClipAnchors { get; private init; }

    /// <summary>The package folder this movie was read from; null for an archive's movie.</summary>
    public string? PackageDirectory { get; private init; }

    /// <summary>A package's 9-sliced shapes (by character id; MoviePackage.Assembled.Slices).</summary>
    public IReadOnlyDictionary<uint, (float Left, float Top, float Right, float Bottom)>? ShapeSlices { get; private init; }

    /// <summary>The pictures under a package's sliced frames (by character id; <see cref="LumenTextureContent.Under"/>).</summary>
    public IReadOnlyDictionary<uint, LumenPlayer.ShapeFill>? ShapeFills { get; private init; }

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

    /// <summary>A patched definition and texture set (a script put in, larger pixel art), before upload.</summary>
    public void Replace(LmbMovieDefinition definition, ImmutableArray<LumenTextureContent> textures)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        Textures = textures;
        _hashes = null;
        _tiled = null;
    }

    /// <summary>Releases decoded pixels after a renderer has uploaded every texture.</summary>
    public void ReleaseDecodedTexturePixels() => Textures = [.. Textures.Select(static texture => texture.WithoutPixels())];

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
        GC.KeepAlive(texture); // as in Pixels
        a ^= BitOperations.RotateLeft(b, 17); b ^= a >> 29; a *= p2; b *= p1; a ^= a >> 32; b ^= b >> 32;
        return new UInt128(a, b) | 1;
    }
}

/// <summary>The GPU block formats a game texture can stay in (NTP3's own).</summary>
public enum LumenBlockFormat { Bc1, Bc3 }

/// <summary>A board's picture (<see cref="LumenTextureContent.Under"/>), in units: its own size, how far in from the
/// shape's sides it lies (hidden under the frame), the frame's nine-slice insets, and whether a larger shape repeats it.</summary>
public sealed record LumenBoardPicture(LumenTextureContent Texture, float Width, float Height, float Inset, float Slice, bool Repeats);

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

    /// <summary><see cref="Bc7"/> holds ASTC 4x4 blocks instead (a phone's imported art; the same size), with their <see cref="Opacity"/>.</summary>
    public bool Astc { get; init; }

    /// <summary>What the <see cref="Bc7"/> blocks show (<see cref="NutexbLayer.Opacity"/>); may be empty for BC7.</summary>
    public ReadOnlyMemory<byte> Opacity { get; init; }

    /// <summary>What stays once the GPU has it. Not the small opacity map either: a slice of the picture's file, it keeps the whole file.</summary>
    public LumenTextureContent WithoutPixels() => this with { Rgba8 = [], Bc7 = default, Blocks = default, Opacity = default };

    /// <summary>False for a package's own art (drawn sharp for this engine): never queued for upscaling.</summary>
    public bool Upscalable { get; init; } = true;

    /// <summary>What it is upscaled by to be sharp at 4K: 3 for art made for 720 lines, 2 for Nijiiro's 1080.</summary>
    public int UpscaleFactor { get; init; } = 3;

    /// <summary>
    /// A package SVG drawn for the size its shapes show it at: the drawing, and that size in units. The host draws it
    /// again when the screen's pixels per unit change (a resized window); null for any other texture.
    /// </summary>
    public byte[]? Svg { get; init; }

    public (float Width, float Height) ShownUnits { get; init; }

    /// <summary>
    /// Installed art for a sliced shape as a frame (<see cref="Svg"/>, drawn for the shape's size) over a picture that is
    /// cropped to the shape or repeated, never stretched; null: plain art.
    /// </summary>
    public LumenBoardPicture? Under { get; init; }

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

    /// <summary>The same for ASTC blocks (<see cref="Astc"/>).</summary>
    public static Func<ReadOnlyMemory<byte>, int, int, byte[]>? AstcDecoder { get; set; }

    /// <summary>A piece's RGBA pixels (a new array): of blocks only those it touches are decoded, not the whole sheet.</summary>
    public byte[] Piece(int left, int top, int width, int height)
    {
        var (sheet, stride) = (this, Width);
        int x = left, y = top;
        if (Rgba8.IsDefaultOrEmpty && !Bc7.IsEmpty)
        {
            int column = left / 4, row = top / 4, columns = (left + width + 3) / 4 - column, rows = (top + height + 3) / 4 - row;
            var blocks = new byte[columns * rows * 16];
            for (var line = 0; line < rows; line++)
                Bc7.Span.Slice(((row + line) * (Width / 4) + column) * 16, columns * 16).CopyTo(blocks.AsSpan(line * columns * 16));
            sheet = this with { Width = columns * 4, Height = rows * 4, Bc7 = blocks };
            (x, y, stride) = (left - column * 4, top - row * 4, columns * 4);
        }
        var pixels = sheet.Pixels();
        var piece = new byte[width * height * 4];
        for (var line = 0; line < height; line++)
            pixels.AsSpan(((y + line) * stride + x) * 4, width * 4).CopyTo(piece.AsSpan(line * width * 4));
        return piece;
    }

    /// <summary>
    /// The texture's RGBA pixels: <see cref="Rgba8"/> itself, or decoded (a new array) from <see cref="Blocks"/> or
    /// from <see cref="Bc7"/> (an upscale, at its own size).
    /// </summary>
    public byte[] Pixels()
    {
        if (!Rgba8.IsDefaultOrEmpty)
            return ImmutableCollectionsMarshal.AsArray(Rgba8)!;
        if (!Bc7.IsEmpty && (Astc ? AstcDecoder : Bc7Decoder) is { } decode)
            return decode(Bc7, Width, Height);
        if (Blocks.IsEmpty)
            throw new InvalidOperationException($"Texture {Index} has no pixels to decode.");
        var pixels = BlockFormat == LumenBlockFormat.Bc1
            ? BlockCompressionDecoder.DecodeBc1(Blocks.Span, Width, Height)
            : BlockCompressionDecoder.DecodeBc3(Blocks.Span, Width, Height);
        // Blocks may be a slice of a mapped archive, which its span alone does not keep mapped.
        GC.KeepAlive(this);
        return pixels;
    }
}
