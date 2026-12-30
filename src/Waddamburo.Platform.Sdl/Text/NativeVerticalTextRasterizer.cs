using Waddamburo.Formats.Text;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Text;

public sealed record RgbaTextSurface(uint Width, uint Height, byte[] Pixels);

/// <summary>A styled text as laid out in its box: size in logical units (without the layers' reach), lines, font size, cut.</summary>
public readonly record struct StyledTextMeasure(float Width, float Height, int Lines, float FontPx, bool Truncated);

/// <summary>
/// One rendered glyph: its fill and outline masks (8-bit, <see cref="Width"/> x <see cref="Height"/>), the
/// masks' top-left from the pen position on the baseline (<see cref="Top"/> above it), and the size's metrics.
/// </summary>
public sealed record GlyphMasks(int Width, int Height, int Left, int Top, float Advance, float Ascender, float Descender,
    byte[] Fill, byte[] Outline);

public enum SongTitleTextProfile : uint
{
    Compact = 0,
    Expanded = 1,
    Transition = 2,
    /// <summary>Gameplay song_info title: fixed height, right-aligned, squeezed to fit.</summary>
    GameplayTitle = 3,
}

/// <summary>Rasterizes a user-supplied font through Waddamburo's stable FreeType C adapter.</summary>
public static unsafe partial class NativeVerticalTextRasterizer
{
    // The oldest library each call works with: one of the same major version, this minor or later.
    private const uint AbiVersion = 0x0001_0007, StyledAbiVersion = 0x0001_000b;

    private static bool compatible(uint needed) => GetAbiVersion() is var version && version >> 16 == needed >> 16 && version >= needed;
    private const uint SquashFlag = 1; // WADDAMBURO_TEXT_SONG_TITLE_SQUASH
    private static readonly ConcurrentDictionary<string, Lazy<NativeFontContext>> FontContexts =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Fonts that draw the characters a font lacks, in order (the bundled ones; set once at startup).
    /// </summary>
    public static IReadOnlyList<string> FallbackFonts { get; set; } = [];

    /// <summary>
    /// A font's own first fallback, before <see cref="FallbackFonts"/>, by full path: one that matches its look (the
    /// service font's accented Latin letters, which it lacks).
    /// </summary>
    public static ConcurrentDictionary<string, string> OwnFallback { get; } = new(StringComparer.Ordinal);

    // The native chain: the font, its own fallback, then the shared ones, newline-separated (text ABI 1.7).
    private static string chain(string fontPath)
    {
        var full = Path.GetFullPath(fontPath);
        return string.Join('\n', [full, .. OwnFallback.TryGetValue(full, out var own) ? [own] : Array.Empty<string>(), .. FallbackFonts.Where(font => font != full)]);
    }

    public static RgbaTextSurface RenderSongTitle(
        string fontPath,
        string title,
        string? subtitle,
        SongTitleTextProfile profile,
        uint outlineRgb,
        uint rasterScale,
        bool squash = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentOutOfRangeException.ThrowIfZero(rasterScale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rasterScale, 4U);
        requireFont(fontPath);
        if (!compatible(AbiVersion))
            throw new InvalidOperationException("The native text rasterizer ABI is incompatible.");

        var baseDimensions = profile switch
        {
            SongTitleTextProfile.Compact => (Width: 56U, Height: 400U),
            SongTitleTextProfile.Expanded => (Width: 96U, Height: 400U),
            SongTitleTextProfile.Transition => (Width: 720U, Height: 103U),
            SongTitleTextProfile.GameplayTitle => (Width: 720U, Height: 64U),
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };
        var width = checked(baseDimensions.Width * rasterScale);
        var height = checked(baseDimensions.Height * rasterScale);
        var context = FontContexts.GetOrAdd(
            chain(fontPath),
            static path => new Lazy<NativeFontContext>(
                () => new NativeFontContext(path),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        if (profile is SongTitleTextProfile.Transition or SongTitleTextProfile.GameplayTitle)
            (title, subtitle) = (HalfWidth(title), subtitle is null ? null : HalfWidth(subtitle));
        return context.Render(title, subtitle, profile, squash ? SquashFlag : 0, outlineRgb, rasterScale, width, height);
    }

    /// <summary>
    /// Full-width Latin (Ｄｒｅａｄｎｏｕｇｈｔ, as some stock titles are written) as plain ASCII, for titles laid out in a
    /// row: at full width each letter takes a kanji's box (GitHub #57). Upright in a spine's column it stays as written.
    /// Same length, so offsets into the text still hold.
    /// </summary>
    public static string HalfWidth(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var index = 0; index < span.Length; index++)
            span[index] = source[index] switch
            {
                >= '\uff01' and <= '\uff5e' and var c => (char)(c - 0xfee0),
                '\u3000' => ' ',
                var c => c,
            };
    });

