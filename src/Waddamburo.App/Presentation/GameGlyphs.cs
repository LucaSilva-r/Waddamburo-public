using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;
using Waddamburo.Formats.Nut;
using Waddamburo.Formats.Text;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Nijiiro's own letters: the glyph sheets of the player's installation (Data/x64/font, one per language and font), laid
/// out as the game does. A letter's width in the sheet is its advance, a line is its full-width space tall, and a text too
/// big for its box shrinks both ways.
/// </summary>
internal sealed class GameGlyphs
{
    private readonly record struct Glyph(int U, int V, int Width, int Height);

    private sealed class Font(float point, float line, float pitch, Dictionary<char, Glyph> glyphs, SafeFileHandle file, int sheetWidth, string? kept)
    {
        /// <summary>The file its letters are kept in from one start to the next.</summary>
        public string? Kept => kept;
        /// <summary>Letters read from the sheet and not in that file yet.</summary>
        public List<char> Fresh { get; } = [];
        public float Point => point;
        public float Line => line;
        public float Pitch => pitch;
        public Dictionary<char, Glyph> Glyphs => glyphs;
        public SafeFileHandle File => file;
        public int SheetWidth => sheetWidth;
        public Dictionary<char, byte[]> Alpha { get; } = [];
        /// <summary>How far below its line's centre the letter H comes out, in font sizes.</summary>
        public float Ink;
        /// <summary>What our movies' sizes, made for a broad font, are times in this one: the English letters are narrow.</summary>
        public float Broad = 1;
    }

    private readonly record struct MaskKey(Font Font, char Letter, float ScaleX, float ScaleY, float Grow);

    private readonly record struct Mask(byte[] Coverage, int Width, int Height, int Pad);

    // Letters come back with the same size and outline on every label: each is drawn once.
    private const int KeptMasks = 4096;
    // The sheets' compression leaves alphas of 1 to 4 around the letters: an outline's stamps of it make a visible haze.
    private const byte Noise = 8;
    private readonly Dictionary<MaskKey, Mask> _masks = [];
    private readonly Dictionary<string, Font?> _fonts = [];
    private readonly string _folder;
    private readonly string[] _languages;

    private GameGlyphs(string folder, bool english) =>
        (_folder, _languages) = (folder, english ? ["en", "jp", "tw", "kr"] : ["jp", "en", "tw", "kr"]);

    /// <summary>Where the letters read so far are kept (null: nowhere): a letter is two dozen reads all over a sheet of
    /// tens of megabytes, tens of milliseconds on a hard disk or an SD card, and one read of all of them at the next start.</summary>
    public static string? CacheFolder { get; set; }

    /// <summary>The thread the letters are read and drawn on.</summary>
    public static WorkThread Worker { get; } = new("text");

    /// <summary>The installation's letters; null: none (its texts are drawn in our font).</summary>
    public static GameGlyphs? Current { get; private set; }

    /// <summary>Counts the changes of <see cref="Current"/>, for whoever keeps texts drawn with it.</summary>
    public static int Version { get; private set; }

    /// <summary>
    /// Takes the letters of an installation's font folder. <paramref name="english"/>: the menus are in English, whose
    /// words have a font of their own; what it lacks (Japanese titles) comes in the Japanese one.
    /// </summary>
    // ponytail: the game picks the font by each word's own language; this picks by the letters, which differs for the few
    // titles its English list leaves in the Japanese font (121 of 2600).
    public static void Use(string folder, bool english)
    {
        Current = Directory.Exists(folder) ? new GameGlyphs(folder, english) : null;
        Version++;
        // The usual sheets' lists are read now, where a screen loads anyway (~10 ms each), not on the frame that needs one.
        foreach (var name in (string[])["30", "64", "32_EB", "32_B", "32_DB"])
        {
            Current?.load("jp", name);
            if (english)
                Current?.load("en", name);
        }
    }

