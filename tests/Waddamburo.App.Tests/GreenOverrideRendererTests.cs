using Waddamburo.App.Cli;
using Waddamburo.App.Presentation;
using Waddamburo.Game;

namespace Waddamburo.App.Tests;

public sealed class GreenOverrideRendererTests
{
    [Theory]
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
        var plain = GreenOverrideRenderer.Render(draft, 180, 60, font);
        box.RichText = true;
        box.Text = $"{verb}  [color=#ffcc00]{noun}[/color] now";
        var rich = GreenOverrideRenderer.Render(draft, 180, 60, font);
        Assert.Equal(plain.Where((_, i) => i % 4 == 3), rich.Where((_, i) => i % 4 == 3));
        Assert.Contains(Enumerable.Range(0, 180 * 60), i => rich[4*i] > 200 && rich[4*i+2] < 10);
    }

    [Fact]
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
        var plain = GreenOverrideRenderer.Render(draft, box.Width, box.Height, font);
        box.RichText = true;
        box.Text = "Te[color=#ffff00]x[/color]t";
        var rich = GreenOverrideRenderer.Render(draft, box.Width, box.Height, font);
        Assert.Contains(Enumerable.Range(0, box.Width * box.Height), i => plain[4*i+2] == 255 && rich[4*i+2] == 0);
        // Both faces have full green. An outline painted over either face would reduce it.
        for (int i = 0; i < plain.Length; i += 4)
        {
            Assert.True(rich[i+1] >= plain[i+1] - 1, $"Face at pixel {i/4} went from {plain[i+1]} to {rich[i+1]}");
            Assert.InRange(Math.Abs(plain[i+3] - rich[i+3]), 0, 1);
        }
    }

    [Fact]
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
        var padded = GreenOverrideRenderer.Render(saved, 180, 70, font);
        (box.X, box.Y, box.Width, box.Height) = box.ContentArea;
        box.Left = box.Top = box.Right = box.Bottom = 0;
        Assert.Equal(GreenOverrideRenderer.Render(draft, 180, 70, font), padded);
    }

    [Fact]
    public void ArtworkAndCaptionUseTheSameOriginalTextureSlot()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(root.FullName).Title;
            var overrides = GreenOverrideRenderer.Open(root.FullName, font);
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
            var greenOverRed = GreenOverrideRenderer.Render(layout, 128, 40, font);
            layout.Boxes.Reverse();
            var redOverGreen = GreenOverrideRenderer.Render(layout, 128, 40, font);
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
}
