using System.Runtime.InteropServices;
using SkiaSharp;
using Waddamburo.Catalog;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Asynchronously loads, heavily blurs, and darkens a song's background image (e.g. an osu! beatmap background or TJA
/// BGIMAGE) into lightweight GPU textures for <c>songBg</c> and crossfade slots <c>songBg0</c> / <c>songBg1</c>.
/// </summary>
internal sealed class SongBackgroundService(SdlApplication application, CatalogAssetRouter resolver) : IDisposable
{
    public static readonly LumenNativeSurfaceKey CurrentSurface = new("song-bg:current");
    public static readonly LumenNativeSurfaceKey Slot0Surface = new("song-bg:0");
    public static readonly LumenNativeSurfaceKey Slot1Surface = new("song-bg:1");

    // Lightweight 16:9 canvas: rendered once off-thread and cached as a GPU texture.
    private const int TargetWidth = 640;
    private const int TargetHeight = 360;
    private const float BlurSigma = 11f;
    private const int MaxResident = 8;
    // Cap raw encoded file read so a huge/malformed asset never stalls or blows memory.
    private const int MaxSourceBytes = 24 * 1024 * 1024;

    private readonly Dictionary<CatalogAssetKey, Resident> _resident = [];
    private readonly LinkedList<CatalogAssetKey> _lru = [];
    private readonly HashSet<CatalogAssetKey> _failures = [];
    private readonly RenderTextureId?[] _slotTextures = new RenderTextureId?[2];

    private CatalogAssetKey? _target;
    private int? _activeSlot;
    private bool _hasBackground;
    private PendingLoad? _pending;
    private bool _disposed;

    /// <summary>True when a blurred background is currently ready to display.</summary>
    public bool HasBackground => _hasBackground && _activeSlot is not null;

    /// <summary>Which crossfade slot (0 or 1) holds the latest background, or null when none has loaded yet.</summary>
    public int? ActiveSlot => _hasBackground ? _activeSlot : null;

    public RenderTextureId? Resolve(LumenNativeSurfaceKey surface)
    {
        if (surface == Slot0Surface)
            return _slotTextures[0];
        if (surface == Slot1Surface)
            return _slotTextures[1];
        if (surface == CurrentSurface)
            return _activeSlot is { } slot ? _slotTextures[slot] : null;
        return null;
    }

    /// <summary>
    /// Selects which song's background to show. When <paramref name="asset"/> is null, clears the active background
    /// (leaving slot textures valid while movies fade them out). When switching between two songs with backgrounds,
    /// keeps the previous background visible until the new one finishes decoding so movies can crossfade seamlessly.
    /// </summary>
    public void Select(CatalogAssetKey? asset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (asset == _target)
            return;

        _target = asset;
        cancelPending();

        if (asset is null)
        {
            _hasBackground = false;
            return;
        }

        if (_failures.Contains(asset) || !resolver.Resolves(asset))
        {
            _hasBackground = false;
            return;
        }

        if (_resident.TryGetValue(asset, out var cached))
        {
            touch(cached.Node);
            activate(cached.Texture);
            return;
        }

        var cts = new CancellationTokenSource();
        var task = Task.Run(() => loadAndBlurAsync(asset, cts.Token), cts.Token);
        _pending = new PendingLoad(asset, task, cts);
    }

