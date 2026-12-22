using Waddamburo.App.Cli;
using Waddamburo.Formats.Text;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Tests;

public sealed class StyledTextTests
{
    private static readonly string Font = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-test-fonts")).Title;

    // The player-entry title: shadow, black border, red border, white fill. Each layer shows where the others do not.
    private static readonly TextStyle Title = new("title", 64, [
        new(17, 4, 5, 6, 0x000000b0, 0x000000b0), TextLayer.Solid(0x101010ff, 15), TextLayer.Solid(0xe01818ff, 9),
        new(Top: 0xffffffff, Bottom: 0xc8c8d0ff)], LetterSpacing: -6, Slant: 0.12f, Align: TextAlign.Center, Fit: TextFit.Squeeze);

    private static (byte R, byte G, byte B, byte A) at(RgbaTextSurface surface, int x, int y)
    {
        var i = (y * (int)surface.Width + x) * 4;
        return (surface.Pixels[i], surface.Pixels[i + 1], surface.Pixels[i + 2], surface.Pixels[i + 3]);
    }

    [NativeTextTheory]
    [InlineData(22, 0, 1)]
    [InlineData(32, 3, 1)]
    [InlineData(22, 2, 2)]
    public void MovieLabelsShareOneBaseline(int size, int outline, int scale)
    {
        const int width = 480, height = 120;
        var style = new TextStyle("game", size, [TextLayer.Solid(0x101010ff, outline), TextLayer.Solid(0xffffffff)]);
        var renderer = new Presentation.TextFieldTextures.LabelRenderer();
        int? sharedOffset = null;
        foreach (var label in new[] { "H国", "Head", "Body", "Songs", "Kigurumi", "きぐるみ", "楽曲" })
        {
            // Native layout supplies a common baseline. Compare the first ink row of
            // each word before and after the movie renderer applies its correction.
            var raw = NativeVerticalTextRasterizer.RenderStyled(Font, label, style, scale, width, height);
            var surface = renderer.Render(Font, label, style, 0, scale, width, height);
            static int[] painted(RgbaTextSurface image) => Enumerable.Range(0, height)
                .Where(y => Enumerable.Range(0, width).Any(x => at(image, x, y).A != 0)).ToArray();
            var rows = painted(surface);
            var original = painted(raw);
            Assert.NotEmpty(rows);
            sharedOffset ??= rows[0] - original[0];
            Assert.Equal(original.Select(y => y + sharedOffset.Value), rows);
            if (label == "H国")
                Assert.InRange(Math.Abs(rows[0] - (height - 1 - rows[^1])), 0, 1);
        }
    }

    // Nijiiro shrinks a text too big for its box both ways, outline included, to no less than its font's smallest size.
    [Theory]
    [InlineData(200, 1)]
    [InlineData(384, 1)]
    [InlineData(784, 0.5f)]
    [InlineData(4000, 0.4f)]
    public void NijiiroTextShrinksBothWays(float textWidth, float expected) =>
        Assert.Equal(expected, Presentation.TextFieldTextures.LabelRenderer.Shrink(textWidth, 62.5f, 40, 8, 400, 80, 16), 0.001f);

