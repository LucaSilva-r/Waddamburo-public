using Waddamburo.App.Cli;
using Waddamburo.App.Presentation;
using Waddamburo.Game;

namespace Waddamburo.App.Tests;

public sealed class GreenOverrideRendererTests
{
    [NativeTextTheory]
    [InlineData("Tap", "card")]
    [InlineData("タッチ", "プレイヤーカード")]
    public void InlineColourPreservesWholeSentenceLayout(string verb, string noun)
    {
        var font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-composition-test-fonts")).Title;
        var draft = new Waddamburo.Game.Scenes.TextureTextComposition();
        var box = new Waddamburo.Game.Scenes.TextureTextComposition.Box
        {
            Text = $"{verb}  {noun} now", Width = 180, Height = 60
        };
        draft.Boxes.Add(box);
        var plain = TextureOverrideRenderer.Render(draft, 180, 60, font);
        box.RichText = true;
        box.Text = $"{verb}  [color=#ffcc00]{noun}[/color] now";
        var rich = TextureOverrideRenderer.Render(draft, 180, 60, font);
        Assert.Equal(plain.Where((_, i) => i % 4 == 3), rich.Where((_, i) => i % 4 == 3));
        Assert.Contains(Enumerable.Range(0, 180 * 60), i => rich[4*i] > 200 && rich[4*i+2] < 10);
    }

    [NativeTextFact]
    public void AColourBoundaryInsideAWordKeepsTheSharedOutlineBehindBothFaces()
    {
        var font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-composition-test-fonts")).Title;
        var draft = new Waddamburo.Game.Scenes.TextureTextComposition();
        var box = new Waddamburo.Game.Scenes.TextureTextComposition.Box
        {
            Width = 180, Height = 64, Text = "Text",
            Settings = System.Text.Json.Nodes.JsonNode.Parse("""
                {"size":36,"spacing":-4,"layers":[{"grow":8,"color":"#000000"},{"grow":4,"color":"#ff0000"},{"color":"#ffffff"}]}
                """)!.AsObject()
        };
        draft.Boxes.Add(box);
        var plain = TextureOverrideRenderer.Render(draft, box.Width, box.Height, font);
        box.RichText = true;
        box.Text = "Te[color=#ffff00]x[/color]t";
        var rich = TextureOverrideRenderer.Render(draft, box.Width, box.Height, font);
        Assert.Contains(Enumerable.Range(0, box.Width * box.Height), i => plain[4*i+2] == 255 && rich[4*i+2] == 0);
        // Both faces have full green. An outline painted over either face would reduce it.
        for (int i = 0; i < plain.Length; i += 4)
        {
            Assert.True(rich[i+1] >= plain[i+1] - 1, $"Face at pixel {i/4} went from {plain[i+1]} to {rich[i+1]}");
            Assert.InRange(Math.Abs(plain[i+3] - rich[i+3]), 0, 1);
        }
    }

