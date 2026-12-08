using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Waddamburo.Formats.Lmb;

namespace Waddamburo.Formats.Package;

/// <summary>
/// A movie package's <c>movie.json</c> (docs/development/free-movies.md): a movie written by hand or by
/// the editor, as names, layers and keyframes. <see cref="Assemble"/> turns it into the record stream the
/// Lumen reader takes, so a package movie goes through the same parser, validation and player as an
/// archive movie.
/// </summary>
public static class MoviePackage
{
    public const string FileName = "movie.json";

    /// <summary>The assembled movie and its texture files (package-relative), in texture-index order.</summary>
    public sealed record Assembled(byte[] Lmb, ImmutableArray<string> TextureFiles)
    {
        /// <summary>
        /// The layers anchored to a stage edge ("anchor": "left", "right" or "stretch"; the engine's LumenStage): by the
        /// sprite's character id and the layer's depth.
        /// </summary>
        public ImmutableArray<(uint Sprite, uint Depth, string Anchor)> Anchors { get; init; } = [];

        /// <summary>9-sliced shapes ("slice": [left, top, right, bottom] insets, in the shape's units) by character id.</summary>
        public ImmutableArray<(uint Shape, float Left, float Top, float Right, float Bottom)> Slices { get; init; } = [];

        /// <summary>Sprites that lay their children out ("layout"), by character id.</summary>
        public ImmutableArray<(uint Sprite, MovieLayout Layout)> Layouts { get; init; } = [];

        /// <summary>Layers shown only while a Wd state says so ("show"), by sprite and depth.</summary>
        public ImmutableArray<(uint Sprite, uint Depth, MovieShow Show)> Shows { get; init; } = [];

        /// <summary>Layers sized by their row ("grow", "shrink", "minWidth", "maxWidth") or fitted to the stage ("fit").</summary>
        public ImmutableArray<(uint Sprite, uint Depth, MovieItem Item)> Items { get; init; } = [];

        /// <summary>Layers drawn in a skin colour ("tint": a theme name, "#rrggbb", or a template "course.{play.course}").</summary>
        public ImmutableArray<(uint Sprite, uint Depth, string Tint)> Tints { get; init; } = [];

        /// <summary>Layers whose children move along a path ("wheel": a list or a carousel run by the engine).</summary>
        public ImmutableArray<(uint Sprite, uint Depth, MovieWheel Wheel)> Wheels { get; init; } = [];

        /// <summary>Sprites that jump to a label when a Wd state changes or an event comes ("on"), by character id.</summary>
        public ImmutableArray<(uint Sprite, ImmutableArray<MovieOn> On)> Ons { get; init; } = [];
    }

