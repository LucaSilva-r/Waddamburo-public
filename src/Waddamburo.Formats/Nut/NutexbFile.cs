using System.Buffers.Binary;
using System.Collections.Immutable;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Nut;

/// <summary>Validated, source-backed NUTEXB texture container (linear BC7/BC3/RGBA8 array layers of the x64 data; base mip of each layer).</summary>
public sealed class NutexbFile
{
    public const int FooterLength = 0xB0;
    public const uint FormatBc7 = 0x04E0;
    public const uint FormatBc3 = 0x04A0;
    public const uint FormatRgba8 = 0x0400;

    /// <summary>
    /// Ours, never in the game's files: ASTC 4x4 blocks where the BC7 ones were (the same size), as a phone's import writes
    /// them (<see cref="WithAstc"/>). Each layer's opacity map (<see cref="NutexbLayer.Opacity"/>) follows the texture data.
    /// </summary>
    public const uint FormatAstc = 0x57A5;

    private NutexbFile(
        ushort versionMajor,
        ushort versionMinor,
        int width,
        int height,
        int depth,
        uint format,
        int mipCount,
        ImmutableArray<NutexbLayer> layers)
    {
        VersionMajor = versionMajor;
        VersionMinor = versionMinor;
        Width = width;
        Height = height;
        Depth = depth;
        Format = format;
        MipCount = mipCount;
        Layers = layers;
    }

    public ushort VersionMajor { get; }

    public ushort VersionMinor { get; }

    public int Width { get; }

    public int Height { get; }

    public int Depth { get; }

    public uint Format { get; }

    public int MipCount { get; }

    public ImmutableArray<NutexbLayer> Layers { get; }

