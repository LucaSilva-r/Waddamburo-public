using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

[Collection(nameof(Waddamburo.Lumen.Rendering.LumenStage))]
public sealed class LumenStageTests
{
    // On a 21:9 stage (1680) the 1280 box sits 200 in from each side: a right-anchored layer keeps its distance to the
    // right edge, a stretched one spans the stage, a centred one stays; and the end mapping puts 1280-stage points there.
    [Fact]
    public void AnchorsHoldTheirEdge()
    {
        var before = LumenStage.Width;
        try
        {
            LumenStage.Width = LumenStage.Fit(21d / 9);
            Assert.Equal(1680, LumenStage.Width);
            var at = new LumenMatrix(1, 0, 0, 1, 1200, 10);
            Assert.Equal(1400, LumenStage.Anchored(at, LumenAnchor.Right).X);
            Assert.Equal(1000, LumenStage.Anchored(at, LumenAnchor.Left).X);
            Assert.Equal(1200, LumenStage.Anchored(at, LumenAnchor.Center).X);
            var stretched = LumenStage.Anchored(LumenMatrix.Identity, LumenAnchor.Stretch);
            Assert.Equal((-200f, 1480f), (stretched.Transform(0, 0).X, stretched.Transform(1280, 0).X));
            // Through the end mapping: the stretched edges are the stage's, a right-anchored 1280 is the right edge.
            Assert.Equal((0f, 1f), (LumenStage.ToStage(-200), LumenStage.ToStage(1480)));
            Assert.Equal(640, LumenStage.FromStage(.5f));
            // A touch button at the left (made at 0.05) is drawn 200 further left; a touch there finds it again.
            Assert.Equal(.05f, LumenStage.FromSides(.05f + LumenStage.SideShift(.05f)), 4);
            Assert.Equal(.5f, LumenStage.FromSides(.5f)); // the drum, in the middle, stays
            // A notch on the left: the left button keeps out of it (40 in), the right one is as before; touches find both.
            LumenStage.SafeLeft = 40;
            Assert.Equal((-160f / 1280, 200f / 1280), (LumenStage.SideShift(.05f), LumenStage.SideShift(.95f)));
            Assert.Equal(.05f, LumenStage.FromSides(.05f + LumenStage.SideShift(.05f)), 4);
            Assert.Equal(.95f, LumenStage.FromSides(.95f + LumenStage.SideShift(.95f)), 4);
            LumenStage.SafeLeft = 0;
            LumenStage.Width = LumenStage.Fit(4d / 3);
            Assert.Equal((960f, 1040f), (LumenStage.Width, LumenStage.Anchored(at, LumenAnchor.Right).X)); // the right edge at 1120: 80 in
            Assert.Equal(2560, LumenStage.Fit(32d / 9)); // any wider screen is filled
            Assert.Equal(LumenStage.MinWidth, LumenStage.Fit(9d / 16)); // a portrait one letterboxed
        }
        finally
        {
            LumenStage.SafeLeft = 0;
            LumenStage.Width = before;
        }
    }

