using System.Collections.Immutable;
using System.Numerics;

namespace Waddamburo.Formats.Ssbh;

public sealed record SsbhBone(string Name, int Parent, Matrix4x4 Local, Matrix4x4 World);

/// <summary>A .nusktb skeleton (SKEL 1.0): bones in parent-first order with bind transforms.</summary>
public sealed class SsbhSkeleton
{
    private SsbhSkeleton(ImmutableArray<SsbhBone> bones) => Bones = bones;

    public ImmutableArray<SsbhBone> Bones { get; }

    public int IndexOf(string name)
    {
        for (var index = 0; index < Bones.Length; index++)
            if (Bones[index].Name == name)
                return index;
        return -1;
    }

    public static SsbhSkeleton Parse(ReadOnlyMemory<byte> bytes)
    {
        var data = SsbhData.Open(bytes, "LEKS", 1, 0);
        var (entries, count) = data.Array(SsbhData.Body, 16);
        var (world, _) = data.Array(SsbhData.Body + 0x10, 64);
        var (local, _) = data.Array(SsbhData.Body + 0x30, 64);
        var bones = ImmutableArray.CreateBuilder<SsbhBone>(count);
        for (var index = 0; index < count; index++)
        {
            var entry = entries + 16 * index;
            var parent = data.I16(entry + 10);
            if (parent >= index)
                throw new IO.FormatReadException("SKEL bone parent does not precede it", entry + 10);
            bones.Add(new SsbhBone(data.String(entry) ?? "", parent,
                data.Matrix(local + 64 * index), data.Matrix(world + 64 * index)));
        }
        return new SsbhSkeleton(bones.MoveToImmutable());
    }
}
