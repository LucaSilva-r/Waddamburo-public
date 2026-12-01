using System.Text;

namespace Waddamburo.Platform.Sdl.Shaders;

/// <summary>Backend target tokens matching <see cref="Rendering.BgfxSupport"/> shader loading.</summary>
public enum SkinShaderBackend
{
    Spirv,
    Glsl,
    Essl,
    Metal,
    Dx11,
}

/// <summary>
/// Writes bgfx fragment shader binaries (<c>FSH</c>, version 12) for the fixed skin-shader uniform contract
/// (<c>u_skin_time</c>, <c>u_skin_param0/1</c>, <c>u_skin_uv_rect</c>, <c>u_skin_audio</c>, <c>s_texture</c>, <c>s_audio</c>)
/// paired with <c>vs_quad</c>.
/// </summary>
public static class BgfxShaderBinWriter
{
    /// <summary>Pinned bgfx shader binary container version (<c>BGFX_SHADER_BIN_VERSION</c> in bgfx v1.161.9510-579).</summary>
    public const byte ShaderBinVersion = 12;

    /// <summary>Input varying hash matching <c>vs_quad</c> (<c>v_color0</c>, <c>v_color1</c>, <c>v_texcoord0</c>).</summary>
    public const uint QuadInputHash = 0x6622beb8u;

    private const byte UniformTypeSampler = 0x00;
    private const byte UniformTypeEnd = 0x01;
    private const byte UniformTypeVec4 = 0x02;

    private const byte UniformFragmentBit = 0x10;
    private const byte UniformSamplerBit = 0x20;

    private const byte TextureDim2D = 2;
    private const ushort SpirvTextureFormatRgba8 = 41; // TextureFormat::Count / default sampled image in shaderc_spirv

    /// <summary>File token used by <see cref="Rendering.BgfxSupport"/> (e.g. <c>spirv</c>, <c>glsl</c>).</summary>
    public static string Token(SkinShaderBackend backend) => backend switch
    {
        SkinShaderBackend.Spirv => "spirv",
        SkinShaderBackend.Glsl => "glsl",
        SkinShaderBackend.Essl => "essl",
        SkinShaderBackend.Metal => "metal",
        SkinShaderBackend.Dx11 => "dx11",
        _ => throw new ArgumentOutOfRangeException(nameof(backend), backend, null),
    };

    /// <summary>
    /// Wraps a compiled fragment shader payload (SPIR-V words, GLSL/ESSL/Metal text, or DXBC bytes) in a bgfx
    /// <c>FSH\x0c</c> binary container ready for <c>bgfx.create_shader</c>.
    /// </summary>
    public static byte[] PackFragment(SkinShaderBackend backend, ReadOnlySpan<byte> payload, bool includeSampler = true, bool includeAudio = false)
    {
        using var stream = new MemoryStream(payload.Length + 256);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        // Magic: 'F', 'S', 'H', BGFX_SHADER_BIN_VERSION
        writer.Write((byte)'F');
        writer.Write((byte)'S');
        writer.Write((byte)'H');
        writer.Write(ShaderBinVersion);

        // Input hash (matches vs_quad output hash), output hash (0 for fragment), RawBindings (srv=0, uav=0).
        writer.Write(QuadInputHash);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);

        var uniforms = buildUniforms(backend, includeSampler, includeAudio);
        writer.Write(checked((ushort)uniforms.Count));
        foreach (var u in uniforms)
        {
            var nameBytes = Encoding.ASCII.GetBytes(u.Name);
            writer.Write(checked((byte)nameBytes.Length));
            writer.Write(nameBytes);
            writer.Write(u.Type);
            writer.Write(u.Num);
            writer.Write(u.RegIndex);
            writer.Write(u.RegCount);
            writer.Write(u.TexComponent);
            writer.Write(u.TexDimension);
            writer.Write(u.TexFormat);
        }

        // Shader payload + trailing null terminator.
        writer.Write(checked((uint)payload.Length));
        writer.Write(payload);
        writer.Write((byte)0);

