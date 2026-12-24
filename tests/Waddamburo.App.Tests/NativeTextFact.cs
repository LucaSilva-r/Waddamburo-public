using System.Runtime.InteropServices;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Tests;

// Tests that draw text need the native text library, which only the platform builds make (CI's test job has none):
// skipped where it does not load.
internal static class NativeText
{
    public static readonly string? Missing =
        NativeLibrary.TryLoad("waddamburo_text", typeof(NativeVerticalTextRasterizer).Assembly, null, out var handle)
            ? null : "The native text library (waddamburo_text) is not built here.";
}

// SVG drawing (SvgRaster) needs the native texture library likewise.
internal static class NativeTexture
{
    public static readonly string? Missing =
        NativeLibrary.TryLoad("waddamburo_texture", typeof(Waddamburo.Platform.Sdl.Rendering.SvgRaster).Assembly, null, out _)
            ? null : "The native texture library (waddamburo_texture) is not built here.";
}

public sealed class NativeTextureTheoryAttribute : TheoryAttribute
{
    public NativeTextureTheoryAttribute() => Skip = NativeTexture.Missing;
}

public sealed class NativeTextureFactAttribute : FactAttribute
{
    public NativeTextureFactAttribute() => Skip = NativeTexture.Missing;
}

public sealed class NativeTextFactAttribute : FactAttribute
{
    public NativeTextFactAttribute() => Skip = NativeText.Missing;
}

public sealed class NativeTextTheoryAttribute : TheoryAttribute
{
    public NativeTextTheoryAttribute() => Skip = NativeText.Missing;
}
