using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Lmb;

/// <summary>Builds immutable, evidence-labelled Lumen definitions without replacing the lossless record stream.</summary>
public static class LmbSemanticReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static ParseResult<LmbMovieDefinition> Read(
        LmbFile file,
        ParserLimits? limits = null,
        LmbSemanticValidationContext? validationContext = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        var parserLimits = limits ?? ParserLimits.Default;
        var diagnostics = ImmutableArray.CreateBuilder<ParseDiagnostic>();
        var strings = ImmutableArray.CreateBuilder<LmbString>();
        var colors = ImmutableArray.CreateBuilder<LmbColorTransform>();
        var matrices = ImmutableArray.CreateBuilder<LmbMatrix>();
        var translations = ImmutableArray.CreateBuilder<LmbTranslation>();
        var bounds = ImmutableArray.CreateBuilder<LmbBounds>();
        var textureBounds = ImmutableArray.CreateBuilder<LmbTextureBounds>();
        var actions = ImmutableArray.CreateBuilder<LmbAction>();
        var shapes = new List<ShapeBuilder>();
        var sprites = new List<SpriteBuilder>();
        var texts = ImmutableArray.CreateBuilder<LmbTextDefinition>();
        var uninterpreted = ImmutableArray.CreateBuilder<LmbRecord>();
        LmbMovieProperties? properties = null;
        ShapeBuilder? currentShape = null;
        SpriteBuilder? currentSprite = null;
        var le = file.IsLittleEndian;

        foreach (var record in file.Records)
        {
            if (record.Tag is not (LmbTags.ShapeGeometry or LmbTags.ShapeGeometryMesh))
                currentShape = null;

            switch (record.Tag)
            {
                case LmbTags.MovieProperties:
                    if (properties is not null)
                    {
                        diagnostics.Add(new ParseDiagnostic(
                            DiagnosticSeverity.Warning,
                            "LMB_DUPLICATE_PROPERTIES",
                            record.HeaderOffset,
                            record.Index,
                            EvidenceStatus.Candidate,
                            "Movie properties appear more than once; the last record is retained."));
                    }
                    properties = new LmbMovieProperties(readWords(record, 0, le).ToImmutableArray(), record.Info);
                    break;
                case LmbTags.StringPool:
                    reportDuplicatePool(record, diagnostics);
                    readStrings(record, parserLimits, strings, le);
                    break;
                case LmbTags.ColorTransformPool:
                    reportDuplicatePool(record, diagnostics);
                    readColorTransforms(record, parserLimits, colors, le);
                    break;
                case LmbTags.MatrixPool:
                    reportDuplicatePool(record, diagnostics);
                    readMatrices(record, parserLimits, matrices, le);
                    break;
                case LmbTags.TranslationPool:
                    reportDuplicatePool(record, diagnostics);
                    readTranslations(record, parserLimits, translations, le);
                    break;
                case LmbTags.BoundsPool:
                    reportDuplicatePool(record, diagnostics);
                    readBounds(record, parserLimits, bounds, le);
                    break;
                case LmbTags.TextureBoundsPool:
                    reportDuplicatePool(record, diagnostics);
                    readTextureBounds(record, parserLimits, textureBounds, le);
                    break;
                case LmbTags.ActionPool:
                    reportDuplicatePool(record, diagnostics);
                    readActions(record, parserLimits, actions, le);
                    break;
                case LmbTags.DefineShape:
                    {
                        currentSprite = null;
                        var words = readWords(record, 4, le);
                        var countIndex = words.Length >= 5 ? 4 : 3;
                        currentShape = new ShapeBuilder(
                            words[0],
                            words[countIndex],
                            words[1..countIndex].ToImmutableArray(),
                            record);
                        shapes.Add(currentShape);
                        break;
                    }
                case LmbTags.ShapeGeometry:
                    {
                        var words = readWords(record, 18, le);
                        if (currentShape is null)
                        {
                            reportOrphan(record, "LMB_ORPHAN_GEOMETRY", "Shape geometry does not follow a shape definition.", diagnostics);
                            uninterpreted.Add(record);
                            break;
                        }

                        var vertices = ImmutableArray.CreateBuilder<LmbVertex>(4);
                        for (var index = 0; index < 16; index += 4)
                        {
                            vertices.Add(new LmbVertex(
                                toSingle(words[index]),
                                toSingle(words[index + 1]),
                                toSingle(words[index + 2]),
                                toSingle(words[index + 3])));
                        }
                        currentShape.Geometry.Add(new LmbShapeGeometry(
                            vertices.MoveToImmutable(),
                            words[16],
                            words[17],
                            record.Info));
                        break;
                    }
                case LmbTags.ShapeGeometryMesh:
                    {
                        if (currentShape is null)
                        {
                            reportOrphan(record, "LMB_ORPHAN_GEOMETRY", "Shape geometry does not follow a shape definition.", diagnostics);
                            uninterpreted.Add(record);
                            break;
                        }
                        currentShape.Geometry.Add(readShapeGeometryMesh(record, parserLimits, le));
                        break;
                    }
                case LmbTags.DefineText:
                    {
                        var words = readWords(record, 16, le);
                        texts.Add(new LmbTextDefinition(words[0], words[2], words[5], toSingle(words[11]), words.ToImmutableArray(), record.Info));
                        break;
                    }
                case LmbTags.DefineSprite:
                    {
                        var words = readWords(record, 7, le);
                        currentSprite = new SpriteBuilder(
                            words[0],
                            words[3],
                            words[4],
                            words[5],
                            words[6],
                            words[1..3].ToImmutableArray(),
                            record,
                            timelineLength(file.Records, record.Index + 1));
                        sprites.Add(currentSprite);
                        break;
                    }
                case LmbTags.ShowFrame:
                    {
                        var words = readWords(record, 2, le);
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.ShowFrame(words[0], words[1], record.Info),
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                case LmbTags.FrameKey:
                    {
                        var words = readWords(record, 2, le);
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.FrameKey(words[0], words[1], record.Info),
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                case LmbTags.FrameLabel:
                    {
                        var words = readWords(record, 3, le);
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.FrameLabel(words[0], words[1], words[2], record.Info),
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                case LmbTags.PlaceObject:
                    {
                        var words = readWords(record, 12, le);
                        var span = record.Payload.Span;
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.PlaceObject(
                                words[0],
                                words[1],
                                words[3],
                                readUInt16(span, 16, le),
                                readUInt16(span, 18, le),
                                readUInt16(span, 20, le),
                                readUInt16(span, 24, le),
                                high(words[7]),
                                low(words[7]),
                                words[8],
                                words[9],
                                record.Info) with { ClipDepth = readUInt16(span, 22, le) },
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                case LmbTags.RemoveObject:
                    {
                        var words = readWords(record, 2, le);
                        var packedDepth = le ? (words[1] << 16) | (words[1] >> 16) : words[1];
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.RemoveObject(words[0], packedDepth, record.Info),
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                case LmbTags.DoAction:
                    {
                        var words = readWords(record, 2, le);
                        addTimelineCommand(
                            currentSprite,
                            LmbTimelineCommand.DoAction(words[0], words[1], record.Info),
                            record,
                            diagnostics,
                            uninterpreted);
                        break;
                    }
                default:
                    uninterpreted.Add(record);
                    break;
            }
        }

        var definition = new LmbMovieDefinition(
            file,
            properties,
            strings.ToImmutable(),
            colors.ToImmutable(),
            matrices.ToImmutable(),
            translations.ToImmutable(),
            bounds.ToImmutable(),
            textureBounds.ToImmutable(),
            actions.ToImmutable(),
            shapes.Select(shape => shape.Build()).ToImmutableArray(),
            sprites.Select(sprite => sprite.Build()).ToImmutableArray(),
            uninterpreted.ToImmutable())
        {
            Texts = texts.ToImmutable(),
        };
        LmbReferenceValidator.Validate(definition, validationContext, diagnostics);
        return new ParseResult<LmbMovieDefinition>(definition, diagnostics.ToImmutable());
    }

    private static void readStrings(
        LmbRecord record,
        ParserLimits limits,
        ImmutableArray<LmbString>.Builder destination,
        bool isLittleEndian)
    {
        var span = record.Payload.Span;
        var count = readCount(record, limits.MaxStringCount, isLittleEndian);
        var cursor = 4;
        long totalBytes = 0;
        for (var index = 0; index < count; index++)
        {
            requireBytes(record, cursor, 4, "string length");
            var byteLength = readUInt32(span, cursor, isLittleEndian);
            cursor += 4;
            if (byteLength > limits.MaxStringBytes)
                throw new FormatLimitException(nameof(ParserLimits.MaxStringBytes), byteLength, limits.MaxStringBytes, record.PayloadOffset + cursor);
            totalBytes = checked(totalBytes + byteLength);
            if (totalBytes > limits.MaxAllocationBytes)
                throw new FormatLimitException(nameof(ParserLimits.MaxAllocationBytes), totalBytes, limits.MaxAllocationBytes, record.PayloadOffset + cursor);

            var storageLength = align4(checked((int)byteLength + 1));
            requireBytes(record, cursor, storageLength, "string data");
            if (span[cursor + (int)byteLength] != 0)
                throw new FormatReadException("LMB string is not NUL terminated", record.PayloadOffset + cursor + byteLength, 1, 1);
            string value;
            try
            {
                value = StrictUtf8.GetString(span.Slice(cursor, (int)byteLength));
            }
            catch (DecoderFallbackException exception)
            {
                throw new FormatReadException("LMB string is not valid UTF-8", record.PayloadOffset + cursor, byteLength, byteLength, exception);
            }
            destination.Add(new LmbString(destination.Count, value, record.PayloadOffset + cursor));
            cursor += storageLength;
        }
        requireExactEnd(record, cursor);
    }

    private static void readActions(
        LmbRecord record,
        ParserLimits limits,
        ImmutableArray<LmbAction>.Builder destination,
        bool isLittleEndian)
    {
        var span = record.Payload.Span;
        var count = readCount(record, limits.MaxRecordCount, isLittleEndian);
        var cursor = 4;
        long totalBytes = 0;
        for (var index = 0; index < count; index++)
        {
            requireBytes(record, cursor, 4, "action length");
            var byteLength = readUInt32(span, cursor, isLittleEndian);
            cursor += 4;
            if (byteLength > limits.MaxActionBytes)
                throw new FormatLimitException(nameof(ParserLimits.MaxActionBytes), byteLength, limits.MaxActionBytes, record.PayloadOffset + cursor);
            totalBytes = checked(totalBytes + byteLength);
            if (totalBytes > limits.MaxAllocationBytes)
                throw new FormatLimitException(nameof(ParserLimits.MaxAllocationBytes), totalBytes, limits.MaxAllocationBytes, record.PayloadOffset + cursor);

            var storageLength = align4(checked((int)byteLength));
            requireBytes(record, cursor, storageLength, "action bytecode");
            var bytecode = ImmutableArray.Create(span.Slice(cursor, (int)byteLength));
            var actionOffset = record.PayloadOffset + cursor;
            destination.Add(new LmbAction(
                destination.Count,
                bytecode,
                actionOffset)
            {
                Code = Avm1BytecodeReader.Read(bytecode, actionOffset, limits),
            });
            cursor += storageLength;
        }
        requireExactEnd(record, cursor);
    }

    private static LmbShapeGeometry readShapeGeometryMesh(LmbRecord record, ParserLimits limits, bool isLittleEndian)
    {
        requireBytes(record, 0, 12, "shape mesh header");
        var span = record.Payload.Span;
        var textureIndex = readUInt32(span, 0, isLittleEndian);
        var flags = readUInt16(span, 4, isLittleEndian);
        var vertexCount = readUInt16(span, 6, isLittleEndian);
        var indexCount = readUInt32(span, 8, isLittleEndian);
        if (indexCount > limits.MaxRecordCount)
            throw new FormatLimitException(nameof(ParserLimits.MaxRecordCount), indexCount, limits.MaxRecordCount, record.PayloadOffset + 8);
        var vertexBytes = checked((long)vertexCount * 16);
        var indexBytes = align4(checked((int)indexCount * 2));
        var expectedBytes = checked(12L + vertexBytes + indexBytes);
        if (expectedBytes > limits.MaxAllocationBytes)
            throw new FormatLimitException(nameof(ParserLimits.MaxAllocationBytes), expectedBytes, limits.MaxAllocationBytes, record.PayloadOffset);
        if (record.Payload.Length != expectedBytes)
            throw new FormatReadException("LMB shape mesh size does not match its vertex and index counts", record.PayloadOffset, expectedBytes, record.Payload.Length);

        var vertices = ImmutableArray.CreateBuilder<LmbVertex>(vertexCount);
        var cursor = 12;
        for (var i = 0; i < vertexCount; i++)
        {
            vertices.Add(new LmbVertex(
                toSingle(readUInt32(span, cursor, isLittleEndian)),
                toSingle(readUInt32(span, cursor + 4, isLittleEndian)),
                toSingle(readUInt32(span, cursor + 8, isLittleEndian)),
                toSingle(readUInt32(span, cursor + 12, isLittleEndian))));
            cursor += 16;
        }
        var indices = ImmutableArray.CreateBuilder<ushort>(checked((int)indexCount));
        for (var i = 0; i < indexCount; i++)
        {
            var vertexIndex = readUInt16(span, cursor, isLittleEndian);
            if (vertexIndex >= vertexCount)
                throw new FormatReadException($"LMB shape mesh index {vertexIndex} is out of range for {vertexCount} vertices", record.PayloadOffset + cursor, 2, 2);
            indices.Add(vertexIndex);
            cursor += 2;
        }
        return new LmbShapeGeometry(vertices.MoveToImmutable(), textureIndex, (uint)flags << 16, record.Info)
        {
            Indices = indices.MoveToImmutable(),
        };
    }

    private static void readColorTransforms(
        LmbRecord record,
        ParserLimits limits,
        ImmutableArray<LmbColorTransform>.Builder destination,
        bool isLittleEndian)
    {
        var count = readCount(record, limits.MaxRecordCount, isLittleEndian);
        var requiredBytes = checked(4L + ((long)count * 8));
        if (requiredBytes > limits.MaxAllocationBytes)
            throw new FormatLimitException(nameof(ParserLimits.MaxAllocationBytes), requiredBytes, limits.MaxAllocationBytes, record.PayloadOffset);
        if (record.Payload.Length != requiredBytes)
            throw new FormatReadException("LMB pool size does not match its count", record.PayloadOffset, requiredBytes, record.PayloadLength);
        var span = record.Payload.Span;
        for (var index = 0; index < count; index++)
        {
            var offset = 4 + (index * 8);
            destination.Add(new LmbColorTransform(
                readInt16(span, offset, isLittleEndian),
                readInt16(span, offset + 2, isLittleEndian),
                readInt16(span, offset + 4, isLittleEndian),
                readInt16(span, offset + 6, isLittleEndian)));
        }
    }

    private static void readMatrices(LmbRecord record, ParserLimits limits, ImmutableArray<LmbMatrix>.Builder destination, bool isLittleEndian)
    {
        var words = readCountedWords(record, 6, limits, isLittleEndian);
        for (var index = 0; index < words.Length; index += 6)
        {
            destination.Add(new LmbMatrix(
                toSingle(words[index]),
                toSingle(words[index + 1]),
                toSingle(words[index + 2]),
                toSingle(words[index + 3]),
                toSingle(words[index + 4]),
                toSingle(words[index + 5])));
        }
    }

    private static void readTranslations(LmbRecord record, ParserLimits limits, ImmutableArray<LmbTranslation>.Builder destination, bool isLittleEndian)
    {
        var words = readCountedWords(record, 2, limits, isLittleEndian);
        for (var index = 0; index < words.Length; index += 2)
            destination.Add(new LmbTranslation(toSingle(words[index]), toSingle(words[index + 1])));
    }

    private static void readBounds(LmbRecord record, ParserLimits limits, ImmutableArray<LmbBounds>.Builder destination, bool isLittleEndian)
    {
        var words = readCountedWords(record, 4, limits, isLittleEndian);
        for (var index = 0; index < words.Length; index += 4)
            destination.Add(new LmbBounds(toSingle(words[index]), toSingle(words[index + 1]), toSingle(words[index + 2]), toSingle(words[index + 3])));
    }

    private static void readTextureBounds(LmbRecord record, ParserLimits limits, ImmutableArray<LmbTextureBounds>.Builder destination, bool isLittleEndian)
    {
        var words = readCountedWords(record, 4, limits, isLittleEndian);
        for (var index = 0; index < words.Length; index += 4)
            destination.Add(new LmbTextureBounds(toSingle(words[index]), toSingle(words[index + 1]), toSingle(words[index + 2]), toSingle(words[index + 3])));
    }

    private static Words readCountedWords(LmbRecord record, int stride, ParserLimits limits, bool isLittleEndian)
    {
        var count = readCount(record, limits.MaxRecordCount, isLittleEndian);
        var requiredWords = checked(1L + ((long)count * stride));
        if (requiredWords > limits.MaxAllocationBytes / sizeof(uint))
            throw new FormatLimitException(nameof(ParserLimits.MaxAllocationBytes), requiredWords * sizeof(uint), limits.MaxAllocationBytes, record.PayloadOffset);
        if (record.WordCount != requiredWords)
            throw new FormatReadException("LMB pool size does not match its count", record.PayloadOffset, requiredWords * 4, record.PayloadLength);
        return readWords(record, 1, isLittleEndian)[1..];
    }

    private static int readCount(LmbRecord record, int maximum, bool isLittleEndian)
    {
        requireBytes(record, 0, 4, "pool count");
        var count = readUInt32(record.Payload.Span, 0, isLittleEndian);
        if (count > maximum)
            throw new FormatLimitException("LmbPoolCount", count, maximum, record.PayloadOffset);
        return checked((int)count);
    }

    private static Words readWords(LmbRecord record, int minimumCount, bool isLittleEndian)
    {
        if (record.WordCount < minimumCount)
            throw new FormatReadException("LMB semantic record is too short", record.PayloadOffset, minimumCount * 4L, record.PayloadLength);
        return new Words(record.Payload.Span, isLittleEndian);
    }

    // A record's words, read where they are: a movie has tens of thousands of timeline records.
    private readonly ref struct Words(ReadOnlySpan<byte> bytes, bool isLittleEndian)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;

        public int Length => _bytes.Length / 4;

        public uint this[int index] => readUInt32(_bytes, index * 4, isLittleEndian);

        public Words Slice(int start, int length) => new(_bytes.Slice(start * 4, length * 4), isLittleEndian);

        public ImmutableArray<uint> ToImmutableArray()
        {
            var words = ImmutableArray.CreateBuilder<uint>(Length);
            for (var index = 0; index < Length; index++)
                words.Add(this[index]);
            return words.MoveToImmutable();
        }
    }

    // The timeline records from a sprite's definition to the next definition.
    private static int timelineLength(ImmutableArray<LmbRecord> records, int from)
    {
        var count = 0;
        for (var index = from; index < records.Length && records[index].Tag is not (LmbTags.DefineSprite or LmbTags.DefineShape); index++)
            if (records[index].Tag is LmbTags.ShowFrame or LmbTags.FrameKey or LmbTags.FrameLabel or LmbTags.PlaceObject
                or LmbTags.RemoveObject or LmbTags.DoAction)
                count++;
        return count;
    }

    private static uint readUInt32(ReadOnlySpan<byte> span, int offset, bool isLittleEndian) =>
        isLittleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(offset, 4))
            : BinaryPrimitives.ReadUInt32BigEndian(span.Slice(offset, 4));

    private static ushort readUInt16(ReadOnlySpan<byte> span, int offset, bool isLittleEndian) =>
        isLittleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset, 2))
            : BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));

    private static short readInt16(ReadOnlySpan<byte> span, int offset, bool isLittleEndian) =>
        isLittleEndian
            ? BinaryPrimitives.ReadInt16LittleEndian(span.Slice(offset, 2))
            : BinaryPrimitives.ReadInt16BigEndian(span.Slice(offset, 2));

    private static void addTimelineCommand(
        SpriteBuilder? sprite,
        LmbTimelineCommand command,
        LmbRecord record,
        ImmutableArray<ParseDiagnostic>.Builder diagnostics,
        ImmutableArray<LmbRecord>.Builder uninterpreted)
    {
        if (sprite is not null)
        {
            sprite.Timeline.Add(command);
            return;
        }
        reportOrphan(record, "LMB_ORPHAN_TIMELINE", "Timeline command appears outside a sprite definition.", diagnostics);
        uninterpreted.Add(record);
    }

    private static void reportDuplicatePool(LmbRecord record, ImmutableArray<ParseDiagnostic>.Builder diagnostics)
    {
        if (record.TagOccurrenceIndex == 0)
            return;
        diagnostics.Add(new ParseDiagnostic(
            DiagnosticSeverity.Warning,
            "LMB_DUPLICATE_POOL",
            record.HeaderOffset,
            record.Index,
            EvidenceStatus.Confirmed,
            $"Pool tag 0x{record.Tag:X8} occurs more than once; entries are retained in record order."));
    }

    private static void reportOrphan(
        LmbRecord record,
        string code,
        string message,
        ImmutableArray<ParseDiagnostic>.Builder diagnostics) =>
        diagnostics.Add(new ParseDiagnostic(
            DiagnosticSeverity.Warning,
            code,
            record.HeaderOffset,
            record.Index,
            EvidenceStatus.Candidate,
            message));

    private static void requireBytes(LmbRecord record, int offset, int length, string label)
    {
        if (offset < 0 || length < 0 || (long)offset + length > record.Payload.Length)
        {
            var available = offset >= 0 && offset <= record.Payload.Length ? record.Payload.Length - offset : 0;
            throw new FormatReadException($"LMB {label} is truncated", record.PayloadOffset + Math.Max(0, offset), length, available);
        }
    }

    private static void requireExactEnd(LmbRecord record, int cursor)
    {
        if (cursor != record.Payload.Length)
            throw new FormatReadException("LMB pool has trailing or missing data", record.PayloadOffset + cursor, 0, record.Payload.Length - cursor);
    }

    private static int align4(int value) => checked((value + 3) & ~3);

    private static float toSingle(uint value) => BitConverter.UInt32BitsToSingle(value);

    private static ushort high(uint value) => checked((ushort)(value >> 16));

    private static ushort low(uint value) => checked((ushort)(value & ushort.MaxValue));

    private sealed class ShapeBuilder(
        uint characterId,
        uint declaredGeometryCount,
        ImmutableArray<uint> uninterpretedHeaderWords,
        LmbRecord rawRecord)
    {
        public List<LmbShapeGeometry> Geometry { get; } = [];

        public LmbShapeDefinition Build() => new(
            characterId,
            declaredGeometryCount,
            uninterpretedHeaderWords,
            Geometry.ToImmutableArray(),
            rawRecord.Info);
    }

    private sealed class SpriteBuilder(
        uint characterId,
        uint declaredLabelCount,
        uint declaredFrameCount,
        uint repeatedLabelCount,
        uint flags,
        ImmutableArray<uint> uninterpretedHeaderWords,
        LmbRecord rawRecord,
        int timelineLength)
    {
        public ImmutableArray<LmbTimelineCommand>.Builder Timeline { get; } = ImmutableArray.CreateBuilder<LmbTimelineCommand>(timelineLength);

        public LmbSpriteDefinition Build() => new(
            characterId,
            declaredLabelCount,
            declaredFrameCount,
            repeatedLabelCount,
            flags,
            uninterpretedHeaderWords,
            Timeline.DrainToImmutable(),
            rawRecord.Info);
    }
}