    private static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <param name="json">The text of movie.json.</param>
    /// <param name="readScript">Reads a script file of the package by its relative path (movies without scripts need none).</param>
    /// <exception cref="FormatException">The text is not a valid movie, or a script has an error; the message says where.</exception>
    /// <param name="scriptErrors">
    /// Given: a script that does not compile (or cannot be read) is left out of the movie and reported here, so the
    /// rest of the movie still plays (the editor). Null: the first such error is thrown.
    /// </param>
    public static Assembled Assemble(string json, Func<string, string>? readScript = null,
        ICollection<ActionScriptException>? scriptErrors = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json, Options);
            return new Assembler(readScript, scriptErrors).Run(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or OverflowException)
        {
            throw new FormatException($"{FileName}: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// The movie's characters in the order of their ids (the first is character 1): shapes, then text fields, then
    /// sprites, each in file order. The editor uses it to tell which entry a clip on stage comes from.
    /// </summary>
    public static IReadOnlyList<string> CharacterNames(JsonElement root) =>
    [
        .. CharacterGroups.SelectMany(group => root.TryGetProperty(group, out var map)
            ? map.EnumerateObject().Select(static entry => entry.Name) : []),
    ];

    private static readonly string[] CharacterGroups = ["shapes", "texts", "sprites"];

    /// <summary>The ways a key's values can run to the next key ("ease"; "linear" when left out).</summary>
    public static readonly string[] Eases = ["linear", "in", "out", "inOut"];

    /// <summary>
    /// How far along the values are at fraction <paramref name="t"/> (0..1) of the way from a key to the next:
    /// "in" starts slowly, "out" ends slowly, "inOut" both.
    /// </summary>
    public static double Ease(string? ease, double t) => ease switch
    {
        null or "linear" => t,
        "in" => t * t,
        "out" => 1 - (1 - t) * (1 - t),
        "inOut" => t < .5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t),
        _ => throw new FormatException($"{FileName}: unknown ease \"{ease}\" (linear, in, out, inOut)."),
    };

    /// <summary>The parsing options of movie.json (comments and trailing commas allowed).</summary>
    public static JsonDocumentOptions ReadOptions => Options;

    private sealed class Assembler(Func<string, string>? readScript, ICollection<ActionScriptException>? scriptErrors)
    {
        private readonly List<byte[]> _actions = [];
        private readonly List<float[]> _bounds = [];
        private readonly List<(uint Sprite, uint Depth, string Anchor)> _anchors = [];
        private readonly List<(uint Shape, float Left, float Top, float Right, float Bottom)> _slices = [];
        private readonly List<(uint Sprite, MovieLayout Layout)> _layouts = [];
        private readonly List<(uint Sprite, uint Depth, MovieItem Item)> _items = [];
        private readonly List<(uint Sprite, uint Depth, MovieShow Show)> _shows = [];
        private readonly List<(uint Sprite, ImmutableArray<MovieOn> On)> _ons = [];
        private readonly List<(uint Sprite, uint Depth, string Tint)> _tints = [];
        private readonly List<(uint Sprite, uint Depth, MovieWheel Wheel)> _wheels = [];
        private readonly List<string> _strings = [""]; // Index 0 is "no name".
        private readonly List<(float A, float B, float C, float D, float X, float Y)> _matrices = [];
        private readonly List<(short R, short G, short B, short A)> _colours = [];
        private readonly Dictionary<string, uint> _characters = new(StringComparer.Ordinal);
        private readonly List<(uint Tag, uint[] Words)> _records = [];

        private int _format;

        public Assembled Run(JsonElement root)
        {
            _format = (int)number(root, "format", 0);
            if (_format is not (1 or 2))
                throw new FormatException($"{FileName}: \"format\" must be 1 or 2.");
            var textures = root.TryGetProperty("textures", out var textureMap)
                ? textureMap.EnumerateObject().Select(static entry => (entry.Name, File: entry.Value.GetString() ?? "")).ToArray()
                : [];
            var shapes = root.TryGetProperty("shapes", out var shapeMap) ? shapeMap.EnumerateObject().ToArray() : [];
            var texts = root.TryGetProperty("texts", out var textMap) ? textMap.EnumerateObject().ToArray() : [];
            var sprites = root.GetProperty("sprites").EnumerateObject().ToArray();
            // Every character gets its id first: a sprite may place one defined after it.
            foreach (var name in CharacterNames(root))
                if (!_characters.TryAdd(name, (uint)_characters.Count + 1))
                    throw new FormatException($"{FileName}: two characters are named \"{name}\".");

            var body = new List<(uint Tag, uint[] Words)>();
            var nextCharacter = (uint)_characters.Count + 1;
            // "classes": scripts that run once before anything is placed (class definitions, registerClass), each as
            // a one-frame "__Packages." sprite, which is how the player finds such code in the game's movies.
            foreach (var file in root.TryGetProperty("classes", out var classes) ? classes.EnumerateArray() : default)
            {
                var path = file.GetString() ?? "";
                body.Add((LmbTags.DefineSprite, [nextCharacter++, 0, text($"__Packages.{path}"), 0, 1, 0, 0]));
                body.Add((LmbTags.ShowFrame, [0, 1]));
                body.Add((LmbTags.DoAction, [script(path), 0]));
            }
            foreach (var shape in shapes)
                addShape(body, shape, textures);
            // A text field: a box a script fills through its "text" member (clip.field.text = "12"), drawn by the
            // engine's own text renderer. "size" in pixels, "align" left / center / right, "color" "#rrggbb"; and
            // (Text/TextStyleJson) a "style" of the skin's text.json, any style setting of its own over it, a "text"
            // shown until a script or the engine gives one, a "bind" to a Wd name the engine fills it from. Those ride
            // in the HTML after the paragraph (<!--wd {...}-->), which the game's own text readers skip.
            foreach (var field in texts)
            {
                var rect = floats(field.Value.GetProperty("rect"), 4, $"text \"{field.Name}\" rect");
                var own = System.Text.Json.Nodes.JsonNode.Parse(field.Value.GetRawText())!.AsObject();
                own.Remove("rect");
                foreach (var (key, value) in own)
                    if (key is not ("style" or "text" or "bind" or "format" or "empty") && !Text.TextStyleJson.Keys.Contains(key))
                        throw new FormatException($"{FileName}: text \"{field.Name}\": \"{key}\" is no text setting.");
                    else if (key is "style" or "text" or "bind" or "format" or "empty" && value?.GetValueKind() != JsonValueKind.String)
                        throw new FormatException($"{FileName}: text \"{field.Name}\": \"{key}\" is a string.");
                var align = own["align"]?.GetValueKind() == JsonValueKind.String ? own["align"]!.GetValue<string>() : "left";
                if (align is not ("left" or "center" or "right"))
                    throw new FormatException($"{FileName}: text \"{field.Name}\" needs align left, center or right.");
                var settings = new System.Text.Json.Nodes.JsonObject();
                foreach (var (key, value) in own)
                    if (key is not ("style" or "text" or "bind" or "format" or "empty"))
                        settings[key] = value?.DeepClone();
                try
                {
                    Text.TextStyleJson.Parse(settings);
                }
                catch (Exception error) when (error is FormatException or InvalidOperationException)
                {
                    throw new FormatException($"{FileName}: text \"{field.Name}\": {error.Message}");
                }
                // The game's readers take the fill's colour (the top of a gradient) from the paragraph.
                var colour = own["color"] switch
                {
                    System.Text.Json.Nodes.JsonArray { Count: > 0 } pair => pair[0]!.GetValue<string>()[..7],
                    System.Text.Json.Nodes.JsonValue value => value.GetValue<string>()[..7],
                    _ => "#000000",
                };
                var words = new uint[16];
                words[0] = _characters[field.Name];
                words[2] = text($"<p align=\"{align}\"><font color=\"{colour}\"></font></p>"
                    + (own.Count > 0 ? $"<!--wd {own.ToJsonString()}-->" : ""));
                words[5] = (uint)_bounds.Count;
                words[11] = bits((float)number(field.Value, "size", 24));
                _bounds.Add([rect[0], rect[1], rect[0] + rect[2], rect[1] + rect[3]]);
                body.Add((LmbTags.DefineText, words));
            }
            foreach (var sprite in sprites)
                addSprite(body, sprite);

            var rootName = root.GetProperty("root").GetString() ?? "";
            if (!sprites.Any(sprite => sprite.Name == rootName))
                throw new FormatException($"{FileName}: \"root\" names no sprite: \"{rootName}\".");
            _records.Add((LmbTags.MovieProperties,
                [0, 0, 0, _characters[rootName], 0, 0, 0, bits((float)number(root, "frameRate", 60))]));
            _records.Add((LmbTags.ColorTransformPool, [(uint)_colours.Count, .. _colours.SelectMany(static colour => new[]
            {
                (uint)(ushort)colour.R << 16 | (ushort)colour.G, (uint)(ushort)colour.B << 16 | (ushort)colour.A,
            })]));
            _records.Add((LmbTags.MatrixPool, [(uint)_matrices.Count, .. _matrices.SelectMany(static matrix => new[]
            {
                bits(matrix.A), bits(matrix.B), bits(matrix.C), bits(matrix.D), bits(matrix.X), bits(matrix.Y),
            })]));
            if (_actions.Count > 0)
                _actionPool = actionPool();
            if (_bounds.Count > 0)
                _records.Add((LmbTags.BoundsPool, [(uint)_bounds.Count, .. _bounds.SelectMany(static box => box.Select(bits))]));
            _records.AddRange(body);

            using var stream = new MemoryStream();
            stream.Write("LMB\0"u8);
            stream.Write(new byte[LmbFile.HeaderLength - 4]);
            writeRecord(stream, LmbTags.StringPool, stringPool());
            if (_actionPool is not null)
                writeRecord(stream, LmbTags.ActionPool, _actionPool);
            foreach (var (tag, words) in _records)
            {
                var payload = new byte[words.Length * 4];
                for (var index = 0; index < words.Length; index++)
                    BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(index * 4), words[index]);
                writeRecord(stream, tag, payload);
            }
            return new Assembled(stream.ToArray(), [.. textures.Select(static texture => texture.File)]) { Anchors = [.. _anchors], Slices = [.. _slices], Layouts = [.. _layouts], Items = [.. _items], Shows = [.. _shows], Ons = [.. _ons], Tints = [.. _tints], Wheels = [.. _wheels] };
        }

        // One textured quad: "rect" [x, y, width, height] in the shape's own space, "uv" [left, top, right, bottom]
        // (the whole texture when left out). Without a texture it is a slot the host draws into (a native fill).
        private void addShape(List<(uint, uint[])> body, JsonProperty shape, (string Name, string File)[] textures)
        {
            var rect = floats(shape.Value.GetProperty("rect"), 4, $"shape \"{shape.Name}\" rect");
            var uv = shape.Value.TryGetProperty("uv", out var uvValue) ? floats(uvValue, 4, $"shape \"{shape.Name}\" uv") : [0, 0, 1, 1];
            uint texture = 0, flags = 0;
            if (shape.Value.TryGetProperty("texture", out var textureName))
            {
                var index = Array.FindIndex(textures, entry => entry.Name == textureName.GetString());
                if (index < 0)
                    throw new FormatException($"{FileName}: shape \"{shape.Name}\" uses a texture that is not listed: \"{textureName}\".");
                (texture, flags) = ((uint)index, 0x00410000);
            }
            float left = rect[0], top = rect[1], right = rect[0] + rect[2], bottom = rect[1] + rect[3];
            // "slice": [left, top, right, bottom] insets: stretched, its corners and caps keep their size (a 9-slice).
            if (shape.Value.TryGetProperty("slice", out var sliceValue))
            {
                var insets = floats(sliceValue, 4, $"shape \"{shape.Name}\" slice");
                if (insets.Any(static inset => inset < 0) || insets[0] + insets[2] > rect[2] || insets[1] + insets[3] > rect[3])
                    throw new FormatException($"{FileName}: shape \"{shape.Name}\" slice: insets from 0, together no more than the shape's size.");
                _slices.Add((_characters[shape.Name], insets[0], insets[1], insets[2], insets[3]));
            }
            body.Add((LmbTags.DefineShape, [_characters[shape.Name], 0, 0, 1]));
            body.Add((LmbTags.ShapeGeometry,
            [
                bits(left), bits(top), bits(uv[0]), bits(uv[1]),
                bits(right), bits(top), bits(uv[2]), bits(uv[1]),
                bits(right), bits(bottom), bits(uv[2]), bits(uv[3]),
                bits(left), bits(bottom), bits(uv[0]), bits(uv[3]),
                texture, flags,
            ]));
        }

        // A sprite is layers: each one character at one depth, placed at its first key, moved on every frame
        // its interpolated values change, removed at "until" (never, when left out).
        private void addSprite(List<(uint, uint[])> body, JsonProperty sprite)
        {
            var frameCount = (int)number(sprite.Value, "frames", 1);
            if (frameCount is < 1 or > ushort.MaxValue)
                throw new FormatException($"{FileName}: sprite \"{sprite.Name}\" needs 1 to 65535 frames.");
            var frames = Enumerable.Range(0, frameCount).Select(static _ => new List<(uint, uint[])>()).ToArray();
            if (sprite.Value.TryGetProperty("layout", out var layoutValue))
                _layouts.Add((_characters[sprite.Name], layout(layoutValue, $"sprite \"{sprite.Name}\" layout")));
            if (sprite.Value.TryGetProperty("on", out var onValue))
                _ons.Add((_characters[sprite.Name], MovieOn.Read(onValue, $"{FileName}: sprite \"{sprite.Name}\" on")));
            var layerIndex = 0u;
            foreach (var layer in sprite.Value.TryGetProperty("layers", out var layers) ? layers.EnumerateArray() : default)
            {
                var where = $"sprite \"{sprite.Name}\" layer {layerIndex}";
                var characterName = layer.GetProperty("character").GetString() ?? "";
                if (!_characters.TryGetValue(characterName, out var character))
                    throw new FormatException($"{FileName}: {where} places an unknown character: \"{characterName}\".");
                var depth = (uint)number(layer, "depth", layerIndex + 1);
                // "anchor": where the clip holds on a stage wider or narrower than 1280 (center: with the stage).
                if (layer.TryGetProperty("anchor", out var anchorValue))
                {
                    var anchor = anchorValue.ValueKind == JsonValueKind.String ? anchorValue.GetString() : null;
                    if (anchor is not ("left" or "center" or "right" or "stretch" or "stretch-left" or "stretch-right" or "cover" or "left-when-narrow"))
                        throw new FormatException($"{FileName}: {where}: \"anchor\" is left, center, right, stretch, stretch-left, stretch-right, cover or left-when-narrow.");
                    if (anchor != "center")
                        _anchors.Add((_characters[sprite.Name], depth, anchor));
                }
                // "grow" / "shrink" / "minWidth" / "maxWidth" in a row, "fit" anywhere: the layer's width reacts to the stage.
                if (MovieItem.Read(layer, $"{FileName}: {where}") is { } item)
                    _items.Add((_characters[sprite.Name], depth, item));
                // "show": a Wd state the layer is shown by ("play.goGo", "!play.goGo", {"play.branch": ["expert", "master"]}).
                if (layer.TryGetProperty("show", out var showValue))
                    _shows.Add((_characters[sprite.Name], depth, MovieShow.Read(showValue, $"{FileName}: {where} show")));
                // "tint": the skin's colour it is drawn in (theme.json), with {Wd name} filled in: "course.{play.course}".
                if (layer.TryGetProperty("tint", out var tintValue))
                    _tints.Add((_characters[sprite.Name], depth, tintValue.ValueKind == JsonValueKind.String && tintValue.GetString() is { Length: > 0 } tint
                        ? tint : throw new FormatException($"{FileName}: {where}: \"tint\" is a colour's name, \"#rrggbb\" or \"set.{{Wd name}}\".")));
                // "wheel": its children (made by script) move along a path, eased by the engine (MovieWheel).
                if (layer.TryGetProperty("wheel", out var wheelValue))
                    _wheels.Add((_characters[sprite.Name], depth, MovieWheel.Read(wheelValue, $"{FileName}: {where} wheel")));
                var name = layer.TryGetProperty("name", out var nameValue) ? text(nameValue.GetString() ?? "") : 0;
                var blend = (layer.TryGetProperty("blend", out var blendValue) ? blendValue.GetString() : "normal") switch
                {
                    "normal" => 0u,
                    "multiply" => 3u,
                    "screen" => 4u,
                    "add" => 8u,
                    var other => throw new FormatException($"{FileName}: {where} has an unknown blend: \"{other}\"."),
                };
                var keys = layer.GetProperty("keys").EnumerateArray().Select(key => Key.Read(key, _format == 1)).OrderBy(static key => key.Frame).ToArray();
                if (keys.Length == 0 || keys[^1].Frame >= frameCount)
                    throw new FormatException($"{FileName}: {where} needs keys inside the sprite's {frameCount} frames.");
                var until = (int)number(layer, "until", frameCount);
                // "from": the frame the layer appears on (its first key's, when left out); it is there until "until".
                var from = (int)number(layer, "from", keys[0].Frame);
                if (from < 0 || from >= Math.Min(until, frameCount))
                    throw new FormatException($"{FileName}: {where} appears (\"from\") outside its own frames.");
                // "masks": n: this layer is not drawn; its shape clips the n layers above it (the next n depths).
                var clip = (uint)number(layer, "masks", 0) is > 0 and var masked ? depth + masked : 0;
                if (clip > ushort.MaxValue)
                    throw new FormatException($"{FileName}: {where} masks too many layers.");
                (uint Matrix, uint Colour)? last = null;
                for (var frame = from; frame < Math.Min(until, frameCount); frame++)
                {
                    var value = Key.At(keys, frame);
                    var now = (matrix(value), colour(value));
                    if (now == last)
                        continue;
                    // Mode 1 places, 2 moves what is there; position kind 0 is a matrix-pool index.
                    frames[frame].Add((LmbTags.PlaceObject,
                    [
                        character, layerIndex + 1, 0, last is null ? name : 0, (last is null ? 1u : 2u) << 16 | blend, depth << 16 | clip,
                        (uint)from << 16, now.Item1, now.Item2, uint.MaxValue, 0, 0,
                    ]));
                    last = now;
                }
                if (until < frameCount)
                    frames[until].Add((LmbTags.RemoveObject, [character, depth << 16]));
                layerIndex++;
            }

            var labels = sprite.Value.TryGetProperty("labels", out var labelMap) ? labelMap.EnumerateObject().ToArray() : [];
            // "scripts": frame (a number or one of the labels) -> script file, run when the frame is entered,
            // after the frame's placements.
            foreach (var entry in sprite.Value.TryGetProperty("scripts", out var scripts) ? scripts.EnumerateObject() : default)
            {
                var frame = int.TryParse(entry.Name, out var number) ? number
                    : labels.FirstOrDefault(label => label.Name == entry.Name) is { Value.ValueKind: JsonValueKind.Number } named ? named.Value.GetInt32()
                    : throw new FormatException($"{FileName}: sprite \"{sprite.Name}\" has a script on an unknown label: \"{entry.Name}\".");
                if (frame < 0 || frame >= frameCount)
                    throw new FormatException($"{FileName}: sprite \"{sprite.Name}\" has a script outside its {frameCount} frames.");
                frames[frame].Add((LmbTags.DoAction, [script(entry.Value.GetString() ?? ""), 0]));
            }
            // "export": the linkage name Object.registerClass binds a class to.
            var export = sprite.Value.TryGetProperty("export", out var exportName) ? text(exportName.GetString() ?? "") : 0;
            body.Add((LmbTags.DefineSprite, [_characters[sprite.Name], 0, export, (uint)labels.Length, (uint)frameCount, (uint)labels.Length, 0]));
            foreach (var label in labels)
                body.Add((LmbTags.FrameLabel, [text(label.Name), (uint)label.Value.GetInt32(), 0]));
            for (var frame = 0; frame < frameCount; frame++)
            {
                body.Add((LmbTags.ShowFrame, [(uint)frame, (uint)frames[frame].Count]));
                body.AddRange(frames[frame]);
            }
        }

        private uint matrix(Pose key)
        {
            var (sin, cos) = MathF.SinCos(key.Rotation * MathF.PI / 180);
            var value = (cos * key.ScaleX, sin * key.ScaleX, -sin * key.ScaleY, cos * key.ScaleY, key.X, key.Y);
            var index = _matrices.IndexOf(value);
            if (index < 0)
            {
                index = _matrices.Count;
                _matrices.Add(value);
            }
            // ponytail: a placement's matrix index is 16 bits and the search is linear; per-sprite pools or a
            // dictionary when a movie's tweens outgrow either.
            return index <= ushort.MaxValue ? (uint)index
                : throw new FormatException($"{FileName}: more than 65536 different transforms (shorten or split the tweens).");
        }

        private uint colour(Pose key)
        {
            // Always an entry, plain white included: a move without one keeps the colour it had.
            var value = (fixed8(key.Red), fixed8(key.Green), fixed8(key.Blue), fixed8(key.Alpha));
            var index = _colours.IndexOf(value);
            if (index < 0)
            {
                index = _colours.Count;
                _colours.Add(value);
            }
            return (uint)index;

            static short fixed8(float value) => (short)MathF.Round(Math.Clamp(value, -127, 127) * 256);
        }

        private byte[]? _actionPool;

        // Compiles a script file (once per use: a file on two frames is two actions) and gives its action index.
        private uint script(string path)
        {
            if (readScript is null)
                throw new FormatException($"{FileName}: the movie has scripts but no script files were given.");
            try
            {
                _actions.Add(ActionScript.Compile(readScript(path), path, value => checked((ushort)text(value))));
            }
            catch (Exception exception) when (scriptErrors is not null && exception is ActionScriptException or IOException)
            {
                scriptErrors.Add(exception as ActionScriptException ?? new ActionScriptException(path, 1, 1, "The file could not be read."));
                _actions.Add([0x00]); // An empty script: End.
            }
            return (uint)_actions.Count - 1;
        }

        private byte[] actionPool()
        {
            using var stream = new MemoryStream();
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(word, (uint)_actions.Count);
            stream.Write(word);
            foreach (var action in _actions)
            {
                BinaryPrimitives.WriteUInt32BigEndian(word, (uint)action.Length);
                stream.Write(word);
                stream.Write(action);
                while (stream.Position % 4 != 0)
                    stream.WriteByte(0);
            }
            return stream.ToArray();
        }

        private uint text(string value)
        {
            var index = _strings.IndexOf(value);
            if (index < 0)
            {
                index = _strings.Count;
                _strings.Add(value);
            }
            return (uint)index;
        }

        private byte[] stringPool()
        {
            using var stream = new MemoryStream();
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(word, (uint)_strings.Count);
            stream.Write(word);
            foreach (var value in _strings)
            {
                var encoded = Encoding.UTF8.GetBytes(value);
                BinaryPrimitives.WriteUInt32BigEndian(word, (uint)encoded.Length);
                stream.Write(word);
                stream.Write(encoded);
                stream.WriteByte(0);
                while (stream.Position % 4 != 0)
                    stream.WriteByte(0);
            }
            return stream.ToArray();
        }

        private static void writeRecord(Stream stream, uint tag, byte[] payload)
        {
            Span<byte> header = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(header, tag);
            BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)payload.Length / 4);
            stream.Write(header);
            stream.Write(payload);
        }

        private static uint bits(float value) => BitConverter.SingleToUInt32Bits(value);

        private static double number(JsonElement element, string name, double fallback) =>
            element.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;

        // "layout": {"direction": "column" | "row", "box": [x, y, width, height], "justify": "start" | "center" | "end",
        // "align": "start" | "center" | "end", "gap": 4, "background": "bubble", "padding": [left, top, right, bottom]}.
        private static MovieLayout layout(JsonElement value, string where)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("box", out var boxValue))
                throw new FormatException($"{FileName}: {where} needs a \"box\": [x, y, width, height].");
            var box = floats(boxValue, 4, where + " box");
            if (box[2] < 0 || box[3] < 0)
                throw new FormatException($"{FileName}: {where} box: width and height from 0.");
            string word(string name, string fallback, params string[] allowed)
            {
                var text = value.TryGetProperty(name, out var found) ? found.GetString() ?? "" : fallback;
                return allowed.Contains(text) ? text
                    : throw new FormatException($"{FileName}: {where}: \"{name}\" is {string.Join(", ", allowed)}.");
            }
            var padding = value.TryGetProperty("padding", out var paddingValue) ? floats(paddingValue, 4, where + " padding") : [0f, 0f, 0f, 0f];
            var row = word("direction", "column", "column", "row") == "row";
            var stage = word("stage", "none", "none", "left", "right", "both");
            if (stage != "none" && !row)
                throw new FormatException($"{FileName}: {where}: \"stage\" is for rows (only widths change).");
            var gap = (float)number(value, "gap", 0);
            return new MovieLayout(row, box[0], box[1], box[2], box[3],
                MovieLayout.Place(word("justify", "start", "start", "center", "end")), MovieLayout.Place(word("align", "start", "start", "center", "end")),
                gap)
            {
                Background = value.TryGetProperty("background", out var background) ? background.GetString() : null,
                Padding = (padding[0], padding[1], padding[2], padding[3]),
                Stage = stage switch { "left" => MovieLayout.StageLeft, "right" => MovieLayout.StageRight, "both" => MovieLayout.StageLeft | MovieLayout.StageRight, _ => 0 },
                MinWidth = (float)number(value, "minWidth", 0),
                MaxWidth = (float)number(value, "maxWidth", float.PositiveInfinity),
                GapMin = Math.Min(gap, (float)number(value, "gapMin", gap)),
            };
        }

        private static float[] floats(JsonElement element, int count, string what)
        {
            var values = element.EnumerateArray().Select(static value => value.GetSingle()).ToArray();
            return values.Length == count ? values : throw new FormatException($"{FileName}: {what} needs {count} numbers.");
        }
    }

    /// <summary>
    /// One keyframe of a layer. Format 2: it holds the channels it names and no others; a channel runs from one key
    /// that names it to the next that does (by the first one's ease, or held), whatever keys lie between. Format 1:
    /// every key holds every channel, the ones left out at their defaults.
    /// </summary>
    private readonly record struct Key(int Frame, float? X, float? Y, float? ScaleX, float? ScaleY, float? Rotation,
        float? Alpha, float? Red, float? Green, float? Blue, bool Hold, string? Ease)
    {
        public static Key Read(JsonElement key, bool whole)
        {
            float? get(string name, float fallback) => key.TryGetProperty(name, out var value) ? value.GetSingle() : whole ? fallback : null;
            float? scale = key.TryGetProperty("scale", out var both) ? both.GetSingle() : null;
            var tint = key.TryGetProperty("tint", out var tintValue) ? tintValue.EnumerateArray().Select(static value => (float?)value.GetSingle()).ToArray()
                : whole ? [1, 1, 1] : [null, null, null];
            if (tint.Length != 3)
                throw new FormatException($"{FileName}: a key's tint needs 3 numbers.");
            return new Key(key.GetProperty("frame").GetInt32(), get("x", 0), get("y", 0), get("scaleX", scale ?? 1) ?? scale, get("scaleY", scale ?? 1) ?? scale,
                get("rotation", 0), get("alpha", 1), tint[0], tint[1], tint[2],
                key.TryGetProperty("hold", out var hold) && hold.GetBoolean(),
                key.TryGetProperty("ease", out var ease) ? ease.GetString() : null);
        }

        /// <summary>The layer's values on a frame: every channel worked out by itself.</summary>
        public static Pose At(Key[] keys, int frame)
        {
            float channel(Func<Key, float?> of, float fallback)
            {
                Key? start = null, end = null;
                foreach (var key in keys)
                {
                    if (of(key) is null) continue;
                    if (key.Frame <= frame) start = key;
                    else { end = key; break; }
                }
                if (start is not { } from)
                    return end is { } first ? of(first)!.Value : fallback; // before its first key: already there
                if (end is not { } to || from.Hold)
                    return of(from)!.Value;
                var t = (float)MoviePackage.Ease(from.Ease, (frame - from.Frame) / (double)(to.Frame - from.Frame));
                return of(from)!.Value + (of(to)!.Value - of(from)!.Value) * t;
            }
            return new(channel(static key => key.X, 0), channel(static key => key.Y, 0), channel(static key => key.ScaleX, 1),
                channel(static key => key.ScaleY, 1), channel(static key => key.Rotation, 0), channel(static key => key.Alpha, 1),
                channel(static key => key.Red, 1), channel(static key => key.Green, 1), channel(static key => key.Blue, 1));
        }
    }

    private readonly record struct Pose(float X, float Y, float ScaleX, float ScaleY, float Rotation, float Alpha, float Red, float Green, float Blue);
}

