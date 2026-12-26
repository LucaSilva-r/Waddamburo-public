using System.Collections.Concurrent;
using System.Net;
using SkiaSharp;
using Waddamburo.Formats.Nut;

namespace Waddamburo.App.Sync;

/// <summary>
/// Serves the player's own Green costume art to TaikOnline's pages on http://localhost:8382, so the website never
/// hosts the game's art (TaikOnline's lib/waddamburo-bridge). Loopback only. <c>GET /health</c> answers the
/// TaikOnline origins (CORS) with the versions it has; <c>GET /icons/green/&lt;slot&gt;/&lt;id&gt;.png</c> is one
/// icon, slot kigurumi, head, body, face (make) or puchi, by in-game id. <c>/don/*</c> is the Don-chan preview
/// (AssetBridge.Don.cs).
/// </summary>
internal sealed partial class AssetBridge : IDisposable
{
    public const int Port = 8382;

    private readonly HttpListener _listener = new();
    private readonly string _data; // USRDIR/data
    private readonly ConcurrentDictionary<string, byte[]?> _icons = new();
    private readonly ConcurrentDictionary<string, NutFile?> _packs = new();

    private AssetBridge(string data) => _data = data;

    /// <summary>Starts serving Green's art from <paramref name="data"/> (USRDIR/data); null when it has none or the
    /// port is taken (another Waddamburo).</summary>
    public static AssetBridge? Start(string data)
    {
        if (!Directory.Exists(Path.Combine(data, "nutdata")))
            return null;
        var bridge = new AssetBridge(data);
        try
        {
            bridge._listener.Prefixes.Add($"http://localhost:{Port}/");
            bridge._listener.Start();
        }
        catch (Exception exception) when (exception is HttpListenerException or PlatformNotSupportedException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Asset bridge: can't listen on port {Port}: {exception.Message}");
            return null;
        }
        new Thread(bridge.serve) { IsBackground = true, Name = "Asset bridge" }.Start();
        return bridge;
    }

    public void Dispose() => _listener.Close();