    /// <summary>Reads the letters of the song titles ahead, while no text waits: only the first start has any to read.</summary>
    public static void Prepare(IEnumerable<string> titles)
    {
        if (Current is not { } letters)
            return;
        Worker.WhenIdle(() =>
        {
            var wanted = new HashSet<(Font, char)>();
            foreach (var title in titles)
                if (letters.pick("64", title) is { } font)
                    foreach (var letter in title)
                        if (!char.IsWhiteSpace(letter) && !font.Alpha.ContainsKey(letter))
                            wanted.Add((font, letter));
            // In the order they have on the sheet, a strip of it at a time: a strip holds dozens, and is one read.
            foreach (var strip in wanted.GroupBy(static letter => (letter.Item1, letter.Item1.Glyphs[letter.Item2].V / StripRows)))
                Worker.WhenIdle(() => readStrip(strip.Key.Item1, [.. strip.Select(static letter => letter.Item2)]));
            Worker.WhenIdle(letters.keep);
        });
    }

    /// <summary>The game ends: the letters read are kept for the next start.</summary>
    public static void End() => Current?.end();

    private void end() => Worker.Run(() => { keep(); return true; }).Wait(2000);

    /// <summary>Writes the letters read since the last time to their files.</summary>
    private void keep()
    {
        Font[] fonts;
        lock (_fonts)
            fonts = [.. _fonts.Values.OfType<Font>()];
        foreach (var font in fonts)
            keep(font);
    }

    private static void keep(Font font)
    {
        if (font.Kept is not { } path || font.Fresh.Count == 0)
            return;
        try
        {
            using var file = new MemoryStream();
            foreach (var letter in font.Fresh)
            {
                file.WriteByte((byte)letter);
                file.WriteByte((byte)(letter >> 8));
                file.Write(font.Alpha[letter]);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var to = new FileStream(path, FileMode.Append);
            to.Write(file.GetBuffer(), 0, (int)file.Length);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Nijiiro: letters not kept ({exception.Message}).");
        }
        font.Fresh.Clear();
    }

    // Letter after letter: its code, then its pixels, as many as the sheet's list says. A last one cut short is read again.
    private static void readKept(Font font)
    {
        if (font.Kept is not { } path || !File.Exists(path))
            return;
        var file = File.ReadAllBytes(path);
        var at = 0;
        while (at + 2 <= file.Length && font.Glyphs.TryGetValue((char)(file[at] | file[at + 1] << 8), out var glyph)
            && at + 2 + glyph.Width * glyph.Height is var end && end <= file.Length)
        {
            font.Alpha[(char)(file[at] | file[at + 1] << 8)] = file[(at + 2)..end];
            at = end;
        }
        if (at < file.Length)
            using (var cut = File.OpenWrite(path))
                cut.SetLength(at);
    }

    /// <summary>Whether these letters can wear a style: one of our movies' (their own have nothing else). Flat outlines
    /// only; a shadow, a gradient or a tilt is our renderer's.</summary>
    public static bool Wears(TextStyle style) => !style.Vertical && style.Slant == 0 && style.LetterSpacing == 0
        && style.Layers.All(static layer => layer is { OffsetX: 0, OffsetY: 0, Blur: 0, Wrap: false } && layer.Top == layer.Bottom);

    /// <summary>How far a field of our movies' is drawn past its box on every side: a box made for a broad font's letters
    /// is too low for these ones' tails.</summary>
    public static float Room(TextStyle style) => Math.Max(style.Reach + 1, 7);

    /// <summary>
    /// One of our movies' fields: how its text is laid out in a box, as our own renderer would (centred on the letters'
    /// ink, broken and shrunk as the style says). Null when no sheet has all its letters.
    /// </summary>
    private Laid? lay(string name, string text, TextStyle style, float boxWidth, float boxHeight)
    {
        if (pick(name, text) is not { } font)
            return null;
        style = style with { Size = style.Size * font.Broad };
        var margin = Room(style);
        var (width, height) = (boxWidth - margin * 2, boxHeight - margin * 2);
        var pitch = style.LineHeight > 0 ? style.LineHeight : 1.2f;
        var least = style.Fit is TextFit.Clip || style is { Fit: TextFit.Ellipsis, MinSize: 0 } ? style.Size : Math.Min(style.MinSize, style.Size);
        for (var size = style.Size; ; size *= 0.94f)
        {
            var unit = size / font.Point;
            var lines = style.Fit == TextFit.Wrap ? broken(font, text, width / unit) : text.Split('\n');
            var (wide, tall) = (lines.Max(line => advance(font, line)) * unit, (1 + pitch * (lines.Length - 1)) * size);
            var last = size * 0.94f < least || size < 4;
            var fits = tall <= height + 1 && (style.MaxLines == 0 || lines.Length <= style.MaxLines);
            if (style.Fit != TextFit.Wrap)
            {
                // One line: straight to its size.
                var shrink = Math.Min(1, width / Math.Max(1, wide));
                size = Math.Max(size * shrink, least);
                return new(font, lines, size, pitch, wide * size / style.Size, (1 + pitch * (lines.Length - 1)) * size);
            }
            if (fits || last)
                return new(font, lines, size, pitch, wide, tall);
        }
    }

    private sealed record Laid(Font Font, string[] Lines, float Size, float Pitch, float Width, float Height);

    /// <summary>The size a field of our movies' takes on screen (its letters, not its outline).</summary>
    public (float Width, float Height)? Measure(string name, string text, TextStyle style, float boxWidth, float boxHeight) =>
        lay(name, text, style, boxWidth, boxHeight) is { } laid ? (Math.Min(laid.Width, boxWidth), laid.Height) : null;

    // Lines no wider than the box: at spaces, or between any two letters that are not Latin.
    private static string[] broken(Font font, string text, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var (start, split, wide) = (0, 0, 0f);
            for (var at = 0; at < paragraph.Length; at++)
            {
                if (at > start && (paragraph[at] == ' ' || paragraph[at] >= 0x2E80 && !"、。！？）」』ー".Contains(paragraph[at]) || paragraph[at - 1] >= 0x2E80))
                    split = at;
                wide += font.Glyphs[paragraph[at]].Width;
                if (wide <= width || paragraph[at] == ' ' || split <= start)
                    continue;
                lines.Add(paragraph[start..split].TrimEnd());
                start = split;
                while (start < paragraph.Length && paragraph[start] == ' ')
                    start++;
                (at, split, wide) = (start - 1, start, 0);
            }
            lines.Add(paragraph[start..].TrimEnd());
        }
        return [.. lines];
    }

