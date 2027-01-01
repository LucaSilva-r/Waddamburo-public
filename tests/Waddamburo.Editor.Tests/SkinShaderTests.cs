using System.Buffers.Binary;
using System.Text;
using Waddamburo.Platform.Sdl.Shaders;

namespace Waddamburo.Editor.Tests;

public sealed class SkinShaderTests
{
    private const string SampleSlang = """
        float4 effect(float2 uv, float4 colorMul, float4 colorAdd) {
            float4 tex = sampleTex(uv);
            float pulse = 0.5 + 0.5 * sin(u_skin_time.x * 4.0 + uv.x * 6.28318);
            float3 rgb = tex.rgb * colorMul.rgb + colorAdd.rgb + float3(pulse * u_skin_param0.x, u_skin_param1.x, 0.0);
            return premultiply(float4(rgb, tex.a * colorMul.a + colorAdd.a));
        }
        """;

    [Theory]
    [InlineData(SkinShaderBackend.Spirv, 6, 4)]
    [InlineData(SkinShaderBackend.Glsl, 6, 1)]
    [InlineData(SkinShaderBackend.Essl, 6, 1)]
    [InlineData(SkinShaderBackend.Metal, 8, 4)]
    [InlineData(SkinShaderBackend.Dx11, 6, 4)]
    public void BinWriterProducesValidBgfxFsh12Container(SkinShaderBackend backend, int expectedUniforms, int expectedTailBytes)
    {
        var payload = "payload-bytes"u8.ToArray();
        var bin = BgfxShaderBinWriter.PackFragment(backend, payload, includeSampler: true);

        Assert.Equal((byte)'F', bin[0]);
        Assert.Equal((byte)'S', bin[1]);
        Assert.Equal((byte)'H', bin[2]);
        Assert.Equal(BgfxShaderBinWriter.ShaderBinVersion, bin[3]);
        Assert.Equal(BgfxShaderBinWriter.QuadInputHash, BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(4, 4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(8, 4)));

        var uniformCount = BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(20, 2));
        Assert.Equal(expectedUniforms, uniformCount);

        var pos = 22;
        for (var i = 0; i < uniformCount; i++)
            pos += 1 + bin[pos] + 10;

