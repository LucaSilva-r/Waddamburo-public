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

    private void setNijiiroCostume(int playerIndex, int? whole, int head, int body, int paint, int variant)
    {
        if (whole is { } wanted && !nijiiroCostumeExists(3, wanted))
            (whole, head, body) = (null, 0, 0);
        if (!nijiiroCostumeExists(4, body))
            body = 0;
        if (!nijiiroCostumeExists(5, head))
            head = 0;
        var meshes = new List<GpuMesh>();
        string face;
        if (whole is { } costume)
        {
            meshes.AddRange(nijiiroModel(variant > 0
                && nijiiroModelPath("cos", costume, variant) is var ranked && assetExists(ranked) ? ranked : nijiiroModelPath("cos", costume)));
            face = Path.Combine("model", "face", $"face_{costume:000}000.nutexb");
            if (!assetExists(face))
                face = Path.Combine("model", "face", "face_000000.nutexb");
        }
        else
        {
            meshes.AddRange(nijiiroModel(nijiiroModelPath("body", body)));
            meshes.AddRange(nijiiroModel(nijiiroModelPath("head", head)));
            face = Path.Combine("model", "paint", $"paint_{paint:000}000.nutexb");
            if (paint < 0 || !assetExists(face))
                face = Path.Combine("model", "paint", "paint_000000.nutexb");
        }
        _meshes[playerIndex] = meshes;
        _faceTextures[playerIndex] = nijiiroFaces(face); // the game never loads its few face_NNNr files
    }

    private List<GpuMesh> nijiiroModel(string relativePath)
    {
        if (!_modelCache.TryGetValue(relativePath, out var meshes))
            _modelCache[relativePath] = meshes = loadNijiiroModel(relativePath);
        return meshes;
    }

    private Dictionary<uint, bgfx.TextureHandle> nijiiroFaces(string relativePath)
    {
        if (_faceCache.TryGetValue((relativePath, false), out var faces))
            return faces;
        faces = [];
        var atlas = NutexbFile.Parse(File.ReadAllBytes(resolveAsset(relativePath)));
        foreach (var layer in atlas.Layers)
            faces[(uint)layer.Index] = uploadNutexbLayer(layer);
        return _faceCache[(relativePath, false)] = faces;
    }

    private SsbhSkeleton readNijiiroSkeleton(string modelPath)
    {
        var folder = Path.GetDirectoryName(modelPath)!;
        var model = SsbhModel.Parse(File.ReadAllBytes(resolveAsset(modelPath)));
        return SsbhSkeleton.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Skeleton))));
    }

    private List<GpuMesh> loadNijiiroModel(string modelPath)
    {
        var folder = Path.GetDirectoryName(modelPath)!;
        var model = SsbhModel.Parse(File.ReadAllBytes(resolveAsset(modelPath)));
        var skeleton = SsbhSkeleton.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Skeleton))));
        var mesh = SsbhMesh.Parse(File.ReadAllBytes(resolveAsset(Path.Combine(folder, model.Mesh))));

        // Material label -> texture path (the __maya__ list) and Taiko shader (the __nust__ list).
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        var shaders = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in model.Materials)
        {
            var materialsPath = Path.Combine(folder, file);
            foreach (var material in SsbhMaterials.Parse(File.ReadAllBytes(resolveAsset(materialsPath))))
            {
                if (material.Shader.StartsWith("taikoEffect", StringComparison.Ordinal))
                    shaders[material.Label] = material.Shader;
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

        var meshes = new List<GpuMesh>();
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
            var textureMap = new Dictionary<uint, bgfx.TextureHandle>();
            if (kind != FaceKind && textures.TryGetValue(label, out var texturePath) && assetExists(texturePath))
                textureMap[0] = uploadNutexbLayer(NutexbFile.Parse(File.ReadAllBytes(resolveAsset(texturePath))).Layers[0]);
            // The face disc is a blended decal over the drum, and a costume's glass (AI-Don's visor) blends over what is
            // behind it: the material's label carries its blend (_A_AB_) and no alpha test (AT_ZERO).
            // ponytail: blended cut-outs (AT_ONE: hair, prints) stay opaque, with their depth and black lines.
            // Back faces culled (0x405, GL_BACK): the materials' RasterizerState0 says Back. ponytail: hard-coded, not read from the numatb.
            var blended = kind == FaceKind || label.Contains("_A_AB_", StringComparison.Ordinal)
                && label.Contains("AT_ZERO", StringComparison.Ordinal);
            var material = new NudMaterial(kind, (ushort)(blended ? 1 : 0), 0, 0, 0, 0x405, textureMap.Count > 0 ? [0u] : []);
            fixed (bgfx.VertexLayout* layout = &_meshLayout)
            {
                var gpu = new GpuMesh(
                    bgfx.create_vertex_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(vertices.AsSpan())), layout, 0),
                    bgfx.create_index_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(indices.AsSpan())), 0),
                    // Nijiiro's black lines (DonBlackLinePass, as captured): the mesh again as an inverted hull, front faces
                    // culled (0x404), pushed out along the screen normal by the vertex colour's green, drawn black.
                    kind == FaceKind ? [material] : [material, new NudMaterial(3, 0, 0, 0, 0, 0x404, material.TextureIds)],
                    textureMap, boneBoxes(vertices));
                _ownedMeshes.Add(gpu);
                meshes.Add(gpu);
            }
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
