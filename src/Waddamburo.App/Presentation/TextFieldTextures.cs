using System.Buffers;
using System.Diagnostics;
using Waddamburo.Formats.Text;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Movies' dynamic text fields (song select's ranking names, our movies' scores and words), drawn by the native styled
/// text renderer in the field's style (<see cref="SkinText"/>: the skin's text.json and the field's own settings; the
/// game font with the field's size, alignment and colour when it has none) on first use. The least recently drawn go
/// once more than <see cref="Kept"/> are held (every score is a new text); all go when the skin's text changes.
/// </summary>
/// <remarks>Drawn on the frame that first shows it (a 7-digit bordered score: ~0.15 ms at 1x, ~1.3 ms at 3x), but a text in
/// a game's own letters (<see cref="GameGlyphs"/>: ~10 ms a title at 1x, ~40 ms at 2x) on a worker, shown once it is done.
/// ponytail: such a field is empty until then, a few frames; keep its previous text if one that changes in place blinks.</remarks>
internal sealed class TextFieldTextures : IDisposable
{
    private readonly LabelRenderer _labels = new();

    internal sealed class LabelRenderer
    {
        // Measure one cap and one ideograph, never the label itself. The settings id identifies
        // the authored style (including outlines). Neither the word nor its width belongs in the key.
        private readonly Dictionary<(string Font, int Settings, float Size, int Scale), int> _baselines = [];

        private static int referenceOffset(string font, TextStyle style, int scale, byte[]? buffer = null)
        {
            // Leave room for both glyphs even when the real field is narrow or wraps.
            var side = (int)Math.Ceiling((style.Size * 2 + style.Reach * 2 + 4) * scale);
            var width = side * 2;
            var sample = NativeVerticalTextRasterizer.RenderStyled(font, "H国", style, scale, (uint)width, (uint)side, buffer: buffer);
            var stride = width * 4;
            var pixels = sample.Pixels.AsSpan(0, stride * side);
            var first = 3;
            while (first < pixels.Length && pixels[first] == 0)
                first += 4;
            if (first >= pixels.Length)
                return 0;
            var last = pixels.Length - 1;
            while (pixels[last] == 0)
                last -= 4;
            return (side - 1 - last / stride - first / stride) / 2;
        }

        private static void shiftRows(Span<byte> pixels, int width, int rows)
        {
            if (rows == 0 || Math.Abs(rows) >= pixels.Length / (width * 4))
                return;
            var shift = rows * width * 4;
            if (shift > 0)
            {
                pixels[..^shift].CopyTo(pixels[shift..]);
                pixels[..shift].Clear();
            }
            else if (shift < 0)
            {
                pixels[(-shift)..].CopyTo(pixels);
                pixels[(pixels.Length + shift)..].Clear();
            }
        }

        public void Clear() => _baselines.Clear();

        private readonly Dictionary<int, (float[]? Fit, string? Font)> _gameFits = [];

        // A Nijiiro field's own "gameFit" setting (LumenMovieContent.placeNulmTexts): line, pitch and ink in font sizes,
        // the smallest size, and how far its box was moved for the ink of its full size; and its "gameFont", the game's own
        // font it is in (GameGlyphs). Null: not such a field. A font alone: one of our movies' fields on that frontend.
        public (float[]? Fit, string? Font) GameFit(int settings)
        {
            if (!_gameFits.TryGetValue(settings, out var fit))
            {
                if (LumenTextSurface.Settings(settings) is { } json && System.Text.Json.Nodes.JsonNode.Parse(json) is { } node
                    && node["gameFit"] is System.Text.Json.Nodes.JsonArray { Count: 5 } values)
                    fit = ([.. values.Select(static value => (float)value!)], (string?)node["gameFont"]);
                else if (settings != 0 && LumenTextSurface.Settings(settings) is { } own && System.Text.Json.Nodes.JsonNode.Parse(own)?["gameFont"] is { } name)
                    fit = (null, (string?)name);
                _gameFits[settings] = fit;
            }
            return fit;
        }

