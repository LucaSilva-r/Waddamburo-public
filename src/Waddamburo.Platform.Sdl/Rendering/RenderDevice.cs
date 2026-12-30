using System.Runtime.InteropServices;
using Bgfx;
using ImGuiNET;
using SDL;
using static SDL.SDL3;

namespace Waddamburo.Platform.Sdl.Rendering;

public readonly record struct RgbaTextureUpload(uint Width, uint Height, ReadOnlyMemory<byte> Pixels);

/// <summary>Owns bgfx resources and frame submission for one window.</summary>
internal sealed unsafe partial class RenderDevice : IDisposable
{
    // Prepasses (the Don targets) own views 0..ClearView-1 and run first; bgfx executes views in id order.
    internal const ushort ClearView = 16;
    private const ushort MainView = 17;
    private const ushort PresentView = 18; // the stage drawn at RenderHeight, scaled into the window
    private const ushort ImGuiView = 19; // the effects editor's panels, over the whole window

    private readonly SDL_Window* _window;
    private readonly Dictionary<uint, bgfx.TextureHandle> _textures = [];
    // Upscaled copies drawn in place of their originals (same id).
    private readonly Dictionary<uint, bgfx.TextureHandle> _replacements = [];
    private readonly HashSet<uint> _borrowedTextures = [];
    private readonly HashSet<uint> _drawnBorrowed = [];

    /// <summary>The frame being presented draws this prepass texture.</summary>
    internal bool Draws(RenderTextureId texture) => _drawnBorrowed.Contains(texture.Value);
    private readonly List<IGpuRenderPrepass> _prepasses = [];
    private readonly bgfx.ProgramHandle _quadProgram;
    private readonly bgfx.ProgramHandle _maskProgram;
    private readonly bgfx.ProgramHandle _lumaProgram;
    private readonly bgfx.UniformHandle _lumaUniform;
    private readonly SkinShaderCache _skinShaders = new();
    private readonly bgfx.UniformHandle _skinTimeUniform;
    private readonly bgfx.UniformHandle _skinParam0Uniform;
    private readonly bgfx.UniformHandle _skinParam1Uniform;
    private readonly bgfx.UniformHandle _skinUvRectUniform;
    private readonly bgfx.UniformHandle _skinAudioUniform;
    private System.Numerics.Vector4 _skinAudio;
    private readonly bgfx.UniformHandle _audioSampler;
    private readonly bgfx.TextureHandle _audioTexture;
    private readonly long _startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
    private long _lastFrameTimestamp;
    private System.Numerics.Vector4 _skinTime;
    // The frosted backdrop: its own program (absent where its shader isn't packaged) and quarter-size targets.
    private readonly bgfx.ProgramHandle? _blurProgram;
    private readonly bgfx.UniformHandle _blurUniform;
    private Backdrop? _backdrop;
    private const ushort BackdropView = 11; // 11 draws the scene small, 12-15 blur it (the Don prepasses use 0-3)
    private readonly bgfx.UniformHandle _textureSampler;
    private bgfx.VertexLayout _layout;
    private uint _width;
    private uint _height;
    private uint _resetFlags = BgfxSupport.ResetFlags;
    private byte _frameLatency = BgfxSupport.MaxFrameLatency;
    private uint _nextTextureId = 1;
    private bool _disposed;