    private void serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = _listener.GetContext();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            ThreadPool.QueueUserWorkItem(_ => answer(context));
        }
    }

    private void answer(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            if (Origin(context.Request.Headers["Origin"]) is { } origin)
                response.AddHeader("Access-Control-Allow-Origin", origin);
            var path = context.Request.Url?.AbsolutePath.Trim('/').Split('/') ?? [];
            if (path is ["health"])
            {
                write(response, "application/json", """{"versions":["green"]}"""u8.ToArray());
            }
            else if (path is ["icons", "green", var slot, var file] && file.EndsWith(".png", StringComparison.Ordinal)
                && int.TryParse(file[..^4], out var id) && id is >= 0 and < 1000
                && _icons.GetOrAdd($"{slot}/{id}", _ => icon(slot, id)) is { } png)
            {
                // Local and cheap: always fresh, so a changed icon (or another game install) shows at once.
                response.AddHeader("Cache-Control", "no-cache");
                write(response, "image/png", png);
            }
            else if (path is ["puchi", var puchiId, var frameFile] && int.TryParse(puchiId, out var puchi) && puchi is > 0 and < 1000
                && frameFile is "0.png" or "1.png"
                && _icons.GetOrAdd($"puchi-frame/{puchi}/{frameFile[0]}", _ => PuchiFrame(puchi, frameFile[0] - '0')) is { } frame)
            {
                // The avatar editor's 2D puchi: one of its sprite's two frames, whole (256 px).
                response.AddHeader("Cache-Control", "no-cache");
                write(response, "image/png", frame);
            }
            else if (path is ["don", var what] && don(context, what))
            {
            }
            else
            {
                response.StatusCode = 404;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Asset bridge: {context.Request.Url?.AbsolutePath}: {exception.Message}");
            response.StatusCode = 500;
        }
        finally
        {
            response.Close();
        }
    }

    /// <summary>The TaikOnline sites (and a local one) that may read the bridge's answers; null for anything else.</summary>
    internal static string? Origin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && (uri.Host is "taikonline.com" or "localhost" || uri.Host.EndsWith(".taikonline.com", StringComparison.Ordinal))
            ? origin
            : null;

    private static void write(HttpListenerResponse response, string type, byte[] body)
    {
        response.ContentType = type;
        response.ContentLength64 = body.Length;
        response.OutputStream.Write(body);
    }

    private byte[]? icon(string slot, int id) => slot switch
    {
        // The pickers' icon catalogs: one NUT, texture index = id.
        "kigurumi" => packed("costume_icon", id),
        "head" => packed("costume_head_icon", id),
        "body" => packed("costume_body_icon", id),
        "puchi" => texture(Path.Combine("don3d", "parts", "acc", $"acc_{id:000}000.nut"), 0) is { Width: > 16 } puchi ? Png(Puchi(puchi)) : null,
        "face" => texture(Path.Combine("don3d", "parts", "paint", $"paint_{id:000}000.nut"), 4) is { } paint ? Png(Make(paint)) : null,
        _ => null,
    };

    private byte[]? PuchiFrame(int id, int frame)
    {
        if (texture(Path.Combine("don3d", "parts", "acc", $"acc_{id:000}000.nut"), 0) is not { Width: > 16 } sprite)
            return null;
        using (sprite)
        {
            var two = sprite.Width == 2 * sprite.Height;
            var cell = new SKBitmap(sprite.Height, sprite.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            return sprite.ExtractSubset(cell, SKRectI.Create(two ? frame * sprite.Height : 0, 0, sprite.Height, sprite.Height))
                ? Png(cell.Copy()) : null;
        }
    }

    private byte[]? packed(string kind, int id)
    {
        // ponytail: Green's own pack folder; other releases name theirs differently (S10100-1, ST9100-1, ...).
        var image = texture(Path.Combine("nutdata", "S11100-1", "appendable", "00", kind, kind + ".nut"), id);
        return image is null ? null : Trim(image) is { } trimmed ? Png(trimmed) : null;
    }

    /// <summary>The icon cropped to what is drawn (the pages scale it to fill their tiles); null for an empty slot
    /// (a 16 px placeholder or nothing drawn), which the pages show as the costume's name.</summary>
    internal static SKBitmap? Trim(SKBitmap icon)
    {
        using (icon)
        {
            if (Drawn(icon, icon.Width) is not { } box || icon.Width <= 16)
                return null;
            var trimmed = new SKBitmap(box.Width, box.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            return icon.ExtractSubset(trimmed, box) ? trimmed.Copy() : null;
        }
    }

    /// <summary>The box around the drawn pixels of the left <paramref name="width"/> columns; null if none.</summary>
    private static SKRectI? Drawn(SKBitmap bitmap, int width)
    {
        int left = width, top = bitmap.Height, right = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < width; x++)
        {
            if (bitmap.GetPixel(x, y).Alpha == 0)
                continue;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        return right < 0 ? null : new SKRectI(left, top, right + 1, bottom + 1);
    }

    private SKBitmap? texture(string relative, int index)
    {
        var nut = _packs.GetOrAdd(relative, _ =>
        {
            var path = Path.Combine(_data, relative);
            return File.Exists(path) ? NutFile.Parse(File.ReadAllBytes(path)) : null;
        });
        if (nut is null || index >= nut.Textures.Length)
            return null;
        var texture = nut.Textures[index];
        var bitmap = new SKBitmap(new SKImageInfo(texture.Width, texture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(NutTextureDecoder.DecodeRgba8(texture), 0, bitmap.GetPixels(), texture.Width * texture.Height * 4);
        return bitmap;
    }

    internal static byte[] Png(SKBitmap bitmap)
    {
        using (bitmap)
        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
            return data.ToArray();
    }

    /// <summary>A puchi chara's sprite: the left frame of a two-frame strip, cropped to the figure (drawn off-centre),
    /// centred in a square of <paramref name="size"/> pixels with a small margin.</summary>
    internal static SKBitmap Puchi(SKBitmap sprite, int size = 96)
    {
        using (sprite)
        {
            var icon = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
            if (Drawn(sprite, sprite.Width == 2 * sprite.Height ? sprite.Height : sprite.Width) is not { } box)
                return icon;
            var figure = (SKRect)box;
            var scale = (size - 4) / Math.Max(figure.Width, figure.Height);
            var (w, h) = (figure.Width * scale, figure.Height * scale);
            using var canvas = new SKCanvas(icon);
            using var image = SKImage.FromBitmap(sprite);
            canvas.DrawImage(image, figure, SKRect.Create((size - w) / 2, (size - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            return icon;
        }
    }

    /// <summary>A make (face paint) has no icon in the game: its frame 4 (the regular face; one 128 px texture per
    /// frame) drawn on the drum head, rim and red face, as Green's picker shows it.</summary>
    internal static SKBitmap Make(SKBitmap frame)
    {
        using (frame)
        {
            const int size = 128;
            var icon = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(icon);
            using var oval = new SKPathBuilder();
            oval.AddOval(SKRect.Create(1, 1, 126, 126));
            using var clip = oval.Detach();
            canvas.ClipPath(clip, antialias: true);
            using var paint = new SKPaint { IsAntialias = true };
            paint.Color = new SKColor(248, 240, 220);
            canvas.DrawOval(SKRect.Create(1, 1, 126, 126), paint);
            paint.Color = new SKColor(249, 76, 44);
            var r = 64 * 6.84f / 8.81f; // the red face inside the rim (don3d disc radii)
            canvas.DrawCircle(64, 64, r, paint);
            paint.Color = new SKColor(40, 40, 40);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 3;
            canvas.DrawOval(SKRect.Create(2.5f, 2.5f, 123, 123), paint);
            // Over the rim: a full-cover make stays on the drum.
            using var image = SKImage.FromBitmap(frame);
            canvas.DrawImage(image, SKRect.Create(0, 0, size, size), new SKSamplingOptions(SKFilterMode.Linear));
            return icon;
        }
    }
}
