using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using Bgfx;
using Waddamburo.Formats.Nud;
using Waddamburo.Formats.Nut;
using Waddamburo.Formats.Ssbh;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Nijiiro's Don-chan (asset root = Data/x64): SSBH models under model/, motions under animation/.
/// The same 40-bone rig as Green's at 1/100 the size and facing the same way, so Green's cameras,
/// colour masks (ramp red = body, green = face, blue = limbs) and face atlases (one per expression) apply.
/// </summary>
public sealed unsafe partial class SdlDonRenderer
{
    private const string NijiiroMotions = "animation";
    private const float NijiiroScale = 100;
    private const byte RecolourKind = 1;
    private const byte FaceKind = 2;

    private readonly bool _nijiiro;
    private SsbhSkeleton _nijiiroSkeleton = null!;
    private SsbhPose _nijiiroPose = null!;
    private Matrix4x4[] _nijiiroInverseBind = [];
    private Matrix4x4[] _nijiiroWorld = [];

    private void loadNijiiroRig()
    {
        _nijiiroSkeleton = readNijiiroSkeleton(nijiiroModelPath("body", 0));
        if (_nijiiroSkeleton.Bones.Length > PaletteSize)
            throw new InvalidDataException($"Nijiiro Don skeleton has {_nijiiroSkeleton.Bones.Length} bones (at most {PaletteSize}).");
        _nijiiroPose = new SsbhPose(_nijiiroSkeleton);
        _nijiiroInverseBind = [.. _nijiiroSkeleton.Bones.Select(static bone => Matrix4x4.Invert(bone.World, out var inverse) ? inverse : Matrix4x4.Identity)];
        _nijiiroWorld = new Matrix4x4[_nijiiroSkeleton.Bones.Length];
    }

    private Motion loadNijiiroMotion(string name)
    {
        var path = Path.Combine(NijiiroMotions, name + ".nuanmb");
        // ponytail: Green-only motion names (none mapped yet) fall back to the idle rather than failing.
        if (!assetExists(path))
            return name == "don_norm_loop" ? throw new FileNotFoundException("Nijiiro Don idle motion is missing", path) : loadMotion("don_norm_loop");
        return new Motion(null, SsbhAnimation.Parse(File.ReadAllBytes(resolveAsset(path))));
    }

    /// <summary>Writes the palette (bones 1..) for a player's current frame; returns the face expression.</summary>
    /// <param name="player">Whose Don-chan is posed.</param>
    /// <param name="palette">Receives the bones' matrices.</param>
    /// <param name="turned">The turn of the whole body.</param>
    /// <param name="centred">The body stays put (a picture), as Green's preview does.</param>
    private int poseNijiiro(Player player, Span<Matrix4x4> palette, Matrix4x4 turned, bool centred)
    {
        var frame = player.DrawnFrame(Interpolation);
        var curves = player.Motion.Curves!;
        _nijiiroPose.Evaluate(curves, frame, _nijiiroWorld);
        if (centred)
            turned = Matrix4x4.CreateTranslation((_nijiiroSkeleton.Bones[BodyBone].World.Translation - _nijiiroWorld[BodyBone].Translation) * NijiiroScale) * turned;
        var placement = Matrix4x4.CreateScale(NijiiroScale) * turned;
        for (var index = 0; index < PaletteSize; index++)
            palette[index] = index < _nijiiroWorld.Length ? _nijiiroInverseBind[index] * _nijiiroWorld[index] * placement : Matrix4x4.Identity;
        return curves.Face?.Step(frame) ?? 0;
    }

    // variant: the dan costume's model for a rank (cos_036001-025, the 25 ranks as TaikOnline numbers them).
    private static string nijiiroModelPath(string kind, int id, int variant = 0)
    {
        var name = $"{kind}_{id:000}{variant:000}";
        return Path.Combine("model", kind, name, name, name + ".numdlb");
    }

    private bool nijiiroCostumeExists(int type, int id) => assetExists(type switch
    {
        3 => nijiiroModelPath("cos", id),
        4 => nijiiroModelPath("body", id),
        7 => nijiiroPuchiPath(id),
        _ => nijiiroModelPath("head", id),
    });

    private static string nijiiroPuchiPath(int id) => Path.Combine("model", "acce", $"acce_{id:000}000.nutexb");

