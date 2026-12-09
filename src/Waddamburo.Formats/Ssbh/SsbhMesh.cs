using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Ssbh;

/// <summary>A mesh object; <c>Influences</c> holds per-vertex (bone, weight) pairs, empty for rigid objects.</summary>
public sealed record SsbhMeshObject(
    string Name,
    int SubIndex,
    string ParentBone,
    ImmutableArray<Vector3> Positions,
    ImmutableArray<Vector3> Normals,
    ImmutableArray<Vector2> TextureCoordinates,
    ImmutableArray<Vector4> Colors,
    ImmutableArray<uint> Indices,
    ImmutableArray<ImmutableArray<(string Bone, float Weight)>> Influences);

/// <summary>A .numshb mesh (MESH 1.9): objects with float attributes, u16/u32 triangle lists and bone weights.</summary>
public sealed class SsbhMesh
{
    private const int ObjectSize = 208;
    private const int AttributeSize = 48;

    private SsbhMesh(ImmutableArray<SsbhMeshObject> objects) => Objects = objects;

    public ImmutableArray<SsbhMeshObject> Objects { get; }

    public static SsbhMesh Parse(ReadOnlyMemory<byte> bytes)
    {
        var data = SsbhData.Open(bytes, "HSEM", 1, 9);
        // name (8) + bounding info (100) + u32 → objects at +0x70.
        var at = SsbhData.Body + 0x70;
        var (objectsStart, objectCount) = data.Array(at, ObjectSize);
        var (buffersStart, bufferCount) = data.Array(at + 40, 16);
        var vertexBuffers = Enumerable.Range(0, bufferCount).Select(i => data.Bytes(buffersStart + 16 * i)).ToArray();
        var indexBuffer = data.Bytes(at + 56);
        var (riggingStart, riggingCount) = data.Array(at + 72, 40);

        var objects = new List<SsbhMeshObject>(objectCount);
        for (var index = 0; index < objectCount; index++)
        {
            var o = objectsStart + ObjectSize * index;
            var name = data.String(o) ?? "";
            var subIndex = (int)data.U64(o + 8);
            var vertexCount = checked((int)data.U32(o + 24));
            var indexCount = checked((int)data.U32(o + 28));
            var bufferOffsets = new[] { data.U32(o + 36), data.U32(o + 40), data.U32(o + 44), data.U32(o + 48) };
            var strides = new[] { data.U32(o + 52), data.U32(o + 56), data.U32(o + 60), data.U32(o + 64) };
            var indexOffset = data.U32(o + 68);
            var wideIndices = data.U32(o + 76) == 1;
            var (attributesStart, attributeCount) = data.Array(o + 192, AttributeSize);

            ImmutableArray<Vector3> positions = [], normals = [];
            ImmutableArray<Vector2> uvs = [];
            ImmutableArray<Vector4> colors = [];
            for (var a = 0; a < attributeCount; a++)
            {
                var attribute = attributesStart + AttributeSize * a;
                var usage = data.U32(attribute);
                var type = data.U32(attribute + 4);
                var buffer = (int)data.U32(attribute + 8);
                if (buffer >= vertexBuffers.Length)
                    throw new FormatReadException("MESH attribute buffer is out of range", attribute + 8);
                var values = readAttribute(vertexBuffers[buffer].Span, bufferOffsets[buffer] + data.U32(attribute + 12),
                    strides[buffer], vertexCount, type, attribute);
                // The first of each usage (Position0, Normal0, map1, colorSet1).
                switch (usage)
                {
                    case 0 when positions.IsDefaultOrEmpty: positions = [.. values.Select(v => new Vector3(v.X, v.Y, v.Z))]; break;
                    case 1 when normals.IsDefaultOrEmpty: normals = [.. values.Select(v => new Vector3(v.X, v.Y, v.Z))]; break;
                    case 4 when uvs.IsDefaultOrEmpty: uvs = [.. values.Select(v => new Vector2(v.X, v.Y))]; break;
                    case 5 when colors.IsDefaultOrEmpty: colors = [.. values]; break;
                }
            }
            var stride = wideIndices ? 4 : 2;
            var indexBytes = indexBuffer.Span;
            if (indexOffset + (long)indexCount * stride > indexBytes.Length)
                throw new FormatReadException("MESH indices are out of range", o + 68);
            var indices = ImmutableArray.CreateBuilder<uint>(indexCount);
            for (var i = 0; i < indexCount; i++)
            {
                var offset = (int)indexOffset + i * stride;
                var value = wideIndices ? BinaryPrimitives.ReadUInt32LittleEndian(indexBytes[offset..])
                    : BinaryPrimitives.ReadUInt16LittleEndian(indexBytes[offset..]);
                if (value >= vertexCount)
                    throw new FormatReadException("MESH index is out of range", o + 68);
                indices.Add(value);
            }
            objects.Add(new SsbhMeshObject(name, subIndex, data.String(o + 16) ?? "", positions,
                normals.IsDefaultOrEmpty ? [.. Enumerable.Repeat(Vector3.UnitZ, vertexCount)] : normals,
                uvs.IsDefaultOrEmpty ? [.. Enumerable.Repeat(Vector2.Zero, vertexCount)] : uvs,
                colors.IsDefaultOrEmpty ? [.. Enumerable.Repeat(Vector4.One, vertexCount)] : colors,
                indices.MoveToImmutable(), []));
        }

        // Rigging groups: per mesh object, per bone, (u32 vertex, f32 weight) pairs.
        for (var g = 0; g < riggingCount; g++)
        {
            var group = riggingStart + 40 * g;
            var name = data.String(group) ?? "";
            var subIndex = (int)data.U64(group + 8);
            var target = objects.FindIndex(o => o.Name == name && o.SubIndex == subIndex);
            if (target < 0)
                continue;
            var influences = Enumerable.Range(0, objects[target].Positions.Length).Select(_ => new List<(string, float)>()).ToArray();
            var (bonesStart, boneCount) = data.Array(group + 24, 24);
            for (var b = 0; b < boneCount; b++)
            {
                var bone = bonesStart + 24 * b;
                var boneName = data.String(bone) ?? "";
                var (weights, weightCount) = data.Array(bone + 8, 8);
                for (var w = 0; w < weightCount; w++)
                {
                    var vertex = data.U32(weights + 8 * w);
                    if (vertex >= influences.Length)
                        throw new FormatReadException("MESH weight vertex is out of range", weights + 8 * w);
                    influences[vertex].Add((boneName, data.F32(weights + 8 * w + 4)));
                }
            }
            objects[target] = objects[target] with { Influences = [.. influences.Select(list => list.ToImmutableArray())] };
        }
        return new SsbhMesh([.. objects]);
    }

