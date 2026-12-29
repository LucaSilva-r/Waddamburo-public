using Waddamburo.Game;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Skins.Green.Tests;

public sealed class GreenTextureOverridesTests
{
    [Fact]
    public void OverrideFollowsOriginalPixelsAcrossSlotsAndCompression()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var overrides = new TextureOverrides(root.FullName, (data, source) => source with { Width = data[0] });
            var compressed = new LumenTextureContent(1, 4, 4, []) { Blocks = new byte[8], BlockFormat = LumenBlockFormat.Bc1 };
            var editor = new LumenTextureContent(0, 4, 4, [.. compressed.Pixels()]);
            overrides.Save(editor, [8]);
            Assert.Equal(8, overrides.Resolve(compressed).Width);
            var different = editor with { Rgba8 = editor.Rgba8.SetItem(0, 123) };
            Assert.Same(different, overrides.Resolve(different));
            overrides.Save(editor, null);
            Assert.Same(compressed, overrides.Resolve(compressed));
        }
        finally { root.Delete(true); }
    }
}