    /// <summary>
    /// Draws a field's text; null when no sheet has all its letters. <paramref name="name"/>: the Japanese sheet's name
    /// (30, 64, 32_B ...). <paramref name="moved"/>: how far the field's box was moved down for our own font; NaN: a field
    /// of our movies', laid out as our renderer does. The pixels are straight alpha, as textures are.
    /// </summary>
    public RgbaTextSurface? Render(string name, string text, TextStyle style, float smallest, float moved, int scale,
        uint width, uint height, byte[]? buffer = null)
    {
        var own = float.IsNaN(moved) ? lay(name, text, style, width / (float)scale, height / (float)scale) : null;
        if ((own?.Font ?? pick(name, text)) is not { } font)
            return null;
        var lines = own?.Lines ?? text.Split('\n');
        var unit = style.Size / font.Point;
        var natural = lines.Max(line => advance(font, line)) * unit;
        var margin = own is not null ? Room(style) : style.Reach > 0 ? style.Reach + 1 : 0;
        var box = width / (float)scale - margin * 2;
        var shrink = own is not null ? Math.Min(own.Size / style.Size, 1) : TextFieldTextures.LabelRenderer.Shrink(natural, (font.Line + font.Pitch * (lines.Length - 1)) * unit, style.Size,
            style.Reach, box, height / (float)scale - margin * 2, smallest);
        var reach = style.Reach * shrink;
        unit = own is not null ? own.Size / font.Point : unit * shrink;
        natural = lines.Max(line => advance(font, line)) * unit;
        // Too long even at the smallest size (the game lets it run out): squeezed when that is enough, else cut.
        var squeeze = Math.Min(1, (box - reach * 2) / Math.Max(1, natural));
        if (squeeze <= 0.8f && lines.Length == 1 && font.Glyphs.ContainsKey('…'))
        {
            var kept = lines[0];
            while (kept.Length > 0 && advance(font, kept + "…") * unit > box - reach * 2)
                kept = kept[..^1];
            lines[0] = kept.TrimEnd() + "…";
            squeeze = 1;
        }
        squeeze = Math.Max(squeeze, 0.1f);

        var size = checked((int)(width * height * 4));
        var pixels = buffer is not null && buffer.Length >= size ? buffer : new byte[size];
        // Clear pixels have the outermost layer's colour: a texture drawn between screen pixels mixes them in.
        var outermost = style.Layers.Where(static layer => (layer.Top & 0xff) != 0).MaxBy(static layer => layer.Grow)?.Top ?? 0;
        MemoryMarshal.Cast<byte, uint>(pixels.AsSpan(0, size)).Fill(BinaryPrimitives.ReverseEndianness(outermost) & 0xffffff);
        float scaleY = unit * scale, scaleX = scaleY * squeeze;
        // The other languages' letters are moved to where the Japanese ones come out.
        var japanese = load("jp", name) ?? font;
        var top = height / 2f - (moved + (font.Line + font.Pitch * (lines.Length - 1)) * unit / 2 - (japanese.Ink - font.Ink) * style.Size * shrink) * scale;
        var pitch = font.Pitch * scaleY;
        if (own is not null)
        {
            pitch = own.Pitch * own.Size * scale;
            var room = (height / (float)scale - margin * 2 - own.Height) / 2 * ((int)style.VerticalAlign - 1);
            top = height / 2f + (room - font.Line * unit / 2 - font.Ink * own.Size) * scale - pitch * (lines.Length - 1) / 2;
        }
        foreach (var layer in style.Layers)
        {
            if ((layer.Top & 0xff) == 0)
                continue;
            for (var line = 0; line < lines.Length; line++)
            {
                var length = advance(font, lines[line]) * scaleX;
                var pen = style.Align switch
                {
                    TextAlign.Center => (width - length) / 2,
                    TextAlign.End => width - (margin + reach) * scale - length,
                    _ => (margin + reach) * scale,
                };
                foreach (var letter in lines[line])
                {
                    if (!char.IsWhiteSpace(letter))
                    {
                        var mask = this.mask(new(font, letter, scaleX, scaleY, layer.Grow * shrink * scale));
                        paint(pixels, (int)width, (int)height, mask, (int)MathF.Round(pen) - mask.Pad,
                            (int)MathF.Round(top + pitch * line) - mask.Pad, layer.Top);
                    }
                    pen += font.Glyphs[letter].Width * scaleX;
                }
            }
        }
        return new RgbaTextSurface(width, height, pixels);
    }