    private static Vector4[] readAttribute(ReadOnlySpan<byte> buffer, long start, uint stride, int count, uint type, long attributeOffset)
    {
        var (components, size) = type switch
        {
            820 => (3, 4),  // Float3
            1076 => (4, 4), // Float4
            1077 => (4, 2), // HalfFloat4
            1079 => (2, 4), // Float2
            1024 => (4, 1), // Byte4 (unorm)
            _ => throw new FormatReadException($"Unsupported MESH attribute type {type}", attributeOffset + 4),
        };
        if (count > 0 && start + (long)stride * (count - 1) + components * size > buffer.Length)
            throw new FormatReadException("MESH attribute data is out of range", attributeOffset);
        var values = new Vector4[count];
        Span<float> v = stackalloc float[4];
        for (var i = 0; i < count; i++)
        {
            var at = (int)(start + stride * i);
            v.Clear();
            for (var c = 0; c < components; c++)
            {
                var p = buffer[(at + c * size)..];
                v[c] = size switch
                {
                    4 => BinaryPrimitives.ReadSingleLittleEndian(p),
                    2 => (float)BinaryPrimitives.ReadHalfLittleEndian(p),
                    _ => p[0] / 255f,
                };
            }
            values[i] = new Vector4(v[0], v[1], v[2], v[3]);
        }
        return values;
    }
}
