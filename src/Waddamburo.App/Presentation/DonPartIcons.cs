using SkiaSharp;
using Waddamburo.Formats.Nut;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Pictures for the Don parts the game has no icon for, drawn from don3d's own textures as the pickers show them: a
/// puchi chara's sprite cut to its figure, a make on the drum face (<see cref="Sync.AssetBridge.Puchi"/>,
/// <see cref="Sync.AssetBridge.Make"/>). Native surfaces "don-part:puchi:ID" and "don-part:make:ID", drawn on a worker, one
/// at a time, the loading icon until then.
/// </summary>
internal sealed class DonPartIcons(SdlApplication application, LoadingIcon loading, Func<string?> donRoot)
{
    private const string Prefix = "don-part:";
    private readonly Dictionary<string, RenderTextureId?> _uploaded = [];
    private readonly Dictionary<string, Task<SKBitmap?>> _drawing = [];
    private Task _last = Task.CompletedTask;

    public static LumenNativeSurfaceKey Key(string part, int id) => new($"{Prefix}{part}:{id}");

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        if (!key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        var parts = key.Value.Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[2], out var number) || number is not (> 0 and < 1000) || donRoot() is not { } root)
            return null;
        return Picture(key.Value, () => parts[1] switch
        {
            "puchi" => texture(Path.Combine(root, "parts", "acc", $"acc_{number:000}000.nut"), 0) is { Width: > 16 } sprite ? Sync.AssetBridge.Puchi(sprite) : null,
            "make" => texture(Path.Combine(root, "parts", "paint", $"paint_{number:000}000.nut"), 4) is { } paint ? Sync.AssetBridge.Make(paint) : null,
            _ => null,
        });
    }

    /// <summary>A named picture (null: there is none), drawn on a worker the first time it is asked for.</summary>
    public RenderTextureId? Picture(string name, Func<SKBitmap?> draw)
    {
        if (_uploaded.TryGetValue(name, out var known))
            return known;
        if (!_drawing.TryGetValue(name, out var drawing))
            _last = _drawing[name] = drawing = _last.ContinueWith(_ => draw(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        if (!drawing.IsCompleted)
            return loading.Texture;
        _drawing.Remove(name);
        if (drawing.Exception is { } failed)
            Console.Error.WriteLine($"Picture {name} could not be drawn: {failed.InnerException?.Message}");
        using var picture = drawing.IsCompletedSuccessfully ? drawing.Result : null;
        return _uploaded[name] = picture is null ? null : Upload(application, picture);
    }

    // Straight RGBA, as uploads take it (the pictures are drawn premultiplied).
    internal static RenderTextureId Upload(SdlApplication application, SKBitmap picture)
    {
        var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var straight = new SKBitmap(info);
        picture.PeekPixels().ReadPixels(info, straight.GetPixels(), info.RowBytes, 0, 0);
        var rgba = straight.Bytes;
        return application.UploadRgba8((uint)info.Width, (uint)info.Height, rgba);
    }

    private static SKBitmap? texture(string path, int index)
    {
        if (!File.Exists(path) || NutFile.Parse(File.ReadAllBytes(path)) is not { } nut || index >= nut.Textures.Length)
            return null;
        var texture = nut.Textures[index];
        var bitmap = new SKBitmap(new SKImageInfo(texture.Width, texture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(NutTextureDecoder.DecodeRgba8(texture), 0, bitmap.GetPixels(), texture.Width * texture.Height * 4);
        return bitmap;
    }
}