/// <summary>
/// A sprite that places its children itself, as CSS's flex box does: one after another down (<see cref="Row"/>: across)
/// its box, from its start, centred or to its end (<see cref="Justify"/>), each one at the start, centre or end of the box
/// across (<see cref="Align"/>), <see cref="Gap"/> apart. A child's size is what it draws (a text field's text as laid out);
/// a hidden or empty child takes no room. 0: start, 1: center, 2: end.
/// </summary>
public sealed record MovieLayout(bool Row, float X, float Y, float Width, float Height, int Justify, int Align, float Gap)
{
    /// <summary>
    /// The child (by instance name) stretched behind the others instead of placed among them: over the box they take up
    /// grown by <see cref="Padding"/> (a 9-sliced shape keeps its corners: a pill that hugs its text).
    /// </summary>
    public string? Background { get; init; }
    public (float Left, float Top, float Right, float Bottom) Padding { get; init; }

    /// <summary>
    /// Which sides of the box follow their stage edge (a row's "stage": left, right or both), keeping the margin they
    /// have on the 1280 stage; the width then kept between <see cref="MinWidth"/> and <see cref="MaxWidth"/>.
    /// </summary>
    public int Stage { get; init; }
    public const int StageLeft = 1, StageRight = 2;
    public float MinWidth { get; init; }
    public float MaxWidth { get; init; } = float.PositiveInfinity;

