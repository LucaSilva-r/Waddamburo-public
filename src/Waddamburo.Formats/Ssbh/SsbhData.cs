using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Ssbh;

/// <summary>
/// An SSBH container ("HBSS", then a 4-byte magic and u16 major/minor at 0x10, fields from 0x18).
/// Every pointer is a little-endian u64 relative to the pointer's own position; 0 is null. Arrays
/// are a pointer plus a u64 count. Layouts follow ultimate-research/ssbh_lib (MIT).
/// </summary>
internal readonly struct SsbhData
{
    public const int Body = 0x18;

    private readonly ReadOnlyMemory<byte> _data;

    private SsbhData(ReadOnlyMemory<byte> data) => _data = data;

    public ReadOnlySpan<byte> Span => _data.Span;

    public int Length => _data.Length;

    public static SsbhData Open(ReadOnlyMemory<byte> data, string magic, ushort major, ushort minor)
    {
        var span = data.Span;
        if (span.Length < Body || !span[..4].SequenceEqual("HBSS"u8))
            throw new FormatReadException("Not an SSBH file", 0, Body, span.Length);
        if (!span.Slice(0x10, 4).SequenceEqual(Encoding.ASCII.GetBytes(magic)))
            throw new FormatReadException($"SSBH file is not {magic}", 0x10, 4, 4);
        var (fileMajor, fileMinor) = (BinaryPrimitives.ReadUInt16LittleEndian(span[0x14..]), BinaryPrimitives.ReadUInt16LittleEndian(span[0x16..]));
        if (fileMajor != major || fileMinor != minor)
            throw new FormatReadException($"Unsupported {magic} version {fileMajor}.{fileMinor} (expected {major}.{minor})", 0x14, 4, 4);
        return new SsbhData(data);
    }

    public ReadOnlySpan<byte> Slice(long offset, long length)
    {
        if (offset < 0 || length < 0 || offset + length > _data.Length)
            throw new FormatReadException("SSBH read is out of range", Math.Max(0, offset), length, _data.Length);
        return _data.Span.Slice((int)offset, (int)length);
    }

    public ReadOnlyMemory<byte> Memory(long offset, long length)
    {
        Slice(offset, length);
        return _data.Slice((int)offset, (int)length);
    }

    public ushort U16(long offset) => BinaryPrimitives.ReadUInt16LittleEndian(Slice(offset, 2));
    public short I16(long offset) => BinaryPrimitives.ReadInt16LittleEndian(Slice(offset, 2));
    public uint U32(long offset) => BinaryPrimitives.ReadUInt32LittleEndian(Slice(offset, 4));
    public ulong U64(long offset) => BinaryPrimitives.ReadUInt64LittleEndian(Slice(offset, 8));
    public float F32(long offset) => BinaryPrimitives.ReadSingleLittleEndian(Slice(offset, 4));

    /// <summary>Absolute target of the pointer at <paramref name="offset"/>, or null.</summary>
    public long? Pointer(long offset)
    {
        var relative = U64(offset);
        if (relative == 0)
            return null;
        if (relative > (ulong)_data.Length)
            throw new FormatReadException("SSBH pointer is out of range", offset, 8, _data.Length);
        return offset + (long)relative;
    }

    /// <summary>(start, count) of the array at <paramref name="offset"/>; a null array is empty.</summary>
    public (long Start, int Count) Array(long offset, int elementSize)
    {
        var start = Pointer(offset);
        var count = U64(offset + 8);
        if (start is null)
            return (0, 0);
        if (count > (ulong)(_data.Length / Math.Max(1, elementSize)))
            throw new FormatReadException("SSBH array count is out of range", offset + 8, 8, _data.Length);
        Slice(start.Value, (long)count * elementSize);
        return (start.Value, (int)count);
    }

    public ReadOnlyMemory<byte> Bytes(long offset)
    {
        var (start, count) = Array(offset, 1);
        return count == 0 ? ReadOnlyMemory<byte>.Empty : Memory(start, count);
    }

    public string? String(long offset)
    {
        if (Pointer(offset) is not { } start)
            return null;
        var rest = Slice(start, _data.Length - start);
        var end = rest.IndexOf((byte)0);
        if (end < 0)
            throw new FormatReadException("SSBH string is not terminated", start);
        return Encoding.UTF8.GetString(rest[..end]);
    }

    /// <summary>A column-major 4x4 (four column vectors) as a System.Numerics row-vector matrix.</summary>
    public Matrix4x4 Matrix(long offset)
    {
        var m = new float[16];
        for (var index = 0; index < 16; index++)
            m[index] = F32(offset + 4 * index);
        // Column c of the file is row c of System.Numerics (v * M convention): the same 16 floats.
        return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
    }
}