    public RenderDevice(SDL_Window* window, uint width, uint height)
    {
        _window = window;
        _width = width;
        _height = height;
        _quadProgram = BgfxSupport.LoadProgram("vs_quad", "fs_quad");
        _maskProgram = BgfxSupport.LoadProgram("vs_quad", "fs_mask");
        _lumaProgram = BgfxSupport.LoadProgram("vs_quad", "fs_luma");
        _lumaUniform = bgfx.create_uniform("u_luma", bgfx.UniformType.Vec4, 1);
        _skinTimeUniform = bgfx.create_uniform("u_skin_time", bgfx.UniformType.Vec4, 1);
        _skinParam0Uniform = bgfx.create_uniform("u_skin_param0", bgfx.UniformType.Vec4, 1);
        _skinParam1Uniform = bgfx.create_uniform("u_skin_param1", bgfx.UniformType.Vec4, 1);
        _skinUvRectUniform = bgfx.create_uniform("u_skin_uv_rect", bgfx.UniformType.Vec4, 1);
        _skinAudioUniform = bgfx.create_uniform("u_skin_audio", bgfx.UniformType.Vec4, 1);
        _audioSampler = bgfx.create_uniform("s_audio", bgfx.UniformType.Sampler, 1);
        _audioTexture = createInitialAudioTexture();
        _lastFrameTimestamp = _startTimestamp;
        _textureSampler = bgfx.create_uniform("s_texture", bgfx.UniformType.Sampler, 1);
        _blurUniform = bgfx.create_uniform("u_blur", bgfx.UniformType.Vec4, 1);
        try
        {
            _blurProgram = BgfxSupport.LoadProgram("vs_quad", "fs_blur");
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"Warning RENDER_BLUR: no frosted backdrop ({exception.Message}).");
        }
        fixed (bgfx.VertexLayout* layout = &_layout)
        {
            bgfx.vertex_layout_begin(layout, bgfx.RendererType.Noop);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Position, 2, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.TexCoord0, 2, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Color0, 4, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Color1, 4, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_end(layout);
        }
        bgfx.set_view_mode(MainView, bgfx.ViewMode.Sequential);
    }

    // atlas: may share an atlas page (never drawn tiled, never updated in place).
    public RenderTextureId UploadRgba8(uint width, uint height, ReadOnlySpan<byte> pixels, bool atlas = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        if ((ulong)pixels.Length != checked((ulong)width * height * 4))
            throw new ArgumentException("RGBA8 data must contain exactly width * height * 4 bytes.", nameof(pixels));
        if (atlas && tryAtlasRgba8(width, height, pixels) is { } atlased)
        {
            setCells(atlased, TextureCells.FromRgba8(pixels, (int)width, (int)height));
            return atlased;
        }
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, BgfxSupport.CreateRgba8(width, height, pixels));
        setCells(id, TextureCells.FromRgba8(pixels, (int)width, (int)height));
        return id;
    }

    public RenderTextureId[] UploadRgba8Batch(IReadOnlyList<RgbaTextureUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        var ids = new RenderTextureId[uploads.Count];
        for (var index = 0; index < ids.Length; index++)
            ids[index] = UploadRgba8(uploads[index].Width, uploads[index].Height, uploads[index].Pixels.Span);
        return ids;
    }

    /// <summary>Replaces the pixels of an owned texture of the same size (streamed video frames).</summary>
    public void UpdateRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_borrowedTextures.Contains(id.Value) || _atlased.ContainsKey(id.Value) || !_textures.TryGetValue(id.Value, out var texture))
            throw new ArgumentException($"Texture {id.Value} is not an owned standalone texture.", nameof(id));
        if ((ulong)pixels.Length != checked((ulong)width * height * 4))
            throw new ArgumentException("RGBA8 data must contain exactly width * height * 4 bytes.", nameof(pixels));
        _cells.Remove(id.Value);
        bgfx.update_texture_2d(texture, 0, 0, 0, 0, (ushort)width, (ushort)height, BgfxSupport.Copy(pixels), ushort.MaxValue);
    }

    /// <summary>
    /// Swaps an owned texture for new pixels of any size under the same id (UVs are normalised, so
    /// an upscaled copy drops in); false when the texture is gone. When <paramref name="keepOriginal"/> is true
    /// (the upscaler), the original stays for <see cref="ShowReplacements"/> off; when false (SVG sharpening),
    /// the old GPU texture is destroyed immediately.
    /// </summary>
    public bool TryReplaceRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels, bool keepOriginal = true)
    {
        if ((ulong)pixels.Length != checked((ulong)width * height * 4))
            throw new ArgumentException("RGBA8 data must contain exactly width * height * 4 bytes.", nameof(pixels));
        if (!replaceable(id))
            return false;
        var created = BgfxSupport.CreateRgba8(width, height, pixels);
        if (!keepOriginal && !_atlased.ContainsKey(id.Value))
        {
            bgfx.destroy_texture(_textures[id.Value]);
            _textures[id.Value] = created;
            _cells.Remove(id.Value);
            if (_replacements.Remove(id.Value, out var previous))
                bgfx.destroy_texture(previous);
        }
        else
            replace(id, created);
        return true;
    }

    /// <summary>As <see cref="TryReplaceRgba8"/> with BC7 blocks.</summary>
    public bool TryReplaceBc7(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> blocks)
    {
        checkBc7(width, height, blocks);
        if (!replaceable(id))
            return false;
        replace(id, BgfxSupport.CreateBc7(width, height, blocks));
        return true;
    }

    private bool replaceable(RenderTextureId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return !_borrowedTextures.Contains(id.Value) && _textures.ContainsKey(id.Value);
    }

    private void replace(RenderTextureId id, bgfx.TextureHandle texture)
    {
        if (_replacements.Remove(id.Value, out var previous))
            bgfx.destroy_texture(previous);
        _replacements[id.Value] = texture;
    }

    /// <summary>Whether BC7 textures can be drawn (natively, or decoded by bgfx).</summary>
    public bool SupportsBc7 { get; } = BgfxSupport.SupportsBc7();

    /// <summary>A frame's backdrop can be drawn frosted (<see cref="RenderFrame.BlurredQuads"/>).</summary>
    public bool BlursBackdrop => _blurProgram is not null;

    /// <remarks>opacity: what its blocks show (Bc7Opacity.Map); empty: worked out here, tens of milliseconds on a slow device.</remarks>
    public RenderTextureId UploadBc7(uint width, uint height, ReadOnlySpan<byte> blocks, ReadOnlySpan<byte> opacity = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        checkBc7(width, height, blocks);
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, BgfxSupport.CreateBc7(width, height, blocks));
        setCells(id, opacity.IsEmpty ? TextureCells.FromBlocks(TextureBlockFormat.Bc7, blocks, (int)width, (int)height)
            : TextureCells.FromOpacity(opacity, (int)width, (int)height));
        return id;
    }

    /// <summary>The block formats drawn natively (BC1, BC3 and BC7 on every desktop GPU).</summary>
    public bool Supports(TextureBlockFormat format)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return BgfxSupport.Supports(format);
    }

    /// <summary>A BC1 (8 bytes per 4x4 block) or BC3/BC7 (16) texture, sizes multiples of 4.</summary>
    public RenderTextureId UploadBlocks(TextureBlockFormat format, uint width, uint height, ReadOnlySpan<byte> blocks, bool atlas = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width == 0 || height == 0 || width % 4 != 0 || height % 4 != 0
            || (ulong)blocks.Length != (ulong)width / 4 * (height / 4) * (format == TextureBlockFormat.Bc1 ? 8u : 16u))
            throw new ArgumentException($"{format} textures need sizes that are multiples of 4 and whole blocks.", nameof(blocks));
        if (atlas && tryAtlasBlocks(format, width, height, blocks) is { } atlased)
        {
            setCells(atlased, TextureCells.FromBlocks(format, blocks, (int)width, (int)height));
            return atlased;
        }
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, BgfxSupport.CreateBlocks(format, width, height, blocks));
        setCells(id, TextureCells.FromBlocks(format, blocks, (int)width, (int)height));
        return id;
    }

    /// <summary>ASTC 4x4 blocks (sizes multiples of 4, 16 bytes each) with their opacity map, two bits per block.</summary>
    public RenderTextureId UploadAstc(uint width, uint height, ReadOnlySpan<byte> blocks, ReadOnlySpan<byte> opacity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        checkBc7(width, height, blocks); // the same layout
        if ((ulong)opacity.Length != ((ulong)width / 4 * (height / 4) + 3) / 4)
            throw new ArgumentException("ASTC textures need two bits of opacity per block.", nameof(opacity));
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, BgfxSupport.CreateBlocks(TextureBlockFormat.Astc, width, height, blocks));
        setCells(id, TextureCells.FromOpacity(opacity, (int)width, (int)height));
        return id;
    }

    private static void checkBc7(uint width, uint height, ReadOnlySpan<byte> blocks)
    {
        if (width == 0 || height == 0 || width % 4 != 0 || height % 4 != 0 || (ulong)blocks.Length != (ulong)width * height)
            throw new ArgumentException("BC7 textures need sizes that are multiples of 4 and one byte per pixel.", nameof(blocks));
    }

    /// <summary>Draw replaced textures (true) or their originals.</summary>
    public bool ShowReplacements { get; set; } = true;

    private bgfx.TextureHandle drawn(uint id) =>
        ShowReplacements && _replacements.TryGetValue(id, out var replacement) ? replacement : _textures[id];

    /// <summary>Textures alive here, upscaled copies included (what <see cref="ReleaseTexture"/> has not taken).</summary>
    public int TextureCount => gpuTextureCount;

    public void ReleaseTexture(RenderTextureId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_borrowedTextures.Contains(id.Value))
            throw new ArgumentException($"Texture {id.Value} is owned by a render prepass.", nameof(id));
        if (!_textures.Remove(id.Value, out var texture))
            throw new ArgumentException($"Texture {id.Value} is not owned by this render device.", nameof(id));
        _cells.Remove(id.Value);
        _sharpArt.Remove(id.Value);
        if (_atlased.Remove(id.Value, out var entry))
            releaseAtlased(entry);
        else
            bgfx.destroy_texture(texture);
        if (_replacements.Remove(id.Value, out var replacement))
            bgfx.destroy_texture(replacement);
    }

    internal RenderTextureId RegisterBorrowedTexture(bgfx.TextureHandle texture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, texture);
        _borrowedTextures.Add(id.Value);
        return id;
    }

    /// <summary>Points a borrowed id at a new texture, so frames built earlier stay valid.</summary>
    internal void ReplaceBorrowedTexture(RenderTextureId id, bgfx.TextureHandle texture)
    {
        if (!_borrowedTextures.Contains(id.Value))
            throw new ArgumentException($"Texture {id.Value} is not borrowed by this render device.", nameof(id));
        _textures[id.Value] = texture;
    }

    // What of a texture shows (TextureCells), and the part of a borrowed one its prepass drew.
    private readonly Dictionary<uint, TextureCells> _cells = [];
    private readonly Dictionary<uint, RenderRectangle> _regions = [];
    private readonly QuadTrimmer _trimmer = new();
    private Func<uint, TextureCells?>? _cellsOf;
    private Func<uint, RenderRectangle?>? _regionOf;

    /// <summary>Quads and Don-chan's targets drawn without their invisible pixels (WADDAMBURO_NO_TRIM=1: whole).</summary>
    internal static bool Trims { get; private set; } = Environment.GetEnvironmentVariable("WADDAMBURO_NO_TRIM") != "1";

    // WADDAMBURO_TRIM_CHECK=1: every captured frame is drawn again whole, and any pixel that differs reported.
    private static readonly bool s_trimCheck = Environment.GetEnvironmentVariable("WADDAMBURO_TRIM_CHECK") == "1";

    private void checkTrim(RenderFrame frame, RenderCapture trimmed)
    {
        Trims = false;
        var whole = Present(frame, capture: true)!;
        Trims = true;
        var (a, b) = (trimmed.Rgba8, whole.Rgba8);
        var (different, most, first) = (0, 0, -1);
        for (var index = 0; index < a.Length; index++)
            if (Math.Abs(a[index] - b[index]) is var by and > 0)
            {
                (different, most) = (different + 1, Math.Max(most, by));
                if (first < 0 && by > 2) first = index / 4;
            }
        Console.Error.WriteLine($"Trim check: {different} of {a.Length} values differ, by at most {most}"
            + (first < 0 ? "." : $"; first past 2 at {first % trimmed.Width},{first / trimmed.Width}."));
    }

    private void setCells(RenderTextureId id, TextureCells? cells)
    {
        if (cells is not null)
            _cells[id.Value] = cells;
    }

    // An upscaled copy may show a little past the original's edges: drawn whole.
    private TextureCells? cellsOf(uint id) => ShowReplacements && _replacements.ContainsKey(id) ? null : _cells.GetValueOrDefault(id);

    private RenderRectangle? regionOf(uint id) => _regions.TryGetValue(id, out var region) ? region : null;

    /// <summary>The part of a borrowed texture (0..1) that holds a picture; the rest of it is clear and not drawn.</summary>
    internal void SetBorrowedRegion(RenderTextureId id, RenderRectangle region) => _regions[id.Value] = region;

    internal void UnregisterBorrowedTexture(RenderTextureId id)
    {
        _regions.Remove(id.Value);
        if (!_borrowedTextures.Remove(id.Value) || !_textures.Remove(id.Value))
            throw new ArgumentException($"Texture {id.Value} is not borrowed by this render device.", nameof(id));
    }

    internal void AddPrepass(IGpuRenderPrepass prepass) => _prepasses.Add(prepass ?? throw new ArgumentNullException(nameof(prepass)));

    internal void RemovePrepass(IGpuRenderPrepass prepass)
    {
        if (!_prepasses.Remove(prepass))
            throw new ArgumentException("Render prepass is not registered.", nameof(prepass));
    }

    /// <summary>
    /// Without blocking, whether the next <see cref="Present"/> can start: false while the render
    /// thread still presents the previous frame (vsync), so the caller can keep polling input.
    /// </summary>
    public bool TryAcquireSwapchain()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return BgfxSupport.RenderThreadReady;
    }

    internal ImGuiLayer? ImGuiLayer { get; set; }

    public RenderViewport StageViewport { get; private set; }

    private bool _surfaceLost;

    /// <summary>The window's surface was destroyed and made again (Android, back from the background): the next
    /// frame resets bgfx onto the new one.</summary>
    public void SurfaceLost() => _surfaceLost = true;

    public RenderRectangle? StageRegion { get; set; }

    /// <summary>
    /// With <see cref="StageRegion"/>: where the stage goes (normalized window coordinates, may reach past the region),
    /// the whole region drawn as a canvas around it (the layout editor shows what lies outside the stage).
    /// </summary>
    public RenderRectangle? StageBox { get; set; }

    // The stage's place inside the main view (offset, then scale, in view units): identity but for a StageBox.
    private (float X, float Y, float Width, float Height) _map = (0, 0, 1, 1);

    // Draws submitted and frames presented: a line at exit (the atlas's measure).
    private long _drawsSubmitted, _framesPresented;

    /// <summary>Sets the ordered skin directories searched for compiled custom fragment shaders.</summary>
    public void SetSkinShaderRoots(IReadOnlyList<string> roots) => _skinShaders.SetSearchRoots(roots);

    /// <summary>Drops all cached custom skin shader programs so updated <c>.bin</c> files are loaded next frame.</summary>
    public void InvalidateSkinShaders() => _skinShaders.Invalidate();

    /// <summary>
    /// Uploads the 256×2 R8 audio texture (<c>s_audio</c>: row 0 spectrum, row 1 waveform) and the
    /// <c>u_skin_audio</c> levels (bass, mid, high, energy) for skin shaders.
    /// </summary>
    public void UpdateAudio(ReadOnlySpan<byte> r8, System.Numerics.Vector4 levels)
    {
        if (_disposed)
            return;
        const int w = Media.AudioSpectrum.TextureWidth;
        const int h = Media.AudioSpectrum.TextureHeight;
        if (r8.Length < w * h)
            throw new ArgumentException($"Expected at least {w * h} bytes for s_audio.", nameof(r8));
        _skinAudio = levels;
        bgfx.update_texture_2d(_audioTexture, 0, 0, 0, 0, w, h, BgfxSupport.Copy(r8[..(w * h)]), ushort.MaxValue);
    }

    private static bgfx.TextureHandle createInitialAudioTexture()
    {
        const int w = Media.AudioSpectrum.TextureWidth;
        const int h = Media.AudioSpectrum.TextureHeight;
        var pixels = new byte[w * h];
        pixels.AsSpan(w).Fill(128); // row 0 silent spectrum (0), row 1 centred waveform (0.5)
        var texture = bgfx.create_texture_2d(w, h, false, 1, bgfx.TextureFormat.R8, 0, null, 0);
        if (!texture.Valid)
            throw new InvalidOperationException("bgfx could not create the s_audio texture.");
        bgfx.update_texture_2d(texture, 0, 0, 0, 0, w, h, BgfxSupport.Copy(pixels), ushort.MaxValue);
        return texture;
    }

    /// <summary>A skin shader drew in the last presented frame (the audio texture is only fed while one does).</summary>
    public bool SkinShadersDrawn { get; private set; }

    public RenderCapture? Present(RenderFrame frame, bool capture = false)
    {
        _framesPresented++;
        SkinShadersDrawn = false;
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frame);
        validateFrame(frame);

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        // Wrapped hourly: a float of seconds since start loses precision on a cabinet left running for hours.
        // ponytail: one jump per hour in time-based effects; pass sin/cos phases instead if that ever shows.
        var elapsed = (float)(System.Diagnostics.Stopwatch.GetElapsedTime(_startTimestamp, now).TotalSeconds % 3600d);
        var delta = (float)System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrameTimestamp, now).TotalSeconds;
        _lastFrameTimestamp = now;

        int pixelWidth, pixelHeight;
        if (!SDL_GetWindowSizeInPixels(_window, &pixelWidth, &pixelHeight))
            throw new InvalidOperationException($"Failed to query the window pixel size: {SDL_GetError()}");
        var width = (uint)Math.Max(1, pixelWidth);
        var height = (uint)Math.Max(1, pixelHeight);
        _skinTime = new System.Numerics.Vector4(elapsed, delta, width, height);
        if (width != _width || height != _height || _resetFlags != BgfxSupport.ResetFlags || _frameLatency != BgfxSupport.MaxFrameLatency
            || _surfaceLost)
        {
            _frameLatency = BgfxSupport.MaxFrameLatency;
            _width = width;
            _height = height;
            _resetFlags = BgfxSupport.ResetFlags;
            var swapChain = new bgfx.SwapChain
            {
                width = width,
                height = height,
                formatColor = bgfx.TextureFormat.Count,
                formatDepthStencil = bgfx.TextureFormat.D24S8,
                depth = BgfxSupport.InvalidTexture,
                maxFrameLatency = BgfxSupport.MaxFrameLatency,
                // Android made the window again (back from the background): bgfx's surface moves onto it (patched bgfx).
                nwh = _surfaceLost && OperatingSystem.IsAndroid()
                    ? (void*)SDL_GetPointerProperty(SDL_GetWindowProperties(_window), SDL_PROP_WINDOW_ANDROID_WINDOW_POINTER, IntPtr.Zero)
                    : null,
            };
            // BGFX_RESET_INTERNAL_FORCE: Android's EGL surface is made again on the window (bgfx GlContext::resize).
            bgfx.reset(BgfxSupport.ResetFlags | (_surfaceLost ? 0x80000000u : 0), &swapChain);
            _surfaceLost = false;
        }

        // A prepass draws only what this frame shows (an off-screen Don costs ~5 ms on integrated GPUs).
        _drawnBorrowed.Clear();
        foreach (var quad in frame.QuadSpan)
            if (_borrowedTextures.Contains(quad.Texture.Value))
                _drawnBorrowed.Add(quad.Texture.Value);
        RenderViewport viewport;
        if (StageRegion is { } region)
        {
            var x = (int)Math.Clamp(region.X * width, 0, width - 1);
            var y = (int)Math.Clamp(region.Y * height, 0, height - 1);
            var w = (uint)Math.Clamp(region.Width * width, 1, width - x);
            var h = (uint)Math.Clamp(region.Height * height, 1, height - y);
            if (StageBox is { } box)
            {
                viewport = new RenderViewport(x, y, (int)w, (int)h);
                _map = ((box.X * width - x) / w, (box.Y * height - y) / h, box.Width * width / w, box.Height * height / h);
            }
            else
            {
                var fitted = stage169(frame) ? RenderViewport.AspectFit(w, h, stageAspect()) : frame.ResolveViewport(w, h);
                viewport = fitted with { X = fitted.X + x, Y = fitted.Y + y };
            }
        }
        else viewport = letterbox(stage169(frame) ? RenderViewport.AspectFit(width, height, stageAspect()) : frame.ResolveViewport(width, height), width, height);
        StageViewport = viewport;
        // Below the window's own resolution (RenderHeight), the stage draws into a target of that size, scaled up at
        // the end; the Don prepasses then draw at that size too.
        var lowered = RenderHeight > 0 && viewport.Height > RenderHeight;
        var scaled = lowered || s_offscreen;
        var stage = scaled ? stageTarget(viewport, lowered ? RenderHeight : viewport.Height) : viewport;
        _drawsSharp = !(FilterSharpArt ?? stage.Height != 1080);
        // The whole window (letterbox bars included) takes the clear colour; the stage draws inside. Skipped when a
        // scaled stage covers the window on a desktop GPU: its copy writes every pixel and it keeps its own stencil (0.9 ms
        // of an HD 530 at 1080p). Tiled GPUs (phones, Switch) keep it: there a clear spares loading the last frame.
        var covered = scaled && !PlatformInfo.IsMobile && !PlatformInfo.IsSwitch
            && viewport is { X: 0, Y: 0 } && viewport.Width >= width && viewport.Height >= height;
        if (!covered)
        {
            bgfx.set_view_rect(ClearView, 0, 0, (ushort)width, (ushort)height, 0, 1);
            bgfx.set_view_clear(ClearView, (ushort)(bgfx.ClearFlags.Color | bgfx.ClearFlags.Stencil),
                BgfxSupport.PackRgba(frame.ClearColor), 1, 0);
            bgfx.touch(ClearView);
        }
        var ratio = (double)stage.Height / viewport.Height;
        foreach (var prepass in _prepasses)
            prepass.Record((uint)Math.Max(1, Math.Round(width * ratio)), (uint)Math.Max(1, Math.Round(height * ratio)));
        if (scaled)
        {
            bgfx.set_view_frame_buffer(MainView, _stage!.Buffer);
            bgfx.set_view_clear(MainView, (ushort)(bgfx.ClearFlags.Color | bgfx.ClearFlags.Stencil),
                BgfxSupport.PackRgba(frame.ClearColor), 1, 0);
        }
        else
        {
            bgfx.set_view_frame_buffer(MainView, BgfxSupport.BackBuffer);
            bgfx.set_view_clear(MainView, (ushort)bgfx.ClearFlags.None, 0, 1, 0);
        }
        bgfx.set_view_rect(MainView, (short)stage.X, (short)stage.Y, (ushort)stage.Width, (ushort)stage.Height, 0, 1);
        bgfx.set_view_scissor(MainView, (ushort)stage.X, (ushort)stage.Y, (ushort)stage.Width, (ushort)stage.Height);
        bgfx.touch(MainView);
        var quads = frame.QuadSpan;
        if (frame.BlurredQuads > 0 && _blurProgram is { } blur)
        {
            var backdrop = Math.Min(frame.BlurredQuads, quads.Length);
            frosted(quads[..backdrop], blur, stage, frame.BackdropBrightness);
            quads = quads[backdrop..];
        }
        var sharp = scaled ? Math.Clamp(frame.SharpQuads, 0, quads.Length) : 0;
        submitQuads(MainView, quads[..^sharp]);
        if (scaled)
        {
            bgfx.set_view_rect(PresentView, (short)viewport.X, (short)viewport.Y, (ushort)viewport.Width, (ushort)viewport.Height, 0, 1);
            bgfx.set_view_scissor(PresentView, (ushort)viewport.X, (ushort)viewport.Y, (ushort)viewport.Width, (ushort)viewport.Height);
            bgfx.set_view_mode(PresentView, bgfx.ViewMode.Sequential);
            // Copied with the quad shader: one fetch, not the blur's five (11.5 ms -> a few on a Mali-G57 at 1920x1200). The
            // target is opaque (cleared opaque, drawn premultiplied), so its straight-to-premultiplied step changes nothing.
            fullscreen(PresentView, _stage!.Color, _quadProgram, 0, 0, 1, blend: false);
            submitQuads(PresentView, quads[^sharp..]);
        }
        _map = (0, 0, 1, 1);

        drawPreviews();
        if (ImGuiLayer is { } gui)
            submitImGui(gui.EndFrame());

        if (!capture)
        {
            Formats.Diagnostics.HangWatch.At("waiting for the graphics driver");
            BgfxSupport.Frame();
            return null;
        }
        BgfxSupport.Callbacks.Capture = null;
        bgfx.request_screen_shot(BgfxSupport.BackBuffer, "capture");
        // The request is served while a later frame renders.
        for (var attempt = 0; attempt < 4 && BgfxSupport.Callbacks.Capture is null; attempt++)
            BgfxSupport.Frame();
        var captured = BgfxSupport.Callbacks.Capture
            ?? throw new InvalidOperationException("bgfx did not deliver the screenshot.");
        if (s_trimCheck && Trims)
            checkTrim(frame, captured);
        return captured;
    }

    // Editor previews: frames drawn into textures of their own, shown by ImGui. Views 4-10 are free (the Don prepasses
    // use 0-3, the backdrop 11-15), so at most PreviewViews previews draw per present; the rest wait for the next one.
    private const ushort FirstPreviewView = 4;
    internal const int PreviewViews = 7;
    private readonly Dictionary<uint, StageTarget> _previews = [];
    private readonly List<(uint Id, RenderFrame Frame)> _previewQueue = [];

    /// <summary>A texture to draw frames into (<see cref="DrawPreview"/>), sampled like any other.</summary>
    public RenderTextureId CreatePreview(ushort width, ushort height)
    {
        var target = StageTarget.Create((width, height));
        var id = RegisterBorrowedTexture(target.Color);
        _previews[id.Value] = target;
        return id;
    }

    /// <summary>Draws the frame into the preview with the next present. False: this present's previews are full.</summary>
    public bool DrawPreview(RenderTextureId preview, RenderFrame frame)
    {
        if (!_previews.ContainsKey(preview.Value))
            throw new ArgumentException($"Texture {preview.Value} is not a preview.", nameof(preview));
        if (_previewQueue.Count >= PreviewViews)
            return false;
        validateFrame(frame);
        _previewQueue.Add((preview.Value, frame));
        return true;
    }

    public void ReleasePreview(RenderTextureId preview)
    {
        if (!_previews.Remove(preview.Value, out var target))
            return;
        UnregisterBorrowedTexture(preview);
        target.Dispose();
    }

    private void drawPreviews()
    {
        for (var index = 0; index < _previewQueue.Count; index++)
        {
            var (id, frame) = _previewQueue[index];
            var target = _previews[id];
            var view = (ushort)(FirstPreviewView + index);
            bgfx.set_view_frame_buffer(view, target.Buffer);
            bgfx.set_view_rect(view, 0, 0, target.Size.Width, target.Size.Height, 0, 1);
            bgfx.set_view_scissor(view, 0, 0, target.Size.Width, target.Size.Height);
            bgfx.set_view_clear(view, (ushort)(bgfx.ClearFlags.Color | bgfx.ClearFlags.Stencil), BgfxSupport.PackRgba(frame.ClearColor), 1, 0);
            bgfx.set_view_mode(view, bgfx.ViewMode.Sequential);
            bgfx.touch(view);
            // ponytail: frosted backdrops draw as plain quads in a preview.
            submitQuads(view, frame.QuadSpan);
        }
        _previewQueue.Clear();
    }

    /// <summary>
    /// The stage's resolution in lines when lower than the window's (0: the window's own): the stage is drawn at it and
    /// scaled up once (the basic quality, for weak GPUs; the stage is authored at 720).
    /// </summary>
    public int RenderHeight { get; set; }

    private StageTarget? _stage;

    // The stage draws into a target of its own at the window's resolution too, copied once: overdraw straight into
    // Direct3D's window buffer costs an Intel GPU twice as much a pixel (HD 530 at 1080p, a Nijiiro song: 115 -> 169 fps).
    // ponytail: only where it was measured; ARM's tiled GPUs would pay for a pass more, Linux is untested on a weak GPU.
    private static readonly bool s_offscreen = OperatingSystem.IsWindows()
        && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64;

    // The target the stage draws into: the viewport's shape at this many lines.
    private RenderViewport stageTarget(RenderViewport viewport, int lines)
    {
        var size = ((ushort)Math.Max(1, Math.Round(viewport.Width * (double)lines / viewport.Height)), (ushort)lines);
        if (_stage is not { } stage || stage.Size != size)
        {
            _stage?.Dispose();
            _stage = StageTarget.Create(size);
        }
        return new RenderViewport(0, 0, size.Item1, size.Item2);
    }

    // The depth-stencil format a target's masks can use: D24S8, else D32FS8 (AMD's Vulkan drivers have no D24S8: without
    // the fallback the stage drawn below the window's resolution had no stencil, and every mask let its content through).
    private static bgfx.TextureFormat? StencilFormat
    {
        get
        {
            var caps = bgfx.get_caps();
            foreach (var format in (ReadOnlySpan<bgfx.TextureFormat>)[bgfx.TextureFormat.D24S8, bgfx.TextureFormat.D32FS8])
                if ((caps->formats[(int)format] & (uint)bgfx.CapsFormatFlags.TextureFramebuffer) != 0)
                    return format;
            return null;
        }
    }

    // Colour (sampled by the scaling pass) and a depth-stencil for the stage's masks.
    private sealed class StageTarget : IDisposable
    {
        public (ushort Width, ushort Height) Size { get; private init; }
        public bgfx.FrameBufferHandle Buffer;
        public bgfx.TextureHandle Color;

        public static StageTarget Create((ushort Width, ushort Height) size)
        {
            var (width, height) = size;
            var target = new StageTarget { Size = size };
            target.Color = bgfx.create_texture_2d(width, height, false, 1, bgfx.TextureFormat.RGBA8,
                (ulong)bgfx.TextureFlags.Rt | (ulong)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp), null, 0);
            var attachments = stackalloc bgfx.TextureHandle[2];
            attachments[0] = target.Color;
            var format = StencilFormat;
            var stencil = format is not null;
            if (format is { } depth)
                attachments[1] = bgfx.create_texture_2d(width, height, false, 1, depth, (ulong)bgfx.TextureFlags.RtWriteOnly, null, 0);
            target.Buffer = bgfx.create_frame_buffer_from_handles((byte)(stencil ? 2 : 1), attachments, true);
            return target;
        }

        public void Dispose() => bgfx.destroy_frame_buffer(Buffer);
    }

    /// <summary>The whole 16:9 stage squeezed into a 4:3 viewport (a 4:3 layout's songs, and the editor previewing one).</summary>
    public bool Squeeze43 { get; set; }

    // How far the stage is into its 4:3 shape (0 16:9, 1 4:3), eased towards Squeeze43 so a switch slides, not jumps.
    private float _squeezed;
    private long _squeezedAt;
    private const float SqueezeSeconds = .35f;

    // The 16:9 stage's shape this frame, in the slide between 16:9 and 4:3.
    private double stageAspect()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        // A frame's step is capped at 1/30 s: a stall (the results loading as the shutter closes) must not skip the slide.
        var step = _squeezedAt == 0 ? 1 : (float)Math.Min(System.Diagnostics.Stopwatch.GetElapsedTime(_squeezedAt, now).TotalSeconds, 1 / 30d) / SqueezeSeconds;
        _squeezedAt = now;
        _squeezed = Squeeze43 ? Math.Min(1, _squeezed + step) : Math.Max(0, _squeezed - step);
        var eased = _squeezed * _squeezed * (3 - 2 * _squeezed); // smoothstep
        return 16d / 9 + (4d / 3 - 16d / 9) * eased;
    }

    /// <summary>osu!-style letterbox: the stage at this fraction of its size, placed in the free space (0-1, 0.5 = centred).</summary>
    public (float Size, float X, float Y) Letterbox { get; set; } = (1, .5f, .5f);

    // Only the 16:9 stage is squeezed (frames without an aspect, such as tools, draw as they are).
    private static bool stage169(RenderFrame frame) => frame.ContentAspectRatio is { } aspect && Math.Abs(aspect - 16d / 9) < .01;

    private RenderViewport letterbox(RenderViewport fitted, uint width, uint height)
    {
        var (size, x, y) = Letterbox;
        if (size >= 1)
            return fitted;
        var w = Math.Max(1, (int)(fitted.Width * size));
        var h = Math.Max(1, (int)(fitted.Height * size));
        return new RenderViewport((int)((width - w) * x), (int)((height - h) * y), w, h);
    }

    // The backdrop drawn at a quarter of the stage's size, blurred twice each way (a wide, cheap Gaussian: a few
    // hundred thousand pixels per pass), then stretched over the stage at the given brightness.
    private void frosted(ReadOnlySpan<RenderQuad> quads, bgfx.ProgramHandle blur, RenderViewport viewport, float brightness)
    {
        var size = ((ushort)Math.Max(1, viewport.Width / 4), (ushort)Math.Max(1, viewport.Height / 4));
        if (_backdrop is not { } backdrop || backdrop.Size != size)
        {
            _backdrop?.Dispose();
            _backdrop = backdrop = Backdrop.Create(size);
        }
        var (width, height) = size;
        bgfx.set_view_frame_buffer(BackdropView, backdrop.Scene);
        bgfx.set_view_rect(BackdropView, 0, 0, width, height, 0, 1);
        bgfx.set_view_scissor(BackdropView, 0, 0, width, height);
        bgfx.set_view_clear(BackdropView, (ushort)(bgfx.ClearFlags.Color | bgfx.ClearFlags.Stencil), 0x000000ff, 1, 0);
        bgfx.set_view_mode(BackdropView, bgfx.ViewMode.Sequential);
        bgfx.touch(BackdropView);
        submitQuads(BackdropView, quads);
        // Scene -> A (across) -> B (down) -> A (across, wider) -> B (down, wider).
        (bgfx.TextureHandle From, bgfx.FrameBufferHandle To, float X, float Y)[] passes =
        [
            // Taps no more than ~3 texels apart, so the wide pass leaves no gaps (wider ones streak).
            (backdrop.SceneColor, backdrop.A, 1f / width, 0), (backdrop.AColor, backdrop.B, 0, 1f / height),
            (backdrop.BColor, backdrop.A, 2f / width, 0), (backdrop.AColor, backdrop.B, 0, 2f / height),
        ];
        for (var pass = 0; pass < passes.Length; pass++)
        {
            var view = (ushort)(BackdropView + 1 + pass);
            bgfx.set_view_frame_buffer(view, passes[pass].To);
            bgfx.set_view_rect(view, 0, 0, width, height, 0, 1);
            bgfx.set_view_scissor(view, 0, 0, width, height);
            fullscreen(view, passes[pass].From, blur, passes[pass].X, passes[pass].Y, 1, blend: false);
        }
        fullscreen(MainView, backdrop.BColor, _quadProgram, 0, 0, brightness, blend: true); // opaque too: a plain copy
    }

    // A quad over the whole view sampling a render target (flipped where targets start at the bottom left).
    private void fullscreen(ushort view, bgfx.TextureHandle texture, bgfx.ProgramHandle program, float x, float y, float brightness, bool blend)
    {
        bgfx.TransientVertexBuffer buffer;
        fixed (bgfx.VertexLayout* layout = &_layout)
        {
            if (bgfx.get_avail_transient_vertex_buffer(6, layout) < 6)
                return;
            bgfx.alloc_transient_vertex_buffer(&buffer, 6, layout);
        }
        var flip = bgfx.get_caps()->originBottomLeft != 0;
        var (top, bottom) = flip ? (1f, 0f) : (0f, 1f);
        var tint = new RenderColor(brightness, brightness, brightness, 1);
        var vertices = new Span<QuadVertex>(buffer.data, 6);
        vertices[0] = vertex(new(0, 0, 0, top), tint, RenderColor.Transparent);
        vertices[1] = vertex(new(1, 0, 1, top), tint, RenderColor.Transparent);
        vertices[2] = vertex(new(1, 1, 1, bottom), tint, RenderColor.Transparent);
        vertices[3] = vertices[0];
        vertices[4] = vertices[2];
        vertices[5] = vertex(new(0, 1, 0, bottom), tint, RenderColor.Transparent);
        var state = (ulong)(bgfx.StateFlags.WriteRgb | bgfx.StateFlags.WriteA);
        if (blend)
            state |= BgfxSupport.BlendSeparate(bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha,
                bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha);
        bgfx.set_state(state, 0);
        var step = stackalloc float[4] { x, y, 0, 0 };
        bgfx.set_uniform(_blurUniform, step, 1);
        bgfx.set_texture(0, _textureSampler, texture, (uint)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp));
        bgfx.set_transient_vertex_buffer(0, &buffer, 0, 6);
        bgfx.submit(view, program, 0, (byte)bgfx.DiscardFlags.All);
    }

    // The backdrop's targets: the scene (colour, with a stencil for its masks where the backend has one) and two to
    // blur between.
    private sealed class Backdrop : IDisposable
    {
        public (ushort Width, ushort Height) Size { get; private init; }
        public bgfx.FrameBufferHandle Scene, A, B;
        public bgfx.TextureHandle SceneColor, AColor, BColor;

        public static Backdrop Create((ushort Width, ushort Height) size)
        {
            var (width, height) = size;
            const ulong target = (ulong)bgfx.TextureFlags.Rt | (ulong)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp);
            bgfx.TextureHandle color() => bgfx.create_texture_2d(width, height, false, 1, bgfx.TextureFormat.RGBA8, target, null, 0);
            var backdrop = new Backdrop { Size = size, SceneColor = color(), AColor = color(), BColor = color() };
            var caps = bgfx.get_caps();
            var scene = stackalloc bgfx.TextureHandle[2];
            scene[0] = backdrop.SceneColor;
            var format = StencilFormat;
            var stencil = format is not null;
            if (format is { } depth)
                scene[1] = bgfx.create_texture_2d(width, height, false, 1, depth, (ulong)bgfx.TextureFlags.RtWriteOnly, null, 0);
            backdrop.Scene = bgfx.create_frame_buffer_from_handles((byte)(stencil ? 2 : 1), scene, true);
            var a = backdrop.AColor;
            backdrop.A = bgfx.create_frame_buffer_from_handles(1, &a, true);
            var b = backdrop.BColor;
            backdrop.B = bgfx.create_frame_buffer_from_handles(1, &b, true);
            return backdrop;
        }

        public void Dispose()
        {
            bgfx.destroy_frame_buffer(Scene);
            bgfx.destroy_frame_buffer(A);
            bgfx.destroy_frame_buffer(B);
        }
    }

    // ImGui shares the straight-alpha quad shader; it premultiplies its output for BlendOne.
    private void submitImGui(ImDrawDataPtr data)
    {
        if (data.NativePtr == null || data.TotalVtxCount == 0 || data.DisplaySize.X <= 0 || data.DisplaySize.Y <= 0)
            return;
        const ushort view = ImGuiView;
        bgfx.set_view_frame_buffer(view, BgfxSupport.BackBuffer);
        bgfx.set_view_rect(view, 0, 0, (ushort)_width, (ushort)_height, 0, 1);
        bgfx.set_view_scissor(view, 0, 0, (ushort)_width, (ushort)_height);
        bgfx.set_view_clear(view, (ushort)bgfx.ClearFlags.None, 0, 1, 0);
        bgfx.set_view_mode(view, bgfx.ViewMode.Sequential);
        for (var listIndex = 0; listIndex < data.CmdListsCount; listIndex++)
        {
            var list = data.CmdLists[listIndex];
            var vertexCount = (uint)list.VtxBuffer.Size;
            var indexCount = (uint)list.IdxBuffer.Size;
            bgfx.TransientVertexBuffer vb;
            bgfx.TransientIndexBuffer ib;
            fixed (bgfx.VertexLayout* layout = &_layout)
            {
                if (bgfx.get_avail_transient_vertex_buffer(vertexCount, layout) < vertexCount
                    || bgfx.get_avail_transient_index_buffer(indexCount, false) < indexCount)
                    return;
                bgfx.alloc_transient_vertex_buffer(&vb, vertexCount, layout);
                bgfx.alloc_transient_index_buffer(&ib, indexCount, false);
            }
            var vertices = new Span<QuadVertex>(vb.data, (int)vertexCount);
            for (var i = 0; i < vertices.Length; i++)
            {
                var v = list.VtxBuffer[i];
                var position = (v.pos - data.DisplayPos) / data.DisplaySize;
                var c = v.col;
                vertices[i] = new QuadVertex(position.X, position.Y, v.uv.X, v.uv.Y,
                    (c & 255) / 255f, ((c >> 8) & 255) / 255f, ((c >> 16) & 255) / 255f, (c >> 24) / 255f,
                    0, 0, 0, 0);
            }
            new ReadOnlySpan<ushort>((void*)list.IdxBuffer.Data, (int)indexCount)
                .CopyTo(new Span<ushort>(ib.data, (int)indexCount));
            for (var commandIndex = 0; commandIndex < list.CmdBuffer.Size; commandIndex++)
            {
                var command = list.CmdBuffer[commandIndex];
                // The reset-state sentinel needs no action: each submission sets every state it uses.
                if (command.UserCallback != 0)
                {
                    if (command.UserCallback != -8)
                        throw new NotSupportedException("Custom ImGui draw callbacks are not supported.");
                    continue;
                }
                var clip = command.ClipRect;
                var scale = data.FramebufferScale;
                var x = (int)Math.Clamp(MathF.Floor((clip.X - data.DisplayPos.X) * scale.X), 0, _width);
                var y = (int)Math.Clamp(MathF.Floor((clip.Y - data.DisplayPos.Y) * scale.Y), 0, _height);
                var right = (int)Math.Clamp(MathF.Ceiling((clip.Z - data.DisplayPos.X) * scale.X), 0, _width);
                var bottom = (int)Math.Clamp(MathF.Ceiling((clip.W - data.DisplayPos.Y) * scale.Y), 0, _height);
                if (right <= x || bottom <= y || command.ElemCount == 0) continue;
                var id = (uint)command.TextureId;
                if (!_textures.ContainsKey(id)) continue;
                bgfx.set_scissor((ushort)x, (ushort)y, (ushort)(right - x), (ushort)(bottom - y));
                bgfx.set_stencil(0, 0);
                bgfx.set_state((ulong)(bgfx.StateFlags.WriteRgb | bgfx.StateFlags.WriteA)
                    | BgfxSupport.BlendSeparate(bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha,
                        bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha), 0);
                bgfx.set_texture(0, _textureSampler, drawn(id), (uint)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp));
                bgfx.set_transient_vertex_buffer(0, &vb, command.VtxOffset, vertexCount - command.VtxOffset);
                bgfx.set_transient_index_buffer(&ib, command.IdxOffset, command.ElemCount);
                bgfx.submit(view, _quadProgram, 0, (byte)bgfx.DiscardFlags.All);
            }
        }
    }

    private void submitQuads(ushort view, ReadOnlySpan<RenderQuad> quads)
    {
        quads = onTexels(quads);
        if (Trims)
            quads = _trimmer.Trim(quads, _cellsOf ??= cellsOf, _regionOf ??= regionOf, stageOnly: _map == (0, 0, 1, 1));
        if (quads.IsEmpty)
            return;
        var vertexCount = (uint)quads.Length * 6;
        bgfx.TransientVertexBuffer buffer;
        fixed (bgfx.VertexLayout* layout = &_layout)
        {
            // ponytail: frames past the transient buffer size draw only what fits; raise
            // Init.limits.maxTransientVbSize if a scene ever gets there.
            vertexCount = Math.Min(vertexCount, bgfx.get_avail_transient_vertex_buffer(vertexCount, layout) / 6 * 6);
            if (vertexCount == 0)
                return;
            bgfx.alloc_transient_vertex_buffer(&buffer, vertexCount, layout);
        }
        var vertices = new Span<QuadVertex>(buffer.data, (int)vertexCount);
        var quadCount = (int)vertexCount / 6;
        for (var index = 0; index < quadCount; index++)
        {
            ref readonly var quad = ref quads[index];
            var (topLeft, topRight, bottomRight, bottomLeft) = (quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft);
            // A skin shader gets its texture's own 0..1 UVs; u_skin_uv_rect places them in the atlas page (a plain one the page's).
            if ((quad.Shader is null || _skinShaders.IsPlain(quad.Shader.Name)) && atlasRect(quad.Texture.Value) is { } rect)
                (topLeft, topRight, bottomRight, bottomLeft) =
                    (inAtlas(topLeft, rect), inAtlas(topRight, rect), inAtlas(bottomRight, rect), inAtlas(bottomLeft, rect));
            var multiply = quad.MultiplyColor;
            // An additive quad tells fs_quad by its multiply alpha, stored as -1 - alpha (normal ones are 0..1).
            if (quad.Blend == RenderBlend.Add && quad.LumaKey <= 0 && quad.Shader is null)
                multiply = multiply with { Alpha = -1 - multiply.Alpha };
            var add = quad.AddColor;
            var corners = vertices.Slice(index * 6, 6);
            corners[0] = vertex(topLeft, multiply, add);
            corners[1] = vertex(topRight, multiply, add);
            corners[2] = vertex(bottomRight, multiply, add);
            corners[3] = corners[0];
            corners[4] = corners[2];
            corners[5] = vertex(bottomLeft, multiply, add);
        }

        if (s_batchStats && view == MainView)
            countPainted(quads[..quadCount]);
        // One draw per run of quads that share texture, sampling and blend/stencil state.
        var start = 0;
        for (var index = 1; index <= quadCount; index++)
        {
            if (index < quadCount && sameBatch(quads[start], quads[index])
                && drawn(quads[start].Texture.Value).idx == drawn(quads[index].Texture.Value).idx)
                continue;
            if (s_batchStats && index < quadCount)
                countBreak(quads[start], quads[index]);
            ref readonly var first = ref quads[start];
            bgfx.set_state(stateFor(first), 0);
            var stencilOperation = first.MaskOperation switch
            {
                RenderMaskOperation.Push => bgfx.StencilFlags.OpPassZIncrsat,
                RenderMaskOperation.Pop => bgfx.StencilFlags.OpPassZDecrsat,
                _ => bgfx.StencilFlags.OpPassZKeep,
            };
            var stencil = (uint)(bgfx.StencilFlags.TestEqual | bgfx.StencilFlags.OpFailSKeep | bgfx.StencilFlags.OpFailZKeep | stencilOperation)
                | first.MaskDepth | (0xffu << (int)bgfx.StencilFlags.FuncRmaskShift);
            if (view != PresentView) // the window's own stencil: no masks there, and it may not have been cleared
                bgfx.set_stencil(stencil, (uint)bgfx.StencilFlags.None);
            bgfx.set_texture(0, _textureSampler, drawn(first.Texture.Value), samplerFor(first));
            bgfx.set_transient_vertex_buffer(0, &buffer, (uint)start * 6, (uint)(index - start) * 6);
            bgfx.ProgramHandle program;
            if (first.MaskOperation != RenderMaskOperation.Draw)
                program = _maskProgram;
            else if (first.Shader is { } skinShader && _skinShaders.TryGet(skinShader.Name, out var customProgram))
            {
                program = customProgram;
                var plain = _skinShaders.IsPlain(skinShader.Name);
                SkinShadersDrawn |= !plain;
                var time = _skinTime;
                var p0 = skinShader.Param0;
                var p1 = skinShader.Param1;
                var uvRect = !plain && atlasRect(first.Texture.Value) is { } placed
                    ? new System.Numerics.Vector4(placed.U, placed.V, placed.Width, placed.Height)
                    : new System.Numerics.Vector4(0, 0, 1, 1);
                var audio = _skinAudio;
                bgfx.set_uniform(_skinTimeUniform, &time, 1);
                bgfx.set_uniform(_skinParam0Uniform, &p0, 1);
                bgfx.set_uniform(_skinParam1Uniform, &p1, 1);
                bgfx.set_uniform(_skinUvRectUniform, &uvRect, 1);
                bgfx.set_uniform(_skinAudioUniform, &audio, 1);
                bgfx.set_texture(1, _audioSampler, _audioTexture, (uint)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp));
            }
            else if (first.LumaKey > 0)
            {
                program = _lumaProgram;
                var luma = new System.Numerics.Vector4(first.LumaKey, 0, 0, 0);
                bgfx.set_uniform(_lumaUniform, &luma, 1);
            }
            else
                program = _quadProgram;
            bgfx.submit(view, program, 0, (byte)bgfx.DiscardFlags.All);
            _drawsSubmitted++;
            start = index;
        }
    }

    private static RenderVertex inAtlas(RenderVertex corner, AtlasEntry rect) =>
        corner with { U = rect.U + corner.U * rect.Width, V = rect.V + corner.V * rect.Height };

    // The texture itself is compared by the caller (its page: atlased textures batch together).
    // WADDAMBURO_BATCH_STATS=1: why consecutive quads went into separate draws and how much they paint, per frame, in the exit summary.
    private static readonly bool s_batchStats = Environment.GetEnvironmentVariable("WADDAMBURO_BATCH_STATS") == "1";
    private readonly Dictionary<string, int> _breaks = [];

    // How many stages of pixels the quads paint (overdraw), invisible ones apart, and the textures that paint the most.
    private readonly Dictionary<uint, double> _painted = [];
    private double _paintedInvisible;

    private void countPainted(ReadOnlySpan<RenderQuad> quads)
    {
        foreach (var quad in quads)
        {
            var (a, b, c, d) = (quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft);
            var (left, right) = (Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)), Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)));
            var (top, bottom) = (Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)), Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
            // The box on the stage times the share of its box a turned quad fills.
            double box = (right - left) * (bottom - top);
            if (box <= 0) continue;
            var fill = Math.Abs((c.X - a.X) * (d.Y - b.Y) - (d.X - b.X) * (c.Y - a.Y)) / 2 / box;
            var area = Math.Max(0, Math.Min(right, 1) - Math.Max(left, 0)) * Math.Max(0d, Math.Min(bottom, 1) - Math.Max(top, 0)) * fill;
            if (quad.MultiplyColor.Alpha <= 0 && quad.AddColor.Alpha <= 0) _paintedInvisible += area;
            else _painted[quad.Texture.Value] = _painted.GetValueOrDefault(quad.Texture.Value) + area;
        }
    }

    private void countBreak(in RenderQuad a, in RenderQuad b)
    {
        var why = blendState(a.Blend) != blendState(b.Blend) ? "blend" : a.MaskOperation != b.MaskOperation || a.MaskDepth != b.MaskDepth ? "mask"
            : a.Sampling != b.Sampling ? "sampling" : tiles(a) != tiles(b) ? "tiles" : a.LumaKey != b.LumaKey ? "luma"
            : !sameShader(a, b) ? "shader"
            : _atlased.ContainsKey(a.Texture.Value) || _atlased.ContainsKey(b.Texture.Value) ? "atlas page" : "texture";
        _breaks[why] = _breaks.GetValueOrDefault(why) + 1;
    }

    // Add draws in the normal blend state (fs_quad writes its alpha as 0: s + d(1 - 0) = s + d), so normal and additive quads,
    // which Lumen movies interleave, share draws.
    private static RenderBlend blendState(RenderBlend blend) => blend == RenderBlend.Add ? RenderBlend.Normal : blend;

    private bool sameShader(in RenderQuad a, in RenderQuad b) =>
        // Shaded quads batch only on one texture, u_skin_uv_rect being per draw, not per atlas page; plain ones don't use it.
        Equals(a.Shader, b.Shader) && (a.Shader is null
            || (a.Blend == b.Blend && (a.Texture == b.Texture || _skinShaders.IsPlain(a.Shader.Name))));

    private bool sameBatch(in RenderQuad a, in RenderQuad b) =>
        blendState(a.Blend) == blendState(b.Blend) && a.MaskOperation == b.MaskOperation && a.LumaKey == b.LumaKey
        && a.MaskDepth == b.MaskDepth && a.Sampling == b.Sampling && tiles(a) == tiles(b) && sameShader(a, b);

    private static ulong stateFor(in RenderQuad quad)
    {
        if (quad.MaskOperation != RenderMaskOperation.Draw)
            return 0; // stencil only: no colour writes
        // Premultiplied source: normal s + d(1 - sa), add s + d, screen s + d(1 - s), multiply sd + d(1 - sa).
        var source = quad.Blend == RenderBlend.Multiply ? bgfx.StateFlags.BlendDstColor : bgfx.StateFlags.BlendOne;
        // fs_luma and custom skin shaders have no additive flag: their quads keep their own blend.
        var destination = (quad.LumaKey > 0 || quad.Shader is not null ? quad.Blend : blendState(quad.Blend)) switch
        {
            RenderBlend.Add => bgfx.StateFlags.BlendOne,
            RenderBlend.Screen => bgfx.StateFlags.BlendInvSrcColor,
            _ => bgfx.StateFlags.BlendInvSrcAlpha,
        };
        return (ulong)(bgfx.StateFlags.WriteRgb | bgfx.StateFlags.WriteA)
            | BgfxSupport.BlendSeparate(source, destination, bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha);
    }

    /// <summary>
    /// Whether game art drawn for 1080 lines (<see cref="MarkSharp"/>) is filtered. Null: not on a stage of 1080 lines, where
    /// a texel is a pixel: the arcade draws it unfiltered (screenshots match to the pixel).
    /// </summary>
    public bool? FilterSharpArt { get; set; }

    private readonly Dictionary<uint, (float Width, float Height)> _sharpArt = [];
    private readonly List<RenderQuad> _onTexels = [];
    private bool _drawsSharp;

    /// <summary>A texture <see cref="FilterSharpArt"/> is about (until released). Its upscale, when shown, is always filtered.</summary>
    public void MarkSharp(RenderTextureId id, int width, int height) => _sharpArt[id.Value] = (width, height);

    private bool unfiltered(uint id) => _drawsSharp && _sharpArt.ContainsKey(id) && !(ShowReplacements && _replacements.ContainsKey(id));

    // Unfiltered art is read from edge to edge. The loader takes half a texel off every side of a sprite, against seams when
    // it is filtered; unfiltered, a sprite between two pixels would lose a row or a column of its texels to that.
    private ReadOnlySpan<RenderQuad> onTexels(ReadOnlySpan<RenderQuad> quads)
    {
        if (!_drawsSharp || _sharpArt.Count == 0)
            return quads;
        _onTexels.Clear();
        foreach (ref readonly var quad in quads)
            _onTexels.Add(unfiltered(quad.Texture.Value) ? OnTexels(quad, _sharpArt[quad.Texture.Value]) : quad);
        return CollectionsMarshal.AsSpan(_onTexels);
    }

    /// <summary>The quad with sides that end in the middle of a texel (the loader's inset) moved out to that texel's edge.</summary>
    internal static RenderQuad OnTexels(in RenderQuad quad, (float Width, float Height) texture)
    {
        var (a, b, c, d) = (quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft);
        var (minU, maxU) = (Math.Min(Math.Min(a.U, b.U), Math.Min(c.U, d.U)), Math.Max(Math.Max(a.U, b.U), Math.Max(c.U, d.U)));
        var (minV, maxV) = (Math.Min(Math.Min(a.V, b.V), Math.Min(c.V, d.V)), Math.Max(Math.Max(a.V, b.V), Math.Max(c.V, d.V)));
        return quad with { TopLeft = moved(a), TopRight = moved(b), BottomRight = moved(c), BottomLeft = moved(d) };

        RenderVertex moved(RenderVertex vertex) => vertex with
        {
            U = edge(vertex.U, minU, maxU, texture.Width), V = edge(vertex.V, minV, maxV, texture.Height),
        };

        static float edge(float at, float low, float high, float size)
        {
            var texel = at * size;
            if (low >= high || (at != low && at != high) || Math.Abs(texel - MathF.Floor(texel) - 0.5f) > 0.01f)
                return at;
            return (at == low ? MathF.Floor(texel) : MathF.Ceiling(texel)) / size;
        }
    }

    private uint samplerFor(in RenderQuad quad)
    {
        var id = quad.Texture.Value;
        var flags = quad.Sampling is RenderSampling.Nearest
            || unfiltered(id)
            ? bgfx.SamplerFlags.MinPoint | bgfx.SamplerFlags.MagPoint | bgfx.SamplerFlags.MipPoint
            : bgfx.SamplerFlags.None;
        // Authored shapes tile a texture by giving UVs beyond 0..1; everything else clamps so
        // atlas edges do not bleed.
        if (!tiles(quad))
            flags |= bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp;
        return (uint)flags;
    }

    private static bool tiles(in RenderQuad quad)
    {
        static bool outside(RenderVertex vertex) =>
            vertex.U is < -0.001f or > 1.001f || vertex.V is < -0.001f or > 1.001f;
        return outside(quad.TopLeft) || outside(quad.TopRight) || outside(quad.BottomRight) || outside(quad.BottomLeft);
    }

    private QuadVertex vertex(RenderVertex corner, RenderColor multiply, RenderColor add) => new(
        _map.X + corner.X * _map.Width, _map.Y + corner.Y * _map.Height, corner.U, corner.V,
        multiply.Red, multiply.Green, multiply.Blue, multiply.Alpha,
        add.Red, add.Green, add.Blue, add.Alpha);

    private void validateFrame(RenderFrame frame)
    {
        validateColor(frame.ClearColor, nameof(frame.ClearColor));
        foreach (var quad in frame.QuadSpan)
        {
            if (!_textures.ContainsKey(quad.Texture.Value))
                throw new ArgumentException($"Render frame references unknown texture {quad.Texture.Value}.", nameof(frame));
            if (!Enum.IsDefined(quad.Sampling))
                throw new ArgumentException("Render frame contains an unknown sampling mode.", nameof(frame));
            if (!Enum.IsDefined(quad.MaskOperation)
                || (quad.MaskOperation == RenderMaskOperation.Push && quad.MaskDepth == byte.MaxValue)
                || (quad.MaskOperation == RenderMaskOperation.Pop && quad.MaskDepth == 0))
                throw new ArgumentException("Render frame contains an invalid stencil operation.", nameof(frame));
            if (!Enum.IsDefined(quad.Blend))
                throw new ArgumentException("Render frame contains an unknown blend mode.", nameof(frame));
            validateVertex(quad.TopLeft, nameof(quad.TopLeft));
            validateVertex(quad.TopRight, nameof(quad.TopRight));
            validateVertex(quad.BottomRight, nameof(quad.BottomRight));
            validateVertex(quad.BottomLeft, nameof(quad.BottomLeft));
            validateColor(quad.MultiplyColor, nameof(quad.MultiplyColor));
            validateColor(quad.AddColor, nameof(quad.AddColor));
        }
    }

    private static void validateVertex(RenderVertex vertex, string name)
    {
        if (!float.IsFinite(vertex.X) || !float.IsFinite(vertex.Y)
            || !float.IsFinite(vertex.U) || !float.IsFinite(vertex.V))
            throw new ArgumentException($"{name} must contain finite values.");
    }

    private static void validateColor(RenderColor color, string name)
    {
        if (!float.IsFinite(color.Red) || !float.IsFinite(color.Green)
            || !float.IsFinite(color.Blue) || !float.IsFinite(color.Alpha))
            throw new ArgumentException($"{name} must contain finite values.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        if (_framesPresented > 0)
            Console.WriteLine(FormattableString.Invariant(
                $"Draws: {(double)_drawsSubmitted / _framesPresented:F1} quad draws a frame over {_framesPresented} frames; {_pages.Count} atlas pages, {_atlased.Count} atlased textures.")
                + (s_batchStats ? FormattableString.Invariant($" Breaks a frame: {string.Join(", ", _breaks.OrderByDescending(p => p.Value).Select(p => FormattableString.Invariant($"{p.Key} {(double)p.Value / _framesPresented:F1}")))}. Painted: {_painted.Values.Sum() / _framesPresented:F2} stages a frame ({_paintedInvisible / _framesPresented:F2} more invisible); most by texture {string.Join(", ", _painted.OrderByDescending(p => p.Value).Take(12).Select(p => FormattableString.Invariant($"{p.Key}{(_borrowedTextures.Contains(p.Key) ? "*" : "")} {p.Value / _framesPresented:F2}")))}.") : ""));
        foreach (var (id, texture) in _textures)
            if (!_borrowedTextures.Contains(id) && !_atlased.ContainsKey(id))
                bgfx.destroy_texture(texture);
        _textures.Clear();
        disposeAtlas();
        foreach (var replacement in _replacements.Values)
            bgfx.destroy_texture(replacement);
        _replacements.Clear();
        _borrowedTextures.Clear();
        _prepasses.Clear();
        bgfx.destroy_program(_quadProgram);
        bgfx.destroy_program(_maskProgram);
        bgfx.destroy_program(_lumaProgram);
        bgfx.destroy_uniform(_lumaUniform);
        _skinShaders.Dispose();
        bgfx.destroy_texture(_audioTexture);
        bgfx.destroy_uniform(_audioSampler);
        bgfx.destroy_uniform(_skinTimeUniform);
        bgfx.destroy_uniform(_skinParam0Uniform);
        bgfx.destroy_uniform(_skinParam1Uniform);
        bgfx.destroy_uniform(_skinUvRectUniform);
        bgfx.destroy_uniform(_skinAudioUniform);
        if (_blurProgram is { } blurProgram)
            bgfx.destroy_program(blurProgram);
        bgfx.destroy_uniform(_blurUniform);
        _backdrop?.Dispose();
        _stage?.Dispose();
        bgfx.destroy_uniform(_textureSampler);
        _disposed = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct QuadVertex(
        float X, float Y, float U, float V,
        float MultiplyRed, float MultiplyGreen, float MultiplyBlue, float MultiplyAlpha,
        float AddRed, float AddGreen, float AddBlue, float AddAlpha);
}

internal interface IGpuRenderPrepass
{
    /// <summary>Submits off-screen views; width/height are the window size in pixels.</summary>
    void Record(uint width, uint height);
}