    /// <summary>How far the gaps may shrink when the children don't fit ("gapMin"; <see cref="Gap"/>: not at all).</summary>
    public float GapMin { get; init; }

    public static int Place(string word) => word switch { "center" => 1, "end" => 2, _ => 0 };
}

/// <summary>
/// A layer whose children the engine moves along a path (a list, a carousel, a wheel): a script gives each child a
/// place along the path once (<c>clip.wheelTo(s, alpha)</c>), and every tick the engine eases it there, puts it on the
/// path (x, y, turned along an arc when <see cref="Rotate"/>), scales it and fades it. <see cref="Path"/> "arc": about
/// <see cref="CenterX"/>/<see cref="CenterY"/> at <see cref="Radius"/>, s = 0 to the right (angle s / <see cref="Spacing"/>);
/// "line": from that point along (<see cref="DirectionX"/>, <see cref="DirectionY"/>). <see cref="Ease"/>, <see cref="Fade"/>
/// and <see cref="Out"/>: the share of the distance left after a tick (place, alpha, the offset off the path).
/// <see cref="Focus"/> above 0: a child within that distance of s = 0 is told how near (its <c>onFocus(f)</c>, 1 at 0).
/// </summary>
public sealed record MovieWheel(bool Arc, float CenterX, float CenterY, float Radius, float Spacing, float DirectionX, float DirectionY,
    bool Rotate, float Scale, float Ease, float Fade, float Out, float Focus)
{
    public static MovieWheel Default { get; } = new(true, 0, 0, 400, 400, 0, 1, true, 1, 0.8f, 0.8f, 0.84f, 0);

    public static MovieWheel Read(JsonElement value, string where)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{where}: \"wheel\" is an object: {{\"path\": \"arc\", \"center\": [x, y], \"radius\": 400}}.");
        float get(string name, float fallback, float min = float.NegativeInfinity, float max = float.PositiveInfinity)
        {
            if (!value.TryGetProperty(name, out var found))
                return fallback;
            return found.ValueKind == JsonValueKind.Number && found.GetSingle() is var number && number >= min && number <= max
                ? number : throw new FormatException($"{where}: \"{name}\" is a number from {min} to {max}.");
        }
        (float, float) pair(string name, (float, float) fallback) => !value.TryGetProperty(name, out var found) ? fallback
            : found.ValueKind == JsonValueKind.Array && found.GetArrayLength() == 2 ? (found[0].GetSingle(), found[1].GetSingle())
            : throw new FormatException($"{where}: \"{name}\" is [x, y].");
        var path = value.TryGetProperty("path", out var pathValue) ? pathValue.GetString() : "arc";
        if (path is not ("arc" or "line"))
            throw new FormatException($"{where}: \"path\" is arc or line.");
        var arc = path == "arc";
        var (x, y) = pair(arc ? "center" : "origin", (0, 0));
        var (dx, dy) = pair("direction", (0, 1));
        var radius = get("radius", 400, 1);
        return new MovieWheel(arc, x, y, radius, get("spacing", radius, 1), dx, dy,
            value.TryGetProperty("rotate", out var rotate) ? rotate.ValueKind == JsonValueKind.True : arc,
            get("scale", 1, 0), get("ease", 0.8f, 0, 1), get("fade", 0.8f, 0, 1), get("out", 0.84f, 0, 1), get("focus", 0, 0));
    }
}