        /// <summary>How much the game shrinks a text, outline included, to fit its box: by the tighter side, both ways, but
        /// to no less than its font's smallest size (a text already below that comes out at it, as in the game).</summary>
        internal static float Shrink(float textWidth, float textHeight, float size, float outline, float boxWidth, float boxHeight, float smallest)
        {
            var fit = Math.Min(boxWidth / (textWidth + outline * 2), boxHeight / (textHeight + outline * 2));
            return fit >= 1 || fit <= 0 ? 1 : Math.Max(fit * size, smallest) / size;
        }

        /// <summary>Draws a text in our fonts (the game's own letters: GameGlyphs).</summary>
        public RgbaTextSurface Render(string path, string text, TextStyle style, int settings, int scale,
            uint width, uint height, byte[]? buffer = null)
        {
            var game = GameFit(settings);
            var offset = 0;
            if (!style.Vertical && style.VerticalAlign == TextAlign.Center)
            {
                var band = (path, settings, style.Size, scale);
                if (!_baselines.TryGetValue(band, out offset))
                    _baselines[band] = offset = referenceOffset(path, style, scale, buffer);
            }
            // (a field made for the game's letters, which lack one of this text's)
            float? reach = game is { Fit: null, Font: not null } && GameGlyphs.Current is not null && GameGlyphs.Wears(style) ? GameGlyphs.Room(style) - 1 : null;
            if (game.Fit is [var line, var pitch, var smallest, var ink, var moved] && !style.Vertical)
            {
                var margin = style.Reach > 0 ? style.Reach + 1 : 0;
                var natural = NativeVerticalTextRasterizer.MeasureStyled(path, text, style with { Fit = TextFit.Clip }, 1, width, height);
                var box = width / (float)scale - margin * 2;
                var shrink = Shrink(natural.Width, (line + pitch * text.Count(static c => c == '\n')) * style.Size, style.Size,
                    style.Reach, box, height / (float)scale - margin * 2, smallest);
                // The outline shrinks too, and keeps inside the box. A line too long even at the smallest size is cut
                // with an ellipsis, as Drumhead's, where the game lets it run out of its box. One only a little too long
                // is squeezed: the game's own labels do that (English "1 Songs" by 4%), and must not lose letters.
                // ponytail: a text of several lines is squeezed instead, since the ellipsis fit keeps only one.
                reach = style.Reach * (1 + shrink);
                var squeeze = box / ((natural.Width + style.Reach * 2) * shrink);
                offset = (int)MathF.Round(offset * shrink + (ink * style.Size * shrink - moved) * scale);
                style = style with
                {
                    // Clip: our font's line is taller than the game's brush line, and must not shrink it again.
                    Fit = squeeze > 0.99f ? TextFit.Clip : squeeze > 0.8f || text.Contains('\n') ? TextFit.Squeeze : TextFit.Ellipsis,
                    Size = style.Size * shrink,
                    LetterSpacing = style.LetterSpacing * shrink,
                    Layers = [.. style.Layers.Select(layer => layer with { Grow = layer.Grow * shrink })],
                };
            }
            var surface = NativeVerticalTextRasterizer.RenderStyled(path, text, style, scale, width, height, layoutReach: reach, buffer: buffer);
            shiftRows(surface.Pixels.AsSpan(0, checked((int)(width * height * 4))), (int)width, offset);
            return surface;
        }
    }

    private const int Kept = 256;
    // Texts waiting for the worker; more are asked for again by the next frame, if they are still shown.
    private const int MostDrawing = 8;
    private readonly SdlApplication application;
    private readonly string fontPath;
    private readonly bool asynchronous;
    private readonly Dictionary<(LumenNativeSurfaceKey Key, int Scale), Task<RgbaTextSurface?>> _drawing = [];
    // Texts the game's letters lack, drawn in our font.
    private readonly HashSet<LumenNativeSurfaceKey> _lacking = [];
    private readonly Dictionary<int, float> _margins = [];