    // A puchi is a texture alone, a layer per sprite (two). Its square and float are those every puchi
    // has in Green's files (22.5 units wide, 15 beside Don, 10 before him, up and down by 1 in 80 ticks).
    private Accessory loadNijiiroAccessory(int id)
    {
        const float half = 22.5f / 2 / NijiiroScale;
        var layers = NutexbFile.Parse(File.ReadAllBytes(resolveAsset(nijiiroPuchiPath(id)))).Layers;
        var material = new NudMaterial(0, 1, 0, 0, 0, 0, [0u], WrapS: 3, WrapT: 3);
        Vector3[] corners = [new(half, -half, 0), new(-half, -half, 0), new(-half, half, 0), new(half, half, 0)];
        var frames = new List<GpuMesh>[layers.Length];
        for (var sprite = 0; sprite < frames.Length; sprite++)
        {
            var vertices = corners.Select(corner => new GpuVertex(corner, Vector3.UnitZ, new(corner.X > 0 ? 1 : 0, corner.Y > 0 ? 0 : 1),
                Vector4.One, Vector4.UnitX, Vector4.Zero)).ToArray();
            ushort[] indices = [0, 1, 2, 0, 2, 3];
            fixed (bgfx.VertexLayout* layout = &_meshLayout)
            {
                var gpu = new GpuMesh(
                    bgfx.create_vertex_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(vertices.AsSpan())), layout, 0),
                    bgfx.create_index_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(indices.AsSpan())), 0),
                    [material], new() { [0] = uploadNutexbLayer(layers[sprite]) }, boneBoxes(vertices));
                _ownedMeshes.Add(gpu);
                frames[sprite] = [gpu];
            }
        }
        return new Accessory(frames, null, [Matrix4x4.Identity], null, [.. corners.Select(static corner => (corner, Vector4.UnitX, Vector4.Zero))]);
    }

    private static Matrix4x4 nijiiroPuchiFloat(double ticks, bool otherSide) =>
        Matrix4x4.CreateTranslation((otherSide ? 15f : -15f) / NijiiroScale, (15.25f - (float)Math.Cos(ticks * Math.Tau / 80)) / NijiiroScale, 10f / NijiiroScale);

    // What a costume is put together from: its models and its face atlas (those this install lacks: the plain ones).
    private (string[] Models, string Face) nijiiroCostume(int? whole, int head, int body, int paint, int variant)
    {
        if (whole is { } wanted && !nijiiroCostumeExists(3, wanted))
            (whole, head, body) = (null, 0, 0);
        if (!nijiiroCostumeExists(4, body))
            body = 0;
        if (!nijiiroCostumeExists(5, head))
            head = 0;
        if (whole is { } costume)
        {
            var model = variant > 0 && nijiiroModelPath("cos", costume, variant) is var ranked && assetExists(ranked) ? ranked : nijiiroModelPath("cos", costume);
            var own = Path.Combine("model", "face", $"face_{costume:000}000.nutexb"); // the game never loads its few face_NNNr files
            return ([model], assetExists(own) ? own : Path.Combine("model", "face", "face_000000.nutexb"));
        }
        var face = Path.Combine("model", "paint", $"paint_{paint:000}000.nutexb");
        return ([nijiiroModelPath("body", body), nijiiroModelPath("head", head)],
            paint >= 0 && assetExists(face) ? face : Path.Combine("model", "paint", "paint_000000.nutexb"));
    }

    private void setNijiiroCostume(int playerIndex, int? whole, int head, int body, int paint, int variant)
    {
        var (models, face) = nijiiroCostume(whole, head, body, paint, variant);
        var missing = missingParts(models, face);
        uploadNijiiroParts(readNijiiroParts(missing.Models, missing.Face));
        _meshes[playerIndex] = [.. models.SelectMany(model => _modelCache[model])];
        _faceTextures[playerIndex] = _faceCache[(face, false)];
    }

    // A costume's parts read from the disk, not on the GPU yet.
    private sealed record NijiiroParts(Dictionary<string, List<MeshData>> Models, string? Face, NutexbFile? FaceAtlas);

    private sealed record MeshData(GpuVertex[] Vertices, ushort[] Indices, ImmutableArray<NudMaterial> Materials, NutexbLayer? Texture,
        (int, Vector3, Vector3)[]? Boxes);

    private (string[] Models, string? Face) missingParts(string[] models, string face) =>
        ([.. models.Where(model => !_modelCache.ContainsKey(model))], _faceCache.ContainsKey((face, false)) ? null : face);

    // On any thread.
    private NijiiroParts readNijiiroParts(string[] models, string? face) => new(models.ToDictionary(static model => model, readNijiiroModel),
        face, face is null ? null : NutexbFile.Parse(File.ReadAllBytes(resolveAsset(face))));

    // Into the caches; returns what they lacked.
    private (List<string> Models, string? Face) uploadNijiiroParts(NijiiroParts parts)
    {
        var added = new List<string>();
        foreach (var (path, meshes) in parts.Models)
            if (!_modelCache.ContainsKey(path))
            {
                _modelCache[path] = [.. meshes.Select(upload)];
                added.Add(path);
            }
        if (parts is not { Face: { } face, FaceAtlas: { } atlas } || _faceCache.ContainsKey((face, false)))
            return (added, null);
        _faceCache[(face, false)] = atlas.Layers.ToDictionary(static layer => (uint)layer.Index, uploadNutexbLayer);
        return (added, face);

        GpuMesh upload(MeshData mesh)
        {
            fixed (bgfx.VertexLayout* layout = &_meshLayout)
            {
                var gpu = new GpuMesh(
                    bgfx.create_vertex_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan())), layout, 0),
                    bgfx.create_index_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(mesh.Indices.AsSpan())), 0),
                    mesh.Materials, mesh.Texture is { } texture ? new() { [0] = uploadNutexbLayer(texture) } : [], mesh.Boxes);
                _ownedMeshes.Add(gpu);
                return gpu;
            }
        }
    }

    private Task<NijiiroParts>? _costumeRead;

    /// <summary>
    /// Reads a costume's files on a worker, so that <see cref="SetCostume"/> does not stop the game for them. True: it can
    /// be worn now; else ask again. Green's are read as they are worn.
    /// </summary>
    public bool CostumeReady(int? whole, int head, int body, int paint, int variant = 0)
    {
        if (!_nijiiro)
            return true;
        var (models, face) = nijiiroCostume(whole, head, body, paint, variant);
        var missing = missingParts(models, face);
        if (missing is ([], null))
            return true;
        if (_costumeRead is { } read)
        {
            if (!read.IsCompleted)
                return false;
            // (A file that cannot be read: wearing it tells.)
            if (!read.IsCompletedSuccessfully || missing.Models.All(read.Result.Models.ContainsKey) && (missing.Face is null || missing.Face == read.Result.Face))
                return true;
        }
        _costumeRead = Task.Run(() => readNijiiroParts(missing.Models, missing.Face));
        return false;
    }

    private void takeReadCostume()
    {
        if (_costumeRead is not { IsCompleted: true } read)
            return;
        _costumeRead = null;
        if (read.IsCompletedSuccessfully)
            uploadNijiiroParts(read.Result);
    }

    private SsbhSkeleton readNijiiroSkeleton(string modelPath)
    {
        var folder = Path.GetDirectoryName(modelPath)!;
        var model = SsbhModel.Parse(File.ReadAllBytes(resolveAsset(modelPath)));
        return SsbhSkeleton.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Skeleton))));
    }

    private List<MeshData> readNijiiroModel(string modelPath)
    {
        var folder = Path.GetDirectoryName(modelPath)!;
        var model = SsbhModel.Parse(File.ReadAllBytes(resolveAsset(modelPath)));
        var skeleton = SsbhSkeleton.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Skeleton))));
        var mesh = SsbhMesh.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Mesh))));

        // Material label -> texture path (the __maya__ list) and Taiko shader (the __nust__ list).
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        var shaders = new Dictionary<string, string>(StringComparer.Ordinal);
        var doubleSided = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in model.Materials)
        {
            var materialsPath = Path.Combine(folder, file);
            foreach (var material in SsbhMaterials.Parse(File.ReadAllBytes(resolveAsset(materialsPath))))
            {
                if (material.Shader.StartsWith("taikoEffect", StringComparison.Ordinal))
                    shaders[material.Label] = material.Shader;
                if (material.DoubleSided)
                    doubleSided.Add(material.Label);
                if (material.Textures.FirstOrDefault(static texture => texture.Contains('/')) is { } texture)
                    textures[material.Label] = Path.Combine(Path.GetDirectoryName(materialsPath)!, texture + ".nutexb");
            }
        }

        // Each part's bones by name onto the standard rig; a part's extra (sway) bones follow their nearest standard ancestor.
        int boneIndex(string name)
        {
            for (var index = skeleton.IndexOf(name); index >= 0; index = skeleton.Bones[index].Parent)
                if (_nijiiroSkeleton.IndexOf(skeleton.Bones[index].Name) is var standard and >= 0)
                    return standard;
            return 0;
        }

        var meshes = new List<MeshData>();
        Span<float> weights = stackalloc float[4];
        Span<float> bones = stackalloc float[4];
        foreach (var item in mesh.Objects)
        {
            var label = model.Entries.FirstOrDefault(entry => entry.MeshObject == item.Name && entry.SubIndex == item.SubIndex)?.Material ?? "";
            var kind = shaders.GetValueOrDefault(label) switch
            {
                "taikoEffectChangeColors" => RecolourKind,
                "taikoEffectFace" => FaceKind,
                _ => (byte)0,
            };
            var rigid = boneIndex(item.ParentBone);
            var vertices = new GpuVertex[item.Positions.Length];
            for (var v = 0; v < vertices.Length; v++)
            {
                weights.Clear();
                bones.Clear();
                var influences = item.Influences.IsDefaultOrEmpty ? [] : item.Influences[v];
                if (influences.IsEmpty)
                    (weights[0], bones[0]) = (1, rigid);
                for (var i = 0; i < Math.Min(4, influences.Length); i++)
                    (weights[i], bones[i]) = (influences[i].Weight, boneIndex(influences[i].Bone));
                vertices[v] = new GpuVertex(item.Positions[v], item.Normals[v], item.TextureCoordinates[v], item.Colors[v],
                    new Vector4(weights[0], weights[1], weights[2], weights[3]), new Vector4(bones[0], bones[1], bones[2], bones[3]));
            }
            var indices = item.Indices.Select(static index => checked((ushort)index)).ToArray();
            var texture = kind != FaceKind && textures.TryGetValue(label, out var texturePath) && assetExists(texturePath)
                ? NutexbFile.Parse(File.ReadAllBytes(resolveAsset(texturePath))).Layers[0] : null;
            // The face disc is a blended decal over the drum, and a costume's glass (AI-Don's visor) blends over what is
            // behind it: the material's label carries its blend (_A_AB_) and no alpha test (AT_ZERO).
            // ponytail: blended cut-outs (AT_ONE: hair, prints) stay opaque, with their depth and black lines.
            // Back faces culled (0x405, GL_BACK) unless the material says none: some parts have half their triangles the other way round.
            var blended = kind == FaceKind || label.Contains("_A_AB_", StringComparison.Ordinal)
                && label.Contains("AT_ZERO", StringComparison.Ordinal);
            var material = new NudMaterial(kind, (ushort)(blended ? 1 : 0), 0, 0, 0, (ushort)(doubleSided.Contains(label) ? 0 : 0x405), texture is not null ? [0u] : []);
            // Nijiiro's black lines (DonBlackLinePass, as captured): the mesh again as an inverted hull, front faces
            // culled (0x404), pushed out along the screen normal by the vertex colour's green, drawn black.
            meshes.Add(new(vertices, indices, kind == FaceKind ? [material] : [material, new NudMaterial(3, 0, 0, 0, 0, 0x404, material.TextureIds)],
                texture, boneBoxes(vertices)));
        }
        return meshes;
    }

    private bgfx.TextureHandle uploadNutexbLayer(NutexbLayer layer)
    {
        // As it is where the GPU reads its blocks: a costume decoded first took 30-60 ms, and four times the memory.
        if (layer.Format == NutexbFile.FormatBc3 && layer.Width % 4 == 0 && layer.Height % 4 == 0 && BgfxSupport.Supports(TextureBlockFormat.Bc3))
        {
            var texture = BgfxSupport.CreateBlocks(TextureBlockFormat.Bc3, (uint)layer.Width, (uint)layer.Height,
                layer.Data.Span[..(layer.Width * layer.Height)]);
            _ownedTextures.Add(texture);
            return texture;
        }
        var pixels = layer.Format switch
        {
            NutexbFile.FormatRgba8 => layer.Data.Span[..(layer.Width * layer.Height * 4)].ToArray(),
            NutexbFile.FormatBc3 => BlockCompressionDecoder.DecodeBc3(layer.Data.Span, layer.Width, layer.Height),
            _ => throw new InvalidDataException($"Nijiiro Don texture format 0x{layer.Format:X} is not supported."),
        };
        return uploadRgba((uint)layer.Width, (uint)layer.Height, pixels);
    }
}
