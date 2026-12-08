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
/// <remarks>ponytail: drawn on the frame that first shows it (a 7-digit bordered score: ~0.15 ms at 1x, ~1.3 ms at 3x);
/// a worker with the previous text kept on screen, as the song titles do, if a busy screen drops frames.</remarks>
internal sealed class TextFieldTextures : IDisposable
{
    private const int Kept = 256;
    private readonly SdlApplication application;
    private readonly string fontPath;
    private readonly Dictionary<int, float> _margins = [];

    public TextFieldTextures(SdlApplication application, string fontPath)
    {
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
        if (_version != SkinText.Version)
        {
            _margins.Clear();
            _measured.Clear();
            _version = SkinText.Version;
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
        if (_version != SkinText.Version)
        {
            _margins.Clear();
            _version = SkinText.Version;
            release();
        }
        if (!_margins.TryGetValue(settings, out var known))
            _margins[settings] = known = SkinText.Current.Resolve(LumenTextSurface.Settings(settings), 24, 'l', 0).Style.Reach is > 0 and var reach
                ? reach + 1 : 0;
        return known;
    }
    private readonly Dictionary<(LumenNativeSurfaceKey, int), (RenderTextureId Texture, long Used, uint Width, uint Height)> _uploaded = [];
    // A held text not drawn for this long is off screen: when the cache is full its texture takes a new text of its size
    // in place (a field's box gives its size, so a list's titles all match). Making and freeing a GPU texture per new
    // title cost the Switch ~3 ms a frame while scrolling (its driver maps a buffer each time).
    private const long ReuseAfterMs = 250;
    private int _version = SkinText.Version;
    private bool _failed;
    private int _scale = 1;
    private byte[]? _scratch;

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        if (_version != SkinText.Version)
        {
            _margins.Clear();
            _version = SkinText.Version;
            release();
        }
        // The sharpest the window has asked for so far: resizing across a step (720, 1440 pixels tall) back and forth would
        // draw every text again at each crossing (a hitch of tens of milliseconds on a busy screen).
        // Times the interface size: a field it enlarges shows its letters that much bigger.
        _scale = Math.Max(_scale, Math.Clamp((int)MathF.Ceiling(application.GetPixelSize().Height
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
        RgbaTextSurface surface;
        try
        {
            // Into one buffer kept for all (the upload copies it): a title's ~150 KB would otherwise be a large object each.
            surface = NativeVerticalTextRasterizer.RenderStyled(font is not null && fontExists(font) ? font : fontPath, text, style, scale, w, h,
                buffer: _scratch ??= new byte[1 << 20]);
        }
        catch (Exception error) when (error is InvalidOperationException or FileNotFoundException or DllNotFoundException or EntryPointNotFoundException)
        {
            if (!_failed)
                Console.Error.WriteLine($"Text fields not drawn: {error.Message}");
            _failed = true;
            return null;
        }
        // The renderer's output is premultiplied; textures are straight alpha.
        var pixels = surface.Pixels.AsSpan(0, checked((int)(surface.Width * surface.Height * 4)));
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] is > 0 and < 255 and var alpha)
                for (var c = 0; c < 3; c++)
                    pixels[i + c] = (byte)Math.Min(255, pixels[i + c] * 255 / alpha);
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
                _uploaded[(key, scale)] = (texture, now, sw, sh);
                return texture;
            }
            var oldest = _uploaded.MinBy(static pair => pair.Value.Used);
            application.ReleaseTexture(oldest.Value.Texture);
            _uploaded.Remove(oldest.Key);
        }
        texture = application.UploadRgba8(surface.Width, surface.Height, pixels);
        _uploaded[(key, scale)] = (texture, now, surface.Width, surface.Height);
        return texture;
    }

    public void Dispose()
    {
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
    }

    // A stat on the Switch's SD card costs milliseconds: each font path is checked once.
    // ponytail: a font added while the game runs is seen after a restart.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> s_fontExists = new();

    private static bool fontExists(string path) => s_fontExists.GetOrAdd(path, File.Exists);
}
