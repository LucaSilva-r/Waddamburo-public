using Waddamburo.Features.DonRoom;
using Waddamburo.Services.Scores;

namespace Waddamburo.App.Tests;

/// <summary>The Don-chan room's costume editor: tabs over a grid, the cursor, wearing and what may not be worn.</summary>
public sealed class CostumeEditorTests
{
    private static CostumeEditor editor(bool danLocked = true) => new(
        new DonRoomState(1, [new(0, 0, 0, 0, 0), new(0, 3, 4, 0, 0), new(0, 0, 0, 0, 0)], new(0, 1, 3), ["#000000", "#ffffff", "#ff0000", "#00ff00"],
            new() { ["head"] = [5], ["kigurumi"] = [] }, danLocked,
            new() { ["head"] = new() { ["3"] = "Crown" } }),
        new Dictionary<string, int[]>
        {
            ["kigurumi"] = [1, 2, CostumeEditor.DanCostume], ["head"] = [0, 1, 2, 3, 4, 5, 6, 7], ["body"] = [4, 1],
        });

    [Fact]
    public void MovingPreviewsPartsAndReturningToTabsRestoresThePreset()
    {
        var costumes = editor();
        var chosen = costumes.Worn;
        costumes.Move(1, 0, 5);
        Assert.Equal(1, costumes.Preview.Kigurumi);
        Assert.Equal(chosen, costumes.Worn);
        costumes.Move(0, -1, 5);
        Assert.Equal(chosen, costumes.Preview);
        costumes.PickPart(1);
        costumes.FocusItem(7);
        Assert.Equal(5, costumes.Preview.Head);
        Assert.False(costumes.Choose());
        Assert.False(costumes.Dirty);
        costumes.PickPart(2);
        Assert.Equal(chosen, costumes.Preview);
    }

    [Fact]
    public void PreviewColourLeavesSavedPaletteUntouched()
    {
        var costumes = editor();
        costumes.PickSlot(0);
        costumes.FocusItem(2);
        Assert.Equal(2, costumes.PreviewColors.Face);
        Assert.Equal(0, costumes.Colors.Face);
        costumes.PickPart(1);
        Assert.Equal(costumes.Colors, costumes.PreviewColors);
        Assert.False(costumes.Dirty);
    }

    [Fact]
    public void FocusDoesNotWearTheItemUntilConfirmed()
    {
        var costumes = editor();
        costumes.PickPart(1);
        var before = costumes.Worn;
        costumes.FocusItem(0);
        Assert.False(costumes.OnTabs);
        Assert.Equal(before, costumes.Worn);
        Assert.Equal(0, costumes.Preview.Head);
        Assert.False(costumes.Dirty);
        Assert.True(costumes.Choose());
        Assert.Equal(0, costumes.Worn.Head);
    }

    [Fact]
    public void ListsNoneFirstThenTheFilesItemsAndNamesThem()
    {
        var costumes = editor();
        Assert.Equal([0, 1, 2, CostumeEditor.DanCostume], costumes.Items(0));
        Assert.Equal([0, 1, 4], costumes.Items(2));
        Assert.Equal([0], costumes.Items(3)); // no make in the files: only none
        Assert.Equal("Crown", costumes.Name(1, 3));
        Assert.Equal("#6", costumes.Name(1, 6));
    }

    [Fact]
    public void WearsWhatIsOwnedAndRefusesWhatIsLocked()
    {
        var costumes = editor();
        Assert.Equal(CostumeItemState.Locked, costumes.State(0, CostumeEditor.DanCostume)); // no dan rank
        costumes.ShowPart(1);
        Assert.Equal(3, costumes.Items(1)[costumes.Cursor]); // the cursor starts on the worn head
        Assert.Equal(CostumeItemState.Worn, costumes.State(1, 3));
        Assert.Equal(CostumeItemState.Locked, costumes.State(1, 5));

        Assert.Equal([0, 1, 2, 3, 4, 6, 7, 5], costumes.Items(1)); // the player's own first, the locked 5 last
        Assert.False(costumes.Choose(7)); // locked
        Assert.False(costumes.Choose(3)); // already worn
        Assert.False(costumes.Dirty);
        Assert.True(costumes.Choose(5));
        Assert.Equal(new DonPreset(0, 6, 4, 0, 0), costumes.Worn);
        Assert.Equal(new DonPreset(0, 0, 0, 0, 0), costumes.Presets[0]); // only the worn set changes
        Assert.True(costumes.Dirty);
        Assert.Equal(CostumeItemState.Owned, editor(danLocked: false).State(0, CostumeEditor.DanCostume));
    }