/// <summary>
/// A layer's width rules. In a row (<see cref="MovieLayout"/>): narrowed by <see cref="Shrink"/> (to
/// <see cref="MinWidth"/>) when the children don't fit, widened by <see cref="Grow"/> (to <see cref="MaxWidth"/>) when the
/// box has room, as CSS's flex-shrink and flex-grow (by its x scale; a 9-sliced shape keeps its corners). Anywhere:
/// <see cref="Fit"/>.
/// </summary>
public sealed record MovieItem(float Grow, float Shrink, float MinWidth, float MaxWidth, MovieFit? Fit)
{
    public static MovieItem? Read(JsonElement layer, string where)
    {
        float get(string name, float fallback)
        {
            if (!layer.TryGetProperty(name, out var value))
                return fallback;
            return value.ValueKind == JsonValueKind.Number && value.GetSingle() is var number && number >= 0
                ? number : throw new FormatException($"{where}: \"{name}\" is a number from 0.");
        }
        MovieFit? fit = null;
        if (layer.TryGetProperty("fit", out var fitValue))
        {
            if (fitValue.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{where}: \"fit\" is an object: {{\"span\": [from, to]}} and/or {{\"ui\": true}}.");
            var ui = fitValue.TryGetProperty("ui", out var uiValue) && uiValue.ValueKind == JsonValueKind.True;
            static (float, float)? pair(JsonElement fit, string name, string where) =>
                !fit.TryGetProperty(name, out var value) ? null
                : value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2 && value[0].GetSingle() < value[1].GetSingle()
                    ? (value[0].GetSingle(), value[1].GetSingle())
                    : throw new FormatException($"{where}: \"fit\": \"{name}\" is [from, to], from < to (its parent's units, as made for 1280x720).");
            var span = pair(fitValue, "span", where);
            var height = pair(fitValue, "height", where);
            (float, float)? pairOf(string name) => !fitValue.TryGetProperty(name, out var value) ? null
                : value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2
                    ? (value[0].GetSingle(), value[1].GetSingle())
                    : throw new FormatException($"{where}: \"fit\": \"{name}\" is [x, y] (its parent's units, as made for 1280x720).");
            var shift = pairOf("shift");
            (float, float)? about = !fitValue.TryGetProperty("about", out var aboutValue) ? null
                : aboutValue.ValueKind == JsonValueKind.Array && aboutValue.GetArrayLength() == 2
                    ? (aboutValue[0].GetSingle(), aboutValue[1].GetSingle())
                    : throw new FormatException($"{where}: \"fit\": \"about\" is [x, y] (its parent's units, as made for 1280x720).");
            if (span is null && !ui && shift is null)
                throw new FormatException($"{where}: \"fit\" needs a \"span\": [from, to] (its parent's units, as made for 1280), \"ui\": true or a \"shift\".");
            var minScale = fitValue.TryGetProperty("minScale", out var min) ? min.GetSingle() : 0.5f;
            if (minScale is <= 0 or > 1)
                throw new FormatException($"{where}: \"fit\": minScale over 0 up to 1.");
            fit = new MovieFit(span?.Item1 ?? float.NaN, span?.Item2 ?? float.NaN, fitValue.TryGetProperty("y", out var y) ? y.GetSingle() : 360, minScale)
            {
                Ui = ui,
                Top = height?.Item1 ?? float.NaN,
                Bottom = height?.Item2 ?? float.NaN,
                AboutX = about?.Item1 ?? float.NaN,
                AboutY = about?.Item2 ?? float.NaN,
                Pin = fitValue.TryGetProperty("pin", out var pinValue)
                    ? pinValue.GetString() is "left" or "right" ? pinValue.GetString() : throw new FormatException($"{where}: \"fit\": \"pin\" is left or right.")
                    : null,
                ShiftX = shift?.Item1 ?? 0,
                ShiftY = shift?.Item2 ?? 0,
            };
        }
        var item = new MovieItem(get("grow", 0), get("shrink", 0), get("minWidth", 0), get("maxWidth", float.PositiveInfinity), fit);
        return item is { Grow: 0, Shrink: 0, Fit: null } ? null : item;
    }
}

