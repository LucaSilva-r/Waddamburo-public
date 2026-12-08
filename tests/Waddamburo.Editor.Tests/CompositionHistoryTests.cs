using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor.Tests;

public sealed class CompositionHistoryTests
{
    [Fact]
    public void DragIsOneStepAndEditingAfterUndoReplacesRedo()
    {
        var draft = new TextureTextComposition();
        var history = new CompositionHistory(draft);
        draft.Boxes.Add(new() { Width = 48, Height = 20, Text = "First" });
        int index = 0;
        history.Record(draft, index, false);
        draft.Boxes[0].X = 4;
        history.Record(draft, index, false);
        draft.Boxes[0].X = 8;
        history.Record(draft, index, true);
        Assert.True(history.Restore(false, 128, 32, ref draft, ref index));
        Assert.Equal(0, draft.Boxes[0].X);
        Assert.True(history.Restore(true, 128, 32, ref draft, ref index));
        Assert.Equal(8, draft.Boxes[0].X);
        history.Restore(false, 128, 32, ref draft, ref index);
        draft.Boxes[0].RichText = true;
        history.Record(draft, index, false);
        Assert.False(history.CanRedo);
        history.Restore(false, 128, 32, ref draft, ref index);
        Assert.False(draft.Boxes[0].RichText);
        history.Restore(false, 128, 32, ref draft, ref index);
        Assert.Empty(draft.Boxes);
    }

    [Fact]
    public void KeepOriginalAndShapeEditsUndoAndRedo()
    {
        var draft = new TextureTextComposition();
        var history = new CompositionHistory(draft);
        int index = 0;
        draft.KeepOriginal = true;
        history.Record(draft, index, false);
        draft.Boxes.Add(new()
        {
            Kind = TextureTextComposition.BoxKind.Ellipse,
            Width = 30, Height = 20,
            Fill = new() { Type = TextureTextComposition.ShapeFillType.Solid, Color = 0x112233ff }
        });
        history.Record(draft, index, false);
        Assert.True(history.Restore(false, 128, 32, ref draft, ref index));
        Assert.True(draft.KeepOriginal);
        Assert.Empty(draft.Boxes);
        Assert.True(history.Restore(false, 128, 32, ref draft, ref index));
        Assert.False(draft.KeepOriginal);
        Assert.True(history.Restore(true, 128, 32, ref draft, ref index));
        Assert.True(history.Restore(true, 128, 32, ref draft, ref index));
        var shape = Assert.Single(draft.Boxes);
        Assert.Equal(TextureTextComposition.BoxKind.Ellipse, shape.Kind);
        Assert.Equal(0x112233ffu, shape.Fill.Color);
    }
}