    // Looked up once a font: every glyph's first drawing asked the disk (a millisecond each on a Switch's SD card).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Fonts = new(StringComparer.Ordinal);

    private static void requireFont(string fontPath)
    {
        if (Fonts.ContainsKey(fontPath))
            return;
        if (!File.Exists(fontPath))
            throw new FileNotFoundException("The configured title font does not exist.", fontPath);
        Fonts[fontPath] = true;
    }

    /// <summary>One character at <paramref name="fontPx"/> with its <paramref name="outlineRadius"/> border.</summary>
    public static GlyphMasks RenderGlyph(string fontPath, int scalar, float fontPx, uint outlineRadius)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        requireFont(fontPath);
        if (!compatible(AbiVersion))
            throw new InvalidOperationException("The native text rasterizer ABI is incompatible.");
        return FontContexts.GetOrAdd(
            chain(fontPath),
            static path => new Lazy<NativeFontContext>(
                () => new NativeFontContext(path),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value.RenderGlyph(scalar, fontPx, outlineRadius);
    }

    /// <summary>
    /// Any text in a width x height box (pixels: the logical box times <paramref name="scale"/>) in a
    /// <see cref="Waddamburo.Formats.Text.TextStyle"/>, whose font is <paramref name="fontPath"/>. Premultiplied RGBA8.
    /// </summary>
    public static RgbaTextSurface RenderStyled(string fontPath, string text, Waddamburo.Formats.Text.TextStyle style, float scale,
        uint width, uint height, uint paintStart = 0, uint paintEnd = 0, float? layoutReach = null, uint paintLayer = 0, TextFontRun[]? fonts = null,
        byte[]? buffer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        requireFont(fontPath);
        if (!compatible(fonts is { Length: > 0 } ? 0x0001_000f : layoutReach.HasValue || paintLayer != 0 ? 0x0001_000e : paintEnd == 0 ? StyledAbiVersion : 0x0001_000c))
            throw new InvalidOperationException("The native text rasterizer ABI is incompatible.");
        return FontContexts.GetOrAdd(
            chain(fontPath),
            static path => new Lazy<NativeFontContext>(
                () => new NativeFontContext(path),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value.RenderStyled(text, style, scale, width, height, paintStart, paintEnd, layoutReach, paintLayer, fonts, buffer);
    }

    /// <summary>
    /// How <see cref="RenderStyled"/> lays the text out in that box, without drawing: its size (logical units, without the
    /// layers' reach), lines, the font size used and whether it was cut.
    /// </summary>
    public static StyledTextMeasure MeasureStyled(string fontPath, string text, Waddamburo.Formats.Text.TextStyle style, float scale,
        uint width, uint height)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        requireFont(fontPath);
        if (!compatible(StyledAbiVersion))
            throw new InvalidOperationException("The native text rasterizer ABI is incompatible.");
        return FontContexts.GetOrAdd(
            chain(fontPath),
            static path => new Lazy<NativeFontContext>(
                () => new NativeFontContext(path),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value.MeasureStyled(text, style, scale, width, height, null, out _);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TextCell
    {
        public int Offset;
        public float X, Y, Width, Height;
    }

    /// <summary>Margin (units) a text composition box is laid out with on every side, for glyphs reaching out.</summary>
    public const int CompositionMargin = 4;

    /// <summary>
    /// The supersampling a text composition box is laid out and drawn at (its size with the margin). Measuring for
    /// editing uses the same, or the line breaks can differ from what is drawn.
    /// </summary>
    public static int CompositionScale(int logicalWidth, int logicalHeight, Waddamburo.Formats.Text.TextStyle style, TextFontRun[]? fonts) =>
        (long)logicalWidth * logicalHeight <= 1024 * 1024 && style.Size <= 512 &&
        (fonts is null || fonts.All(run => run.SizeRatio * style.Size <= 512)) ? 2 : 1;

    /// <summary>
    /// The cells of a text composition box's text laid out exactly as it is drawn (its margin and supersampling), in
    /// the box's units from its content area's corner: what selection and caret placement must use.
    /// </summary>
    public static TextCell[] CompositionCells(string fontPath, string text, Waddamburo.Formats.Text.TextStyle style, int width, int height,
        TextFontRun[]? fonts, float layoutReach)
    {
        int w = width + 2 * CompositionMargin, h = height + 2 * CompositionMargin;
        var scale = CompositionScale(w, h, style, fonts);
        var cells = Cells(fontPath, text, style, (uint)(w * scale), (uint)(h * scale), fonts, layoutReach + CompositionMargin, scale);
        for (int i = 0; i < cells.Length; i++) { cells[i].X -= CompositionMargin; cells[i].Y -= CompositionMargin; }
        return cells;
    }

    /// <param name="fontPath">The font file.</param>
    /// <param name="text">The text, top to bottom.</param>
    /// <param name="style">Its look (size, layers, spacing).</param>
    /// <param name="width">The column's width in (supersampled) pixels.</param>
    /// <param name="height">The column's height in (supersampled) pixels.</param>
    /// <param name="fonts">Runs of the text in other fonts; null: one font.</param>
    /// <param name="layoutReach">How far the glyphs may reach past the box; null: the style's own.</param>
    /// <param name="scale">Laid out at this supersampling (width and height in its pixels); cells come back in units.</param>
    public static TextCell[] Cells(string fontPath, string text, Waddamburo.Formats.Text.TextStyle style, uint width, uint height, TextFontRun[]? fonts = null, float? layoutReach = null, int scale = 1)
    {
        if (!compatible(fonts is { Length: > 0 } ? 0x0001_000fu : layoutReach.HasValue ? 0x0001_000eu : 0x0001_000du)) throw new InvalidOperationException("Text editing requires native text ABI 1.13.");
        var context = FontContexts.GetOrAdd(chain(fontPath), static path => new Lazy<NativeFontContext>(() => new NativeFontContext(path))).Value;
        var cells = new TextCell[Math.Min(1025, text.Length + 1)];
        context.MeasureStyled(text, style, scale, width, height, cells, out int count, fonts, layoutReach);
        Array.Resize(ref cells, count);
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        int bytePosition = 0, charPosition = 0;
        foreach (ref var cell in cells.AsSpan())
        {
            int next = Math.Clamp(cell.Offset, bytePosition, bytes.Length);
            charPosition += System.Text.Encoding.UTF8.GetCharCount(bytes.AsSpan(bytePosition, next - bytePosition));
            bytePosition = next;
            cell.Offset = charPosition;
            (cell.X, cell.Y, cell.Width, cell.Height) = (cell.X / scale, cell.Y / scale, cell.Width / scale, cell.Height / scale);
        }
        return cells;
    }

    public static RgbaTextSurface Render(string fontPath, string text, uint width, uint height)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        requireFont(fontPath);
        if (!compatible(AbiVersion))
            throw new InvalidOperationException("The native text rasterizer ABI is incompatible.");

        var pixels = new byte[checked((int)((ulong)width * height * 4))];
        var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
        fixed (byte* destination = pixels)
        {
            var result = RenderVertical(chain(fontPath), text, width, height, destination, (ulong)pixels.Length, &error);
            if (result != 0)
                throw new InvalidOperationException(error.Message.Length == 0
                    ? $"Title rasterization failed with code {result}."
                    : error.Message);
        }
        return new RgbaTextSurface(width, height, pixels);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private unsafe struct NativeTextError
    {
        public uint StructSize;
        public int Code;
        public int NativeCode;
        public uint MessageLength;
        public fixed byte MessageBytes[256];

        public string Message
        {
            get
            {
                fixed (byte* bytes = MessageBytes)
                    return Marshal.PtrToStringUTF8((nint)bytes, checked((int)Math.Min(MessageLength, 255))) ?? string.Empty;
            }
        }
    }

    private sealed class NativeFontContext : IDisposable
    {
        private readonly NativeTextContextHandle _handle;
        private readonly object _sync = new();

        // Alternate faces belong to this context and share its lock across layout and paint.
        private readonly Dictionary<string, NativeFontContext> _alternateFonts = new();
        private NativeFontRun[]? fontRuns(TextFontRun[]? runs)
        {
            if (runs is not { Length: > 0 }) return null;
            var native = new NativeFontRun[runs.Length];
            for (int i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                native[i].Start = run.Start;
                native[i].SizeRatio = run.SizeRatio;
                if (run.FontPath is not { } path) continue;
                var key = chain(path);
                if (!_alternateFonts.TryGetValue(key, out var font))
                    _alternateFonts[key] = font = new NativeFontContext(key);
                native[i].Font = font._handle.DangerousGetHandle();
            }
            return native;
        }

        public NativeFontContext(string fontPath)
        {
            var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
            var handle = CreateContext(fontPath, &error);
            if (handle == 0)
                throw new InvalidOperationException(error.Message.Length == 0
                    ? "FreeType could not create a font context."
                    : error.Message);
            _handle = new NativeTextContextHandle(handle);
        }

        public RgbaTextSurface Render(
            string title,
            string? subtitle,
            SongTitleTextProfile profile,
            uint flags,
            uint outlineRgb,
            uint rasterScale,
            uint width,
            uint height)
        {
            var pixels = new byte[checked((int)((ulong)width * height * 4))];
            var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
            lock (_sync)
            {
                fixed (byte* destination = pixels)
                {
                    var result = RenderSongTitleWithContext(
                        _handle.DangerousGetHandle(),
                        title,
                        subtitle,
                        profile,
                        flags,
                        outlineRgb & 0x00ff_ffffU,
                        rasterScale,
                        width,
                        height,
                        destination,
                        (ulong)pixels.Length,
                        &error);
                    if (result != 0)
                        throw new InvalidOperationException(error.Message.Length == 0
                            ? $"Song title rasterization failed with code {result}."
                            : error.Message);
                }
            }
            return new RgbaTextSurface(width, height, pixels);
        }

        // buffer: drawn into when big enough (cleared first; the surface's Pixels then run past width x height x 4).
        public RgbaTextSurface RenderStyled(string text, Waddamburo.Formats.Text.TextStyle style, float scale, uint width, uint height, uint paintStart, uint paintEnd, float? layoutReach, uint paintLayer, TextFontRun[]? fonts, byte[]? buffer = null)
        {
            var length = checked((int)((ulong)width * height * 4));
            var pixels = buffer is not null && buffer.Length >= length ? buffer : new byte[length];
            if (pixels == buffer)
                Array.Clear(pixels, 0, length);
            var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
            var native = stackalloc NativeTextLayer[16];
            var nativeStyle = marshal(style, native);
            nativeStyle.PaintStart = paintStart;
            nativeStyle.PaintEnd = paintEnd;
            nativeStyle.UseLayoutReach = layoutReach.HasValue ? 1u : 0u;
            nativeStyle.LayoutReach = layoutReach.GetValueOrDefault();
            nativeStyle.PaintLayer = paintLayer;
            // Gradient stops (ABI 1.16; an older library draws top to bottom): 16 layers x 16 stops at most.
            var stops = stackalloc NativeTextStop[256];
            uint stopCount = 0;
            for (var l = 0; l < Math.Min(style.Layers.Length, 16); l++)
                if (!style.Layers[l].Stops.IsDefaultOrEmpty)
                    foreach (var stop in style.Layers[l].Stops.AsSpan()[..Math.Min(style.Layers[l].Stops.Length, 16)])
                        stops[stopCount++] = new NativeTextStop { Layer = (uint)l, At = stop.At, Rgba = stop.Rgba };
            nativeStyle.StopCount = stopCount;
            nativeStyle.Stops = stopCount > 0 ? stops : null;
            lock (_sync)
            fixed (NativeFontRun* metrics = fontRuns(fonts))
            {
                nativeStyle.FontRuns = metrics;
                nativeStyle.FontRunCount = (uint)(fonts?.Length ?? 0);
                fixed (byte* destination = pixels)
                {
                    var result = RenderStyledWithContext(_handle.DangerousGetHandle(), text, &nativeStyle, scale, width, height,
                        destination, (ulong)length, &error);
                    if (result != 0)
                        throw new InvalidOperationException(error.Message.Length == 0
                            ? $"Styled text rasterization failed with code {result}."
                            : error.Message);
                }
            }
            return new RgbaTextSurface(width, height, pixels);
        }

        public StyledTextMeasure MeasureStyled(string text, Waddamburo.Formats.Text.TextStyle style, float scale, uint width, uint height, TextCell[]? cells, out int count, TextFontRun[]? fonts = null, float? layoutReach = null)
        {
            var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
            var measure = new NativeTextMeasure { StructSize = (uint)Unsafe.SizeOf<NativeTextMeasure>() };
            var native = stackalloc NativeTextLayer[16];
            var nativeStyle = marshal(style, native);
            nativeStyle.UseLayoutReach = layoutReach.HasValue ? 1u : 0u;
            nativeStyle.LayoutReach = layoutReach.GetValueOrDefault();
            lock (_sync)
            fixed (NativeFontRun* metrics = fontRuns(fonts))
            fixed (TextCell* destination = cells)
            {
                nativeStyle.FontRuns = metrics;
                nativeStyle.FontRunCount = (uint)(fonts?.Length ?? 0);
                measure.Cells = destination;
                measure.Capacity = (uint)(cells?.Length ?? 0);
                var result = MeasureStyledWithContext(_handle.DangerousGetHandle(), text, &nativeStyle, scale, width, height, &measure, &error);
                if (result != 0)
                    throw new InvalidOperationException(error.Message.Length == 0
                        ? $"Styled text measuring failed with code {result}."
                        : error.Message);
            }
            count = (int)measure.Count;
            return new StyledTextMeasure(measure.Width, measure.Height, (int)measure.Lines, measure.FontPx, measure.Truncated != 0);
        }

        // The style as the native side reads it; its layers go in `native` (16 places).
        private static NativeTextStyle marshal(Waddamburo.Formats.Text.TextStyle style, NativeTextLayer* native)
        {
            var layers = style.Layers.IsDefaultOrEmpty ? [new Waddamburo.Formats.Text.TextLayer()] : style.Layers.AsSpan();
            for (var i = 0; i < Math.Min(layers.Length, 16); i++)
                native[i] = new NativeTextLayer
                {
                    Grow = layers[i].Grow, OffsetX = layers[i].OffsetX, OffsetY = layers[i].OffsetY, Blur = layers[i].Blur,
                    TopRgba = layers[i].Top, BottomRgba = layers[i].Bottom,
                    GradientAngle = layers[i].Angle, GradientFrom = layers[i].From, GradientTo = layers[i].To, GradientOver = layers[i].OverText ? 1U : 0U, Wrap = layers[i].Wrap ? 1U : 0U,
                };
            return new NativeTextStyle
            {
                StructSize = (uint)Unsafe.SizeOf<NativeTextStyle>(),
                FontPx = style.Size, LetterSpacing = style.LetterSpacing, LineHeight = style.LineHeight, Slant = style.Slant,
                Align = (uint)style.Align, VerticalAlign = (uint)style.VerticalAlign, Fit = (uint)style.Fit,
                Vertical = style.Vertical ? 1U : 0U, LayerCount = (uint)Math.Min(layers.Length, 16), Layers = native,
                MaxLines = (uint)Math.Max(0, style.MaxLines), MinFontPx = style.MinSize, CollapseSpace = style.Collapse ? 1U : 0U,
            };
        }

        public GlyphMasks RenderGlyph(int scalar, float fontPx, uint outlineRadius)
        {
            var error = new NativeTextError { StructSize = (uint)Unsafe.SizeOf<NativeTextError>() };
            var glyph = new NativeTextGlyph { StructSize = (uint)Unsafe.SizeOf<NativeTextGlyph>() };
            lock (_sync)
            {
                // First the size, then the masks.
                check(RenderGlyphWithContext(_handle.DangerousGetHandle(), (uint)scalar, fontPx, outlineRadius, &glyph,
                    null, null, 0, &error), error);
                var fill = new byte[checked((int)(glyph.Width * glyph.Height))];
                var outline = new byte[fill.Length];
                fixed (byte* fillMask = fill)
                fixed (byte* outlineMask = outline)
                    check(RenderGlyphWithContext(_handle.DangerousGetHandle(), (uint)scalar, fontPx, outlineRadius, &glyph,
                        fillMask, outlineMask, (ulong)fill.Length, &error), error);
                return new GlyphMasks((int)glyph.Width, (int)glyph.Height, glyph.Left, glyph.Top, glyph.Advance,
                    glyph.Ascender, glyph.Descender, fill, outline);
            }

            static void check(int result, NativeTextError error)
            {
                if (result != 0)
                    throw new InvalidOperationException(error.Message.Length == 0
                        ? $"Glyph rasterization failed with code {result}."
                        : error.Message);
            }
        }

        public void Dispose() => _handle.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextGlyph
    {
        public uint StructSize;
        public uint Width;
        public uint Height;
        public int Left;
        public int Top;
        public float Advance;
        public float Ascender;
        public float Descender;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextLayer
    {
        public float Grow;
        public float OffsetX;
        public float OffsetY;
        public float Blur;
        public uint TopRgba;
        public uint BottomRgba;
        public float GradientAngle;
        public float GradientFrom;
        public float GradientTo;
        public uint GradientOver;
        public uint Wrap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextStyle
    {
        public uint StructSize;
        public float FontPx;
        public float LetterSpacing;
        public float LineHeight;
        public float Slant;
        public uint Align;
        public uint VerticalAlign;
        public uint Fit;
        public uint Vertical;
        public uint LayerCount;
        public NativeTextLayer* Layers;
        public uint MaxLines;
        public float MinFontPx;
        public uint CollapseSpace;
        public uint PaintStart, PaintEnd, UseLayoutReach;
        public float LayoutReach;
        public uint PaintLayer, FontRunCount;
        public NativeFontRun* FontRuns;
        public uint StopCount;
        public NativeTextStop* Stops;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextStop
    {
        public uint Layer;
        public float At;
        public uint Rgba;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFontRun
    {
        public uint Start;
        public float SizeRatio;
        public nint Font;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextMeasure
    {
        public uint StructSize;
        public float Width;
        public float Height;
        public uint Lines;
        public float FontPx;
        public uint Truncated;
        public TextCell* Cells;
        public uint Capacity, Count;
    }

    private sealed class NativeTextContextHandle : SafeHandle
    {
        public NativeTextContextHandle(nint value) : base(nint.Zero, true) => SetHandle(value);

        public override bool IsInvalid => handle == 0;

        protected override bool ReleaseHandle()
        {
            DestroyContext(handle);
            return true;
        }
    }

    [LibraryImport("waddamburo_text", EntryPoint = "waddamburo_text_get_abi_version")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial uint GetAbiVersion();

    [LibraryImport(
        "waddamburo_text",
        EntryPoint = "waddamburo_text_context_create",
        StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint CreateContext(string fontPath, NativeTextError* error);

    [LibraryImport("waddamburo_text", EntryPoint = "waddamburo_text_context_destroy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void DestroyContext(nint context);

    [LibraryImport(
        "waddamburo_text",
        EntryPoint = "waddamburo_text_context_render_song_title_ex_rgba8",
        StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int RenderSongTitleWithContext(
        nint context,
        string title,
        string? subtitle,
        SongTitleTextProfile profile,
        uint flags,
        uint outlineRgb,
        uint rasterScale,
        uint width,
        uint height,
        byte* rgba8,
        ulong rgba8Capacity,
        NativeTextError* error);

    [LibraryImport(
        "waddamburo_text",
        EntryPoint = "waddamburo_text_context_measure_styled",
        StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int MeasureStyledWithContext(
        nint context,
        string text,
        NativeTextStyle* style,
        float scale,
        uint width,
        uint height,
        NativeTextMeasure* measure,
        NativeTextError* error);

    [LibraryImport(
        "waddamburo_text",
        EntryPoint = "waddamburo_text_context_render_styled_rgba8",
        StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int RenderStyledWithContext(
        nint context,
        string text,
        NativeTextStyle* style,
        float scale,
        uint width,
        uint height,
        byte* rgba8,
        ulong rgba8Capacity,
        NativeTextError* error);

    [LibraryImport("waddamburo_text", EntryPoint = "waddamburo_text_context_render_glyph")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int RenderGlyphWithContext(
        nint context,
        uint scalar,
        float fontPx,
        uint outlineRadius,
        NativeTextGlyph* glyph,
        byte* fill,
        byte* outline,
        ulong maskCapacity,
        NativeTextError* error);

    [LibraryImport(
        "waddamburo_text",
        EntryPoint = "waddamburo_text_render_vertical_rgba8",
        StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int RenderVertical(
        string fontPath,
        string text,
        uint width,
        uint height,
        byte* rgba8,
        ulong rgba8Capacity,
        NativeTextError* error);

}
