using SkiaSharp;
using Waddamburo.Formats.Nut;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Pictures for the Don parts the game has no icon for, drawn from don3d's own textures as the pickers show them: a
/// puchi chara's sprite cut to its figure, a make on the drum face (<see cref="Sync.AssetBridge.Puchi"/>,
/// <see cref="Sync.AssetBridge.Make"/>). Native surfaces "don-part:puchi:ID" and "don-part:make:ID", uploaded on first use.
/// </summary>
internal sealed class DonPartIcons(SdlApplication application, Func<string?> donRoot)
{
    private const string Prefix = "don-part:";
    private readonly Dictionary<string, RenderTextureId?> _uploaded = [];

    public static LumenNativeSurfaceKey Key(string part, int id) => new($"{Prefix}{part}:{id}");

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        if (!key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        if (_uploaded.TryGetValue(key.Value, out var known))
            return known;
        var parts = key.Value.Split(':');
        RenderTextureId? id = null;
        if (parts.Length == 3 && int.TryParse(parts[2], out var number) && number is > 0 and < 1000 && donRoot() is { } root)
            using (var picture = parts[1] switch
            {
                "puchi" => texture(Path.Combine(root, "parts", "acc", $"acc_{number:000}000.nut"), 0) is { Width: > 16 } sprite ? Sync.AssetBridge.Puchi(sprite) : null,
                "make" => texture(Path.Combine(root, "parts", "paint", $"paint_{number:000}000.nut"), 4) is { } paint ? Sync.AssetBridge.Make(paint) : null,
                _ => null,
            })
                if (picture is not null)
                    id = Upload(application, picture);
        return _uploaded[key.Value] = id;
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
