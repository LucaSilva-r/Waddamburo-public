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

public sealed class NativeTextFactAttribute : FactAttribute
{
    public NativeTextFactAttribute() => Skip = NativeText.Missing;
}

public sealed class NativeTextTheoryAttribute : TheoryAttribute
{
    public NativeTextTheoryAttribute() => Skip = NativeText.Missing;
}
