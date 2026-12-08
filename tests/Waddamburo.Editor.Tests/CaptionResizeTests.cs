using System.Numerics;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor.Tests;

public sealed class CaptionResizeTests
{
    [Theory]
    [InlineData(false, 60, 30)]
    [InlineData(true, 40, 20)]
    public void LeftEdgeChangesLayoutAndKeepsAnchorOnRotatedBox(bool centred, int width, int height)
    {
        var initial = Matrix3x2.CreateRotation(.8f) * Matrix3x2.CreateTranslation(18, 12);
        var box = new TextureTextComposition.Box { Width = 80, Height = 40, Transform = initial };
        var anchor = new Vector2(centred ? .5f : 1f, .5f);
        var before = Vector2.Transform(new Vector2(80, 40) * anchor, initial);
        MovieInspectorSession.ResizeTextBox(box, initial, new(80, 40), 10,
            Vector2.TransformNormal(new(20, 0), initial), new(200, 100), centred, true);
        Assert.Equal((width, height), (box.Width, box.Height));
        var after = Vector2.Transform(new Vector2(width, height) * anchor, box.Transform);
        Assert.InRange(Vector2.Distance(before, after), 0, .001f);
        Assert.Equal(Vector2.TransformNormal(Vector2.One, initial), Vector2.TransformNormal(Vector2.One, box.Transform));
    }

    [Fact]
    public void SideHandleOnlyChangesWidthAndStopsAtOnePixel()
    {
        var box = new TextureTextComposition.Box { Width = 80, Height = 40 };
        MovieInspectorSession.ResizeTextBox(box, box.Transform, new(80, 40), 6, new(-120, 20), new(200, 100), false, false);
        Assert.Equal((1, 40), (box.Width, box.Height));
        Assert.Equal(Matrix3x2.Identity, box.Transform);
    }
}
