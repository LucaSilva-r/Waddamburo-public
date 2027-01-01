using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Bgfx;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// The costumes' pictures of an installation without its own (Nijiiro's): Don-chan in each, standing still. One at a time,
/// a worker looks for the picture in <see cref="PortraitCache"/> or reads the costume's model; the render thread only
/// uploads and draws it, frees the model again and hands the picture back to a worker to keep.
/// </summary>
public sealed unsafe partial class SdlDonRenderer
{
    private const int PortraitSlot = PreviewSlot + 1;
    private const float PortraitUnits = 128; // about a card's picture; drawn at twice its pixels, the shrinking smooths it
    private const int PortraitsKept = 48; // three pages of cards (100 MB at 4K): the longest unseen goes first
    private const int PortraitVersion = 2; // a change of how they are drawn: the kept ones are drawn again

    private readonly Dictionary<(int Type, int Id), Portrait> _portraits = [];
    private readonly LinkedList<(int Type, int Id)> _portraitsSeen = [];
    // Asked for and not drawn yet, in order, with the frame they were last asked in: a page left behind is not drawn.
    private readonly OrderedDictionary<(int Type, int Id), long> _portraitsWanted = [];
    private readonly HashSet<(int Type, int Id)> _portraitsFailed = [];
    private ((int Type, int Id) Costume, Task<PortraitSource> Source)? _portraitLoading;
    private long _portraitFrame;
    private Vector3 _portraitView;

    // A picture on its way back from the GPU, and the file it goes to.
    private bgfx.TextureHandle _portraitReadback = new() { idx = ushort.MaxValue };
    private byte* _portraitPixels;
    private uint _portraitReadbackSide;
    private (uint Frame, string File)? _portraitSaving;

    // A drawn one owns its frame buffer, one from the cache its texture.
    private readonly record struct Portrait(RenderTextureId TextureId, bgfx.FrameBufferHandle? Drawn, bgfx.TextureHandle? Loaded);

    // Its kept pixels, or the costume's parts to draw it from; and where it is kept (null: nowhere).
    private sealed record PortraitSource(byte[]? Pixels, NijiiroParts? Parts, string? File);

    /// <summary>The folder drawn costume pictures are kept in, so they are drawn once; null: for this session only.</summary>
    public string? PortraitCache { get; set; }

    /// <summary>
    /// A costume's picture. Types as <see cref="HasCostume"/>'s, and 6 a make. False: on its way, ask again each frame it
    /// is on screen. Null: there is none (a broken file; Green's).
    /// </summary>
    public bool TryPortrait(int type, int id, out RenderTextureId? picture)
    {
        picture = null;
        if (!_nijiiro)
            return true;
        if (_portraits.TryGetValue((type, id), out var drawn))
        {
            if (_portraitsSeen.Last?.Value != (type, id))
            {
                _portraitsSeen.Remove((type, id));
                _portraitsSeen.AddLast((type, id));
            }
            picture = drawn.TextureId;
            return true;
        }
        if (_portraitsFailed.Contains((type, id)))
            return true;
        _portraitsWanted[(type, id)] = _portraitFrame;
        return false;
    }

    // One step a frame.
    private void recordPortraits(uint pixels)
    {
        savePortrait();
        if (_portraitLoading is var (costume, loading))
        {
            // The read back is one at a time: the next picture is drawn once the last one is out.
            if (!loading.IsCompleted || _portraitSaving is not null)
                return;
            _portraitLoading = null;
            _portraitsWanted.Remove(costume);
            if (loading.Exception is { } failed)
            {
                Console.Error.WriteLine($"Costume picture {costume.Type}:{costume.Id} could not be drawn: {failed.InnerException?.Message}");
                _portraitsFailed.Add(costume);
            }
            else if (loading.Result is { Pixels: { } kept })
            {
                var side = (uint)MathF.Sqrt(kept.Length / 4);
                var texture = BgfxSupport.CreateRgba8(side, side, kept);
                addPortrait(costume, new(_compositor.RegisterBorrowedTexture(texture), null, texture));
            }
            else
                drawPortrait(costume, pixels, loading.Result.Parts!, loading.Result.File);
        }
        while (_portraitsWanted.Count > 0 && _portraitsWanted.GetAt(0) is var (next, asked))
        {
            if (asked < _portraitFrame - 1)
            {
                _portraitsWanted.RemoveAt(0);
                continue;
            }
            var (whole, head, body, paint) = portraitCostume(next);
            var parts = nijiiroCostume(whole, head, body, paint, 0);
            // (The caches are the render thread's: what they lack is found out here.)
            var missing = missingParts(parts.Models, parts.Face);
            _portraitLoading = (next, Task.Run(() => loadPortrait(next, pixels, parts, missing)));
            break;
        }
        _portraitFrame++;
    }

    private static (int? Whole, int Head, int Body, int Paint) portraitCostume((int Type, int Id) costume)
    {
        var (type, id) = costume;
        return (type == 3 && id > 0 ? id : null, type == 5 ? id : 0, type == 4 ? id : 0, type == 6 ? id : 0);
    }

    // On a worker.
    private PortraitSource loadPortrait((int Type, int Id) costume, uint pixels, (string[] Models, string Face) parts, (string[] Models, string? Face) missing)
    {
        string? file = null;
        if (PortraitCache is { } folder)
        {
            // Another model under the same number (a mod, another version) has another name.
            var stamp = new FileStamp();
            foreach (var path in parts.Models.Append(parts.Face))
                stamp.Add(new FileInfo(resolveAsset(path)));
            var flipped = bgfx.get_caps()->originBottomLeft != 0 ? "b" : "";
            file = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{costume.Type}-{costume.Id:000}-{pixels}{flipped}-{PortraitVersion}-{stamp.Value:x16}"));
            if (ReadPicture(file, pixels) is { } kept)
                return new(kept, null, file);
        }
        return new(null, readNijiiroParts(missing.Models, missing.Face), file);
    }