        // Non-GLSL backends append numAttr (0 for fragment shaders) and the constant buffer size in bytes.
        if (backend is not (SkinShaderBackend.Glsl or SkinShaderBackend.Essl))
        {
            writer.Write((byte)0); // numAttr
            const ushort constantBufferBytes = 80; // 5 x vec4 (u_skin_time, u_skin_param0/1, u_skin_uv_rect, u_skin_audio)
            writer.Write(constantBufferBytes);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static List<UniformEntry> buildUniforms(SkinShaderBackend backend, bool includeSampler, bool includeAudio)
    {
        var list = new List<UniformEntry>(11);
        switch (backend)
        {
            case SkinShaderBackend.Glsl:
            case SkinShaderBackend.Essl:
                list.Add(new("u_skin_time", UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_param0", UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_param1", UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_uv_rect", UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_audio", UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                if (includeSampler)
                    list.Add(new("s_texture", UniformTypeSampler, 1, 0, 1, 0, TextureDim2D, 0));
                if (includeAudio)
                    list.Add(new("s_audio", UniformTypeSampler, 1, 0, 1, 0, TextureDim2D, 0));
                break;

            case SkinShaderBackend.Spirv:
                // Vulkan fragment UBO byte offsets: 0, 16, 32; texture stages 0/1 map to bindings 2/3 (+16 for samplers).
                list.Add(new("u_skin_time", UniformFragmentBit | UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_param0", UniformFragmentBit | UniformTypeVec4, 1, 16, 1, 0, 0, 0));
                list.Add(new("u_skin_param1", UniformFragmentBit | UniformTypeVec4, 1, 32, 1, 0, 0, 0));
                list.Add(new("u_skin_uv_rect", UniformFragmentBit | UniformTypeVec4, 1, 48, 1, 0, 0, 0));
                list.Add(new("u_skin_audio", UniformFragmentBit | UniformTypeVec4, 1, 64, 1, 0, 0, 0));
                if (includeSampler)
                    list.Add(new("s_texture", UniformFragmentBit | UniformSamplerBit | UniformTypeSampler, 0, 2, 0, 0, TextureDim2D, SpirvTextureFormatRgba8));
                if (includeAudio)
                    list.Add(new("s_audio", UniformFragmentBit | UniformSamplerBit | UniformTypeSampler, 0, 3, 0, 0, TextureDim2D, SpirvTextureFormatRgba8));
                break;

            case SkinShaderBackend.Metal:
                if (includeSampler)
                {
                    list.Add(new("s_textureSampler", UniformFragmentBit | UniformTypeEnd, 1, ushort.MaxValue, 1, 0, 0, 0));
                    list.Add(new("s_textureTexture", UniformFragmentBit | UniformTypeEnd, 1, ushort.MaxValue, 1, 0, 0, 0));
                }
                if (includeAudio)
                {
                    list.Add(new("s_audioSampler", UniformFragmentBit | UniformTypeEnd, 1, ushort.MaxValue, 1, 0, 0, 0));
                    list.Add(new("s_audioTexture", UniformFragmentBit | UniformTypeEnd, 1, ushort.MaxValue, 1, 0, 0, 0));
                }
                list.Add(new("u_skin_time", UniformFragmentBit | UniformTypeVec4, 1, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_param0", UniformFragmentBit | UniformTypeVec4, 1, 16, 1, 0, 0, 0));
                list.Add(new("u_skin_param1", UniformFragmentBit | UniformTypeVec4, 1, 32, 1, 0, 0, 0));
                list.Add(new("u_skin_uv_rect", UniformFragmentBit | UniformTypeVec4, 1, 48, 1, 0, 0, 0));
                list.Add(new("u_skin_audio", UniformFragmentBit | UniformTypeVec4, 1, 64, 1, 0, 0, 0));
                if (includeSampler)
                    list.Add(new("s_texture", UniformFragmentBit | UniformTypeSampler, 0, 0, 0, 0, TextureDim2D, 0));
                if (includeAudio)
                    list.Add(new("s_audio", UniformFragmentBit | UniformTypeSampler, 0, 1, 0, 0, TextureDim2D, 0));
                break;

            case SkinShaderBackend.Dx11:
                // D3D11 cbuffer byte offsets: 0, 16, 32; samplers at t0/s0 and t1/s1.
                list.Add(new("u_skin_time", UniformFragmentBit | UniformTypeVec4, 0, 0, 1, 0, 0, 0));
                list.Add(new("u_skin_param0", UniformFragmentBit | UniformTypeVec4, 0, 16, 1, 0, 0, 0));
                list.Add(new("u_skin_param1", UniformFragmentBit | UniformTypeVec4, 0, 32, 1, 0, 0, 0));
                list.Add(new("u_skin_uv_rect", UniformFragmentBit | UniformTypeVec4, 0, 48, 1, 0, 0, 0));
                list.Add(new("u_skin_audio", UniformFragmentBit | UniformTypeVec4, 0, 64, 1, 0, 0, 0));
                if (includeSampler)
                    list.Add(new("s_texture", UniformFragmentBit | UniformSamplerBit | UniformTypeSampler, 1, 0, 1, 0, TextureDim2D, 0));
                if (includeAudio)
                    list.Add(new("s_audio", UniformFragmentBit | UniformSamplerBit | UniformTypeSampler, 1, 1, 1, 0, TextureDim2D, 0));
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(backend), backend, null);
        }
        return list;
    }

    private readonly record struct UniformEntry(
        string Name,
        byte Type,
        byte Num,
        ushort RegIndex,
        ushort RegCount,
        byte TexComponent,
        byte TexDimension,
        ushort TexFormat);
}