    [Fact]
    public void TheArrowsWalkTheGridAndTheTabs()
    {
        var costumes = editor();
        costumes.ShowPart(1); // 8 heads, cursor on 3
        costumes.Move(0, 1, columns: 5);
        Assert.Equal(7, costumes.Cursor); // clamped to the last item
        costumes.Move(0, -1, columns: 5);
        Assert.Equal(2, costumes.Cursor);
        costumes.Move(0, -1, columns: 5);
        Assert.True(costumes.OnTabs);
        costumes.Move(1, 0, columns: 5);
        Assert.Equal(2, costumes.Category);
        Assert.Equal(2, costumes.Cursor); // on the worn body (4)
        costumes.Move(-1, 0, columns: 5);
        costumes.Move(-1, 0, columns: 5);
        costumes.Move(-1, 0, columns: 5);
        Assert.Equal(5, costumes.Category); // wraps round, to the colours
        Assert.False(costumes.Choose()); // confirm on a tab goes down
        Assert.False(costumes.OnTabs);
    }

    [Fact]
    public void ColoursTakeASlotThenAPaletteColourAndPresetsSwitch()
    {
        var costumes = editor();
        costumes.ShowPart(CostumeEditor.ColoursTab);
        Assert.Equal(0, costumes.Cursor); // the face's colour (0)
        costumes.Move(0, -1, columns: 13); // up from the palette: the slot row
        Assert.True(costumes.OnSlots);
        costumes.Move(1, 0, columns: 13); // the body
        Assert.Equal(1, costumes.Cursor);
        costumes.Move(0, 1, columns: 13);
        Assert.True(costumes.Choose(2));
        Assert.Equal(new DonColors(0, 2, 3), costumes.Colors);
        Assert.Equal(CostumeItemState.Worn, costumes.State(CostumeEditor.ColoursTab, 2));
        Assert.Equal(new DonPreset(0, 3, 4, 0, 0), costumes.Worn); // the set is untouched

        Assert.True(costumes.PickPreset(0));
        Assert.Equal(new DonPreset(0, 0, 0, 0, 0), costumes.Worn);
        Assert.False(costumes.PickPreset(3));
        Assert.True(costumes.Dirty);
    }

    [Fact]
    public void APictureMayUseAnyPartAndHasAPoseTab()
    {
        var picture = new CostumeEditor(new DonRoomState(0, [new(0, 0, 0, 0, 0)], new(0, 1, 3), ["#000000"],
                new() { ["head"] = [5] }, true, []),
            new Dictionary<string, int[]> { ["head"] = [5, 6], ["kigurumi"] = [CostumeEditor.DanCostume] }, picture: true);
        Assert.Equal(7, picture.TabCount);
        Assert.Equal(CostumeItemState.Owned, picture.State(1, 5)); // locked for costumes, fine for a picture
        Assert.Equal(CostumeItemState.Owned, picture.State(0, CostumeEditor.DanCostume));
        picture.ShowPart(CostumeEditor.PoseTab);
        Assert.Equal(CostumeEditor.PoseRows, picture.Items(CostumeEditor.PoseTab).Count);
        picture.Move(0, 1, columns: 1);
        Assert.Equal(1, picture.Cursor); // the rows, one column
        Assert.False(picture.Choose()); // the frontend changes a row's value
    }
}
