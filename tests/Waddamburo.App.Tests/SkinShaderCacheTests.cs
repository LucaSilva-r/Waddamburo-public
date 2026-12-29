using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class SkinShaderCacheTests
{
    [Fact]
    public void AShaderIsPlainOnlyWhenItsSourceSaysSo()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-shaders-");
        try
        {
            var shaders = root.CreateSubdirectory("shaders").FullName;
            File.WriteAllText(Path.Combine(shaders, "tint.slang"), "// plain\nfloat4 effect() {}");
            File.WriteAllText(Path.Combine(shaders, "wave.slang"), "// not plain\nfloat4 effect() {}");
            using var cache = new SkinShaderCache();
            cache.SetSearchRoots([root.FullName]);
            Assert.True(cache.IsPlain("tint"));
            Assert.False(cache.IsPlain("wave"));
            Assert.False(cache.IsPlain("missing"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
