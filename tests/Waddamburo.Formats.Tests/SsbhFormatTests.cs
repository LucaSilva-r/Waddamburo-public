using System.Buffers.Binary;
using System.Numerics;
using Waddamburo.Formats.IO;
using Waddamburo.Formats.Nut;
using Waddamburo.Formats.Ssbh;

namespace Waddamburo.Formats.Tests;

public sealed class SsbhFormatTests
{
    [Fact]
    public void ConstantAndSparseRawCurvesSample()
    {
        var constant = SsbhCurves.Decode(floats(0x3003, 1, 2, 3));
        Assert.Equal(new Vector4(1, 2, 3, 0), constant.Sample(42));

        // 0x3300: sparse raw keys at frames 0 and 10 (u8 frames x 1.0, aligned to 4).
        var sparse = new byte[12 + 4 + 24];
        BinaryPrimitives.WriteUInt32LittleEndian(sparse, 0x3300);
        BinaryPrimitives.WriteUInt32LittleEndian(sparse.AsSpan(4), 2);
        BinaryPrimitives.WriteSingleLittleEndian(sparse.AsSpan(8), 1);
        sparse[13] = 10;
        BinaryPrimitives.WriteSingleLittleEndian(sparse.AsSpan(28), 10); // key 1 x
        var curve = SsbhCurves.Decode(sparse);
        Assert.Equal([0, 10], curve.Frames!);
        Assert.Equal(5, curve.Sample(5).X, 5);
        Assert.Equal(10, curve.Sample(99).X, 5);
    }

    [Fact]
    public void CompressedCurveWithFlatResidualsLerpsItsEndpoints()
    {
        // 0x3408, 3 keys, one block: base scale, endpoints (0,0,0)-(2,4,6), then three components
        // whose residual header has only zero groups (8 bytes each, value 0).
        var bytes = new List<byte>();
        void u32(uint v) => bytes.AddRange(BitConverter.GetBytes(v));
        void f(float v) => bytes.AddRange(BitConverter.GetBytes(v));
        u32(0x3408); u32(3); f(1); f(1);
        f(0); f(0); f(0); f(2); f(4); f(6);
        for (var c = 0; c < 3; c++)
            bytes.AddRange([1, 0, 1, 0, 1, 0, 0x06, 0x12]);
        var curve = SsbhCurves.Decode(bytes.ToArray(), out var consumed);
        Assert.Equal(bytes.Count, consumed);
        Assert.Equal(new Vector4(1, 2, 3, 0), curve.Key(1));

        // A trailing word means the layout was misread: refuse it.
        bytes.AddRange([0, 0, 0, 0]);
        Assert.Throws<FormatReadException>(() => SsbhCurves.Decode(bytes.ToArray()));
    }

    /// <summary>Every Don model and motion of a Nijiiro install parses (set WADDAMBURO_NIJIIRO_DATA to Data/x64).</summary>
    [Fact]
    public void NijiiroDonDataParses()
    {
        if (Environment.GetEnvironmentVariable("WADDAMBURO_NIJIIRO_DATA") is not { Length: > 0 } root)
            return;
        var motions = Directory.GetFiles(Path.Combine(root, "animation"), "*.nuanmb");
        Assert.NotEmpty(motions);
        foreach (var file in motions)
        {
            var animation = SsbhAnimation.Parse(File.ReadAllBytes(file));
            Assert.True(animation.FrameCount > 0, file);
            Assert.NotEmpty(animation.Tracks);
        }

        // Spot value from the Python prototype: the idle's body bob starts at y 0.161.
        var idle = SsbhAnimation.Parse(File.ReadAllBytes(Path.Combine(root, "animation", "don_norm_loop.nuanmb")));
        Assert.Equal(0.161f, idle.Track("BODY")!.Translate!.Sample(0).Y, 3);
        Assert.Equal(4, idle.Face!.Step(0));

        var models = Directory.GetFiles(Path.Combine(root, "model"), "*.numdlb", SearchOption.AllDirectories);
        Assert.NotEmpty(models);
        foreach (var file in models)
        {
            var folder = Path.GetDirectoryName(file)!;
            var model = SsbhModel.Parse(File.ReadAllBytes(file));
            var skeleton = SsbhSkeleton.Parse(File.ReadAllBytes(Path.Combine(folder, model.Skeleton)));
            var mesh = SsbhMesh.Parse(File.ReadAllBytes(Path.Combine(folder, model.Mesh)));
            foreach (var materials in model.Materials)
                SsbhMaterials.Parse(File.ReadAllBytes(Path.Combine(folder, materials.TrimStart('.', '/'))));
            foreach (var item in mesh.Objects)
                foreach (var influences in item.Influences)
                    foreach (var (bone, _) in influences)
                        Assert.True(skeleton.IndexOf(bone) >= 0, $"{file}: {bone}");
        }
        foreach (var file in Directory.GetFiles(Path.Combine(root, "model"), "*.nutexb", SearchOption.AllDirectories))
            NutexbFile.Parse(File.ReadAllBytes(file));
    }

