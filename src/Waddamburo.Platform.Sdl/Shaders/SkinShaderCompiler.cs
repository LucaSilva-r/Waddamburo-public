using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Waddamburo.Platform.Sdl.Shaders;

/// <summary>Result of compiling one <c>.slang</c> skin fragment shader for all bgfx backends.</summary>
public sealed record SkinShaderCompileResult(
    bool Succeeded,
    string? Error,
    IReadOnlyDictionary<SkinShaderBackend, byte[]> Binaries,
    string? HlslSource);

/// <summary>
/// Compiles skin fragment shaders written in Slang (<c>effect(uv, colorMul, colorAdd)</c>) into bgfx
/// <c>.bin</c> files for Vulkan (SPIR-V), OpenGL (GLSL 330), OpenGL ES (ESSL 300), Metal, and D3D11 (DXBC on Windows,
/// plus <c>.hlsl</c> fallback for cross-OS publishing).
/// </summary>
public static partial class SkinShaderCompiler
{
    /// <summary>Built-in preamble prepended to every skin <c>.slang</c> fragment shader.</summary>
    public const string Preamble = """
        struct VsOut {
            [[vk::location(0)]] float4 v_color0    : COLOR0;
            [[vk::location(1)]] float4 v_color1    : COLOR1;
            [[vk::location(2)]] float2 v_texcoord0 : TEXCOORD0;
        };

        [[vk::binding(1, 0)]]
        cbuffer SkinUniforms : register(b0) {
            float4 u_skin_time;
            float4 u_skin_param0;
            float4 u_skin_param1;
            float4 u_skin_uv_rect;
            float4 u_skin_audio;
        };

        [[vk::binding(2, 0)]]
        Texture2D<float4> s_textureTexture : register(t0);

        [[vk::binding(18, 0)]]
        SamplerState s_textureSampler : register(s0);

        [[vk::binding(3, 0)]]
        Texture2D<float4> s_audioTexture : register(t1);

        [[vk::binding(19, 0)]]
        SamplerState s_audioSampler : register(s1);

        // uv is 0..1 over the clip's own texture; u_skin_uv_rect places it in the atlas page it may share.
        float4 sampleTex(float2 uv) {
            return s_textureTexture.Sample(s_textureSampler, uv * u_skin_uv_rect.zw + u_skin_uv_rect.xy);
        }

        // Row 0 of s_audio (256x2): smoothed log-frequency FFT spectrum (0..1) from 40 Hz to 14 kHz.
        float sampleAudioSpectrum(float freq) {
            return s_audioTexture.Sample(s_audioSampler, float2(clamp(freq, 0.0, 1.0), 0.25)).r;
        }

        // Row 1 of s_audio (256x2): mono PCM waveform (-1..1).
        float sampleAudioWave(float t) {
            return s_audioTexture.Sample(s_audioSampler, float2(clamp(t, 0.0, 1.0), 0.75)).r * 2.0 - 1.0;
        }

        float4 premultiply(float4 straightColor) {
            float4 c = clamp(straightColor, 0.0, 1.0);
            return float4(c.rgb * c.a, c.a);
        }

        """;

    private static string buildEpilogue(string entryPoint) => $$"""

        [shader("fragment")]
        float4 {{entryPoint}}(VsOut input) : SV_Target0 {
            // Keeps every uniform live so the constant buffer layout is the same on every backend. Never taken (the
            // frame delta is never negative), and a branch on a uniform can't be folded away the way "* 0.0" can.
            if (u_skin_time.y < -1.0)
                return u_skin_param0 + u_skin_param1 + u_skin_uv_rect + u_skin_audio;
            return effect(input.v_texcoord0, input.v_color0, input.v_color1);
        }
        """;