    private static float advance(Font font, string line)
    {
        var sum = 0;
        foreach (var letter in line)
            sum += font.Glyphs[letter].Width;
        return sum;
    }

    private Font? pick(string name, string text)
    {
        foreach (var language in _languages)
            if (load(language, name) is { } font && text.All(letter => letter == '\n' || font.Glyphs.ContainsKey(letter)))
                return font;
        return null;
    }

    private Font? load(string language, string name)
    {
        // Only the Japanese 32 comes in weights.
        var file = $"{language}_{(language == "jp" ? name : name.Split('_')[0])}";
        // Texts are drawn on a worker and measured on the main thread.
        lock (_fonts)
            return _fonts.TryGetValue(file, out var known) ? known : _fonts[file] = open(file);
    }

    private Font? open(string file)
    {
        try
        {
            var made = read(Path.Combine(_folder, file));
            if (made is not null && file.StartsWith("en_", StringComparison.Ordinal))
                made.Broad = 1.2f;
            return made;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Xml.XmlException or FormatException or OverflowException)
        {
            Console.Error.WriteLine($"Nijiiro: font {file} is left out ({exception.Message}).");
            return null;
        }
    }

    private static Font? read(string path)
    {
        if (!File.Exists(path + ".xml") || !File.Exists(path + ".nutexb"))
            return null;
        var node = XDocument.Load(path + ".xml").Root?.Element("font") ?? throw new InvalidDataException("no font in its xml");
        int number(XElement from, string key) => int.Parse(from.Attribute(key)?.Value ?? throw new InvalidDataException($"no {key}"), CultureInfo.InvariantCulture);
        int sheetWidth = number(node, "texWidth"), sheetHeight = number(node, "texHeight"), point = number(node, "fontPoint");
        // Only a letter's own rows are read from the sheet (the Japanese 64's is 64 MB).
        var file = File.OpenHandle(path + ".nutexb", options: FileOptions.RandomAccess);
        Span<byte> footer = stackalloc byte[0x2C];
        var length = RandomAccess.GetLength(file);
        if (point <= 0 || sheetWidth <= 0 || sheetHeight <= 0 || sheetWidth % 4 != 0 || length < (long)sheetWidth * sheetHeight + NutexbFile.FooterLength
            || RandomAccess.Read(file, footer, length - footer.Length) != footer.Length
            || BinaryPrimitives.ReadUInt32LittleEndian(footer) != sheetWidth || BinaryPrimitives.ReadUInt32LittleEndian(footer[4..]) != sheetHeight
            || BinaryPrimitives.ReadUInt32LittleEndian(footer[12..]) != NutexbFile.FormatBc7)
        {
            file.Dispose();
            throw new InvalidDataException("its sheet is not the one its xml describes");
        }
        var glyphs = new Dictionary<char, Glyph>();
        foreach (var entry in node.Elements("glyph"))
        {
            var glyph = new Glyph(number(entry, "offsetU"), number(entry, "offsetV"), number(entry, "width"), number(entry, "height"));
            // As the game reads them: an entry under 4 pixels is none, and of two for one letter the later counts (font
            // packs list some twice, the space with a 4x1 second one).
            if (number(entry, "index") is >= 0x20 and <= char.MaxValue and var code && glyph is { U: >= 0, V: >= 0, Width: >= 4, Height: >= 4 }
                && glyph.U + glyph.Width <= sheetWidth && glyph.V + glyph.Height <= sheetHeight)
                glyphs[(char)code] = glyph;
        }
        float space = glyphs.TryGetValue('　', out var full) ? full.Height : number(node, "fontSize");
        // Another sheet of the same name (another release, a font pack) has another file.
        var font = new Font(point, space, number(node, "fontSize"), glyphs, file, sheetWidth, CacheFolder is null ? null : Path.Combine(CacheFolder,
            $"{Path.GetFileName(path)}-{length:x}-{File.GetLastWriteTimeUtc(path + ".nutexb").Ticks:x}-{File.GetLastWriteTimeUtc(path + ".xml").Ticks:x}.letters"));
        readKept(font);
        if (glyphs.TryGetValue('H', out var cap))
        {
            var rows = alpha(font, 'H');
            var inked = Enumerable.Range(0, cap.Height).Where(y => rows.AsSpan(y * cap.Width, cap.Width).ContainsAnyInRange((byte)128, (byte)255)).ToArray();
            if (inked.Length > 0)
                font.Ink = ((inked[0] + inked[^1] + 1) / 2f - space / 2) / point;
        }
        return font;
    }