/// <summary>
/// A clip drawn scaled evenly (never above 1, not below <see cref="MinScale"/>) so its span <see cref="From"/> ..
/// <see cref="To"/> (its parent's units, as made for 1280) fits on the stage: about the span's middle and <see cref="Y"/>,
/// moved in if it would still cross an edge. <see cref="Ui"/>: it grows with the interface size (ui.scale) as far as
/// the span (and <see cref="Top"/> .. <see cref="Bottom"/>, when given) still fits; without a span, about its origin,
/// or about <see cref="AboutX"/>, <see cref="AboutY"/> (its parent's units; moved with the clip's anchor) so a group of
/// layers grows together, the gaps between them too. <see cref="ShiftX"/>, <see cref="ShiftY"/>: moved by (ui.scale - 1)
/// times them, to make room for what grows (with or without <see cref="Ui"/>).
/// </summary>
public sealed record MovieFit(float From, float To, float Y, float MinScale)
{
    public bool Ui { get; init; }
    public float Top { get; init; } = float.NaN;
    public float Bottom { get; init; } = float.NaN;
    public float AboutX { get; init; } = float.NaN;
    public float AboutY { get; init; } = float.NaN;
    /// <summary>"left" / "right": the span grows from that end (and from <see cref="Y"/> down), as far as the stage's
    /// other edge (and, with a height, its bottom) allows; it is not moved in.</summary>
    public string? Pin { get; init; }
    public float ShiftX { get; init; }
    public float ShiftY { get; init; }
}

