using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

/// <summary>A sprite's "layout" places its children by their sizes (MovieLayout), after the scripts.</summary>
public sealed class LayoutTests
{
    private const string Movie = """
        {
          "format": 2, "root": "main",
          "textures": { "t": "t.png" },
          "shapes": { "small": { "texture": "t", "rect": [0, 0, 20, 10] }, "big": { "texture": "t", "rect": [-5, -5, 40, 30] } },
          "sprites": {
            "column": { "frames": 1,
                        "layout": { "direction": "column", "box": [0, 0, 100, 200], "justify": "center", "align": "center", "gap": 10 },
                        "layers": [ { "character": "small", "name": "a", "keys": [ { "frame": 0 } ] },
                                    { "character": "big", "name": "gone", "keys": [ { "frame": 0, "x": 500 } ] },
                                    { "character": "big", "name": "b", "keys": [ { "frame": 0, "x": 300, "y": 300 } ] } ] },
            "main": { "frames": 1, "scripts": { "0": "main.as" },
                      "layers": [ { "character": "column", "name": "column", "keys": [ { "frame": 0, "x": 1000 } ] } ] }
          }
        }
        """;

    [Fact]
    public void AColumnCentresItsChildrenAndSkipsHiddenOnes()
    {
        var assembled = MoviePackage.Assemble(Movie, _ => "this.column.gone._visible = false; stop();");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        Assert.Empty(read.Diagnostics);
        var player = new LumenPlayer(read.Value, 1280, 720)
        {
            Layouts = assembled.Layouts.ToDictionary(static each => each.Sprite, static each => each.Layout),
        };
        player.Advance();
        // 10 + 10 + 30 = 50 tall in a 200 box: from 75; each centred across the 100 wide box. The column sits at x 1000.
        Assert.True(player.TryGetInstanceBounds("column/a", out var a));
        Assert.Equal((1040f, 75f, 20f, 10f), (a.X, a.Y, a.Width, a.Height));
        Assert.True(player.TryGetInstanceBounds("column/b", out var b));
        Assert.Equal((1030f, 95f, 40f, 30f), (b.X, b.Y, b.Width, b.Height));
    }

    [Fact]
    public void ALayoutNeedsABox() =>
        Assert.Throws<FormatException>(() => MoviePackage.Assemble(Movie.Replace("\"box\": [0, 0, 100, 200], ", ""), _ => "stop();"));

    // A row with a background: the background covers the placed children, grown by the padding.
    [Fact]
    public void ABackgroundHugsTheRow()
    {
        var movie = """
            {
              "format": 2, "root": "main",
              "textures": { "t": "t.png" },
              "shapes": { "small": { "texture": "t", "rect": [0, 0, 20, 10] }, "big": { "texture": "t", "rect": [0, 0, 40, 30] },
                          "pill": { "texture": "t", "rect": [0, 0, 10, 10], "slice": [2, 2, 2, 2] } },
              "sprites": {
                "row": { "frames": 1,
                         "layout": { "direction": "row", "box": [0, 0, 200, 100], "align": "center", "background": "bg", "padding": [5, 5, 5, 5] },
                         "layers": [ { "character": "pill", "name": "bg", "keys": [ { "frame": 0 } ] },
                                     { "character": "small", "name": "a", "keys": [ { "frame": 0 } ] },
                                     { "character": "big", "name": "b", "keys": [ { "frame": 0 } ] } ] },
                "main": { "frames": 1, "layers": [ { "character": "row", "name": "row", "keys": [ { "frame": 0 } ] } ] }
              }
            }
            """;
        var assembled = MoviePackage.Assemble(movie, _ => "");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        var player = new LumenPlayer(read.Value, 1280, 720)
        {
            Layouts = assembled.Layouts.ToDictionary(static each => each.Sprite, static each => each.Layout),
            ShapeSlices = assembled.Slices.ToDictionary(static each => each.Shape, static each => (each.Left, each.Top, each.Right, each.Bottom)),
        };
        player.Advance();
        Assert.True(player.TryGetInstanceBounds("row/b", out var b));
        Assert.Equal((20f, 35f), (b.X, b.Y));
        Assert.True(player.TryGetInstanceBounds("row/bg", out var bg));
        Assert.Equal((-5f, 30f, 70f, 40f), (bg.X, bg.Y, bg.Width, bg.Height));
        // Scaled, its corners keep their drawn size and still sample the texture's whole corner.
        var quads = System.Collections.Immutable.ImmutableArray.CreateBuilder<Waddamburo.Lumen.Rendering.LumenRenderQuad>();
        player.AppendRenderQuads(1, quads);
        var corner = quads.First(static quad => quad.Slice == 1);
        Assert.Equal(2f, corner.TopRight.X - corner.TopLeft.X, 3);
        Assert.Equal(0.2f, corner.TopRight.U - corner.TopLeft.U, 3);
    }
}
