using System.Buffers.Binary;
using System.Text;
using Waddamburo.Formats.Audio;
using Waddamburo.Formats.IO;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Nut;

namespace Waddamburo.Formats.Tests;

public sealed class NijiiroLumenFormatTests
{
    [Fact]
    public void ParseLittleEndianLmbAndMeshGeometry()
    {
        var bytes = buildLittleEndianLmb();

        var file = LmbFile.Parse(bytes);
        Assert.True(file.IsLittleEndian);

        var result = LmbSemanticReader.Read(file, validationContext: new LmbSemanticValidationContext(2));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Diagnostics.DiagnosticSeverity.Error);

        var movie = result.Value;
        Assert.NotNull(movie.Properties);
        Assert.Equal(2u, movie.Properties!.RootCharacterId);
        Assert.Equal(60f, movie.Properties.FrameRate);
        Assert.Equal(1920f, movie.Properties.StageWidth);
        Assert.Equal(1080f, movie.Properties.StageHeight);

        Assert.Equal(["", "hero"], movie.Strings.Select(static s => s.Value));
        var color = Assert.Single(movie.ColorTransforms);
        Assert.Equal(new LmbColorTransform(256, 128, 64, 256), color);

        var shape = Assert.Single(movie.Shapes);
        Assert.Equal(1u, shape.CharacterId);
        Assert.Equal(1u, shape.DeclaredGeometryCount);
        var geometry = Assert.Single(shape.Geometry);
        Assert.Equal(1u, geometry.TextureIndex);
        Assert.Equal(0x00410000u, geometry.Flags);
        Assert.Equal(3, geometry.Vertices.Length);
        Assert.Equal(new ushort[] { 0, 1, 2 }, geometry.Indices);
        Assert.Equal(1920f, geometry.Vertices[1].X);