    // A package's clip anchored right moves with the right edge (with what it holds); a nested one would add its own.
    [Fact]
    public void AnchoredClipsMoveWithTheEdge()
    {
        const string movie = """
            { "format": 1, "root": "main",
              "texts": { "box": { "rect": [0, 0, 10, 10], "text": "x" } },
              "sprites": {
                "clip": { "frames": 1, "layers": [ { "character": "box", "keys": [ { "frame": 0, "x": 5 } ] } ] },
                "main": { "frames": 1, "layers": [
                  { "character": "clip", "name": "edge", "anchor": "right", "keys": [ { "frame": 0, "x": 1200, "y": 10 } ] },
                  { "character": "box", "name": "middle", "keys": [ { "frame": 0, "x": 600 } ] } ] } } }
            """;
        var assembled = MoviePackage.Assemble(movie, _ => "");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        var anchors = assembled.Anchors.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => LumenStage.Parse(each.Anchor));
        var player = new LumenPlayer(read.Value, 1280, 720) { ClipAnchors = anchors };
        var before = LumenStage.Width;
        try
        {
            LumenStage.Width = 1680;
            var xs = player.CreateRenderSnapshot().Quads.Select(static quad => quad.TopLeft.X).Order().ToArray();
            Assert.Equal([600f, 1405f], xs);
        }
        finally
        {
            LumenStage.Width = before;
        }
        Assert.Throws<FormatException>(() => MoviePackage.Assemble(movie.Replace("\"right\"", "\"top\""), _ => ""));
    }

    // A text field's _width is its box's (Flash): a script narrows a name's box, the letters keep their size.
    [Fact]
    public void ATextFieldsWidthIsItsBox()
    {
        const string movie = """
            { "format": 1, "root": "main",
              "texts": { "box": { "rect": [0, 0, 100, 10], "text": "x" } },
              "sprites": {
                "main": { "frames": 1, "layers": [ { "character": "box", "name": "field", "keys": [ { "frame": 0 } ] } ],
                          "scripts": { "0": "main.as" } } } }
            """;
        var assembled = MoviePackage.Assemble(movie, _ => "this.field._width = 40;");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.Advance();
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(40f, quad.TopRight.X - quad.TopLeft.X, 2);
    }

    // A board's picture lies under its frame at its own size whatever the board's: repeated on a larger one (cut where the
    // shown part ends), or scaled up evenly.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    public void ABoardsPictureIsNeverStretched(bool repeats, float grown)
    {
        var player = package("""{ "character": "board", "keys": [ { "frame": 0, "scaleX": 3.2, "scaleY": 1.1 } ] }""",
            """ "board": { "texture": "t", "rect": [0, 0, 100, 100], "slice": [20, 20, 20, 20] } """,
            Enumerable.Range(0, 9).ToDictionary(static id => (uint)id, id => new LumenPlayer.ShapeFill(0, 100, 50, 10, repeats)));
        player.Advance();
        var picture = player.CreateRenderSnapshot().Quads.Where(static quad => quad.Slice == 0).ToArray();
        Assert.Equal((10f, 310f), (picture.Min(static quad => quad.TopLeft.X), picture.Max(static quad => quad.BottomRight.X)));
        Assert.Equal((10f, 100f), (picture.Min(static quad => quad.TopLeft.Y), picture.Max(static quad => quad.BottomRight.Y)));
        Assert.All(picture, quad =>
        {
            Assert.Equal(100 * grown, (quad.TopRight.X - quad.TopLeft.X) / (quad.TopRight.U - quad.TopLeft.U), 1);
            Assert.Equal(50 * grown, (quad.BottomLeft.Y - quad.TopLeft.Y) / (quad.BottomLeft.V - quad.TopLeft.V), 1);
        });
    }

    private static LumenPlayer package(string layers, string shapes, IReadOnlyDictionary<uint, LumenPlayer.ShapeFill>? fills = null)
    {
        var movie = $$"""
            { "format": 1, "root": "main", "textures": { "t": "t.png" },
              "shapes": { {{shapes}} },
              "sprites": { "main": { "frames": 1, "layers": [ {{layers}} ] } } }
            """;
        var assembled = MoviePackage.Assemble(movie, _ => "");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        return new LumenPlayer(read.Value, 1280, 720)
        {
            ClipAnchors = assembled.Anchors.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => LumenStage.Parse(each.Anchor)),
            ShapeSlices = assembled.Slices.ToDictionary(static each => each.Shape, static each => (each.Left, each.Top, each.Right, each.Bottom)),
            ShapeFills = fills,
        };
    }

    private static float[] edges(LumenPlayer player) =>
        [.. player.CreateRenderSnapshot().Quads.SelectMany(static quad => (float[])[quad.TopLeft.X, quad.TopRight.X]).Distinct().Order()];

    // On a 21:9 stage (200 more each side): a stretched clip keeps each side's distance to its edge; in a left-anchored
    // movie (the lane) its left stays put and its right reaches the stage's right edge, a 9-sliced one's caps unwidened;
    // a left clip in a right-anchored movie still holds the left edge; cover scales evenly.
    [Fact]
    public void StretchKeepsMarginsAndSlices()
    {
        var before = LumenStage.Width;
        try
        {
            LumenStage.Width = 1680;
            var background = package("""{ "character": "bg", "anchor": "stretch", "keys": [ { "frame": 0 } ] }""",
                """ "bg": { "texture": "t", "rect": [0, 0, 1280, 720] } """);
            Assert.Equal([-200f, 1480f], edges(background));
            var lane = package("""{ "character": "band", "anchor": "stretch", "keys": [ { "frame": 0 } ] }""",
                """ "band": { "texture": "t", "rect": [400, 0, 880, 100], "slice": [20, 0, 20, 0] } """);
            lane.SceneAnchor = LumenAnchor.Left;
            Assert.Equal([400f, 420f, 1660f, 1680f], edges(lane));
            var corner = package("""{ "character": "dot", "anchor": "left", "keys": [ { "frame": 0, "x": 10 } ] }""",
                """ "dot": { "texture": "t", "rect": [0, 0, 10, 10] } """);
            corner.SceneAnchor = LumenAnchor.Right;
            Assert.Equal([-390f, -380f], edges(corner)); // -200 for the left edge, -200 against the movie's +200
            // Gameplay on a wider stage: centred (the judge where a 16:9 screen in the middle has it); the lane stretches
            // right from where it starts, the panel left to the edge; on a narrower one it hugs the left edge.
            Assert.Equal(0, LumenStage.Shift(LumenAnchor.LeftWhenNarrow));
            var right = package("""{ "character": "band", "anchor": "stretch-right", "keys": [ { "frame": 0 } ] }""",
                """ "band": { "texture": "t", "rect": [400, 0, 880, 100] } """);
            right.SceneAnchor = LumenAnchor.LeftWhenNarrow;
            Assert.Equal([400f, 1480f], edges(right));
            var leftward = package("""{ "character": "panel", "anchor": "stretch-left", "keys": [ { "frame": 0 } ] }""",
                """ "panel": { "texture": "t", "rect": [0, 0, 400, 100] } """);
            leftward.SceneAnchor = LumenAnchor.LeftWhenNarrow;
            Assert.Equal([-200f, 400f], edges(leftward));
            LumenStage.Width = 960;
            Assert.Equal(160, LumenStage.Shift(LumenAnchor.LeftWhenNarrow));
            Assert.Equal([400f, 960f], edges(right)); // in the movie: moved 160 right, so 1120, the stage's right edge
            Assert.Equal([0f, 400f], edges(leftward));
            LumenStage.Width = 1680;
            var cover = LumenStage.Anchored(LumenMatrix.Identity, LumenAnchor.Cover);
            Assert.Equal((1.3125f, -200f, -112.5f), (cover.M11, cover.X, cover.Y));
        }
        finally
        {
            LumenStage.Width = before;
        }
    }
}
