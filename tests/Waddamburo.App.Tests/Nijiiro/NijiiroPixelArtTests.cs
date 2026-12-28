using Waddamburo.Formats.Lmb;
using Waddamburo.Game;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Tests;

public sealed class NijiiroPixelArtTests
{
    [Theory]
    [InlineData("000_default/entry/costume.nulm", false, true, false, false)] // its frame, an icon, the arrow
    [InlineData("/games/lumen/019_mario/enso_normal/enso/dancer/dance_b_019.nulm", false, true, true, true)]
    [InlineData("000_default/entry/entry.nulm", true, false, false, false)]
    public void OnlyThePixelArtIsKeptAsItIs(string movie, bool upscalable, bool icon, bool frame, bool arrow)
    {
        static LmbShapeGeometry box(float x, float y, float size) => new(
            [new(0, 0, x / 2048, y / 2048), new(1, 0, (x + size) / 2048, y / 2048), new(1, 1, (x + size) / 2048, (y + size) / 2048),
                new(0, 1, x / 2048, (y + size) / 2048)], 0, 0, default!);
        var content = LumenMovieContent.Empty("test");
        content.Replace(content.Definition with
        {
            Shapes = [new LmbShapeDefinition(1, 3, [], [box(4.5f, 1668.5f, 119), box(228.5f, 1764.5f, 87), box(228.5f, 1956.5f, 47)], default!)],
        }, [new LumenTextureContent(0, 4, 4, [.. new byte[64]])]);
        NijiiroPixelArt.Mark(movie, content);
        Assert.Equal(upscalable, content.Textures[0].Upscalable);
        Assert.Equal([frame, icon, arrow], content.Definition.Shapes[0].Geometry.Select(static geometry => geometry.PixelArt));
    }
}