    private void drawPortrait((int Type, int Id) costume, uint pixels, NijiiroParts parts, string? keepAs)
    {
        _portraitView = costume.Type switch // (moved by, closer by)
        {
            5 => new(0, -0.15f, 1.35f), // the head, room for hats
            6 => new(0, 0, 1.7f), // the face: plain Don-chan fills it
            _ => new(0.05f, -0.08f, 1.15f), // the widest costumes just fit: what they carry stands behind and over him
        };
        var (meshes, textures) = (_ownedMeshes.Count, _ownedTextures.Count);
        var added = uploadNijiiroParts(parts);
        var (whole, head, body, paint) = portraitCostume(costume);
        SetCostume(PortraitSlot, whole, head, body, paint);
        var target = _targets[PortraitSlot] = createTarget((pixels, pixels));
        recordPlayer(PortraitSlot);
        // Drawn this frame and never again: its first pass and the model only it needed go (bgfx keeps them until the
        // frame is out). A page of costumes would fill a small GPU's memory.
        bgfx.destroy_frame_buffer(target.Model);
        (_meshes[PortraitSlot], _faceTextures[PortraitSlot]) = ([], []);
        foreach (var path in added.Models)
            _modelCache.Remove(path);
        if (added.Face is { } face)
            _faceCache.Remove((face, false));
        foreach (var mesh in _ownedMeshes.Skip(meshes))
        {
            bgfx.destroy_vertex_buffer(mesh.VertexBuffer);
            bgfx.destroy_index_buffer(mesh.IndexBuffer);
        }
        foreach (var texture in _ownedTextures.Skip(textures))
            bgfx.destroy_texture(texture);
        _ownedMeshes.RemoveRange(meshes, _ownedMeshes.Count - meshes);
        _ownedTextures.RemoveRange(textures, _ownedTextures.Count - textures);
        addPortrait(costume, new(target.TextureId, target.Post, null));
        if (keepAs is not { } file)
            return;
        if (_portraitReadbackSide != pixels)
        {
            freePortraitReadback();
            _portraitReadback = bgfx.create_texture_2d((ushort)pixels, (ushort)pixels, false, 1, bgfx.TextureFormat.RGBA8,
                (ulong)(bgfx.TextureFlags.BlitDst | bgfx.TextureFlags.ReadBack), null, 0);
            _portraitPixels = (byte*)NativeMemory.Alloc(pixels * pixels * 4);
            _portraitReadbackSide = pixels;
        }
        var destination = new bgfx.TextureRegion { handle = _portraitReadback };
        var picture = new bgfx.TextureRegion { handle = bgfx.get_texture(target.Post, 0) };
        bgfx.blit(PortraitBlitView, &destination, &picture);
        _portraitSaving = (bgfx.read_texture(&destination, _portraitPixels), file);
    }

    private void addPortrait((int Type, int Id) costume, Portrait portrait)
    {
        _portraits[costume] = portrait;
        _portraitsSeen.AddLast(costume);
        if (_portraitsSeen.Count <= PortraitsKept || _portraitsSeen.First is not { Value: var oldest })
            return;
        _portraitsSeen.RemoveFirst();
        _portraits.Remove(oldest, out var gone);
        _compositor.UnregisterBorrowedTexture(gone.TextureId);
        freePortrait(gone);
    }

    private static void freePortrait(Portrait portrait)
    {
        if (portrait.Drawn is { } drawn)
            bgfx.destroy_frame_buffer(drawn);
        if (portrait.Loaded is { } loaded)
            bgfx.destroy_texture(loaded);
    }

    private void savePortrait()
    {
        if (_portraitSaving is not var (frame, file) || BgfxSupport.CurrentFrame < frame)
            return;
        _portraitSaving = null;
        var pixels = new ReadOnlySpan<byte>(_portraitPixels, checked((int)(_portraitReadbackSide * _portraitReadbackSide * 4))).ToArray();
        Task.Run(() =>
        {
            try
            {
                WritePicture(file, pixels);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Costume picture not kept: {exception.Message}");
            }
        });
    }

    private void freePortraitReadback()
    {
        if (_portraitReadback.Valid)
            bgfx.destroy_texture(_portraitReadback);
        if (_portraitPixels != null)
            NativeMemory.Free(_portraitPixels);
        _portraitReadback = new() { idx = ushort.MaxValue };
        _portraitPixels = null;
    }

    /// <summary>Keeps a square picture's pixels, compressed; there whole or not at all.</summary>
    public static void WritePicture(string file, byte[] rgba)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var packed = new ZLibStream(File.Create(file + ".part"), CompressionLevel.Optimal))
            packed.Write(rgba);
        File.Move(file + ".part", file, overwrite: true);
    }

    /// <summary>A kept picture's pixels; null: none, or not one of this size.</summary>
    public static byte[]? ReadPicture(string file, uint side)
    {
        try
        {
            using var packed = new ZLibStream(File.OpenRead(file), CompressionMode.Decompress);
            var rgba = new byte[checked((int)(side * side * 4))];
            packed.ReadExactly(rgba);
            return packed.ReadByte() == -1 ? rgba : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // FNV-1a over files' sizes and times (HashCode differs each session).
    private struct FileStamp()
    {
        public ulong Value { get; private set; } = 14695981039346656037;

        public void Add(FileInfo file)
        {
            foreach (var part in (ReadOnlySpan<long>)[file.Length, file.LastWriteTimeUtc.Ticks])
                for (var shift = 0; shift < 64; shift += 8)
                    Value = (Value ^ (byte)(part >> shift)) * 1099511628211;
        }
    }
}