    private const int StripRows = 128;

    private static void readStrip(Font font, char[] letters)
    {
        var top = letters.Min(letter => font.Glyphs[letter].V) / 4;
        var bottom = letters.Max(letter => (font.Glyphs[letter].V + font.Glyphs[letter].Height + 3) / 4);
        var strip = new byte[(bottom - top) * font.SheetWidth * 4];
        RandomAccess.Read(font.File, strip, (long)top * font.SheetWidth * 4);
        foreach (var letter in letters)
            alpha(font, letter, strip, top);
    }

    // strip: the sheet from its row of blocks stripTop on, when that is read already.
    private static byte[] alpha(Font font, char letter, byte[]? strip = null, int stripTop = 0)
    {
        if (font.Alpha.TryGetValue(letter, out var known))
            return known;
        var glyph = font.Glyphs[letter];
        int left = glyph.U / 4, top = glyph.V / 4, columns = (glyph.U + glyph.Width + 3) / 4 - left, rows = (glyph.V + glyph.Height + 3) / 4 - top;
        var blocks = new byte[columns * rows * 16];
        for (var row = 0; row < rows; row++)
        {
            var to = blocks.AsSpan(row * columns * 16, columns * 16);
            var at = ((long)(top + row) * (font.SheetWidth / 4) + left) * 16;
            if (strip is null)
                RandomAccess.Read(font.File, to, at);
            else
                strip.AsSpan((int)(at - (long)stripTop * font.SheetWidth * 4), to.Length).CopyTo(to);
        }
        var decoded = Bc7.Decode(blocks, columns * 4, rows * 4);
        var made = new byte[glyph.Width * glyph.Height];
        for (var y = 0; y < glyph.Height; y++)
            for (var x = 0; x < glyph.Width; x++)
                made[y * glyph.Width + x] = decoded[((y + glyph.V - top * 4) * columns * 4 + x + glyph.U - left * 4) * 4 + 3] is >= Noise and var ink ? ink : (byte)0;
        font.Alpha[letter] = made;
        font.Fresh.Add(letter);
        // (a write is slow on an SD card: many at once)
        if (font.Fresh.Count >= 64)
            keep(font);
        return made;
    }

