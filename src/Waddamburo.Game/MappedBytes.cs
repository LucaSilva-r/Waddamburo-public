using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace Waddamburo.Game;

/// <summary>
/// A file's bytes without an array of its own: textures read into large arrays made the GC collect in full, pausing the
/// picture, every few files while the screens ahead loaded. The pages are the system's to drop, and the mapping goes
/// with its last reader (the handles' finalizers).
/// </summary>
internal sealed unsafe class MappedBytes : MemoryManager<byte>
{
    private static readonly bool Enabled = !(AppContext.TryGetSwitch("Waddamburo.Switch", out var onSwitch) && onSwitch);

    private readonly MemoryMappedViewAccessor _view;
    private readonly byte* _start;
    private readonly int _length;

    private MappedBytes(MemoryMappedViewAccessor view, int length)
    {
        (_view, _length) = (view, length);
        byte* start = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref start);
        view.SafeMemoryMappedViewHandle.ReleasePointer(); // the view lives as long as this does
        _start = start + view.PointerOffset;
    }

    /// <summary>The file's bytes: mapped, or read where that is not to be had (the Switch, an empty file).</summary>
    public static ReadOnlyMemory<byte> Read(string path)
    {
        if (!Enabled)
            return File.ReadAllBytes(path);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1);
            using var map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
            var length = checked((int)file.Length);
            var bytes = new MappedBytes(map.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read), length);
            bytes.readAll();
            return bytes.Memory;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException and not FileNotFoundException)
        {
            return File.ReadAllBytes(path);
        }
    }

    // Every page once, here on the loading thread: else the first read from the disk is the upload's, on the one that draws.
    private void readAll()
    {
        for (var at = 0; at < _length; at += 4096)
            _ = Volatile.Read(ref _start[at]);
    }

    public override Span<byte> GetSpan() => new(_start, _length);

    public override MemoryHandle Pin(int elementIndex = 0) => new(_start + elementIndex, default, this);

    public override void Unpin()
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _view.Dispose();
    }
}