    /// <remarks><paramref name="asynchronous"/>: the game's own letters are drawn on a worker; else, and in runs of a tick
    /// a frame, the frame waits for them.</remarks>
    public TextFieldTextures(SdlApplication application, string fontPath, bool asynchronous = true)
    {
        this.asynchronous = asynchronous;
        this.application = application;
        this.fontPath = fontPath;
        LumenTextSurface.Margin = margin;
        LumenTextSurface.Measure = measure;
    }

    private readonly Dictionary<LumenNativeSurfaceKey, (float, float, float, float)?> _measured = [];

    // Where a field's text comes out in its box: measured as Resolve draws it (same style, same surface), placed by the
    // style's alignment. ponytail: horizontal text only (a vertical one gets its whole box); cleared past 4096 texts.
    private (float Left, float Top, float Width, float Height)? measure(LumenNativeSurfaceKey key)
    {
        if (_version != TextVersion)
        {
            _margins.Clear();
            _measured.Clear();
            _version = TextVersion;
            release();
        }
        if (_measured.TryGetValue(key, out var known))
            return known;
        if (_measured.Count >= 4096)
            _measured.Clear();
        (float, float, float, float)? found = null;
        if (LumenTextSurface.TryParse(key, out var text, out var width, out var height, out var size, out var align, out var rgb, out var settings))
        {
            var grown = settings != 0 ? margin(settings) * 2 : 0;
            uint w = (uint)Math.Max(1, (int)MathF.Ceiling(width + grown)), h = (uint)Math.Max(1, (int)MathF.Ceiling(height + grown));
            var (style, font) = SkinText.Current.Resolve(LumenTextSurface.Settings(settings), size, align, rgb);
            try
            {
                if (GameGlyphs.Current is { } letters && _labels.GameFit(settings) is { Fit: null, Font: { } sheet } && GameGlyphs.Wears(style)
                    && letters.Measure(sheet, text, style, w, h) is var (wide, tall))
                    return _measured[key] = ((width - wide) * 0.5f * (int)style.Align, (height - tall) * 0.5f * (int)style.VerticalAlign, wide, tall);
                var laid = NativeVerticalTextRasterizer.MeasureStyled(font is not null && fontExists(font) ? font : fontPath, text, style, 1, w, h);
                found = style.Vertical ? (0, 0, width, height)
                    : ((width - laid.Width) * 0.5f * (int)style.Align, (height - laid.Height) * 0.5f * (int)style.VerticalAlign, laid.Width, laid.Height);
            }
            catch (Exception error) when (error is InvalidOperationException or FileNotFoundException or DllNotFoundException or EntryPointNotFoundException)
            {
                found = null;
            }
        }
        _measured[key] = found;
        return found;
    }

    // A styled field's quad grows by its style's reach (and a unit: the renderer's own pixel of room) on every side.
    private float margin(int settings)
    {
        if (_version != TextVersion)
        {
            _margins.Clear();
            _version = TextVersion;
            release();
        }
        if (!_margins.TryGetValue(settings, out var known))
        {
            var style = SkinText.Current.Resolve(LumenTextSurface.Settings(settings), 24, 'l', 0).Style;
            var letters = GameGlyphs.Current is not null && _labels.GameFit(settings) is { Fit: null, Font: not null } && GameGlyphs.Wears(style);
            _margins[settings] = known = letters ? GameGlyphs.Room(style) : style.Reach > 0 ? style.Reach + 1 : 0;
        }
        return known;
    }
    private readonly Dictionary<(LumenNativeSurfaceKey, int), (RenderTextureId Texture, long Used, uint Width, uint Height)> _uploaded = [];
    // A held text not drawn for this long is off screen: when the cache is full its texture takes a new text of its size
    // in place (a field's box gives its size, so a list's titles all match). Making and freeing a GPU texture per new
    // title cost the Switch ~3 ms a frame while scrolling (its driver maps a buffer each time).
    private const long ReuseAfterMs = 250;
    private int _version = TextVersion;

