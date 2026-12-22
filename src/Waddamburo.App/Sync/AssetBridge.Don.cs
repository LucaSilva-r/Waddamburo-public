using System.Net;
using System.Text.Json;
using SkiaSharp;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Sync;

/// <summary>
/// The Don-chan preview for TaikOnline's costume and avatar pages, drawn by the game's own Don renderer (a slot no
/// one sees on screen) from the player's game files. <c>GET /don/stream</c>: frames as a multipart PNG stream an
/// <c>img</c> shows (transparent, so the page's backdrop shows through); <c>POST /don/state</c>: what to show (JSON,
/// sent as text/plain so no preflight); <c>GET /don/snapshot.png</c>: the next frame, for a profile picture.
/// Drawn only while someone watches.
/// </summary>
internal sealed partial class AssetBridge
{
    private const string Boundary = "waddamburoframe";

    /// <summary>What the page shows: costume ids as the game numbers them (kigurumi 0 = parts), colours 0xRRGGBB
    /// (null: Don-chan's), a looping motion, the camera turn in degrees.</summary>
    internal sealed record DonState(int Kigurumi, int Head, int Body, int Make, int Puchi, int Variant,
        (uint Face, uint Body, uint Limb)? Colors, string Motion, float Yaw, float Pitch, int? Expression = null, double? Hold = null)
    {
        public static readonly DonState Default = new(0, 0, 0, 0, 0, 0, null, "don_select_loop", 0, 0);
    }

    private volatile string? _donRoot; // for the motion list

    private volatile DonState _state = DonState.Default;
    private DonState? _applied;
    private long _stateVersion, _appliedVersion; // posts received; the last one Tick applied
    private int _viewers, _snapshots;
    private readonly object _frameLock = new();
    private byte[]? _frame; // the latest frame, PNG
    private long _frameNumber;
    private SdlDonRenderer? _ownRenderer; // when the frontend draws no Don of its own
    private SdlDonRenderer? _renderer;

    /// <summary>Each game tick, on the SDL thread: draws the preview while a page watches.</summary>
    public void Tick(SdlApplication application, SdlDonRenderer? shared, string? donRoot)
    {
        _donRoot ??= shared?.AssetRoot ?? donRoot;
        var wanted = Volatile.Read(ref _viewers) > 0 || Volatile.Read(ref _snapshots) > 0;
        if (!wanted)
        {
            if (_renderer is not null)
                _renderer.PreviewActive = false;
            return;
        }
        if (_renderer is null)
        {
            if (shared is null && donRoot is null)
                return;
            // ponytail: an own renderer stays until exit once a page asked (the Drumhead frontend has no Don).
            _renderer = shared ?? (_ownRenderer = application.CreateDonRenderer(donRoot!));
            _renderer.PreviewCaptured = captured;
        }
        if (_renderer == _ownRenderer)
            _renderer.Advance(); // the game advances its own Don
        var version = Interlocked.Read(ref _stateVersion);
        var state = _state;
        if (state != _applied)
        {
            const int slot = SdlDonRenderer.PreviewSlot;
            if (state.Kigurumi != _applied?.Kigurumi || state.Head != _applied.Head || state.Body != _applied.Body
                || state.Make != _applied.Make || state.Variant != _applied.Variant)
                _renderer.SetCostume(slot, state.Kigurumi > 0 ? state.Kigurumi : null, state.Head, state.Body, state.Make, state.Variant);
            if (state.Puchi != _applied?.Puchi)
                _renderer.SetAccessory(slot, state.Puchi);
            if (state.Motion != _applied?.Motion)
                try
                {
                    _renderer.SetMotion(slot, null, state.Motion);
                }
                catch (Exception exception) when (exception is FileNotFoundException or InvalidDataException or ArgumentException)
                {
                }
            _renderer.SetColors(slot, state.Colors);
            _renderer.HoldPreview(state.Hold);
            _renderer.PreviewExpression = state.Expression;
            _renderer.SetModelRotation(slot, state.Yaw, state.Pitch, 0);
            _applied = state;
        }
        _renderer.PreviewActive = true;
        Interlocked.Exchange(ref _appliedVersion, version);
    }