    private Mask mask(MaskKey key)
    {
        if (_masks.TryGetValue(key, out var known))
            return known;
        if (_masks.Count >= KeptMasks)
            _masks.Clear();
        var glyph = key.Font.Glyphs[key.Letter];
        var sheet = alpha(key.Font, key.Letter);
        var pad = (int)MathF.Ceiling(Math.Max(0, key.Grow)) + 1;
        int width = (int)MathF.Ceiling(glyph.Width * key.ScaleX) + pad * 2, height = (int)MathF.Ceiling(glyph.Height * key.ScaleY) + pad * 2;
        // Across, then down.
        var (columns, rows) = (weigh(width, pad, key.ScaleX, glyph.Width), weigh(height, pad, key.ScaleY, glyph.Height));
        var wide = new float[width * glyph.Height];
        for (var y = 0; y < glyph.Height; y++)
            for (var x = 0; x < width; x++)
            {
                var sum = 0f;
                for (var tap = 0; tap < columns[x].Weights.Length; tap++)
                    sum += sheet[y * glyph.Width + columns[x].First + tap] * columns[x].Weights[tap];
                wide[y * width + x] = sum / 255;
            }
        var ink = new float[width * height];
        for (var y = 0; y < height; y++)
            for (var tap = 0; tap < rows[y].Weights.Length; tap++)
            {
                var weight = rows[y].Weights[tap];
                var from = wide.AsSpan((rows[y].First + tap) * width, width);
                var to = ink.AsSpan(y * width, width);
                for (var x = 0; x < width; x++)
                    to[x] += from[x] * weight;
            }
        // Enlarged, an edge is a wide ramp: steepened by as much, it is as sharp as the sheet's own (a letter needs no
        // upscaling model, its edge is where the ink is half).
        if (Math.Min(key.ScaleX, key.ScaleY) is > 1 and var steep)
            for (var at = 0; at < ink.Length; at++)
                ink[at] = Math.Clamp((ink[at] - 0.5f) * steep + 0.5f, 0, 1);
        var coverage = Array.ConvertAll(ink, static value => (byte)(Math.Min(value, 1) * 255 + 0.5f));
        if (key.Grow > 0)
            coverage = grow(coverage, width, height, key.Grow);
        return _masks[key] = new(coverage, width, height, pad);
    }

    // Which of the letter's pixels, along one side, make each drawn one. Smaller than the sheet: the average of what it
    // covers. Larger: a cubic B-spline, soft but without the sheet's pixels showing (its edges are sharpened after).
    private static (int First, float[] Weights)[] weigh(int count, int pad, float scale, int length)
    {
        var made = new (int, float[])[count];
        var reach = scale > 1 ? 2 : 1 / scale;
        for (var i = 0; i < count; i++)
        {
            var centre = (i - pad + 0.5f) / scale - 0.5f;
            int first = Math.Max(0, (int)MathF.Ceiling(centre - reach)), last = Math.Min(length - 1, (int)MathF.Floor(centre + reach));
            var weights = new float[Math.Max(0, last - first + 1)];
            for (var tap = 0; tap < weights.Length; tap++)
            {
                var far = Math.Abs(first + tap - centre);
                weights[tap] = scale <= 1 ? Math.Max(0, 1 - far * scale) * scale
                    : far < 1 ? 2 / 3f - far * far + far * far * far / 2 : MathF.Pow(2 - far, 3) / 6;
            }
            made[i] = (first, weights);
        }
        return made;
    }

    // The outline as the game draws it, the letter stamped around itself on a circle, but by rows: the letter widened by
    // one pixel after another, and each of the circle's rows takes the one as wide as the circle is there. Stamping it (16
    // times in the game, 70 for a clean edge at 1080p) took ten times as long, most of the time a text needed.
    private static byte[] grow(byte[] ink, int width, int height, float distance)
    {
        // As heavy as the stamps, which overlap at the edge.
        distance += 0.5f;
        var made = new byte[ink.Length];
        var wide = (byte[])ink.Clone();
        var next = new byte[ink.Length];
        var last = (int)MathF.Ceiling(distance);
        // Where the circle is `reach` wide on either side, from its widest row to its narrowest.
        var rows = new float[last + 1];
        for (var y = 0; y <= last; y++)
            rows[y] = y <= distance ? MathF.Sqrt(distance * distance - y * y) : -1;
        for (var reach = 0; reach <= last; reach++)
        {
            for (var y = 0; y <= last; y++)
            {
                // The last pixel in, and the one the edge goes through, by as much as is in.
                var part = rows[y] < 0 ? reach == 0 ? distance + 1 - y : 0 : rows[y] + 1 - reach;
                if (part <= 0 || part > 1 && (int)rows[y] != reach)
                    continue;
                var weight = (int)(Math.Min(part, 1) * 256);
                over(made, wide, width, height, y, weight);
                if (y > 0)
                    over(made, wide, width, height, -y, weight);
            }
            if (reach == last)
                break;
            for (var y = 0; y < height; y++)
                widen(ink.AsSpan(y * width, width), wide.AsSpan(y * width, width), next.AsSpan(y * width, width), reach + 1);
            (wide, next) = (next, wide);
        }
        return made;
    }