    // The skin's text settings, or the game's letters, changed: every text is drawn again.
    private static int TextVersion => SkinText.Version + GameGlyphs.Version;
    private bool _failed;
    private int _scale = 1, _lines;
    private byte[]? _scratch;

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        if (_version != TextVersion)
        {
            _margins.Clear();
            _version = TextVersion;
            release();
        }
        // The sharpest the window has asked for so far: resizing across a step (720, 1440 pixels tall) back and forth would
        // draw every text again at each crossing (a hitch of tens of milliseconds on a busy screen).
        // Times the interface size: a field it enlarges shows its letters that much bigger.
        // Another render resolution chosen starts over.
        if (_lines != application.RenderHeight)
            (_lines, _scale) = (application.RenderHeight, 1);
        _scale = Math.Max(_scale, Math.Clamp((int)MathF.Ceiling(application.DrawnHeight
            * Math.Max(1f, Waddamburo.Lumen.Rendering.LumenStage.UiScale) / 720f - 0.01f), 1, 3));
        var scale = _scale;
        if (_uploaded.TryGetValue((key, scale), out var kept))
        {
            _uploaded[(key, scale)] = kept with { Used = Environment.TickCount64 };
            return kept.Texture;
        }
        // Only a text not drawn yet is parsed (every field asks every frame).
        if (!LumenTextSurface.TryParse(key, out var text, out var width, out var height, out var size, out var align, out var rgb, out var settings))
            return null;
        var grown = settings != 0 ? margin(settings) * 2 : 0;
        uint w = (uint)Math.Max(1, (int)MathF.Ceiling(width + grown)) * (uint)scale, h = (uint)Math.Max(1, (int)MathF.Ceiling(height + grown)) * (uint)scale;
        var (style, font) = SkinText.Current.Resolve(LumenTextSurface.Settings(settings), size, align, rgb);
        if (GameGlyphs.Current is { } letters && !style.Vertical && !_lacking.Contains(key)
            && _labels.GameFit(settings) is { Font: { } sheet } game && (game.Fit is not null || GameGlyphs.Wears(style)))
        {
            var (least, down) = game.Fit is { } fit ? (fit[2], fit[4]) : (0, float.NaN);
            if (!_drawing.TryGetValue((key, scale), out var drawing))
            {
                takeDrawn();
                if (_drawing.Count >= MostDrawing)
                    return null;
                _drawing[(key, scale)] = drawing = draw(letters, sheet, text, style, least, down, scale, w, h);
            }
            if (!asynchronous || application.OneTickPerFrame)
                Task.WaitAny(drawing);
            if (!drawing.IsCompleted)
                return null;
            takeDrawn();
            if (_uploaded.TryGetValue((key, scale), out kept))
                return kept.Texture;
        }
        RgbaTextSurface surface;
        try
        {
            var path = font is not null && fontExists(font) ? font : fontPath;
            // Reuse the scratch buffer for both the reference and the label. The upload copies it.
            surface = _labels.Render(path, text, style, settings, scale, w, h, _scratch ??= new byte[1 << 20]);
        }
        catch (Exception error) when (error is InvalidOperationException or FileNotFoundException or DllNotFoundException or EntryPointNotFoundException)
        {
            if (!_failed)
                Console.Error.WriteLine($"Text fields not drawn: {error.Message}");
            _failed = true;
            return null;
        }
        straighten(surface);
        return upload((key, scale), surface);
    }

    // For the log of a player whose texts come late: how long they waited for the worker, and how long they took.
    private long _drawn, _late, _latest, _took, _longest, _free;

    private void note(long asked, long started)
    {
        var now = Stopwatch.GetTimestamp();
        var (late, took) = (started - Math.Max(asked, _free), now - started);
        (_drawn, _late, _took, _free) = (_drawn + 1, _late + late, _took + took, now);
        (_latest, _longest) = (Math.Max(_latest, late), Math.Max(_longest, took));
    }

    private void report()
    {
        static double ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        if (_drawn > 0)
            Console.WriteLine(FormattableString.Invariant($"Texts: {_drawn} drawn in the game's letters, {ms(_took / _drawn):F1} ms each (longest {ms(_longest):F0}), started {ms(_late / _drawn):F1} ms late (longest {ms(_latest):F0})."));
    }

    private Task<RgbaTextSurface?> draw(GameGlyphs letters, string sheet, string text, TextStyle style, float least, float down, int scale, uint w, uint h)
    {
        var asked = Stopwatch.GetTimestamp();
        return GameGlyphs.Worker.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            // Pooled: a title's pixels are over a megabyte at 2x, and new ones per title made the collector stop the game.
            var buffer = ArrayPool<byte>.Shared.Rent(checked((int)(w * h * 4)));
            if (letters.Render(sheet, text, style, least, down, scale, w, h, buffer) is { } surface)
            {
                note(asked, started);
                return surface;
            }
            ArrayPool<byte>.Shared.Return(buffer);
            return (RgbaTextSurface?)null;
        });
    }

    // What the worker has finished goes to the GPU, still shown or not (scrolled past, it may come back).
    private void takeDrawn()
    {
        foreach (var (id, drawing) in _drawing)
        {
            if (!drawing.IsCompleted)
                continue;
            _drawing.Remove(id);
            if (drawing is { IsCompletedSuccessfully: true, Result: { } surface })
            {
                upload(id, surface);
                ArrayPool<byte>.Shared.Return(surface.Pixels);
                continue;
            }
            if (drawing.Exception is { } error && !_failed)
            {
                Console.Error.WriteLine($"Text fields not drawn in the game's letters: {error.InnerException?.Message}");
                _failed = true;
            }
            _lacking.Add(id.Key);
        }
    }

    // The renderers' output is premultiplied; textures are straight alpha.
    // (optimised from the first call: a list scrolls through its titles before the runtime would get to it)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static void straighten(RgbaTextSurface surface)
    {
        var pixels = surface.Pixels.AsSpan(0, checked((int)(surface.Width * surface.Height * 4)));
        // A text's texture is mostly empty: clear runs are skipped whole (on a phone this pass took longer than the drawing).
        var colours = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        for (var at = NextInk(colours, 0); at < colours.Length; at = NextInk(colours, at + 1))
        {
            var i = at * 4;
            if (pixels[i + 3] is not (> 0 and < 255 and var alpha))
                continue;
            for (var c = 0; c < 3; c++)
                pixels[i + c] = (byte)Math.Min(255, pixels[i + c] * 255 / alpha);
        }
        Spread(pixels, checked((int)surface.Width));
    }

    private RenderTextureId upload((LumenNativeSurfaceKey, int) id, RgbaTextSurface surface)
    {
        var pixels = surface.Pixels.AsSpan(0, checked((int)(surface.Width * surface.Height * 4)));
        var now = Environment.TickCount64;
        RenderTextureId texture;
        if (_uploaded.Count >= Kept)
        {
            var (sw, sh) = (surface.Width, surface.Height);
            KeyValuePair<(LumenNativeSurfaceKey, int), (RenderTextureId Texture, long Used, uint Width, uint Height)>? same = null;
            foreach (var pair in _uploaded)
                if (pair.Value.Width == sw && pair.Value.Height == sh && now - pair.Value.Used >= ReuseAfterMs
                    && (same is null || pair.Value.Used < same.Value.Value.Used))
                    same = pair;
            if (same is { } found)
            {
                var (sameKey, (sameTexture, _, _, _)) = found;
                _uploaded.Remove(sameKey);
                texture = sameTexture;
                application.UpdateRgba8(texture, sw, sh, pixels);
                _uploaded[id] = (texture, now, sw, sh);
                return texture;
            }
            var oldest = _uploaded.MinBy(static pair => pair.Value.Used);
            application.ReleaseTexture(oldest.Value.Texture);
            _uploaded.Remove(oldest.Key);
        }
        texture = application.UploadRgba8(surface.Width, surface.Height, pixels);
        _uploaded[id] = (texture, now, surface.Width, surface.Height);
        return texture;
    }

    /// <summary>The first pixel from <paramref name="from"/> on that is not all zero; the length when none is.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static int NextInk(ReadOnlySpan<uint> colours, int from) =>
        colours[from..].IndexOfAnyExcept(0u) is >= 0 and var skip ? from + skip : colours.Length;

    /// <summary>
    /// Clear pixels up to <paramref name="reach"/> from a shape take its colour (and stay clear): a texture drawn between
    /// screen pixels mixes them in, and black ones drew a thin dark line around a white outline. Straight RGBA.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal static void Spread(Span<byte> pixels, int width, int reach = 1)
    {
        var colours = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        var height = colours.Length / width;
        List<int> edge = [], next = [];
        for (var at = NextInk(colours, 0); at < colours.Length; at = NextInk(colours, at + 1))
            if (colours[at] >> 24 != 0 && besideClear(colours, at))
                edge.Add(at);
        var taken = ArrayPool<bool>.Shared.Rent(colours.Length);
        taken.AsSpan(0, colours.Length).Clear();
        for (; reach > 0; reach--)
        {
            foreach (var at in edge)
                for (var y = Math.Max(0, at / width - 1); y <= Math.Min(height - 1, at / width + 1); y++)
                    for (var x = Math.Max(0, at % width - 1); x <= Math.Min(width - 1, at % width + 1); x++)
                        if (y * width + x is var beside && colours[beside] >> 24 == 0 && !taken[beside])
                        {
                            colours[beside] = colours[at] & 0xffffff;
                            taken[beside] = true;
                            next.Add(beside);
                        }
            (edge, next) = (next, edge);
            next.Clear();
        }
        ArrayPool<bool>.Shared.Return(taken);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        bool besideClear(Span<uint> all, int at)
        {
            if (at % width is var column && column > 0 && column < width - 1 && at >= width && at < all.Length - width)
            {
                Span<uint> above = all.Slice(at - width - 1, 3), here = all.Slice(at - 1, 3), below = all.Slice(at + width - 1, 3);
                const uint Low = 0xffffff;
                return above[0] <= Low || above[1] <= Low || above[2] <= Low || here[0] <= Low || here[2] <= Low
                    || below[0] <= Low || below[1] <= Low || below[2] <= Low;
            }
            for (var y = Math.Max(0, at / width - 1); y <= Math.Min(height - 1, at / width + 1); y++)
                for (var x = Math.Max(0, at % width - 1); x <= Math.Min(width - 1, at % width + 1); x++)
                    if (all[y * width + x] >> 24 == 0)
                        return true;
            return false;
        }
    }

    public void Dispose()
    {
        report();
        GameGlyphs.End();
        release();
        if (LumenTextSurface.Margin == margin)
            LumenTextSurface.Margin = null;
        if (LumenTextSurface.Measure == measure)
            LumenTextSurface.Measure = null;
    }

    private void release()
    {
        foreach (var (texture, _, _, _) in _uploaded.Values)
            application.ReleaseTexture(texture);
        _uploaded.Clear();
        _drawing.Clear(); // drawn for nothing: another text version
        _lacking.Clear();
        _labels.Clear();
    }

    // A stat on the Switch's SD card costs milliseconds: each font path is checked once.
    // ponytail: a font added while the game runs is seen after a restart.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> s_fontExists = new();

    private static bool fontExists(string path) => s_fontExists.GetOrAdd(path, File.Exists);
}