    /// <summary>Locates the <c>slangc</c> compiler executable next to the app, in the dev build tree, or on PATH.</summary>
    public static string? FindSlangc()
    {
        var exeName = OperatingSystem.IsWindows() ? "slangc.exe" : "slangc";
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, exeName),
            Path.Combine(baseDir, "bin", exeName),
            Path.Combine(baseDir, "tools", "slang", "bin", exeName),
        };
        foreach (var path in candidates)
            if (File.Exists(path))
                return path;

        // Dev tree: walk up looking for out/tools/slang/bin/slangc.
        var current = new DirectoryInfo(baseDir);
        for (var i = 0; i < 8 && current is not null; i++, current = current.Parent)
        {
            var devPath = Path.Combine(current.FullName, "out", "tools", "slang", "bin", exeName);
            if (File.Exists(devPath))
                return devPath;
        }

        // Fall back to PATH.
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var full = Path.Combine(dir, exeName);
                if (File.Exists(full))
                    return full;
            }
        }
        return null;
    }

    /// <summary>Compiles a skin <c>.slang</c> source string into bgfx <c>.bin</c> payloads for all backends.</summary>
    public static SkinShaderCompileResult CompileSource(string slangSource, string? slangcPath = null)
    {
        ArgumentNullException.ThrowIfNull(slangSource);
        slangcPath ??= FindSlangc();
        if (string.IsNullOrEmpty(slangcPath) || !File.Exists(slangcPath))
            return new(false, "slangc compiler was not found. Build/stage Slang or install slangc on PATH.", new Dictionary<SkinShaderBackend, byte[]>(), null);

        var tempDir = Path.Combine(Path.GetTempPath(), $"waddamburo-slang-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var mainSrcPath = Path.Combine(tempDir, "shader_main.slang");
            var metalSrcPath = Path.Combine(tempDir, "shader_metal.slang");
            File.WriteAllText(mainSrcPath, Preamble + slangSource + buildEpilogue("main"), Encoding.UTF8);
            File.WriteAllText(metalSrcPath, Preamble + slangSource + buildEpilogue("xlatMtlMain"), Encoding.UTF8);

            var spvPath = Path.Combine(tempDir, "out.spv");
            var glslPath = Path.Combine(tempDir, "out.glsl");
            var metalPath = Path.Combine(tempDir, "out.metal");
            var hlslPath = Path.Combine(tempDir, "out.hlsl");

            if (!runSlangc(slangcPath, $"\"{mainSrcPath}\" -target spirv -line-directive-mode none -entry main -o \"{spvPath}\"", out var err))
                return fail($"SPIR-V compile failed:\n{err}");
            if (!runSlangc(slangcPath, $"\"{mainSrcPath}\" -target glsl -line-directive-mode none -entry main -o \"{glslPath}\"", out err))
                return fail($"GLSL compile failed:\n{err}");
            if (!runSlangc(slangcPath, $"\"{metalSrcPath}\" -target metal -line-directive-mode none -entry xlatMtlMain -o \"{metalPath}\"", out err))
                return fail($"Metal compile failed:\n{err}");
            if (!runSlangc(slangcPath, $"\"{mainSrcPath}\" -target hlsl -line-directive-mode none -profile ps_5_0 -entry main -o \"{hlslPath}\"", out err))
                return fail($"HLSL compile failed:\n{err}");

            var spvBytes = File.ReadAllBytes(spvPath);
            var rawGlsl = File.ReadAllText(glslPath, Encoding.UTF8);
            var rawMetal = File.ReadAllText(metalPath, Encoding.UTF8);
            var hlslSource = File.ReadAllText(hlslPath, Encoding.UTF8);

            var usesSampler = rawGlsl.Contains("s_textureTexture", StringComparison.Ordinal)
                || rawMetal.Contains("s_textureTexture", StringComparison.Ordinal);
            var usesAudio = rawGlsl.Contains("s_audioTexture", StringComparison.Ordinal)
                || rawMetal.Contains("s_audioTexture", StringComparison.Ordinal);

            var glslText = AdaptGlslForBgfx(rawGlsl, isEssl: false, usesSampler, usesAudio);
            var esslText = AdaptGlslForBgfx(rawGlsl, isEssl: true, usesSampler, usesAudio);
            var metalText = AdaptMetalForBgfx(rawMetal);

            var binaries = new Dictionary<SkinShaderBackend, byte[]>
            {
                [SkinShaderBackend.Spirv] = BgfxShaderBinWriter.PackFragment(SkinShaderBackend.Spirv, spvBytes, usesSampler, usesAudio),
                [SkinShaderBackend.Glsl] = BgfxShaderBinWriter.PackFragment(SkinShaderBackend.Glsl, Encoding.UTF8.GetBytes(glslText), usesSampler, usesAudio),
                [SkinShaderBackend.Essl] = BgfxShaderBinWriter.PackFragment(SkinShaderBackend.Essl, Encoding.UTF8.GetBytes(esslText), usesSampler, usesAudio),
                [SkinShaderBackend.Metal] = BgfxShaderBinWriter.PackFragment(SkinShaderBackend.Metal, Encoding.UTF8.GetBytes(metalText), usesSampler, usesAudio),
            };

            if (OperatingSystem.IsWindows())
            {
                if (TryCompileHlslToDx11Bin(hlslSource, usesSampler, usesAudio, out var dx11Bin, out var dxErr))
                    binaries[SkinShaderBackend.Dx11] = dx11Bin;
                else if (!string.IsNullOrEmpty(dxErr))
                    return fail($"D3D11 compile failed:\n{dxErr}");
            }

            return new(true, null, binaries, hlslSource);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        static SkinShaderCompileResult fail(string message) =>
            new(false, message, new Dictionary<SkinShaderBackend, byte[]>(), null);
    }

    /// <summary>Compiles a <c>.slang</c> file on disk and writes <c>compiled/&lt;name&gt;.&lt;token&gt;.bin</c> + <c>.hlsl</c>.</summary>
    public static SkinShaderCompileResult CompileFile(string slangFilePath, string compiledDirectory, string? slangcPath = null)
    {
        var name = Path.GetFileNameWithoutExtension(slangFilePath);
        var result = CompileSource(File.ReadAllText(slangFilePath, Encoding.UTF8), slangcPath);
        if (!result.Succeeded)
            return result;

        Directory.CreateDirectory(compiledDirectory);
        foreach (var (backend, bytes) in result.Binaries)
            File.WriteAllBytes(Path.Combine(compiledDirectory, $"{name}.{BgfxShaderBinWriter.Token(backend)}.bin"), bytes);
        if (result.HlslSource is not null)
            File.WriteAllText(Path.Combine(compiledDirectory, $"{name}.hlsl"), result.HlslSource, Encoding.UTF8);
        return result;
    }

    /// <summary>Compiles every <c>shaders/*.slang</c> file in a skin directory.</summary>
    public static List<(string Name, SkinShaderCompileResult Result)> CompileSkinDirectory(string skinRoot, string? slangcPath = null)
    {
        var results = new List<(string, SkinShaderCompileResult)>();
        var shadersDir = Path.Combine(skinRoot, "shaders");
        if (!Directory.Exists(shadersDir))
            return results;

        var compiledDir = Path.Combine(shadersDir, "compiled");
        foreach (var file in Directory.EnumerateFiles(shadersDir, "*.slang", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            results.Add((name, CompileFile(file, compiledDir, slangcPath)));
        }
        return results;
    }

    /// <summary>
    /// Rewrites Slang's GLSL 450 output into bgfx-compatible GLSL 330 / ESSL 300: plain uniforms (no UBO block),
    /// combined <c>sampler2D s_texture</c>, and varying names matching <c>vs_quad</c>.
    /// </summary>
    internal static string AdaptGlslForBgfx(string slangGlsl, bool isEssl, bool includeSampler, bool includeAudio = false)
    {
        // Strip #version, layout(row_major), #line directives, separate texture2D/sampler declarations, and the UBO struct/block.
        var code = VersionAndRowMajorRegex().Replace(slangGlsl, "");
        code = LineDirectiveRegex().Replace(code, "");
        code = SeparateSamplerDeclRegex().Replace(code, "");
        code = UboStructRegex().Replace(code, "");
        code = UboBlockRegex().Replace(code, "");
        // Strip layout(location = N) from fragment `in` varyings (bgfx GLSL/ESSL links varyings by name).
        code = InputLocationRegex().Replace(code, "in ");

        // Rewrite Slang's generated identifiers to bgfx's uniform and varying names.
        code = CombinedSamplerCallRegex().Replace(code, "s_texture");
        code = CombinedAudioSamplerCallRegex().Replace(code, "s_audio");
        code = code
            .Replace("SkinUniforms_0.u_skin_time_0", "u_skin_time", StringComparison.Ordinal)
            .Replace("SkinUniforms_0.u_skin_param0_0", "u_skin_param0", StringComparison.Ordinal)
            .Replace("SkinUniforms_0.u_skin_param1_0", "u_skin_param1", StringComparison.Ordinal)
            .Replace("SkinUniforms_0.u_skin_uv_rect_0", "u_skin_uv_rect", StringComparison.Ordinal)
            .Replace("SkinUniforms_0.u_skin_audio_0", "u_skin_audio", StringComparison.Ordinal)
            .Replace("input_v_color0_0", "v_color0", StringComparison.Ordinal)
            .Replace("input_v_color1_0", "v_color1", StringComparison.Ordinal)
            .Replace("input_v_texcoord0_0", "v_texcoord0", StringComparison.Ordinal);

        var header = new StringBuilder();
        if (isEssl)
            // highp: ESSL 300 guarantees it in fragment shaders; mediump (fp16 on Mali/Adreno) breaks time math in minutes.
            header.AppendLine("precision highp float;\nprecision highp int;");
        if (includeSampler)
            header.AppendLine(isEssl ? "uniform highp sampler2D s_texture;" : "uniform sampler2D s_texture;");
        if (includeAudio)
            header.AppendLine(isEssl ? "uniform highp sampler2D s_audio;" : "uniform sampler2D s_audio;");
        header.AppendLine(isEssl ? "uniform highp vec4 u_skin_time;" : "uniform vec4 u_skin_time;");
        header.AppendLine(isEssl ? "uniform highp vec4 u_skin_param0;" : "uniform vec4 u_skin_param0;");
        header.AppendLine(isEssl ? "uniform highp vec4 u_skin_param1;" : "uniform vec4 u_skin_param1;");
        header.AppendLine(isEssl ? "uniform highp vec4 u_skin_uv_rect;" : "uniform vec4 u_skin_uv_rect;");
        header.AppendLine(isEssl ? "uniform highp vec4 u_skin_audio;" : "uniform vec4 u_skin_audio;");
        header.AppendLine();
        header.Append(code.TrimStart());
        return header.ToString();
    }

    /// <summary>Rewrites Slang's Metal varying attributes to match <c>vs_quad.metal.bin</c> (<c>locn0..2</c>).</summary>
    internal static string AdaptMetalForBgfx(string slangMetal) => slangMetal
        .Replace("[[user(COLOR)]]", "[[user(locn0)]]", StringComparison.Ordinal)
        .Replace("[[user(COLOR_1)]]", "[[user(locn1)]]", StringComparison.Ordinal)
        .Replace("[[user(TEXCOORD)]]", "[[user(locn2)]]", StringComparison.Ordinal);

    /// <summary>
    /// D3D11 hands a pixel shader its inputs by register, in the order the struct has them, and <c>vs_quad</c> writes the
    /// position first. Without it every input is the one before: the added colour is the white of the multiplied one.
    /// Done here, not in the preamble, so skins published with the old <c>.hlsl</c> are right too.
    /// </summary>
    public static string AdaptHlslForBgfx(string hlsl) =>
        hlsl.Contains("SV_POSITION", StringComparison.OrdinalIgnoreCase) ? hlsl
            : VertexOutput().Replace(hlsl, "$0\n    float4 position : SV_POSITION;", 1);

    [GeneratedRegex(@"struct VsOut\w*\s*\{")]
    private static partial Regex VertexOutput();

    /// <summary>On Windows, compiles HLSL <c>ps_5_0</c> source to DXBC via OS <c>d3dcompiler_47.dll</c> and packs it as a bgfx <c>.dx11.bin</c>.</summary>
    public static bool TryCompileHlslToDx11Bin(string hlslSource, bool includeSampler, bool includeAudio, out byte[] dx11Bin, out string? error)
    {
        dx11Bin = [];
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = "D3D11 bytecode compilation requires Windows (d3dcompiler_47.dll).";
            return false;
        }

        var bytes = Encoding.UTF8.GetBytes(AdaptHlslForBgfx(hlslSource));
        var hr = D3DCompile(
            bytes,
            (nuint)bytes.Length,
            "skin_shader.hlsl",
            nint.Zero,
            nint.Zero,
            "main",
            "ps_5_0",
            0x8000, // D3DCOMPILE_OPTIMIZATION_LEVEL3
            0,
            out var codeBlob,
            out var errorBlob);

        try
        {
            if (hr < 0 || codeBlob == nint.Zero)
            {
                error = errorBlob != nint.Zero ? readBlobString(errorBlob) : $"D3DCompile failed with HRESULT 0x{hr:X8}.";
                return false;
            }

            var dxbc = readBlobBytes(codeBlob);
            dx11Bin = BgfxShaderBinWriter.PackFragment(SkinShaderBackend.Dx11, dxbc, includeSampler, includeAudio);
            return true;
        }
        finally
        {
            if (codeBlob != nint.Zero) Marshal.Release(codeBlob);
            if (errorBlob != nint.Zero) Marshal.Release(errorBlob);
        }
    }

    private static bool runSlangc(string slangcPath, string arguments, out string stderr)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = slangcPath,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.Start();
        var stdErrTask = process.StandardError.ReadToEndAsync();
        var stdOutTask = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            stderr = "slangc did not finish within 30 s.";
            return false;
        }
        stderr = (stdErrTask.Result + "\n" + stdOutTask.Result).Trim();
        return process.ExitCode == 0;
    }

    [LibraryImport("d3dcompiler_47.dll", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static partial int D3DCompile(
        byte[] srcData,
        nuint srcDataSize,
        string? sourceName,
        nint defines,
        nint include,
        string entryPoint,
        string target,
        uint flags1,
        uint flags2,
        out nint code,
        out nint errorMsgs);

    private static unsafe byte[] readBlobBytes(nint blob)
    {
        // ID3DBlob vtable: [0] QueryInterface, [1] AddRef, [2] Release, [3] GetBufferPointer, [4] GetBufferSize.
        var vtable = *(nint**)blob;
        var getPtr = (delegate* unmanaged[Stdcall]<nint, nint>)vtable[3];
        var getSize = (delegate* unmanaged[Stdcall]<nint, nuint>)vtable[4];
        var ptr = getPtr(blob);
        var size = checked((int)getSize(blob));
        var result = new byte[size];
        Marshal.Copy(ptr, result, 0, size);
        return result;
    }

    private static string readBlobString(nint blob) =>
        Encoding.UTF8.GetString(readBlobBytes(blob)).TrimEnd('\0', '\r', '\n');

    [GeneratedRegex(@"^(?:#version\s+\d+[^\n]*\n|layout\s*\(\s*row_major\s*\)\s*(?:uniform|buffer)\s*;\s*\n)", RegexOptions.Multiline)]
    private static partial Regex VersionAndRowMajorRegex();

    [GeneratedRegex(@"^#line\s+[^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex LineDirectiveRegex();

    [GeneratedRegex(@"layout\s*\(\s*binding\s*=\s*\d+\s*\)\s*\n?\s*uniform\s+(?:texture2D|sampler)\s+s_(?:texture|audio)(?:Texture|Sampler)_\d+\s*;\s*\n?", RegexOptions.Multiline)]
    private static partial Regex SeparateSamplerDeclRegex();

    [GeneratedRegex(@"struct\s+SLANG_ParameterGroup_SkinUniforms_\d+\s*\{[^}]*\}\s*;\s*\n?", RegexOptions.Singleline)]
    private static partial Regex UboStructRegex();

    [GeneratedRegex(@"layout\s*\(\s*binding\s*=\s*\d+\s*\)\s*\n?\s*layout\s*\(\s*std140\s*\)\s*uniform\s+block_SLANG_ParameterGroup_SkinUniforms_\d+\s*\{[^}]*\}\s*SkinUniforms_\d+\s*;\s*\n?", RegexOptions.Singleline)]
    private static partial Regex UboBlockRegex();

    [GeneratedRegex(@"layout\s*\(\s*location\s*=\s*\d+\s*\)\s*\n?\s*in\s+", RegexOptions.Multiline)]
    private static partial Regex InputLocationRegex();

    [GeneratedRegex(@"sampler2D\s*\(\s*s_textureTexture_\d+\s*,\s*s_textureSampler_\d+\s*\)")]
    private static partial Regex CombinedSamplerCallRegex();

    [GeneratedRegex(@"sampler2D\s*\(\s*s_audioTexture_\d+\s*,\s*s_audioSampler_\d+\s*\)")]
    private static partial Regex CombinedAudioSamplerCallRegex();
}
