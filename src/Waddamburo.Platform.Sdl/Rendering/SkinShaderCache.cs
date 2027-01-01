using System.Text;
using Bgfx;
using Waddamburo.Platform.Sdl.Shaders;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Loads and caches compiled skin fragment shaders (<c>shaders/compiled/&lt;name&gt;.&lt;token&gt;.bin</c>) paired with
/// <c>vs_quad</c>. Missing or invalid shaders are cached as absent so the renderer falls back to <c>fs_quad</c> without
/// repeated disk I/O or log spam.
/// </summary>
internal sealed class SkinShaderCache : IDisposable
{
    private readonly Dictionary<string, bgfx.ProgramHandle?> _programs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _plain = new(StringComparer.Ordinal);
    private string[] _searchRoots = [];
    private bool _disposed;

    public void SetSearchRoots(IReadOnlyList<string> roots)
    {
        var next = roots.Where(static r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToArray();
        if (_searchRoots.SequenceEqual(next, StringComparer.Ordinal))
            return;
        _searchRoots = next;
        Invalidate();
    }

    public void Invalidate()
    {
        foreach (var program in _programs.Values)
            if (program is { Valid: true } handle)
                bgfx.destroy_program(handle);
        _programs.Clear();
        _plain.Clear();
    }

    /// <summary>
    /// Whether a shader's source has a <c>// plain</c> line: it only turns the texture's colours into others (no use of uv
    /// but sampleTex, no time, no audio), so its quads batch over an atlas page as ordinary ones do and need no spectrum.
    /// </summary>
    public bool IsPlain(string name)
    {
        if (_plain.TryGetValue(name, out var plain))
            return plain;
        if (isSafeShaderName(name))
            foreach (var root in _searchRoots)
            {
                var source = Path.Combine(root, "shaders", name + ".slang");
                if (!File.Exists(source))
                    continue;
                plain = File.ReadLines(source).Any(static line => line.Trim() == "// plain");
                break;
            }
        return _plain[name] = plain;
    }

    public bool TryGet(string name, out bgfx.ProgramHandle program)
    {
        program = default;
        if (_disposed || string.IsNullOrWhiteSpace(name))
            return false;

        if (_programs.TryGetValue(name, out var cached))
        {
            if (cached is { Valid: true } handle)
            {
                program = handle;
                return true;
            }
            return false;
        }

        var loaded = load(name);
        _programs[name] = loaded;
        if (loaded is { Valid: true } ok)
        {
            program = ok;
            return true;
        }
        return false;
    }

    private bgfx.ProgramHandle? load(string name)
    {
        if (!isSafeShaderName(name))
        {
            Console.Error.WriteLine($"Warning SKIN_SHADER: ignoring invalid shader name '{name}'.");
            return null;
        }

        var token = BgfxSupport.RendererShaderToken();
        if (token is null)
            return null;

        foreach (var root in _searchRoots)
        {
            var compiledDir = Path.Combine(root, "shaders", "compiled");
            var binPath = Path.Combine(compiledDir, $"{name}.{token}.bin");
            byte[]? bytes = null;

            if (File.Exists(binPath))
            {
                try { bytes = File.ReadAllBytes(binPath); }
                catch (IOException ex)
                {
                    Console.Error.WriteLine($"Warning SKIN_SHADER: could not read '{binPath}': {ex.Message}");
                    return null;
                }
            }
            else if (token == "dx11" && OperatingSystem.IsWindows())
            {
                var hlslPath = Path.Combine(compiledDir, $"{name}.hlsl");
                if (File.Exists(hlslPath))
                    bytes = tryCompileAndCacheDx11(hlslPath);
            }

            if (bytes is null)
                continue;

            if (BgfxSupport.TryLoadProgramFromFragmentBytes("vs_quad", bytes, out var program))
                return program;

            Console.Error.WriteLine($"Warning SKIN_SHADER: bgfx rejected skin shader '{name}' ({binPath}); falling back to default.");
            return null;
        }

        Console.Error.WriteLine($"Warning SKIN_SHADER: skin shader '{name}' (.{token}.bin) not found; falling back to default.");
        return null;
    }

    // A skin published without .dx11.bin: compiled once per machine into the user's cache, keyed by the source, never
    // written into the skin or install folder (often read-only, and not ours to change).
    private static byte[]? tryCompileAndCacheDx11(string hlslPath)
    {
        try
        {
            var hlsl = File.ReadAllText(hlslPath, Encoding.UTF8);
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes($"{BgfxShaderBinWriter.ShaderBinVersion}\n{SkinShaderCompiler.AdaptHlslForBgfx(hlsl)}")))[..32];
            var binPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Waddamburo", "shader-cache", $"{key}.dx11.bin");
            if (File.Exists(binPath))
                return File.ReadAllBytes(binPath);
            var usesSampler = hlsl.Contains("s_textureTexture", StringComparison.Ordinal);
            var usesAudio = hlsl.Contains("s_audioTexture", StringComparison.Ordinal);
            if (!SkinShaderCompiler.TryCompileHlslToDx11Bin(hlsl, usesSampler, usesAudio, out var dx11Bin, out var error))
            {
                Console.Error.WriteLine($"Warning SKIN_SHADER: D3D11 compile failed for '{hlslPath}': {error}");
                return null;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(binPath)!);
                File.WriteAllBytes(binPath, dx11Bin);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Warning SKIN_SHADER: could not cache '{binPath}': {ex.Message}");
            }
            return dx11Bin;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"Warning SKIN_SHADER: could not read '{hlslPath}': {ex.Message}");
            return null;
        }
    }

    private static bool isSafeShaderName(string name)
    {
        foreach (var ch in name)
            if (!(char.IsLetterOrDigit(ch) || ch is '_' or '-'))
                return false;
        return name.Length > 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        Invalidate();
        _disposed = true;
    }
}
