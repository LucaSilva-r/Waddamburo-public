using System.Buffers.Binary;
using System.Collections.Immutable;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Nut;

/// <summary>Validated, source-backed NUTEXB texture container (linear BC7 array layers used by x64 Lumen movies).</summary>
public sealed class NutexbFile
{
    public const int FooterLength = 0xB0;
    public const uint FormatBc7 = 0x04E0;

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
        if (format != FormatBc7)
            throw new FormatReadException($"Unsupported NUTEXB pixel format 0x{format:X4}", metaOffset + 12, 4, 4);

        var payloadAvailable = data.Length - FooterLength;
        if (dataSize > payloadAvailable)
            throw new FormatReadException("NUTEXB payload size exceeds available data", metaOffset + 32, dataSize, payloadAvailable);

        var blocksX = checked((long)(width + 3) / 4);
        var blocksY = checked((long)(height + 3) / 4);
        var layerBytes = checked(blocksX * blocksY * 16);
        if (layerBytes > parserLimits.MaxTextureBytes)
        {
            throw new FormatLimitException(
                nameof(ParserLimits.MaxTextureBytes),
                layerBytes,
                parserLimits.MaxTextureBytes,
                metaOffset);
        }

        var requiredBytes = checked(layerBytes * layerCount);
        if (dataSize < requiredBytes)
            throw new FormatReadException("NUTEXB payload is too short for its dimensions and layer count", metaOffset + 32, requiredBytes, dataSize);

        var layers = ImmutableArray.CreateBuilder<NutexbLayer>(checked((int)layerCount));
        var layerLength = checked((int)layerBytes);
        for (var index = 0; index < layerCount; index++)
        {
            var offset = checked(index * layerLength);
            layers.Add(new NutexbLayer(
                index,
                checked((int)width),
                checked((int)height),
                format,
                data.Slice(offset, layerLength)));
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
}

public sealed record NutexbLayer(
    int Index,
    int Width,
    int Height,
    uint Format,
    ReadOnlyMemory<byte> Data);