        var payloadSize = BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(pos, 4));
        pos += 4;
        Assert.Equal((uint)payload.Length, payloadSize);
        Assert.Equal(payload, bin[pos..(pos + payload.Length)]);
        Assert.Equal(expectedTailBytes, bin.Length - (pos + payload.Length));
    }

    [SlangFact]
    public void SlangCompilerBuildsAllCrossPlatformTargets()
    {
        var slangc = SkinShaderCompiler.FindSlangc();
        Assert.False(string.IsNullOrEmpty(slangc), "Expected slangc to be available in out/tools/slang/bin or PATH.");

        var result = SkinShaderCompiler.CompileSource(SampleSlang, slangc);
        Assert.True(result.Succeeded, result.Error);
        Assert.Contains(SkinShaderBackend.Spirv, result.Binaries.Keys);
        Assert.Contains(SkinShaderBackend.Glsl, result.Binaries.Keys);
        Assert.Contains(SkinShaderBackend.Essl, result.Binaries.Keys);
        Assert.Contains(SkinShaderBackend.Metal, result.Binaries.Keys);
        Assert.NotNull(result.HlslSource);

        var glsl = extractPayloadText(result.Binaries[SkinShaderBackend.Glsl]);
        Assert.Contains("uniform sampler2D s_texture;", glsl, StringComparison.Ordinal);
        Assert.Contains("uniform vec4 u_skin_time;", glsl, StringComparison.Ordinal);
        Assert.Contains("v_texcoord0", glsl, StringComparison.Ordinal);
        Assert.DoesNotContain("#version", glsl, StringComparison.Ordinal);
        Assert.DoesNotContain("std140", glsl, StringComparison.Ordinal);

        var essl = extractPayloadText(result.Binaries[SkinShaderBackend.Essl]);
        Assert.Contains("precision highp float;", essl, StringComparison.Ordinal);
        Assert.Contains("uniform highp sampler2D s_texture;", essl, StringComparison.Ordinal);

        var metal = extractPayloadText(result.Binaries[SkinShaderBackend.Metal]);
        Assert.Contains("xlatMtlMain", metal, StringComparison.Ordinal);
        Assert.Contains("[[user(locn0)]]", metal, StringComparison.Ordinal);
        Assert.Contains("[[user(locn1)]]", metal, StringComparison.Ordinal);
        Assert.Contains("[[user(locn2)]]", metal, StringComparison.Ordinal);
    }

    // D3D11 matches by register: the struct has to start as vs_quad's outputs do, or every clip with a shader is white.
    [Fact]
    public void HlslInputsStartWithThePositionAsTheVertexShadersOutputsDo()
    {
        const string slang = "struct VsOut_0\r\n{\r\n    float4 v_color0_0 : COLOR0;\r\n};\r\nfloat4 main(VsOut_0 input_0) : SV_TARGET";
        var hlsl = SkinShaderCompiler.AdaptHlslForBgfx(slang);
        Assert.Matches(@"struct VsOut_0\s*\{\s*float4 position : SV_POSITION;\s*float4 v_color0_0 : COLOR0;", hlsl);
        Assert.Equal(hlsl, SkinShaderCompiler.AdaptHlslForBgfx(hlsl));
    }

    [SlangFact]
    public void SlangCompilerReportsSyntaxErrorsCleanly()
    {
        var slangc = SkinShaderCompiler.FindSlangc();
        Assert.False(string.IsNullOrEmpty(slangc));

        var result = SkinShaderCompiler.CompileSource("float4 effect(float2 uv, float4 a, float4 b) { return broken_ident; }", slangc);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [SlangFact]
    public void SkinLintFlagsUncompiledShadersAndClearsAfterCompile()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-shader-lint").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "skin.json"),
                $$"""{ "format": 1, "name": "ShaderTest", "author": "Test", "version": "1.0", "contract": {{Waddamburo.Lumen.Provider.WdNames.Contract}} }""");
            Directory.CreateDirectory(Path.Combine(root, "shaders"));
            File.WriteAllText(Path.Combine(root, "shaders", "pulse.slang"), SampleSlang);

            var before = SkinLint.Check(root);
            Assert.Contains(before, static p => p.File == "shaders/pulse.slang" && p.Text.Contains("--compile-shaders", StringComparison.Ordinal));

            var compiled = SkinShaderCompiler.CompileSkinDirectory(root);
            Assert.Single(compiled);
            Assert.True(compiled[0].Result.Succeeded, compiled[0].Result.Error);

            var after = SkinLint.Check(root);
            Assert.DoesNotContain(after, static p => p.File == "shaders/pulse.slang");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string extractPayloadText(byte[] bin)
    {
        var uniformCount = BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(20, 2));
        var pos = 22;
        for (var i = 0; i < uniformCount; i++)
            pos += 1 + bin[pos] + 10;
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(pos, 4));
        return Encoding.UTF8.GetString(bin, pos + 4, size);
    }

    [SlangFact]
    public void SlangCompilerBindsLiveAudioTextureAcrossBackends()
    {
        var slangc = SkinShaderCompiler.FindSlangc();
        Assert.False(string.IsNullOrEmpty(slangc));

        const string audioShader = """
            float4 effect(float2 uv, float4 colorMul, float4 colorAdd) {
                float s = sampleAudioSpectrum(uv.x);
                float w = sampleAudioWave(uv.x);
                float4 tex = sampleTex(uv);
                return premultiply(float4(tex.rgb + float3(s, abs(w), 0.0), tex.a) * colorMul + colorAdd);
            }
            """;
        var result = SkinShaderCompiler.CompileSource(audioShader, slangc);
        Assert.True(result.Succeeded, result.Error);

        var glsl = extractPayloadText(result.Binaries[SkinShaderBackend.Glsl]);
        Assert.Contains("uniform sampler2D s_audio;", glsl, StringComparison.Ordinal);
        Assert.Contains("texture(s_audio,", glsl, StringComparison.Ordinal);

        var essl = extractPayloadText(result.Binaries[SkinShaderBackend.Essl]);
        Assert.Contains("uniform highp sampler2D s_audio;", essl, StringComparison.Ordinal);

        var metal = extractPayloadText(result.Binaries[SkinShaderBackend.Metal]);
        Assert.Contains("[[texture(1)]]", metal, StringComparison.Ordinal);
        Assert.Contains("[[sampler(1)]]", metal, StringComparison.Ordinal);

        // SPIR-V uniform table: 5 vec4s + s_texture + s_audio.
        Assert.Equal(7, BinaryPrimitives.ReadUInt16LittleEndian(result.Binaries[SkinShaderBackend.Spirv].AsSpan(20, 2)));
    }

    [Fact]
    public void AudioSpectrumPacks256x2R8TextureAndGoesSilentWhenOff()
    {
        const int width = Waddamburo.Platform.Sdl.Media.AudioSpectrum.TextureWidth;
        var spectrum = new Waddamburo.Platform.Sdl.Media.AudioSpectrum(48_000) { HighResolution = true };
        var sine = new float[Waddamburo.Platform.Sdl.Media.AudioSpectrum.FftSize];
        for (var i = 0; i < sine.Length; i++)
            sine[i] = MathF.Sin(2f * MathF.PI * 440f * i / 48_000f);
        spectrum.Update(sine);

        var r8 = new byte[width * Waddamburo.Platform.Sdl.Media.AudioSpectrum.TextureHeight];
        spectrum.CopyAudioTextureR8(r8);

        // Row 0 (spectrum) has energy at 440 Hz; row 1 (waveform) swings above and below 128.
        var row0 = r8.AsSpan(0, width);
        var row1 = r8.AsSpan(width, width);
        Assert.True(row0.ToArray().Max() > 50, $"Expected 440 Hz peak in row 0, got max={row0.ToArray().Max()}");
        Assert.True(row1.ToArray().Min() < 64 && row1.ToArray().Max() > 192, "Expected full-swing waveform in row 1.");

        // Switched off (no skin shader on screen): back to silence, so it never shows an old song's spectrum later.
        spectrum.HighResolution = false;
        spectrum.Update(sine);
        spectrum.CopyAudioTextureR8(r8);
        Assert.All(r8.AsSpan(0, width).ToArray(), static value => Assert.Equal(0, value));
        Assert.All(r8.AsSpan(width, width).ToArray(), static value => Assert.Equal(128, value));
    }
}

/// <summary>A test that compiles shaders: skipped where slangc is not installed (CI; it is optional for players too).</summary>
public sealed class SlangFactAttribute : FactAttribute
{
    public SlangFactAttribute()
    {
        if (string.IsNullOrEmpty(SkinShaderCompiler.FindSlangc()))
            Skip = "slangc is not installed (out/tools/slang/bin or PATH).";
    }
}