    [Fact]
    public void PoseWithoutAnimationIsTheBindPose()
    {
        var skeleton = SsbhSkeleton.Parse(skel(("root", -1), ("child", 0)));
        var pose = new SsbhPose(skeleton);
        var world = new Matrix4x4[2];
        pose.Evaluate(null, 0, world);
        Assert.True(world[1].IsIdentity);
    }

    private static byte[] floats(uint tag, params float[] values)
    {
        var bytes = new byte[4 + 4 * values.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, tag);
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 + 4 * i), values[i]);
        return bytes;
    }

    // A SKEL 1.0 with identity transforms.
    private static byte[] skel(params (string Name, short Parent)[] bones)
    {
        var count = bones.Length;
        var entries = 0x58;
        var names = entries + 16 * count;
        var nameBytes = bones.Select(b => System.Text.Encoding.ASCII.GetBytes(b.Name + "\0\0\0\0\0\0\0\0")[..8]).ToArray();
        var matrices = names + 8 * count;
        var file = new byte[matrices + 4 * 64 * count];
        "HBSS"u8.CopyTo(file);
        "LEKS"u8.CopyTo(file.AsSpan(0x10));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x14), 1);
        void array(int at, int target) { BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(at), (ulong)(target - at)); BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(at + 8), (ulong)count); }
        array(0x18, entries);
        for (var a = 0; a < 4; a++)
            array(0x28 + 16 * a, matrices + a * 64 * count);
        for (var i = 0; i < count; i++)
        {
            var entry = entries + 16 * i;
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(entry), (ulong)(names + 8 * i - entry));
            nameBytes[i].CopyTo(file.AsSpan(names + 8 * i));
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(entry + 10), bones[i].Parent);
        }
        for (var m = 0; m < 4 * count; m++)
            for (var d = 0; d < 4; d++)
                BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(matrices + 64 * m + 20 * d), 1);
        return file;
    }

    [Theory]
    [InlineData(0, false), InlineData(2, true)]
    public void AMaterialSaysWhetherItsBackFacesAreDrawn(int culling, bool doubleSided)
    {
        // One material (0x28) with one attribute (0x48), its raster state (0x60), its label and shader (0x68).
        var bytes = new byte[0x70];
        void u64(int at, ulong value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(at), value);
        void pointer(int at, int target) => u64(at, (ulong)(target - at));
        "HBSS"u8.CopyTo(bytes);
        "LTAM"u8.CopyTo(bytes.AsSpan(0x10));
        (bytes[0x14], bytes[0x16]) = (1, 6);
        pointer(0x18, 0x28);
        u64(0x20, 1);
        pointer(0x28, 0x68);
        pointer(0x30, 0x48);
        u64(0x38, 1);
        pointer(0x40, 0x68);
        pointer(0x50, 0x60);
        u64(0x58, 18);
        bytes[0x60] = (byte)culling;
        bytes[0x68] = (byte)'a';
        var material = Assert.Single(SsbhMaterials.Parse(bytes));
        Assert.Equal(("a", doubleSided), (material.Label, material.DoubleSided));
    }
}
