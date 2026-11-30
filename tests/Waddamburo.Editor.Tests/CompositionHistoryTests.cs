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
}
