using System.Numerics;
using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Editor.Tests;

public sealed class EffectGizmoTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuiltInFourThreeAppliesToEachLane(bool twoPlayers)
    {
        var zero = TimeSpan.Zero;
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), zero, TimeSpan.FromSeconds(20),
            [], [new(zero, 120, 4, 4)], [new(zero, 1)], [new(zero, false)], []);
        var tracks = EffectsEditorSession.FourThreePreset(twoPlayers);
        Assert.Equal(twoPlayers, tracks.ContainsKey("board_p2.x"));
        var laid = ChartModFile.ApplyLayout(chart, tracks);
        for (var lane = 0; lane < (twoPlayers ? 2 : 1); lane++)
        {
            var mods = new ChartModValues(ChartMods.ForLane(laid.Effects.Mods, lane));
            Assert.Equal(.75, mods.Value("camera", "aspect", zero));
            Assert.Equal(-207, mods.Value("board", "x", zero));
            Assert.Equal(twoPlayers ? lane == 0 ? 22 : -22 : 0, mods.Value("playfield", "y", zero));
        }
    }

    [Fact]
    public void FourThreeKeepsTheEntireScrollDistanceAndRoundNotes()
    {
        var zero = TimeSpan.Zero;
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), zero, TimeSpan.FromSeconds(20),
            [], [new(zero, 120, 4, 4)], [new(zero, 1)], [new(zero, false)], []);
        var mods = new ChartModValues([]);
        var geometry = new NoteGeometry(chart, 400, 260, mods);
        var layout = new ChartModValues([new(zero, zero, "camera", "aspect", .75, ChartEase.Linear),
            new(zero, zero, "playfield", "x", -EffectsEditorSession.LaneShift, ChartEase.Linear),
            new(zero, zero, "playfield", "scaley", EffectsEditorSession.FourThreeHeight("playfield", false), ChartEase.Linear)]);
        var field = new StageEffects(mods, geometry, false, layout).Matrix("playfield", geometry.Origin(zero), zero);
        Assert.Equal(193f, field.Transform(400, 260).X);
        Assert.Equal(1280f, field.Transform(1280 + EffectsEditorSession.LaneShift, 260).X);
        // The output maps the full 1280-wide stage to 960 pixels at a height of 720.
        Assert.Equal(field.M11 * (960f / 1280), field.M22);
    }

    [Fact]
    public void SoloBackdropsReachBehindTheShrunkenLane()
    {
        double height(string target) => EffectsEditorSession.FourThreeHeight(target, false);
        double lane(double y) => 260 + (y - 260) * height("playfield");
        Assert.True(184 * height("donbg") >= lane(192));
        Assert.True(720 - 360 * height("background") <= lane(348));
        Assert.Equal(height("playfield"), height("gauge"));
    }

    [Fact]
    public void PairedLanesKeepTheirSpacingAndMeetAtTheInnerEdges()
    {
        var height = 176 * EffectsEditorSession.FourThreeHeight("playfield", true);
        foreach (var role in new[] { "playfield", "board", "gauge", "gogo" })
        {
            var upper = EffectsEditorSession.FourThreeOffsetY(role, true);
            var lower = EffectsEditorSession.FourThreeOffsetY(role + ChartMods.SecondLane, true);
            Assert.Equal(176, height + upper - lower);
            Assert.Equal(0, upper + lower);
            Assert.Equal(0, EffectsEditorSession.FourThreeOffsetY(role, false));
        }
        foreach (var suffix in new[] { "", ChartMods.SecondLane })
        {
            Assert.Equal(1.15, EffectsEditorSession.FourThreeScale("nameplate" + suffix));
            Assert.Equal(1.08, EffectsEditorSession.FourThreeScale("don" + suffix));
            Assert.Equal(1d, EffectsEditorSession.FourThreeScale("playfield" + suffix));
        }
        foreach (var paired in new[] { false, true })
            foreach (var suffix in paired ? new[] { "", ChartMods.SecondLane } : new[] { "" })
                Assert.Equal(EffectsEditorSession.FourThreeOffsetY("don" + suffix, paired),
                    EffectsEditorSession.FourThreeOffsetY("runners" + suffix, paired));
        Assert.Equal(35, EffectsEditorSession.FourThreeOffsetY("don", false));
        Assert.Equal(57, EffectsEditorSession.FourThreeOffsetY("don", true));
        Assert.Equal(-57, EffectsEditorSession.FourThreeOffsetY("don_p2", true));
        Assert.Equal(-289, EffectsEditorSession.FourThreeOffsetY("nameplate", false));
        Assert.Equal(-289, EffectsEditorSession.FourThreeOffsetY("nameplate", true));
        Assert.Equal(288, EffectsEditorSession.FourThreeOffsetY("nameplate_p2", true));
        Assert.Equal(1.33, EffectsEditorSession.FourThreeHeight("donbg_p2", true));
        Assert.Equal(1d, EffectsEditorSession.FourThreeHeight("background", true));
    }

    [Fact]
    public void PickingFindsSmallElementsInsideBackdropsAndKeepsAnOverlappingSelection()
    {
        var background = new StageEffectElement("background", new(0, 0), new(1280, 720), new(640, 360), LumenMatrix.Identity);
        var dancers = new StageEffectElement("dancers", new(500, 300), new(700, 500), new(600, 400), LumenMatrix.Identity);
        var don = dancers with { Target = "don" };
        Assert.Equal("dancers", EffectGizmo.Pick([dancers, background], new(600, 400), null)?.Target);
        Assert.Equal("dancers", EffectGizmo.Pick([dancers, don, background], new(600, 400), "dancers")?.Target);
        Assert.Equal("don", EffectGizmo.Pick([dancers, don, background], new(600, 400), null)?.Target);
        Assert.Null(EffectGizmo.Pick([background, dancers], new(-1, -1), null));
    }

    [Fact]
    public void ToolButtonsSitAboveTheFittedPreviewAndCannotBecomeCanvasInput()
    {
        var stage = EditorLayout.Calculate(1280, 720).Stage;
        var preview = EditorLayout.Preview(stage);
        var map = EffectViewport.Fit(preview);
        Assert.False(map.Contains(stage.Position + new Vector2(100, 20)));
        Assert.True(map.Contains(map.ToScreen(new(640, 360))));
        Assert.True(preview.Y > stage.Y + 32);
    }

    [Theory]
    [InlineData(20, 40, 800, 600)]
    [InlineData(100, 80, 1000, 300)]
    public void ViewportMappingFitsTheStageAndRoundTripsLogicalCoordinates(float x, float y, float width, float height)
    {
        var view = EffectViewport.Fit(new(x, y, width, height));
        Assert.Equal(16f / 9, view.Rectangle.Width / view.Rectangle.Height, 5);
        var point = new Vector2(740, 250);
        var restored = view.ToStage(view.ToScreen(point));
        Assert.Equal(point.X, restored.X, 3); Assert.Equal(point.Y, restored.Y, 3);
        Assert.True(view.Contains(view.ToScreen(point)));
        Assert.False(view.Contains(new(x - 1, y - 1)));
    }

    [Fact]
    public void MovementUsesStageAxesBeforeTheRotatedScaledCamera()
    {
        var parent = StageEffects.Transform(40, 20, 90, 2, 3, 1, (640, 360))!.Value.Matrix;
        var delta = EffectGizmo.ParentVector(parent, new(-60, 20));
        Assert.Equal(10, delta.X, 4); Assert.Equal(20, delta.Y, 4);
        Assert.Equal(90, EffectGizmo.Rotation(new(10, 0), new(0, 10)), 5);
        Assert.Equal(-90, EffectGizmo.Rotation(new(0, 10), new(10, 0)), 5);
        Assert.Equal(2, EffectGizmo.Scale(new(3, 4), new(6, 8)), 5);
        Assert.Throws<InvalidDataException>(() => EffectGizmo.ParentVector(new LumenMatrix(), new(1, 1)));
    }

    [Fact]
    public void AutoKeyWritesChannelsAtomicallyAndPreservesExistingIncomingEasing()
    {
        var document = EffectDocument.Empty.SetKey("don.yaw", new(8, 90, ChartEase.OutBack));
        var changed = document.SetValuesAt(8, new Dictionary<string, double> { ["don.yaw"] = 180 }, false);
        Assert.Equal(ChartEase.OutBack, changed.Tracks["don.yaw"][0].Ease);
        Assert.Equal(180, changed.Tracks["don.yaw"][0].Value);
        var values = new Dictionary<string, double> { ["don.x"] = 10, ["don.y"] = 20 };
        Assert.Throws<InvalidDataException>(() => document.SetValuesAt(8, values, false));
        Assert.Single(document.Tracks);
        var keyed = document.SetValuesAt(8, values, true);
        Assert.Equal(10, keyed.Tracks["don.x"][0].Value);
        Assert.Equal(20, keyed.Tracks["don.y"][0].Value);
        values["don.y"] = double.NaN;
        Assert.Throws<InvalidDataException>(() => document.SetValuesAt(8, values, true));
        Assert.Single(document.Tracks);
    }

    [Fact]
    public void SnapMovesTheNearestEdgeOntoATargetWithinTheThreshold()
    {
        Assert.Equal((3f, (float?)100), EffectGizmo.Snap([97, 150, 203], [0, 100, 640], 6));
        Assert.Equal((-2f, (float?)200), EffectGizmo.Snap([97, 150, 202], [200, 640], 6)); // the right edge is nearer
        Assert.Equal((0f, (float?)null), EffectGizmo.Snap([90, 150], [100, 640], 6));
    }

    [Fact]
    public void ClickingAgainOnOneSpotSelectsTheElementsBehindInTurn()
    {
        static StageEffectElement element(string target, float size) =>
            new(target, new(100 - size, 100 - size), new(100 + size, 100 + size), new(100, 100), Waddamburo.Lumen.Runtime.LumenMatrix.Identity);
        StageEffectElement[] elements = [element("background", 90), element("gauge", 10), element("don", 40)];
        var point = new System.Numerics.Vector2(100, 100);
        Assert.Equal("gauge", EffectGizmo.Pick(elements, point, null)!.Target);
        Assert.Equal("don", EffectGizmo.Next(elements, point, "gauge")!.Target);
        Assert.Equal("background", EffectGizmo.Next(elements, point, "don")!.Target);
        Assert.Equal("gauge", EffectGizmo.Next(elements, point, "background")!.Target);
        Assert.Equal("gauge", EffectGizmo.Next(elements, point, "board")!.Target); // not under the spot: the front one
    }

    [Fact]
    public void ThePlayheadSnapsToTheNearestKeyframeWithinTolerance()
    {
        double[] keys = [4, 8, 8.5];
        Assert.Equal(8, BeatView.SnapTo(keys, 7.8, .5));
        Assert.Equal(8.5, BeatView.SnapTo(keys, 8.4, .5));
        Assert.Equal(6, BeatView.SnapTo(keys, 6, .5));
    }

    [Fact]
    public void OrbitTurnsClockwiseOnTheStageAndScales()
    {
        var turned = EffectGizmo.Orbit(new(10, 0), 90, 2);
        Assert.Equal(0, turned.X, 4);
        Assert.Equal(20, turned.Y, 4); // y points down: a quarter turn takes right to below
        Assert.Equal(new(5, 0), EffectGizmo.Orbit(new(10, 0), 0, .5f));
    }
}