    /// <summary>Uploads a completed background decode on the render thread and activates it if still targeted.</summary>
    public void UploadCompleted()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pending is not { } pending || !pending.Task.IsCompleted)
            return;
        _pending = null;
        pending.Cancellation.Dispose();

        if (pending.Task.IsCanceled)
            return;

        byte[]? rgba = null;
        try
        {
            rgba = pending.Task.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Warning BG: background not loaded ({exception.Message}).");
        }

        if (rgba is null)
        {
            _failures.Add(pending.Asset);
            if (_target == pending.Asset)
                _hasBackground = false;
            return;
        }

        var texture = application.UploadRgba8(TargetWidth, TargetHeight, rgba);
        var node = _lru.AddFirst(pending.Asset);
        _resident[pending.Asset] = new Resident(texture, node);
        if (_target == pending.Asset)
            activate(texture);
        evictIfNeeded();
    }

    private void activate(RenderTextureId texture)
    {
        // If the texture is already on the currently active slot, keep it there so movies don't re-trigger a crossfade.
        if (_activeSlot is { } current && _slotTextures[current] == texture)
        {
            _hasBackground = true;
            return;
        }
        var next = _activeSlot == 0 ? 1 : 0;
        _slotTextures[next] = texture;
        _activeSlot = next;
        _hasBackground = true;
    }

    private void touch(LinkedListNode<CatalogAssetKey> node)
    {
        if (node.List == _lru && _lru.First != node)
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
        }
    }

    private void evictIfNeeded()
    {
        var node = _lru.Last;
        while (_resident.Count > MaxResident && node is not null)
        {
            var prev = node.Previous;
            var key = node.Value;
            var entry = _resident[key];
            if (entry.Texture != _slotTextures[0] && entry.Texture != _slotTextures[1])
            {
                _lru.Remove(node);
                _resident.Remove(key);
                application.ReleaseTexture(entry.Texture);
            }
            node = prev;
        }
    }

    private void cancelPending()
    {
        if (_pending is not { } pending)
            return;
        _pending = null;
        try { pending.Cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
        _ = pending.Task.ContinueWith(static (_, state) => ((CancellationTokenSource)state!).Dispose(),
            pending.Cancellation, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task<byte[]?> loadAndBlurAsync(CatalogAssetKey asset, CancellationToken cancellationToken)
    {
        await using var stream = await resolver.OpenReadAsync(asset, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxSourceBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return renderBlurred(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    private static byte[]? renderBlurred(ReadOnlySpan<byte> encoded)
    {
        if (encoded.IsEmpty)
            return null;
        using var data = SKData.CreateCopy(encoded);
        using var image = SKImage.FromEncodedData(data);
        if (image is null || image.Width <= 0 || image.Height <= 0)
            return null;

        // Aspect-fill (center crop) source rect for 16:9 TargetWidth x TargetHeight.
        var targetAspect = (float)TargetWidth / TargetHeight;
        var srcAspect = (float)image.Width / image.Height;
        SKRect src;
        if (srcAspect > targetAspect)
        {
            var cropW = image.Height * targetAspect;
            var x = (image.Width - cropW) * 0.5f;
            src = new SKRect(x, 0, x + cropW, image.Height);
        }
        else
        {
            var cropH = image.Width / targetAspect;
            var y = (image.Height - cropH) * 0.5f;
            src = new SKRect(0, y, image.Width, y + cropH);
        }

        // First downscale to target size, then blur with Clamp tile mode so edges stay rich (no dark halo).
        using var scaled = SKSurface.Create(new SKImageInfo(TargetWidth, TargetHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        scaled.Canvas.Clear(SKColors.Black);
        scaled.Canvas.DrawImage(image, src, new SKRect(0, 0, TargetWidth, TargetHeight),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var scaledSnapshot = scaled.Snapshot();

        var rgba = new byte[TargetWidth * TargetHeight * 4];
        var pin = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(TargetWidth, TargetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, pin.AddrOfPinnedObject(), TargetWidth * 4);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Black);
            using (var blur = SKImageFilter.CreateBlur(BlurSigma, BlurSigma, SKShaderTileMode.Clamp))
            using (var paint = new SKPaint { ImageFilter = blur })
                canvas.DrawImage(scaledSnapshot, 0, 0, SKSamplingOptions.Default, paint);

            // Darken heavily with a deep charcoal-plum tint + radial vignette so UI text and flashes pop cleanly.
            using (var shade = new SKPaint { Color = new SKColor(8, 6, 10, 206) })
                canvas.DrawRect(0, 0, TargetWidth, TargetHeight, shade);

            using (var vignette = SKShader.CreateRadialGradient(
                new SKPoint(TargetWidth * 0.5f, TargetHeight * 0.48f),
                TargetWidth * 0.72f,
                [new SKColor(0, 0, 0, 0), new SKColor(5, 4, 7, 120)],
                [0.35f, 1.0f],
                SKShaderTileMode.Clamp))
            using (var vignettePaint = new SKPaint { Shader = vignette })
                canvas.DrawRect(0, 0, TargetWidth, TargetHeight, vignettePaint);
        }
        finally
        {
            pin.Free();
        }
        return rgba;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        cancelPending();
        foreach (var entry in _resident.Values)
            application.ReleaseTexture(entry.Texture);
        _resident.Clear();
        _lru.Clear();
        _slotTextures[0] = null;
        _slotTextures[1] = null;
    }

    private sealed record Resident(RenderTextureId Texture, LinkedListNode<CatalogAssetKey> Node);
    private sealed record PendingLoad(CatalogAssetKey Asset, Task<byte[]?> Task, CancellationTokenSource Cancellation);
}