    private void captured(byte[] rgba, int width, int height) => ThreadPool.QueueUserWorkItem(_ =>
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var pixmap = bitmap.PeekPixels();
        // Fast over small: it only crosses this computer.
        using var png = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.NoFilters, 1))!;
        lock (_frameLock)
        {
            _frame = png.ToArray();
            _frameNumber++;
            Monitor.PulseAll(_frameLock);
        }
    });

    private bool don(HttpListenerContext context, string what)
    {
        var request = context.Request;
        switch (what, request.HttpMethod)
        {
            case ("state", "POST") when Origin(request.Headers["Origin"]) is not null:
                using (var reader = new StreamReader(request.InputStream))
                    _state = ParseState(reader.ReadToEnd());
                Interlocked.Increment(ref _stateVersion);
                context.Response.StatusCode = 204;
                return true;
            case ("motions", "GET"):
                // Every motion file but the bind pose (the Don's own motions only: the puchi's live elsewhere).
                var names = _donRoot is { } root && Directory.Exists(Path.Combine(root, "ani"))
                    ? Directory.EnumerateFiles(Path.Combine(root, "ani"), "don_*.bin").Select(Path.GetFileNameWithoutExtension)
                        .Where(static name => name != "don_bind").Order(StringComparer.Ordinal).ToArray()
                    : [];
                write(context.Response, "application/json", JsonSerializer.SerializeToUtf8Bytes(names!, BridgeJson.Default.StringArray));
                return true;
            case ("parts", "GET"):
                // The ids this install has a model (or make, puchi) for, by the pages' slot names: a part
                // missing here is drawn as the default one, so the pages mark it.
                write(context.Response, "application/json", JsonSerializer.SerializeToUtf8Bytes(Parts(_donRoot), BridgeJson.Default.Parts));
                return true;
            case ("stream", "GET"):
                stream(context.Response);
                return true;
            case ("snapshot.png", "GET"):
                Interlocked.Increment(ref _snapshots);
                try
                {
                    // A frame drawn once the game has applied the state sent before this (reads in flight: a few later).
                    var wanted = Interlocked.Read(ref _stateVersion);
                    for (var wait = 0; wait < 300 && Interlocked.Read(ref _appliedVersion) < wanted; wait++)
                        Thread.Sleep(10);
                    if (nextFrame(Interlocked.Read(ref _frameNumber) + 3, TimeSpan.FromSeconds(3)) is not { } png)
                        return false;
                    context.Response.AddHeader("Cache-Control", "no-store");
                    write(context.Response, "image/png", png.Frame);
                }
                finally
                {
                    Interlocked.Decrement(ref _snapshots);
                }
                return true;
            default:
                return false;
        }
    }

    private void stream(HttpListenerResponse response)
    {
        response.ContentType = $"multipart/x-mixed-replace; boundary={Boundary}";
        response.AddHeader("Cache-Control", "no-store");
        response.SendChunked = true;
        Interlocked.Increment(ref _viewers);
        try
        {
            var output = response.OutputStream;
            long shown = 0;
            while (nextFrame(shown + 1, TimeSpan.FromSeconds(5)) is { } next)
            {
                shown = next.Number;
                var header = System.Text.Encoding.ASCII.GetBytes(
                    $"--{Boundary}\r\nContent-Type: image/png\r\nContent-Length: {next.Frame.Length}\r\n\r\n");
                output.Write(header);
                output.Write(next.Frame);
                output.Write("\r\n"u8);
                output.Flush();
            }
        }
        catch (Exception exception) when (exception is IOException or HttpListenerException or ObjectDisposedException)
        {
            // The page went away.
        }
        finally
        {
            Interlocked.Decrement(ref _viewers);
        }
    }

    /// <summary>The first frame numbered <paramref name="from"/> or later, waiting for it; null if none came.</summary>
    private (byte[] Frame, long Number)? nextFrame(long from, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (_frameLock)
        {
            while (_frameNumber < from || _frame is null)
            {
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !Monitor.Wait(_frameLock, left))
                    return null;
            }
            return (_frame, _frameNumber);
        }
    }

    /// <summary>The page's state: <c>{"kigurumi":0,"head":3,"body":5,"make":1,"puchi":0,"variant":0,
    /// "colors":["#f94c2c","#6cc3c6","#f8f0dc"],"motion":"don_select_loop","yaw":0,"pitch":0,"expression":4,"frame":0.5}</c>;
    /// colours face, body, limb; expression a face frame 0-11 (else the motion's); frame holds the motion at a point
    /// 0-1 (else it plays). Anything missing or malformed keeps its default.</summary>
    internal static DonState ParseState(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            int number(string name) => root.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) ? Math.Clamp(parsed, 0, 999) : 0;
            float angle(string name) => root.TryGetProperty(name, out var value) && value.TryGetSingle(out var parsed) && float.IsFinite(parsed)
                ? Math.Clamp(parsed, -360, 360) : 0;
            (uint, uint, uint)? colors = null;
            if (root.TryGetProperty("colors", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() == 3
                && list.EnumerateArray().Select(static c => c.ValueKind == JsonValueKind.String ? hex(c.GetString()!) : null).ToArray() is
                    [{ } face, { } body, { } limb])
                colors = (face, body, limb);
            var motion = root.TryGetProperty("motion", out var m) && m.ValueKind == JsonValueKind.String
                && m.GetString() is { Length: > 0 and < 64 } name && name.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? name : DonState.Default.Motion;
            int? expression = root.TryGetProperty("expression", out var e) && e.TryGetInt32(out var frameIndex) && frameIndex is >= 0 and < 12 ? frameIndex : null;
            double? hold = root.TryGetProperty("frame", out var f) && f.TryGetDouble(out var at) && at is >= 0 and <= 1 ? at : null;
            return new(number("kigurumi"), number("head"), number("body"), number("make"), number("puchi"), number("variant"),
                colors, motion, angle("yaw"), angle("pitch"), expression, hold);
        }
        catch (JsonException)
        {
            return DonState.Default;
        }

        static uint? hex(string text) => text is ['#', .. var digits] && digits.Length == 6
            && uint.TryParse(digits, System.Globalization.NumberStyles.HexNumber, null, out var value) ? value : null;
    }

    internal static Dictionary<string, int[]> Parts(string? root)
    {
        int[] ids(string folder, string prefix, string extension) =>
            root is not null && Directory.Exists(Path.Combine(root, folder))
                ? [.. Directory.EnumerateFiles(Path.Combine(root, folder), $"{prefix}_???000.{extension}")
                    .Select(path => int.TryParse(Path.GetFileName(path).AsSpan(prefix.Length + 1, 3), out var id) ? id : -1)
                    .Where(static id => id >= 0).Order()]
                : [];
        return new()
        {
            ["kigurumi"] = ids("full/cos", "cos", "nud"),
            ["head"] = ids("parts/head", "head", "nud"),
            ["body"] = ids("parts/body", "body", "nud"),
            ["face"] = ids("parts/paint", "paint", "nut"),
            ["puchi"] = ids("parts/acc", "acc", "nut"),
        };
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string[]), TypeInfoPropertyName = "StringArray")]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, int[]>), TypeInfoPropertyName = "Parts")]
internal sealed partial class BridgeJson : System.Text.Json.Serialization.JsonSerializerContext;