    // to = the brightest of `before` and the letter moved `by` pixels left and right.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void widen(ReadOnlySpan<byte> ink, ReadOnlySpan<byte> before, Span<byte> to, int by)
    {
        before.CopyTo(to);
        if (by >= to.Length)
            return;
        brighten(to[by..], ink[..^by]);
        brighten(to[..^by], ink[by..]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void brighten(Span<byte> to, ReadOnlySpan<byte> with)
    {
        var at = 0;
        for (; at <= to.Length - Vector<byte>.Count; at += Vector<byte>.Count)
            Vector.Max(new Vector<byte>(to[at..]), new Vector<byte>(with[at..])).CopyTo(to[at..]);
        for (; at < to.Length; at++)
            to[at] = Math.Max(to[at], with[at]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void over(byte[] made, byte[] wide, int width, int height, int down, int weight)
    {
        int first = Math.Max(0, down), end = Math.Min(height, height + down);
        if (first >= end)
            return;
        var to = made.AsSpan(first * width, (end - first) * width);
        var from = wide.AsSpan((first - down) * width, to.Length);
        if (weight >= 256)
        {
            brighten(to, from);
            return;
        }
        var at = 0;
        var share = new Vector<ushort>((ushort)weight);
        for (; at <= to.Length - Vector<byte>.Count; at += Vector<byte>.Count)
        {
            Vector.Widen(new Vector<byte>(from[at..]), out var low, out var high);
            Vector.Max(new Vector<byte>(to[at..]), Vector.Narrow((low * share) >> 8, (high * share) >> 8)).CopyTo(to[at..]);
        }
        for (; at < to.Length; at++)
            to[at] = Math.Max(to[at], (byte)(from[at] * weight >> 8));
    }

    // Straight alpha, over what is there; colour 0xRRGGBBAA.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void paint(byte[] pixels, int width, int height, Mask mask, int left, int top, uint colour)
    {
        uint opacity = colour & 0xff, ink = BinaryPrimitives.ReverseEndianness(colour) & 0xffffff;
        uint red = colour >> 24, green = (colour >> 16) & 0xff, blue = (colour >> 8) & 0xff;
        var all = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
        int from = Math.Max(0, -left), to = Math.Min(mask.Width, width - left);
        if (from >= to)
            return;
        for (var y = Math.Max(0, -top); y < mask.Height && top + y < height; y++)
        {
            var coverage = mask.Coverage.AsSpan(y * mask.Width + from, to - from);
            var row = all.Slice((top + y) * width + left + from, coverage.Length);
            for (var x = 0; x < coverage.Length; x++)
            {
                uint alpha = coverage[x];
                if (alpha == 0)
                    continue;
                if (opacity != 255)
                    alpha = alpha * opacity / 255;
                var under = row[x];
                if (alpha == 255)
                    row[x] = ink | 0xff000000;
                else if ((under & 0xffffff) == ink)
                    row[x] = ink | (alpha + ((under >> 24) * (255 - alpha) + 127) / 255) << 24;
                else
                {
                    // The colours by what each shows of itself.
                    var kept = (under >> 24) * (255 - alpha);
                    uint mine = alpha * 255, sum = mine + kept;
                    if (sum == 0)
                        continue;
                    uint mix(uint value, uint below) => (value * mine + below * kept + sum / 2) / sum;
                    row[x] = mix(red, under & 0xff) | mix(green, (under >> 8) & 0xff) << 8 | mix(blue, (under >> 16) & 0xff) << 16
                        | (sum + 127) / 255 << 24;
                }
            }
        }
    }
}