        var sprite = Assert.Single(movie.Sprites);
        var place = Assert.Single(sprite.Timeline, static cmd => cmd.Kind == LmbCommandKind.PlaceObject);
        Assert.Equal((ushort)1, place.Mode);
        Assert.Equal((ushort)8, place.BlendMode);
        Assert.Equal((ushort)3, place.Depth);
        Assert.Equal((ushort)5, place.ClipDepth);
        Assert.Equal((ushort)0x8000, place.PositionKind);
        Assert.Equal((ushort)0, place.PositionIndex);
    }

    [Fact]
    public void ParseNutexbMultiLayerBc7()
    {
        const int width = 8;
        const int height = 4;
        const int layers = 2;
        const int layerBytes = (width / 4) * (height / 4) * 16;
        var data = new byte[(layerBytes * layers) + NutexbFile.FooterLength];
        data[0] = 0xAA;
        data[layerBytes] = 0xBB;

        var metaOffset = data.Length - 0x2C;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset, 4), width);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 4, 4), height);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 8, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 12, 4), NutexbFile.FormatBc7);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 20, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 28, 4), layers);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(metaOffset + 32, 4), (uint)(layerBytes * layers));
        " XET"u8.CopyTo(data.AsSpan(data.Length - 8, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(data.Length - 4, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(data.Length - 2, 2), 2);

        var parsed = NutexbFile.Parse(data);
        Assert.Equal(width, parsed.Width);
        Assert.Equal(height, parsed.Height);
        Assert.Equal(layers, parsed.Layers.Length);
        Assert.Equal(0xAA, parsed.Layers[0].Data.Span[0]);
        Assert.Equal(0xBB, parsed.Layers[1].Data.Span[0]);
    }

    [Fact]
    public void RejectInvalidNutexbMagic()
    {
        var data = new byte[NutexbFile.FooterLength + 16];
        Assert.Throws<FormatReadException>(() => NutexbFile.Parse(data));
    }

    private static byte[] buildLittleEndianLmb()
    {
        using var stream = new MemoryStream();
        var header = new byte[LmbFile.HeaderLength];
        "LMB\0"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), 0x10);
        stream.Write(header);

        // 0xF001 StringPool: ["", "hero"]
        writeRecord(stream, LmbTags.StringPool, w =>
        {
            writeU32(w, 2);
            writeString(w, "");
            writeString(w, "hero");
        });

        // 0xF002 ColorTransformPool: (256, 128, 64, 256)
        writeRecord(stream, LmbTags.ColorTransformPool, w =>
        {
            writeU32(w, 1);
            writeI16(w, 256);
            writeI16(w, 128);
            writeI16(w, 64);
            writeI16(w, 256);
        });

        // 0xF103 TranslationPool: (10, 20)
        writeRecord(stream, LmbTags.TranslationPool, w =>
        {
            writeU32(w, 1);
            writeF32(w, 10f);
            writeF32(w, 20f);
        });

        // 0xF00C MovieProperties: root=2, fps=60, stage=1920x1080
        writeRecord(stream, LmbTags.MovieProperties, w =>
        {
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 2);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 0);
            writeF32(w, 60f);
            writeF32(w, 1920f);
            writeF32(w, 1080f);
        });

        // 0xF022 DefineShape (5 words): id=1, geomCount=1
        writeRecord(stream, LmbTags.DefineShape, w =>
        {
            writeU32(w, 1);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 1);
        });

        // 0xF024 ShapeGeometryMesh: tex=1, flags=0x41, verts=3, indices=3
        writeRecord(stream, LmbTags.ShapeGeometryMesh, w =>
        {
            writeU32(w, 1);
            writeU16(w, 0x0041);
            writeU16(w, 3);
            writeU32(w, 3);
            writeF32(w, 0f); writeF32(w, 0f); writeF32(w, 0f); writeF32(w, 0f);
            writeF32(w, 1920f); writeF32(w, 0f); writeF32(w, 1f); writeF32(w, 0f);
            writeF32(w, 0f); writeF32(w, 1080f); writeF32(w, 0f); writeF32(w, 1f);
            writeU16(w, 0); writeU16(w, 1); writeU16(w, 2); writeU16(w, 0);
        });

        // 0x0027 DefineSprite: id=2, 1 frame
        writeRecord(stream, LmbTags.DefineSprite, w =>
        {
            writeU32(w, 2);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 0);
            writeU32(w, 1);
            writeU32(w, 0);
            writeU32(w, 0);
        });

        // 0x0001 ShowFrame
        writeRecord(stream, LmbTags.ShowFrame, w =>
        {
            writeU32(w, 0);
            writeU32(w, 1);
        });

        // 0x0004 PlaceObject
        writeRecord(stream, LmbTags.PlaceObject, w =>
        {
            writeU32(w, 1); // CharacterId
            writeU32(w, 1); // PlacementId
            writeU32(w, 0);
            writeU32(w, 1); // NameStringIndex ("hero")
            writeU16(w, 1); // Flags
            writeU16(w, 8); // BlendMode
            writeU16(w, 3); // Depth
            writeU16(w, 5); // ClipDepth
            writeU16(w, 0); // Ratio
            writeU16(w, 0);
            writeU32(w, 0x80000000u); // PositionFlags=0x8000, PositionIndex=0
            writeU32(w, 0); // ColorMultiplyIndex
            writeU32(w, 0); // ColorAddIndex
            writeU32(w, 0);
            writeU32(w, 0);
        });

        var result = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0x1C, 4), (uint)result.Length);
        return result;
    }

    private static void writeRecord(Stream stream, uint tag, Action<MemoryStream> writePayload)
    {
        using var payload = new MemoryStream();
        writePayload(payload);
        var bytes = payload.ToArray();
        Assert.Equal(0, bytes.Length % 4);
        writeU32(stream, tag);
        writeU32(stream, (uint)(bytes.Length / 4));
        stream.Write(bytes);
    }

    private static void writeString(Stream stream, string value)
    {
        var utf8 = Encoding.UTF8.GetBytes(value);
        writeU32(stream, (uint)utf8.Length);
        stream.Write(utf8);
        stream.WriteByte(0);
        var pad = (4 - ((utf8.Length + 1) % 4)) % 4;
        for (var i = 0; i < pad; i++)
            stream.WriteByte(0);
    }

    private static void writeU32(Stream stream, uint value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, value);
        stream.Write(buf);
    }

    private static void writeF32(Stream stream, float value) =>
        writeU32(stream, BitConverter.SingleToUInt32Bits(value));

    private static void writeU16(Stream stream, ushort value)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buf, value);
        stream.Write(buf);
    }

    [Fact]
    public void Nus3BankIndexParsesPlayableTonesContainersAndHeaders()
    {
        using var tone = new MemoryStream();
        writeU32(tone, 5); // playable, container, empty, playable looping, playable alias target
        var tablePos = tone.Position;
        for (var i = 0; i < 10; i++)
            writeU32(tone, 0);

        (uint Off, uint Size) writeWaveEntry(
            string name,
            uint packSize,
            uint flags = 0xC981Fu,
            float gainDb = -3.5f,
            float pan = 0f,
            float pitch = 0f,
            uint previewMs = 0,
            uint loopStart = 0,
            uint loopEnd = 0,
            uint loopFlag = 0, uint delayMs = 0, uint marks = 0x8427FFFFu)
        {
            var start = (uint)tone.Position;
            writeU32(tone, 0);
            writeU32(tone, marks); // wave tone meta header
            writeU32(tone, flags);
            var utf8 = Encoding.UTF8.GetBytes(name);
            tone.WriteByte((byte)(utf8.Length + 1));
            tone.Write(utf8);
            tone.WriteByte(0);
            while (tone.Position % 4 != 0)
                tone.WriteByte(0);
            var afterStart = tone.Position;
            writeU32(tone, 0);
            writeU32(tone, 8);
            writeU32(tone, 0);        // packOffset
            writeU32(tone, packSize); // packSize
            writeF32(tone, gainDb);
            writeF32(tone, pan);
            writeF32(tone, pitch);
            while (tone.Position - afterStart < 0x38)
                writeU32(tone, 0);
            writeU32(tone, delayMs);
            // Pad up to afterName + 0x9C so preview cue + sentinel + stream info sit at realistic offsets
            while (tone.Position - afterStart < 0xA0)
                writeU32(tone, 0);
            writeU32(tone, previewMs);
            writeU32(tone, 0xFFFF_FFFFu);
            writeU32(tone, 48_000);
            writeU32(tone, 2);
            writeU32(tone, 1_000_000);
            writeU32(tone, loopStart);
            writeU32(tone, loopEnd);
            writeU32(tone, loopFlag);
            return (start, (uint)tone.Position - start);
        }

        (uint Off, uint Size) writeContainerEntry(string name)
        {
            var start = (uint)tone.Position;
            writeU32(tone, 0);
            writeU32(tone, 0x0000007Fu); // container tone (not a wave)
            var utf8 = Encoding.UTF8.GetBytes(name);
            tone.WriteByte((byte)(utf8.Length + 1));
            tone.Write(utf8);
            tone.WriteByte(0);
            while (tone.Position % 4 != 0)
                tone.WriteByte(0);
            for (var i = 0; i < 8; i++)
                writeU32(tone, 0x12345678u);
            return (start, (uint)tone.Position - start);
        }

        var entries = new[]
        {
            writeWaveEntry("don_r", 1024, flags: 0xC981Fu, gainDb: -3.5f, pan: 30f, pitch: -100f, delayMs: 700),
            writeContainerEntry("costume_decide_c"),
            writeWaveEntry("unused_empty", 0),
            writeWaveEntry("primal_loop", 512, flags: 0xC989Fu, gainDb: -7.0f, previewMs: 23_374, loopStart: 192_960, loopEnd: 999_999, loopFlag: 1),
            writeWaveEntry("costume_decide_1_c", 256, flags: 0xC981Fu, gainDb: -2.0f, marks: 0x84F7BFFFu) // as song_3raclt's,
        };

        var toneBytes = tone.ToArray();
        for (var i = 0; i < entries.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(toneBytes.AsSpan((int)tablePos + i * 8 + 0, 4), entries[i].Off);
            BinaryPrimitives.WriteUInt32LittleEndian(toneBytes.AsSpan((int)tablePos + i * 8 + 4, 4), entries[i].Size);
        }

        using var bank = new MemoryStream();
        bank.Write("NUS3"u8);
        writeU32(bank, 0);
        bank.Write("BANKTOC "u8);
        writeU32(bank, 12);
        writeU32(bank, 1);
        bank.Write("TONE"u8);
        writeU32(bank, (uint)toneBytes.Length);
        bank.Write("TONE"u8);
        writeU32(bank, (uint)toneBytes.Length);
        bank.Write(toneBytes);

        var index = Nus3BankIndex.Parse(bank.ToArray());
        Assert.Equal(3u, index.PlayableStreamCount);

        // From a file: the same tones, and the sound data (cut off here) is never read.
        using var packed = new MemoryStream();
        packed.Write("NUS3"u8);
        writeU32(packed, 0);
        packed.Write("BANKTOC "u8);
        writeU32(packed, 20);
        writeU32(packed, 2);
        packed.Write("TONE"u8);
        writeU32(packed, (uint)toneBytes.Length);
        packed.Write("PACK"u8);
        writeU32(packed, 1_000_000);
        packed.Write("TONE"u8);
        writeU32(packed, (uint)toneBytes.Length);
        packed.Write(toneBytes);
        packed.Write("PACK"u8);
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(file, packed.ToArray());
            Assert.Equal(index.PlayableTones.AsEnumerable(), Nus3BankIndex.Load(file).PlayableTones.AsEnumerable());
        }
        finally
        {
            File.Delete(file);
        }

        Assert.True(index.TryGetTone("don_r", out var don));
        Assert.Equal(0u, don.StreamIndex);
        Assert.Equal(1u, don.Subsong);
        Assert.False(don.Loop);
        Assert.Equal(-3.5f, don.GainDb, precision: 3);
        Assert.Equal(30f, don.PanDegrees, precision: 3);
        Assert.Equal(-100f, don.PitchCents, precision: 3);
        Assert.Equal(TimeSpan.FromMilliseconds(700), don.Delay);

        Assert.False(index.TryGetStreamIndex("unused_empty", out _));

        Assert.True(index.TryGetTone("primal_loop", out var bgm));
        Assert.Equal(1u, bgm.StreamIndex);
        Assert.Equal(2u, bgm.Subsong);
        Assert.True(bgm.Loop);
        Assert.Equal(192_960u, bgm.LoopStartSample);
        Assert.Equal(999_999u, bgm.LoopEndSample);
        Assert.Equal(TimeSpan.FromMilliseconds(23_374), bgm.PreviewStart);
        Assert.Equal(TimeSpan.Zero, bgm.Delay);

        // Container alias resolves to its playable wave variant without shifting stream indices.
        Assert.True(index.TryGetTone("costume_decide_c", out var alias));
        Assert.Equal(2u, alias.StreamIndex);
        Assert.Equal(3u, alias.Subsong);
    }

    private static void writeI16(Stream stream, short value)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(buf, value);
        stream.Write(buf);
    }
}
