using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

/// <summary>A row that follows the stage ("stage", "gapMin", "shrink", "grow") and a clip that fits it ("fit").</summary>
[Collection(nameof(LumenStage))]
public sealed class StageLayoutTests
{
    // Three 100 wide children 100 apart in a 500 wide row whose right side follows the stage: at 1280 they fill it.
    private const string Row = """
        {
          "format": 2, "root": "main",
          "textures": { "t": "t.png" },
          "shapes": { "box": { "texture": "t", "rect": [0, 0, 100, 10] }, "wide": { "texture": "t", "rect": [0, 0, 1200, 10] } },
          "sprites": {
            "row": { "frames": 1,
                     "layout": { "direction": "row", "box": [0, 0, 500, 10], "gap": 100, "gapMin": 50, "stage": "right" },
                     "layers": [ { "character": "box", "name": "a", "keys": [ { "frame": 0 } ] },
                                 { "character": "box", "name": "b", "shrink": 1, "grow": 1, "minWidth": 50, "keys": [ { "frame": 0 } ] },
                                 { "character": "box", "name": "c", "keys": [ { "frame": 0 } ] } ] },
            "main": { "frames": 1,
                      "layers": [ { "character": "row", "name": "row", "keys": [ { "frame": 0, "x": 640 } ] },
                                  { "character": "wide", "name": "block", "fit": { "span": [40, 1240], "minScale": 0.5 }, "keys": [ { "frame": 0, "x": 40 } ] } ] }
          }
        }
        """;

    private static LumenPlayer player()
    {
        var assembled = MoviePackage.Assemble(Row, _ => "");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        Assert.Empty(read.Diagnostics);
        return new LumenPlayer(read.Value, 1280, 720)
        {
            Layouts = assembled.Layouts.ToDictionary(static each => each.Sprite, static each => each.Layout),
            Items = assembled.Items.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Item),
        };
    }

    private static (float X, float Width) at(LumenPlayer player, string name) =>
        player.TryGetInstanceBounds(name, out var bounds) ? (bounds.X - 640, bounds.Width) : throw new InvalidOperationException(name);

    private static (float From, float To) drawn(LumenPlayer player)
    {
        var quads = System.Collections.Immutable.ImmutableArray.CreateBuilder<LumenRenderQuad>();
        player.AppendRenderQuads(1, quads);
        var wide = quads.Where(static quad => quad.TopRight.X - quad.TopLeft.X > 500).ToArray();
        return (wide.Min(static quad => quad.TopLeft.X), wide.Max(static quad => quad.TopRight.X));
    }

    private static void onStage(float width, Action check)
    {
        var before = LumenStage.Width;
        try
        {
            LumenStage.Width = width;
            check();
        }
        finally
        {
            LumenStage.Width = before;
        }
    }

    // The row inside a clip anchored left: the clip already moved it to the left edge, so its right side still ends as
    // far from the stage's right edge as at 1280 (drawn 660 from the middle), not moved left a second time.
    [Fact]
    public void ARowInsideAClipAnchoredLeftFollowsTheStageOnce() => onStage(1600, () =>
    {
        const string Placed = """{ "character": "row", "name": "row", "keys": [ { "frame": 0, "x": 640 } ] }""";
        var json = Row.Replace(Placed, """{ "character": "holder", "name": "holder", "anchor": "left", "keys": [ { "frame": 0 } ] }""")
            .Replace("\"main\": {", "\"holder\": { \"frames\": 1, \"layers\": [ " + Placed + " ] },\n\"main\": {");
        Assert.NotEqual(Row, json);
        var assembled = MoviePackage.Assemble(json, _ => "");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        var movie = new LumenPlayer(read.Value, 1280, 720)
        {
            Layouts = assembled.Layouts.ToDictionary(static each => each.Sprite, static each => each.Layout),
            Items = assembled.Items.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Item),
            ClipAnchors = assembled.Anchors.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => LumenStage.Parse(each.Anchor)),
        };
        movie.Advance();
        // Bounds are before the holder's anchor moves it 160 left: 820 here is drawn at 660 (it was 660, drawn at 500).
        var (x, width) = at(movie, "holder/row/c");
        Assert.Equal(820f, x + width, 1);
    });

    [Fact]
    public void At16By9TheRowIsAsMadeAndTheBlockUnscaled() => onStage(1280, () =>
    {
        var movie = player();
        movie.Advance();
        Assert.Equal((0f, 100f), at(movie, "row/a"));
        Assert.Equal((200f, 100f), at(movie, "row/b"));
        Assert.Equal((400f, 100f), at(movie, "row/c"));
        var (from, to) = drawn(movie);
        Assert.Equal(40f, from, 2);
        Assert.Equal(1240f, to, 2);
    });

    // 960: the box loses 160. The gaps give 100 (to 50), the middle child the rest down to its 50: 10 still overflow.
    [Fact]
    public void At4By3GapsShrinkThenTheShrinkingChild() => onStage(960, () =>
    {
        var movie = player();
        movie.Advance();
        movie.Advance(); // again: what it shrank last tick is measured as made, not shrunk twice
        Assert.Equal((0f, 100f), at(movie, "row/a"));
        Assert.Equal((150f, 50f), at(movie, "row/b"));
        Assert.Equal((250f, 100f), at(movie, "row/c"));
        // The 1200 wide block fits the 960 stage (160 .. 1120 on the 1280 one): scaled 0.8 about its middle.
        var (from, to) = drawn(movie);
        Assert.Equal(160f, from, 2);
        Assert.Equal(1120f, to, 2);
    });

    // 1680: the box gains 200; the growing child takes it, the gaps stay.
    [Fact]
    public void AtWideTheGrowingChildTakesTheRoom() => onStage(1680, () =>
    {
        var movie = player();
        movie.Advance();
        movie.Advance();
        Assert.Equal((200f, 300f), at(movie, "row/b"));
        Assert.Equal((600f, 100f), at(movie, "row/c"));
    });

    // ui.scale 1.5 on the 1680 stage: the 1200 wide block grows only as far as it fits (1.4), about its middle.
    [Fact]
    public void AUiFitGrowsAsFarAsItFits() => onStage(1680, () =>
    {
        var before = LumenStage.UiScale;
        try
        {
            LumenStage.UiScale = 1.5f;
            var assembled = MoviePackage.Assemble(Row.Replace("\"minScale\": 0.5", "\"minScale\": 0.5, \"ui\": true"), _ => "");
            var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
            var movie = new LumenPlayer(read.Value, 1280, 720)
            {
                Items = assembled.Items.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Item),
            };
            movie.Advance();
            var (from, to) = drawn(movie);
            Assert.Equal(-200f, from, 2);
            Assert.Equal(1480f, to, 2);
        }
        finally
        {
            LumenStage.UiScale = before;
        }
    });

    [Fact]
    public void AStageSideIsForRowsOnly() =>
        Assert.Throws<FormatException>(() => MoviePackage.Assemble(Row.Replace("\"direction\": \"row\", ", ""), _ => ""));
}
