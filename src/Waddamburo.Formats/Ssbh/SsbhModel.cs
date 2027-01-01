using System.Collections.Immutable;

namespace Waddamburo.Formats.Ssbh;

public sealed record SsbhModelEntry(string MeshObject, int SubIndex, string Material);

/// <summary>A .numdlb model (MODL 1.7): the file names of its parts and which material each mesh object wears.</summary>
public sealed class SsbhModel
{
    private SsbhModel(string skeleton, ImmutableArray<string> materials, string mesh, ImmutableArray<SsbhModelEntry> entries)
    {
        Skeleton = skeleton;
        Materials = materials;
        Mesh = mesh;
        Entries = entries;
    }

    /// <summary>Paths relative to the .numdlb's folder.</summary>
    public string Skeleton { get; }

    public ImmutableArray<string> Materials { get; }

    public string Mesh { get; }

    public ImmutableArray<SsbhModelEntry> Entries { get; }

    public static SsbhModel Parse(ReadOnlyMemory<byte> bytes)
    {
        var data = SsbhData.Open(bytes, "LDOM", 1, 7);
        var at = SsbhData.Body;
        var skeleton = data.String(at + 8) ?? "";
        var (materialsStart, materialCount) = data.Array(at + 16, 8);
        var materials = Enumerable.Range(0, materialCount).Select(i => data.String(materialsStart + 8 * i) ?? "").ToImmutableArray();
        var mesh = data.String(at + 40) ?? "";
        var (entriesStart, entryCount) = data.Array(at + 48, 24);
        var entries = Enumerable.Range(0, entryCount).Select(i =>
        {
            var entry = entriesStart + 24 * i;
            return new SsbhModelEntry(data.String(entry) ?? "", (int)data.U64(entry + 8), data.String(entry + 16) ?? "");
        }).ToImmutableArray();
        return new SsbhModel(skeleton, materials, mesh, entries);
    }
}

/// <summary>One material of a .numatb: its shader name, its texture paths (string parameters) and whether it draws back faces too.</summary>
public sealed record SsbhMaterial(string Label, string Shader, ImmutableArray<string> Textures, bool DoubleSided = false);

/// <summary>A .numatb material list (MATL 1.5/1.6). Only string parameters and the culling are read.</summary>
public static class SsbhMaterials
{
    private const ulong StringParameter = 11;
    private const ulong RasterizerState = 18; // Nijiiro's: one u32, 0 back faces culled, 2 none

    public static ImmutableArray<SsbhMaterial> Parse(ReadOnlyMemory<byte> bytes)
    {
        SsbhData data;
        try
        {
            data = SsbhData.Open(bytes, "LTAM", 1, 6);
        }
        catch (IO.FormatReadException)
        {
            data = SsbhData.Open(bytes, "LTAM", 1, 5);
        }
        var (start, count) = data.Array(SsbhData.Body, 32);
        var materials = ImmutableArray.CreateBuilder<SsbhMaterial>(count);
        for (var index = 0; index < count; index++)
        {
            var entry = start + 32 * index;
            var (attributes, attributeCount) = data.Array(entry + 8, 24);
            var textures = ImmutableArray.CreateBuilder<string>();
            var doubleSided = false;
            for (var a = 0; a < attributeCount; a++)
            {
                var attribute = attributes + 24 * a;
                if (data.U64(attribute + 16) == StringParameter && data.Pointer(attribute + 8) is { } value)
                    textures.Add(data.String(value) ?? "");
                else if (data.U64(attribute + 16) == RasterizerState && data.Pointer(attribute + 8) is { } state)
                    doubleSided = data.U32(state) == 2;
            }
            materials.Add(new SsbhMaterial(data.String(entry) ?? "", data.String(entry + 24) ?? "", textures.ToImmutable(), doubleSided));
        }
        return materials.MoveToImmutable();
    }
}