/// <summary>
/// A Wd state a layer is shown by ("show"): truthy (a value that is not false, 0 or empty), or one of
/// <see cref="Values"/>; <see cref="Not"/> turns it round. <see cref="Drum"/>: a name's "@2" (0: the movie's own).
/// </summary>
public sealed record MovieShow(string Name, int Drum, ImmutableArray<string> Values, bool Not)
{
    public static MovieShow Read(JsonElement value, string where)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? "";
            var not = text.StartsWith('!');
            var (name, drum) = MovieOn.SplitName(not ? text[1..] : text, where);
            return new MovieShow(name, drum, [], not);
        }
        if (value.ValueKind == JsonValueKind.Object && value.EnumerateObject().ToArray() is [var only])
        {
            var not = only.Name.StartsWith('!');
            var (name, drum) = MovieOn.SplitName(not ? only.Name[1..] : only.Name, where);
            ImmutableArray<string> values = only.Value.ValueKind == JsonValueKind.Array
                ? [.. only.Value.EnumerateArray().Select(static each => MovieOn.Text(each))]
                : [MovieOn.Text(only.Value)];
            return new MovieShow(name, drum, values, not);
        }
        throw new FormatException($"{where}: a state's name (\"play.goGo\", \"!play.goGo\") or one name with its values ({{\"play.branch\": [\"expert\", \"master\"]}}).");
    }
}