    public static NutexbFile Parse(ReadOnlyMemory<byte> data, ParserLimits? limits = null)
    {
        var parserLimits = limits ?? ParserLimits.Default;
        if (data.Length > parserLimits.MaxFileBytes)
        {
            throw new FormatLimitException(
                nameof(ParserLimits.MaxFileBytes),
                data.Length,
                parserLimits.MaxFileBytes,
                0);
        }
        if (data.Length < FooterLength)
            throw new FormatReadException("NUTEXB footer is truncated", 0, FooterLength, data.Length);

        var span = data.Span;
        var magicOffset = data.Length - 8;
        if (!span.Slice(magicOffset, 4).SequenceEqual(" XET"u8))
            throw new FormatReadException("Invalid NUTEXB footer magic", magicOffset, 4, 4);

        var versionMajor = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(data.Length - 4, 2));
        var versionMinor = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(data.Length - 2, 2));

        var metaOffset = data.Length - 0x2C;
        var width = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset, 4));
        var height = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 4, 4));
        var depth = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 8, 4));
        var format = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 12, 4));
        var mipCount = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 20, 4));
        var layerCount = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 28, 4));
        var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(metaOffset + 32, 4));

        if (width == 0 || height == 0)
            throw new FormatReadException("NUTEXB texture dimensions must be positive", metaOffset, 8, 8);
        if (width > parserLimits.MaxTextureDimension || height > parserLimits.MaxTextureDimension)
        {
            throw new FormatLimitException(
                nameof(ParserLimits.MaxTextureDimension),
                Math.Max(width, height),
                parserLimits.MaxTextureDimension,
                metaOffset);
        }
        if (layerCount == 0)
            throw new FormatReadException("NUTEXB layer count must be positive", metaOffset + 28, 4, 4);
        if (layerCount > parserLimits.MaxRecordCount)
        {
            throw new FormatLimitException(
                nameof(ParserLimits.MaxRecordCount),
                layerCount,
                parserLimits.MaxRecordCount,
                metaOffset + 28);
        }
        if (format is not (FormatBc7 or FormatBc3 or FormatRgba8 or FormatAstc))
            throw new FormatReadException($"Unsupported NUTEXB pixel format 0x{format:X4}", metaOffset + 12, 4, 4);

        var payloadAvailable = data.Length - FooterLength;
        if (dataSize > payloadAvailable)
            throw new FormatReadException("NUTEXB payload size exceeds available data", metaOffset + 32, dataSize, payloadAvailable);

        long mipBytes(long w, long h) => format == FormatRgba8 ? w * h * 4 : ((w + 3) / 4) * ((h + 3) / 4) * 16;
        var layerBytes = mipBytes(width, height);
        // Each layer carries its whole mip chain (the x64 model face atlases have 8 mips per layer).
        var layerStride = 0L;
        for (var mip = 0; mip < Math.Max(1u, mipCount); mip++)
            layerStride = checked(layerStride + mipBytes(Math.Max(1, width >> mip), Math.Max(1, height >> mip)));
        if (layerBytes > parserLimits.MaxTextureBytes)
        {
            throw new FormatLimitException(
                nameof(ParserLimits.MaxTextureBytes),
                layerBytes,
                parserLimits.MaxTextureBytes,
                metaOffset);
        }

        var requiredBytes = checked(layerStride * (layerCount - 1) + layerBytes);
        if (dataSize < requiredBytes)
            throw new FormatReadException("NUTEXB payload is too short for its dimensions and layer count", metaOffset + 32, requiredBytes, dataSize);

        var layers = ImmutableArray.CreateBuilder<NutexbLayer>(checked((int)layerCount));
        var layerLength = checked((int)layerBytes);
        var opacityLength = format == FormatAstc ? OpacityLength(layerLength) : 0;
        if (dataSize + (long)opacityLength * layerCount > payloadAvailable)
            throw new FormatReadException("NUTEXB opacity maps are truncated", dataSize, (long)opacityLength * layerCount, payloadAvailable - dataSize);
        for (var index = 0; index < layerCount; index++)
        {
            var offset = checked((int)(index * layerStride));
            layers.Add(new NutexbLayer(
                index,
                checked((int)width),
                checked((int)height),
                format,
                data.Slice(offset, layerLength))
            {
                Opacity = data.Slice(checked((int)dataSize) + index * opacityLength, opacityLength),
            });
        }

        return new NutexbFile(
            versionMajor,
            versionMinor,
            checked((int)width),
            checked((int)height),
            checked((int)depth),
            format,
            checked((int)mipCount),
            layers.MoveToImmutable());
    }

    /// <summary>Two bits per block of 16 bytes.</summary>
    public static int OpacityLength(int blockBytes) => (blockBytes / 16 + 3) / 4;

    /// <summary>
    /// The file with its BC7 pictures as ASTC, each made by <paramref name="convert"/> (BC7 blocks, width, height); null when
    /// it has none to convert (another format, smaller copies of itself, sides no multiple of 4).
    /// </summary>
    public static byte[]? WithAstc(ReadOnlyMemory<byte> file, Func<ReadOnlyMemory<byte>, int, int, (byte[] Astc, byte[] Opacity)> convert)
    {
        var parsed = Parse(file);
        if (parsed.Format != FormatBc7 || parsed.MipCount > 1 || parsed.Width % 4 != 0 || parsed.Height % 4 != 0)
            return null;
        var length = parsed.Layers[0].Data.Length;
        var opacity = OpacityLength(length);
        var made = new byte[(length + opacity) * parsed.Layers.Length + FooterLength];
        foreach (var layer in parsed.Layers)
        {
            var (astc, map) = convert(layer.Data, layer.Width, layer.Height);
            if (astc.Length != length || map.Length != opacity)
                throw new InvalidDataException("The converted texture has another size.");
            astc.CopyTo(made, layer.Index * length);
            map.CopyTo(made, parsed.Layers.Length * length + layer.Index * opacity);
        }
        var footer = made.AsSpan(made.Length - FooterLength);
        file.Span[^FooterLength..].CopyTo(footer);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[(FooterLength - 0x2C + 12)..], FormatAstc);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[(FooterLength - 0x2C + 32)..], (uint)(length * parsed.Layers.Length));
        return made;
    }
}

public sealed record NutexbLayer(
    int Index,
    int Width,
    int Height,
    uint Format,
    ReadOnlyMemory<byte> Data)
{
    /// <summary>Of an ASTC layer, two bits per block from the lowest of each byte: 1 all transparent, 2 all opaque, else 0.</summary>
    public ReadOnlyMemory<byte> Opacity { get; init; }
}