    [NativeTextFact]
    public void LongNijiiroTitleKeepsItsProportionsAndItsHeight()
    {
        const int width = 408, height = 88;
        const string word = "国国国国国";
        var settings = Lumen.Rendering.LumenTextSurface.SettingsId("""{"gameFit":[1.5625,1.65625,16,-0.078125,-3.125],"test":"long"}""");
        var style = new TextStyle("game", 40, [TextLayer.Solid(0x000000ff, 3), TextLayer.Solid(0xffffffff)], Align: TextAlign.Center, Fit: TextFit.Squeeze);
        var renderer = new Presentation.TextFieldTextures.LabelRenderer();
        (int Left, int Top, int Right, int Bottom) ink(string text)
        {
            var surface = renderer.Render(Font, text, style, settings, 1, width, height);
            var points = (from y in Enumerable.Range(0, height) from x in Enumerable.Range(0, width) where at(surface, x, y).A > 127 select (x, y)).ToArray();
            return (points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
        }
        var normal = ink(word);
        var small = ink(string.Concat(Enumerable.Repeat(word, 4))); // twice the box: half the size, 20
        Assert.InRange(small.Right - small.Left, 385, 402);
        Assert.InRange((small.Bottom - small.Top) / (float)(normal.Bottom - normal.Top), 0.44f, 0.56f);
        // Past the smallest size (16) it is cut with an ellipsis: still that size, in the box, ending in dots on the baseline.
        var cut = ink(string.Concat(Enumerable.Repeat(word, 12)));
        Assert.InRange(cut.Right - cut.Left, 360, 402);
        Assert.InRange((cut.Bottom - cut.Top) / (float)(normal.Bottom - normal.Top), 0.34f, 0.48f);
        var end = renderer.Render(Font, string.Concat(Enumerable.Repeat(word, 12)), style, settings, 1, width, height);
        Assert.DoesNotContain(Enumerable.Range(cut.Right - 6, 6), x => at(end, x, cut.Top + 3).A > 127);
        // Only a little past it, it keeps all its letters.
        var over = string.Concat(Enumerable.Repeat("国", 27));
        var squeezed = ink(over);
        Assert.Contains(Enumerable.Range(squeezed.Right - 6, 6), x => at(renderer.Render(Font, over, style, settings, 1, width, height), x, squeezed.Top + 3).A > 127);
        // The font's ink offset halves with it: up by 3.1 of the box's middle at 40, by 1.6 at 20.
        Assert.InRange((small.Top + small.Bottom) / 2f - (normal.Top + normal.Bottom) / 2f, 0.5f, 2.5f);
    }

    // GitHub #57: full-width Latin titles drawn in a row as plain letters.
    [Fact]
    public void RowTitlesUseHalfWidthLatin() =>
        Assert.Equal("Purple Rose Fusion!", NativeVerticalTextRasterizer.HalfWidth("Ｐｕｒｐｌｅ\u3000Ｒｏｓｅ　Ｆｕｓｉｏｎ！"));

    // Discord crash report: a zalgo song title (thousands of combining marks) threw and took the game down.
    [NativeTextFact]
    public void OverlongTextIsCutNotRefused()
    {
        var zalgo = string.Concat(Enumerable.Repeat("M\u0303\u0310\u0311\u033d", 300));
        Assert.NotEmpty(NativeVerticalTextRasterizer.RenderSongTitle(Font, zalgo, zalgo, SongTitleTextProfile.Compact, 0, 1).Pixels);
        var style = new TextStyle("game", 16, [TextLayer.Solid(0xffffffff)]);
        Assert.NotEmpty(NativeVerticalTextRasterizer.RenderStyled(Font, zalgo, style, 1, 200, 40, 1, 4).Pixels);
    }

    [NativeTextTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanvasSelectionCellsFollowFontSizeAndUnicodeOffsets(bool vertical)
    {
        var style = new TextStyle("game", 16, [TextLayer.Solid(0xffffffff)], Vertical: vertical);
        var small = NativeVerticalTextRasterizer.Cells(Font, "A🥁日", style, 400, 400);
        var large = NativeVerticalTextRasterizer.Cells(Font, "A🥁日", style with { Size = 48 }, 400, 400);
        Assert.Equal([0, 1, 3], large.Select(c => c.Offset).ToArray());
        Assert.True(large[0].Height > small[0].Height * 2);
        Assert.True(vertical ? large[2].Y > large[0].Y : large[2].X > large[0].X);
    }

    [NativeTextTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedFontMetricsDriveBothCaretAndPaint(bool vertical)
    {
        var fonts = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "waddamburo-test-fonts"));
        var style = new TextStyle("game", 18, [TextLayer.Solid(0xffffffff)], Vertical: vertical);
        const string text = "A日B";
        TextFontRun[] runs = [new(0, 1, null), new(1, 2, fonts.Service), new(4, 1, null)];
        var plain = NativeVerticalTextRasterizer.Cells(Font, text, style, 180, 180);
        var mixed = NativeVerticalTextRasterizer.Cells(Font, text, style, 180, 180, runs);
        Assert.True(vertical ? mixed[2].Y > plain[2].Y + 10 : mixed[2].X > plain[2].X + 10);
        var painted = NativeVerticalTextRasterizer.RenderStyled(Font, text, style, 1, 180, 180, 1, 4, fonts: runs).Pixels;
        var ink = Enumerable.Range(0, 180*180).Where(i => painted[4*i+3] > 0).ToArray();
        Assert.NotEmpty(ink);
        Assert.All(ink, i =>
        {
            Assert.InRange(i % 180, mixed[1].X - 2, mixed[1].X + mixed[1].Width + 2);
            Assert.InRange(i / 180, mixed[1].Y - 2, mixed[1].Y + mixed[1].Height + 2);
        });
    }

    [NativeTextFact]
    public void WrapUsesTheLargestSizeThatFitsAfterReflow()
    {
        const string caption = "This is a test for a first text replacement";
        var style = new TextStyle("game", 24, [TextLayer.Solid(0xffffffff)], Fit: TextFit.Wrap);
        var actual = NativeVerticalTextRasterizer.MeasureStyled(Font, caption, style, 1, 242, 48);
        Assert.InRange(actual.Height, 1, 46);
        Assert.InRange(actual.Width, 1, 240);
        for (float size = 4; size <= 24; size += .25f)
        {
            var fixedSize = NativeVerticalTextRasterizer.MeasureStyled(Font, caption, style with { Size = size, MinSize = size }, 1, 242, 48);
            if (fixedSize.Height <= 46 && fixedSize.Width <= 240)
                Assert.True(actual.FontPx + .02f >= size, $"Wrap chose {actual.FontPx}px although {size}px fits.");
        }
    }

    [NativeTextFact]
    public void LayersStackFromTheBack()
    {
        var surface = NativeVerticalTextRasterizer.RenderStyled(Font, "ーー", Title, 1, 300, 150);
        // The bars' fill (white to grey), then red, then black, then the shadow fading out.
        var row = Enumerable.Range(0, 300 * 150).Select(i => at(surface, i % 300, i / 300)).ToArray();
        Assert.Contains(row, static p => p is { R: > 200, G: > 200, A: 255 });
        Assert.Contains(row, static p => p is { R: > 180, G: < 60, A: 255 });
        Assert.Contains(row, static p => p is { R: < 30, G: < 30, A: 255 });
        Assert.Equal(0, at(surface, 0, 0).A);
    }

    // A gradient at 90 degrees runs left to right; from = to makes a hard edge at that place.
    [NativeTextFact]
    public void GradientsTurnAndMove()
    {
        static TextStyle style(float angle, float from, float to) => new("plain", 60,
            [new(Top: 0xff0000ff, Bottom: 0x0000ffff, Angle: angle, From: from, To: to)], Align: TextAlign.Center);
        var across = NativeVerticalTextRasterizer.RenderStyled(Font, "ーーーー", style(90, 0, 1), 1, 300, 80);
        var inked = Enumerable.Range(0, 300).Select(x => at(across, x, 40)).Where(static p => p.A == 255).ToArray();
        Assert.True(inked[0].R > 200 && inked[0].B < 60, $"left {inked[0]}");
        Assert.True(inked[^1].B > 200 && inked[^1].R < 60, $"right {inked[^1]}");
        // Straight down with a hard edge at the very top: all bottom colour.
        var edge = NativeVerticalTextRasterizer.RenderStyled(Font, "ーーーー", style(0, 0, 0.001f), 1, 300, 80);
        Assert.All(Enumerable.Range(0, 300).Select(x => at(edge, x, 40)).Where(static p => p.A == 255), static p => Assert.True(p.B > 240 && p.R < 15));
    }

    // More than two colours: text.json's [a, b, c] with "stops", drawn red, then green in the middle, then blue.
    [NativeTextFact]
    public void GradientsTakeAnyNumberOfStops()
    {
        var style = TextStyleJson.Parse(System.Text.Json.Nodes.JsonNode.Parse("""
            { "font": "plain", "size": 60, "align": "center", "layers": [ { "color": ["#ff0000", "#00ff00", "#0000ff"],
              "gradient": { "angle": 90, "stops": [0, 0.5, 1] } } ] }
            """)!.AsObject());
        Assert.Equal(3, style.Layers[0].Stops.Length);
        var across = NativeVerticalTextRasterizer.RenderStyled(Font, "ーーーー", style, 1, 300, 80);
        var inked = Enumerable.Range(0, 300).Select(x => at(across, x, 40)).Where(static p => p.A == 255).ToArray();
        var middle = inked[inked.Length / 2];
        Assert.True(inked[0].R > 200 && inked[0].G < 60, $"left {inked[0]}");
        Assert.True(middle.G > 200 && middle.R < 60 && middle.B < 60, $"middle {middle}");
        Assert.True(inked[^1].B > 200 && inked[^1].G < 60, $"right {inked[^1]}");
    }

    // A border wrapping the layers in front follows an offset highlight: from above, every column meets black first.
    [NativeTextFact]
    public void AWrappingBorderFollowsOffsetLayers()
    {
        static TextStyle style(bool wrap) => new("title", 32, [new(6, Top: 0x000000ff, Bottom: 0x000000ff, Wrap: wrap),
            new(3.1f, -1.9f, -3.7f), TextLayer.Solid(0xe01818ff, 4), TextLayer.Solid(0xffffffff)], Align: TextAlign.Center);
        bool blackFirst(RgbaTextSurface surface) => Enumerable.Range(0, (int)surface.Width).All(x =>
            Enumerable.Range(0, (int)surface.Height).Select(y => at(surface, x, y)).FirstOrDefault(static p => p.A > 128) is var p && (p.A == 0 || p.R < 80));
        Assert.True(blackFirst(NativeVerticalTextRasterizer.RenderStyled(Font, "プレイヤー", style(true), 2, 600, 160)));
        Assert.False(blackFirst(NativeVerticalTextRasterizer.RenderStyled(Font, "プレイヤー", style(false), 2, 600, 160)));
        Assert.True(style(true).Reach > style(false).Reach);
    }

    [NativeTextFact]
    public void EmptyTextIsTransparent() =>
        Assert.All(NativeVerticalTextRasterizer.RenderStyled(Font, "", Title, 1, 40, 20).Pixels, static b => Assert.Equal(0, b));

    // Squeezed text stays in its box; clipped text runs out of it.
    [NativeTextTheory]
    [InlineData(TextFit.Squeeze, false)]
    [InlineData(TextFit.Shrink, false)]
    [InlineData(TextFit.Wrap, false)]
    [InlineData(TextFit.Clip, true)]
    public void FitKeepsLongTextInTheBox(TextFit fit, bool overflows)
    {
        var style = new TextStyle("plain", 30, [TextLayer.Solid(0xffffffff)], Fit: fit);
        var surface = NativeVerticalTextRasterizer.RenderStyled(Font, "A long line of text that cannot fit", style, 1, 120, 80);
        bool inked(int x) => Enumerable.Range(0, 80).Any(y => at(surface, x, y).A > 0);
        Assert.Equal(overflows, inked(119));
    }

    // Measuring lays the text out as drawing does: an ellipsis cuts to the box at its own size, two lines wrap then cut.
    [NativeTextFact]
    public void LongTextsAreCutWithAnEllipsis()
    {
        var plain = new TextStyle("plain", 30, [TextLayer.Solid(0xffffffff)]);
        var line = NativeVerticalTextRasterizer.MeasureStyled(Font, "A very long title that will never fit", plain with { Fit = TextFit.Ellipsis }, 1, 200, 60);
        Assert.True(line.Truncated);
        Assert.Equal(1, line.Lines);
        Assert.Equal(30, line.FontPx, 1);
        Assert.True(line.Width <= 198, $"{line.Width}");
        var shortOne = NativeVerticalTextRasterizer.MeasureStyled(Font, "Short", plain with { Fit = TextFit.Ellipsis }, 1, 200, 60);
        Assert.False(shortOne.Truncated);
        var two = NativeVerticalTextRasterizer.MeasureStyled(Font, "A very long title that will never fit in two lines of this box at all",
            plain with { Fit = TextFit.Wrap, MaxLines = 2, MinSize = 24 }, 1, 200, 200);
        Assert.True(two.Truncated);
        Assert.Equal(2, two.Lines);
        Assert.True(two.FontPx >= 24, $"{two.FontPx}");
    }

    // Runs of spaces (ideographic too) are one space: a padded title measures as the tidy one.
    [NativeTextFact]
    public void SpacesCollapse()
    {
        var plain = new TextStyle("plain", 30, [TextLayer.Solid(0xffffffff)], Fit: TextFit.Clip);
        var padded = NativeVerticalTextRasterizer.MeasureStyled(Font, "  Mirumiru \u3000  Mirai ", plain, 1, 600, 60);
        var tidy = NativeVerticalTextRasterizer.MeasureStyled(Font, "Mirumiru Mirai", plain, 1, 600, 60);
        Assert.Equal(tidy.Width, padded.Width, 1);
        var kept = NativeVerticalTextRasterizer.MeasureStyled(Font, "Mirumiru    Mirai", plain with { Collapse = false }, 1, 600, 60);
        Assert.True(kept.Width > tidy.Width);
    }
}