    [NativeTextFact]
    public void PaddedTextMatchesAnInsetBoxAfterSaving()
    {
        var font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-composition-test-fonts")).Title;
        var draft = new Waddamburo.Game.Scenes.TextureTextComposition();
        var box = new Waddamburo.Game.Scenes.TextureTextComposition.Box
        {
            Text = "Play", Width = 180, Height = 70, Left = 22, Right = 8, Top = 4, Bottom = 12
        };
        draft.Boxes.Add(box);
        var saved = Waddamburo.Game.Scenes.TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(draft.Encode()), 180, 70);
        Assert.Equal((22, 4, 150, 54), Assert.Single(saved.Boxes).ContentArea);
        var padded = TextureOverrideRenderer.Render(saved, 180, 70, font);
        (box.X, box.Y, box.Width, box.Height) = box.ContentArea;
        box.Left = box.Top = box.Right = box.Bottom = 0;
        Assert.Equal(TextureOverrideRenderer.Render(draft, 180, 70, font), padded);
    }

    [NativeTextFact]
    public void ArtworkAndCaptionUseTheSameOriginalTextureSlot()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(root.FullName).Title;
            var overrides = TextureOverrideRenderer.Open(root.FullName, font);
            var original = new LumenTextureContent(7, 128, 40, [.. new byte[128 * 40 * 4]]);
            overrides.Save(original, """<svg xmlns="http://www.w3.org/2000/svg" width="4" height="8"><rect width="4" height="8" fill="red"/></svg>"""u8.ToArray());
            var art = overrides.Resolve(original);
            Assert.Equal((7, 4, 8), (art.Index, art.Width, art.Height));
            Assert.False(art.Upscalable);
            overrides.Save(original, """{"Text":"Play","Style":""}"""u8.ToArray());
            var layout = overrides.Composition(original)!;
            var legacy = Assert.Single(layout.Boxes);
            Assert.Equal(("Play", 128, 40), (legacy.Text, legacy.Width, legacy.Height));
            var text = overrides.Resolve(original);
            Assert.Equal((7, 128, 40), (text.Index, text.Width, text.Height));
            Assert.Contains(text.Rgba8, value => value > 0);
            legacy.Width = 50;
            legacy.Settings["color"] = "#ff0000";
            layout.Boxes.Add(new() { X = 70, Width = 50, Height = 40, Text = "Now",
                Settings = new System.Text.Json.Nodes.JsonObject { ["color"] = "#00ff00" } });
            overrides.Save(original, layout.Encode());
            var composed = overrides.Resolve(original).Pixels();
            bool hasInk(int x, int channel) => Enumerable.Range(0, 40).Any(y =>
                composed[(y * 128 + x) * 4 + channel] > 0 && composed[(y * 128 + x) * 4 + 3] > 0);
            Assert.Contains(Enumerable.Range(0, 50), x => hasInk(x, 0) && !hasInk(x, 1));
            Assert.Contains(Enumerable.Range(70, 50), x => hasInk(x, 1) && !hasInk(x, 0));
            Assert.DoesNotContain(Enumerable.Range(50, 20), x => hasInk(x, 3));
            Assert.Equal(2, overrides.Composition(original)!.Boxes.Count);
            var front = layout.Boxes[1];
            front.X = 0;
            front.Text = legacy.Text;
            var greenOverRed = TextureOverrideRenderer.Render(layout, 128, 40, font);
            layout.Boxes.Reverse();
            var redOverGreen = TextureOverrideRenderer.Render(layout, 128, 40, font);
            Assert.Contains(Enumerable.Range(0, 128 * 40), i =>
                greenOverRed[i * 4 + 1] > greenOverRed[i * 4] && redOverGreen[i * 4] > redOverGreen[i * 4 + 1]);
            layout.Boxes.Remove(front);
            // A clockwise quarter turn after a horizontal squash and vertical stretch.
            legacy.Transform = new(0, .5f, -2, 0, 100, 8);
            overrides.Save(original, layout.Encode());
            Assert.Equal(legacy.Transform, Assert.Single(overrides.Composition(original)!.Boxes).Transform);
            var rotated = overrides.Resolve(original).Pixels();
            var ink = Enumerable.Range(0, 128 * 40).Where(i => rotated[i * 4 + 3] > 0).ToArray();
            Assert.NotEmpty(ink);
            Assert.All(ink, i =>
            {
                Assert.InRange(i % 128, 20, 99);
                Assert.InRange(i / 128, 8, 32);
            });
            overrides.Save(original, null);
            Assert.Same(original, overrides.Resolve(original));
        }
        finally { root.Delete(true); }
    }

    [NativeTextFact]
    public void KeepOriginalAndCoverShapesCompositeOverOriginalTexture()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(root.FullName).Title;
            var overrides = TextureOverrideRenderer.Open(root.FullName, font);
            // Solid blue original texture (64x64)
            var originalBytes = new byte[64 * 64 * 4];
            for (int i = 0; i < originalBytes.Length; i += 4)
            {
                originalBytes[i] = 10;
                originalBytes[i + 1] = 20;
                originalBytes[i + 2] = 220;
                originalBytes[i + 3] = 255;
            }
            var original = new LumenTextureContent(3, 64, 64, [.. originalBytes]);

            var draft = new Waddamburo.Game.Scenes.TextureTextComposition { KeepOriginal = true };
            // Solid red rectangle covering top-left quadrant
            draft.Boxes.Add(new()
            {
                Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Rectangle,
                X = 0, Y = 0, Width = 32, Height = 32,
                Fill = new() { Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Solid, Color = 0xff0000ff }
            });
            // Green circle in bottom-right quadrant
            draft.Boxes.Add(new()
            {
                Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Ellipse,
                X = 32, Y = 32, Width = 32, Height = 32,
                Fill = new() { Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Solid, Color = 0x00ff00ff }
            });
            // White text over the red rectangle
            draft.Boxes.Add(new()
            {
                X = 0, Y = 0, Width = 32, Height = 32, Text = "A",
                Settings = new System.Text.Json.Nodes.JsonObject { ["color"] = "#ffffff", ["size"] = 24, ["align"] = "center", ["valign"] = "center" }
            });

            overrides.Save(original, draft.Encode());
            var reopened = overrides.Composition(original)!;
            Assert.True(reopened.KeepOriginal);
            Assert.Equal(3, reopened.Boxes.Count);
            Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Rectangle, reopened.Boxes[0].Kind);
            Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Ellipse, reopened.Boxes[1].Kind);
            Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Text, reopened.Boxes[2].Kind);

            var resolved = overrides.Resolve(original).Pixels();
            static (byte R, byte G, byte B, byte A) at(byte[] px, int x, int y)
            {
                int o = (y * 64 + x) * 4;
                return (px[o], px[o + 1], px[o + 2], px[o + 3]);
            }

            // Untouched top-right corner retains original blue texture.
            Assert.Equal((10, 20, 220, 255), at(resolved, 56, 8));
            // Top-left corner is covered by the red rectangle.
            Assert.Equal((255, 0, 0, 255), at(resolved, 2, 2));
            // Center of bottom-right circle is green, while outside the circle (corner 33,33) stays original blue.
            Assert.Equal((0, 255, 0, 255), at(resolved, 48, 48));
            Assert.Equal((10, 20, 220, 255), at(resolved, 33, 33));
            // Text "A" painted white pixels on top of the red rectangle.
            Assert.Contains(
                from y in Enumerable.Range(0, 32)
                from x in Enumerable.Range(0, 32)
                let p = at(resolved, x, y)
                where p.R > 240 && p.G > 240 && p.B > 240
                select p,
                _ => true);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ShapeLinearAndRadialGradientsRoundTripAndRender()
    {
        var font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-composition-test-fonts")).Title;
        var draft = new Waddamburo.Game.Scenes.TextureTextComposition();
        var linear = new Waddamburo.Game.Scenes.TextureTextComposition.Box
        {
            Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Rectangle,
            X = 0, Y = 0, Width = 64, Height = 32, CornerRadius = 4,
            Fill = new()
            {
                Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Linear,
                Angle = 90,
            }
        };
        linear.Fill.Stops.Clear();
        linear.Fill.Stops.Add(new() { Offset = 0f, Color = 0xff0000ff });
        linear.Fill.Stops.Add(new() { Offset = 0.5f, Color = 0x00ff00ff });
        linear.Fill.Stops.Add(new() { Offset = 1f, Color = 0x0000ffff });
        draft.Boxes.Add(linear);

        var radial = new Waddamburo.Game.Scenes.TextureTextComposition.Box
        {
            Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Ellipse,
            X = 0, Y = 32, Width = 64, Height = 32,
            Fill = new()
            {
                Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Radial,
                CenterX = 0.5f, CenterY = 0.5f, Radius = 0.5f,
            }
        };
        radial.Fill.Stops.Clear();
        radial.Fill.Stops.Add(new() { Offset = 0f, Color = 0xffffffff });
        radial.Fill.Stops.Add(new() { Offset = 1f, Color = 0x000000ff });
        draft.Boxes.Add(radial);

        var saved = Waddamburo.Game.Scenes.TextureTextComposition.Read(
            System.Text.Json.Nodes.JsonNode.Parse(draft.Encode()), 64, 64);
        Assert.Equal(2, saved.Boxes.Count);
        Assert.Equal(3, saved.Boxes[0].Fill.Stops.Count);
        Assert.Equal(90f, saved.Boxes[0].Fill.Angle);
        Assert.Equal(4f, saved.Boxes[0].CornerRadius);
        Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Radial, saved.Boxes[1].Fill.Type);

        var pixels = TextureOverrideRenderer.Render(saved, 64, 64, font);
        static (byte R, byte G, byte B, byte A) at(byte[] px, int x, int y)
        {
            int o = (y * 64 + x) * 4;
            return (px[o], px[o + 1], px[o + 2], px[o + 3]);
        }

        // Linear gradient at 90 deg (left to right): red -> green -> blue
        var left = at(pixels, 4, 16);
        var mid = at(pixels, 32, 16);
        var right = at(pixels, 60, 16);
        Assert.True(left.R > 200 && left.B < 30);
        Assert.True(mid.G > 200 && mid.R < 30 && mid.B < 30);
        Assert.True(right.B > 200 && right.R < 30);

        // Radial gradient: white at center (32, 48), dark near edge (60, 48)
        var center = at(pixels, 32, 48);
        var edge = at(pixels, 60, 48);
        Assert.True(center.R > 240 && center.G > 240 && center.B > 240);
        Assert.True(edge.R < 60 && edge.G < 60 && edge.B < 60 && edge.A == 255);
    }

    [NativeTextFact]
    public void EraseShapesClearOriginalPixelsToTransparent()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(root.FullName).Title;
            var overrides = TextureOverrideRenderer.Open(root.FullName, font);
            var originalBytes = new byte[64 * 64 * 4];
            for (int i = 0; i < originalBytes.Length; i += 4)
            {
                originalBytes[i] = 10;
                originalBytes[i + 1] = 20;
                originalBytes[i + 2] = 220;
                originalBytes[i + 3] = 255;
            }
            var original = new LumenTextureContent(4, 64, 64, [.. originalBytes]);

            var draft = new Waddamburo.Game.Scenes.TextureTextComposition { KeepOriginal = true };
            draft.Boxes.Add(new()
            {
                Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Rectangle,
                X = 0, Y = 0, Width = 32, Height = 32,
                Fill = new() { Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Erase }
            });
            draft.Boxes.Add(new()
            {
                Kind = Waddamburo.Game.Scenes.TextureTextComposition.BoxKind.Ellipse,
                X = 32, Y = 32, Width = 32, Height = 32,
                Fill = new() { Type = Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Erase }
            });
            draft.Boxes.Add(new()
            {
                X = 0, Y = 0, Width = 32, Height = 32, Text = "A",
                Settings = new System.Text.Json.Nodes.JsonObject { ["color"] = "#ffffff", ["size"] = 24, ["align"] = "center", ["valign"] = "center" }
            });

            overrides.Save(original, draft.Encode());
            var reopened = overrides.Composition(original)!;
            Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Erase, reopened.Boxes[0].Fill.Type);
            Assert.Equal(Waddamburo.Game.Scenes.TextureTextComposition.ShapeFillType.Erase, reopened.Boxes[1].Fill.Type);

            var resolved = overrides.Resolve(original).Pixels();
            static (byte R, byte G, byte B, byte A) at(byte[] px, int x, int y)
            {
                int o = (y * 64 + x) * 4;
                return (px[o], px[o + 1], px[o + 2], px[o + 3]);
            }

            // Untouched top-right corner retains original blue.
            Assert.Equal((10, 20, 220, 255), at(resolved, 56, 8));
            // Erased top-left corner is completely transparent.
            Assert.Equal((0, 0, 0, 0), at(resolved, 2, 2));
            // Center of erased bottom-right circle is transparent; corner outside the circle keeps original blue.
            Assert.Equal((0, 0, 0, 0), at(resolved, 48, 48));
            Assert.Equal((10, 20, 220, 255), at(resolved, 33, 33));
            // White text drawn after the erase mask appears cleanly over the erased region.
            Assert.Contains(
                from y in Enumerable.Range(0, 32)
                from x in Enumerable.Range(0, 32)
                let p = at(resolved, x, y)
                where p.R > 240 && p.G > 240 && p.B > 240 && p.A > 240
                select p,
                _ => true);
        }
        finally { root.Delete(true); }
    }

    [NativeTextFact]
    public void CustomBackgroundCompositesWithOriginalAndSupportsInPlaceText()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(root.FullName).Title;
            var overrides = TextureOverrideRenderer.Open(root.FullName, font);
            var originalBytes = new byte[64 * 64 * 4];
            var bgPixels = new byte[64 * 64 * 4];
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    int o = (y * 64 + x) * 4;
                    originalBytes[o] = 10;
                    originalBytes[o + 1] = 20;
                    originalBytes[o + 2] = 220;
                    originalBytes[o + 3] = 255;
                    if (x < 32)
                    {
                        bgPixels[o + 1] = 200;
                        bgPixels[o + 3] = 255;
                    }
                }
            var original = new LumenTextureContent(5, 64, 64, [.. originalBytes]);
            var bgPng = Waddamburo.Upscale.PngFile.Encode(64, 64, bgPixels);

            // Raw PNG override opens as a composition background automatically.
            overrides.Save(original, bgPng);
            var fromRaw = overrides.Composition(original)!;
            Assert.NotNull(fromRaw.Background);
            Assert.Equal(bgPng, fromRaw.Background);

            // Composition with background only (KeepOriginal = false) + text on top.
            var draft = new Waddamburo.Game.Scenes.TextureTextComposition { KeepOriginal = false, Background = bgPng };
            draft.Boxes.Add(new()
            {
                X = 0, Y = 0, Width = 32, Height = 32, Text = "B",
                Settings = new System.Text.Json.Nodes.JsonObject { ["color"] = "#ffffff", ["size"] = 24, ["align"] = "center", ["valign"] = "center" }
            });
            overrides.Save(original, draft.Encode());
            var reopened = overrides.Composition(original)!;
            Assert.Equal(bgPng, reopened.Background);

            static (byte R, byte G, byte B, byte A) at(byte[] px, int x, int y)
            {
                int o = (y * 64 + x) * 4;
                return (px[o], px[o + 1], px[o + 2], px[o + 3]);
            }

            var bgOnly = overrides.Resolve(original).Pixels();
            Assert.Equal((0, 200, 0, 255), at(bgOnly, 2, 2));
            Assert.Equal((0, 0, 0, 0), at(bgOnly, 56, 8));
            Assert.Contains(
                from y in Enumerable.Range(0, 32)
                from x in Enumerable.Range(0, 32)
                let p = at(bgOnly, x, y)
                where p.R > 240 && p.G > 240 && p.B > 240 && p.A > 240
                select p,
                _ => true);

            // With KeepOriginal = true, transparent parts of the background reveal the original texture underneath.
            draft.KeepOriginal = true;
            overrides.Save(original, draft.Encode());
            var overOriginal = overrides.Resolve(original).Pixels();
            Assert.Equal((0, 200, 0, 255), at(overOriginal, 2, 2));
            Assert.Equal((10, 20, 220, 255), at(overOriginal, 56, 8));
        }
        finally { root.Delete(true); }
    }

    [NativeTextFact]
    public void EditingCellsBreakLinesWhereTheRendererDoes()
    {
        // At this width the plain 1x measure fit two lines while the drawn (margin, 2x) layout wraps to three: the
        // selection then sat on other letters than the ones drawn.
        var font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-composition-test-fonts")).Title;
        const string text = "Testing for replacing text with multiple colors";
        var box = new Waddamburo.Game.Scenes.TextureTextComposition.Box { Width = 452, Height = 110,
            Settings = System.Text.Json.Nodes.JsonNode.Parse("""{"size":40,"fit":"wrap","layers":[{"grow":6,"color":"#000000"},{"color":"#ffffff"}]}""")!.AsObject() };
        var (look, _) = box.Typography();
        var cells = Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.CompositionCells(font, text, look, 452, 110, null, box.LayoutReach(look));
        var lineStarts = cells.Where((c, i) => i > 0 && c.Y > cells[i - 1].Y + 5).Select(c => c.Offset);
        Assert.Equal([22, 41], lineStarts);
    }
}