/// <summary>
/// A sprite's jump on a Wd state's change or an event ("on"): to the label its value (an event: its first argument)
/// names in <see cref="Labels"/>, or the "*" one. <see cref="Drum"/>: a name's "@2" (0: the movie's own).
/// </summary>
public sealed record MovieOn(string Name, int Drum, ImmutableDictionary<string, string> Labels)
{
    public static ImmutableArray<MovieOn> Read(JsonElement value, string where)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{where}: {{\"<Wd name>\": \"label\" or {{\"<value>\": \"label\", \"*\": \"label\"}}}}.");
        var rules = ImmutableArray.CreateBuilder<MovieOn>();
        foreach (var entry in value.EnumerateObject())
        {
            var (name, drum) = SplitName(entry.Name, where);
            var labels = entry.Value.ValueKind == JsonValueKind.String
                ? ImmutableDictionary<string, string>.Empty.Add("*", entry.Value.GetString() ?? "")
                : entry.Value.ValueKind == JsonValueKind.Object
                    ? entry.Value.EnumerateObject().ToImmutableDictionary(static each => each.Name, each => each.Value.ValueKind == JsonValueKind.String
                        ? each.Value.GetString() ?? "" : throw new FormatException($"{where} \"{entry.Name}\": labels are strings."))
                    : throw new FormatException($"{where} \"{entry.Name}\": a label, or {{\"<value>\": \"label\"}}.");
            rules.Add(new MovieOn(name, drum, labels));
        }
        return rules.ToImmutable();
    }

    // "result.score@2" -> ("result.score", 2).
    internal static (string Name, int Drum) SplitName(string text, string where)
    {
        var at = text.LastIndexOf('@');
        if (at < 0)
            return text.Length > 0 ? (text, 0) : throw new FormatException($"{where}: a Wd name is needed.");
        return int.TryParse(text.AsSpan(at + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var drum)
            && drum is 1 or 2 && at > 0 ? (text[..at], drum) : throw new FormatException($"{where}: \"{text}\": a drum is @1 or @2.");
    }

    // A JSON value as the text a Wd value is compared with.
    internal static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => value.GetRawText(),
    };
}
