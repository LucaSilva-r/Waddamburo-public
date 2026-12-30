using System.Buffers.Binary;
using Waddamburo.App.Presentation;
using Waddamburo.Formats.Text;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Tests;

public sealed class GameGlyphsTests : IDisposable
{
    [Fact]
    public void ClearPixelsBesideALetterTakeItsColour()
    {
        foreach (var reach in (int[])[1, 2])
        {
            var pixels = new byte[4 * 3 * 4];
            pixels.AsSpan((1 * 4 + 1) * 4, 4).Fill(255); // one white pixel
            TextFieldTextures.Spread(pixels, 4, reach);
            for (var at = 0; at < 12; at++)
                Assert.Equal(at % 4 > reach + 1 ? new byte[4] : [255, 255, 255, (byte)(at == 5 ? 255 : 0)], pixels.AsSpan(at * 4, 4).ToArray());
        }
    }

    [Fact]
    public void EveryClearPixelBesideInkAndNoOtherTakesAColour()
    {
        const int Width = 23, Height = 17;
        var random = new Random(1);
        var pixels = new byte[Width * Height * 4];
        for (var at = 0; at < Width * Height; at++)
            if (random.Next(5) == 0)
                pixels.AsSpan(at * 4, 4).Fill((byte)random.Next(1, 256));
        var before = pixels.ToArray();
        TextFieldTextures.Spread(pixels, Width);
        for (var at = 0; at < Width * Height; at++)
        {
            var beside = Enumerable.Range(0, Width * Height).Where(other => before[other * 4 + 3] != 0
                && Math.Abs(other % Width - at % Width) <= 1 && Math.Abs(other / Width - at / Width) <= 1).ToArray();
            Assert.Equal(before[at * 4 + 3], pixels[at * 4 + 3]);
            if (before[at * 4 + 3] != 0 || beside.Length == 0)
                Assert.Equal(before[at * 4], pixels[at * 4]);
            else
                Assert.Contains(pixels[at * 4], beside.Select(other => before[other * 4]));
        }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("waddamburo-glyphs").FullName;

    public void Dispose()
    {
        GameGlyphs.Use(Path.Combine(_folder, "none"), english: false);
        Directory.Delete(_folder, recursive: true);
    }

    // A sheet of 64x16 pixels, all ink: each letter is a solid box of its own width, 8 pixels tall, in a line of 16.
    private void sheet(string name, string letters, int width, bool faint = false)
    {
        var glyphs = string.Concat(letters.Select(letter =>
            $"""<glyph index="{(int)letter}" type="1" offsetU="0" offsetV="0" width="{width}" height="8" /><glyph index="{(int)letter}" type="1" offsetU="0" offsetV="0" width="4" height="1" />"""));
        File.WriteAllText(Path.Combine(_folder, name + ".xml"), $"""
            <root><font texWidth="64" texHeight="16" fontSize="20" fontPoint="16" glyphNum="9">{glyphs}
            <glyph index="{(int)'　'}" type="1" offsetU="0" offsetV="0" width="16" height="16" /></font></root>
            """);
        var file = new byte[64 * 16 + 0xB0];
        for (var block = 0; block < 64 * 16; block += 16) // BC7 mode 6, both ends white, opaque or with alpha 3
        {
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(block), faint ? 0x8103FFFFFFFFFFC0 : 0xFFFFFFFFFFFFFFC0);
            file[block + 8] = 1;
        }
        var footer = file.AsSpan(file.Length - 0x2C);
        BinaryPrimitives.WriteUInt32LittleEndian(footer, 64);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[4..], 16);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[12..], 0x04E0);
        File.WriteAllBytes(Path.Combine(_folder, name + ".nutexb"), file);
    }

    private static readonly TextStyle White = new("game", 16, [TextLayer.Solid(0xffffffff)], Align: TextAlign.Center);

    private static (int Left, int Top, int Width, int Height) ink(RgbaTextSurface surface)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var i = 0; i < surface.Width * surface.Height; i++)
            if (surface.Pixels[i * 4 + 3] >= 128)
            {
                int x = i % (int)surface.Width, y = i / (int)surface.Width;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        return (left, top, right - left + 1, bottom - top + 1);
    }

    // Letters read once come from their file at the next start; one whose sheet changed does not.
    [NativeTextureFact]
    public void LettersAreKeptForTheNextStart()
    {
        GameGlyphs.CacheFolder = Path.Combine(_folder, "letters");
        try
        {
            sheet("jp_64", "ABH", 8);
            byte[] drawn()
            {
                GameGlyphs.Use(_folder, english: false);
                var pixels = GameGlyphs.Current!.Render("64", "AB", White, 16, 0, 1, 64, 32)!.Pixels;
                GameGlyphs.End();
                return pixels;
            }
            var first = drawn();
            var kept = Assert.Single(Directory.GetFiles(GameGlyphs.CacheFolder));
            Assert.Equal(3 * (2 + 8 * 8), new FileInfo(kept).Length); // A, B and H
            File.AppendAllText(kept, "A cut"); // the game ended while writing
            Assert.Equal(first, drawn());
            Assert.Equal(3 * (2 + 8 * 8), new FileInfo(kept).Length);
            File.WriteAllBytes(kept, [.. File.ReadAllBytes(kept).Select((value, at) => at % 66 < 2 ? value : (byte)0)]);
            Assert.NotEqual(first, drawn()); // from the file indeed
            File.SetLastWriteTimeUtc(Path.Combine(_folder, "jp_64.nutexb"), new DateTime(2020, 1, 1));
            Assert.Equal(first, drawn());
            // Read ahead, many letters at once: the same ones.
            File.SetLastWriteTimeUtc(Path.Combine(_folder, "jp_64.nutexb"), new DateTime(2020, 1, 2));
            GameGlyphs.Use(_folder, english: false);
            GameGlyphs.Prepare(["AB"]);
            Assert.True(SpinWait.SpinUntil(() => Directory.GetFiles(GameGlyphs.CacheFolder).Length == 3, 5000));
            Assert.Equal(first, drawn());
        }
        finally
        {
            GameGlyphs.CacheFolder = null;
        }
    }

    [NativeTextureFact]
    public void OurOwnFieldsAreCentredShrunkAndBrokenIntoLines()
    {
        sheet("jp_30", "Hあ ", 16);
        GameGlyphs.Use(_folder, english: false);
        var letters = GameGlyphs.Current!;
        (int Left, int Top, int Width, int Height) draw(string text, uint width, uint height, TextStyle style) =>
            ink(letters.Render("30", text, style, 0, float.NaN, 1, width, height)!);
        const uint room = 14; // drawn 7 past the box on every side: the letters' tails
        // The ink sits on the box's centre, where the game's own fields keep the line's.
        Assert.Equal((42, 16, 16, 8), draw("H", 100, 40, White));
        Assert.Equal((16f, 16f), letters.Measure("30", "H", White, 100, 40));
        // Too wide: smaller, unless it may not be.
        Assert.InRange(draw("HHHH", 32 + room, 40, White).Width, 28, 32);
        Assert.Equal(32, letters.Measure("30", "HHHH", White, 32 + room, 40)!.Value.Width);
        // Broken at the space, then between Japanese letters; two lines of 1.2 sizes.
        var wrap = White with { Fit = TextFit.Wrap };
        Assert.Equal((32f, 16 * 2.2f), letters.Measure("30", "HH HH", wrap, 40 + room, 60));
        Assert.Equal((32f, 16 * 2.2f), letters.Measure("30", "ああああ", wrap, 40 + room, 60));
        Assert.Equal((64f, 16f), letters.Measure("30", "ああああ", wrap, 70 + room, 60));
        Assert.False(GameGlyphs.Wears(White with { Layers = [new(OffsetX: 2)] }));
    }

    [NativeTextureFact]
    public void LettersComeFromTheGamesSheetsAndShrinkToTheirBox()
    {
        sheet("jp_30", "Hあ", 16);
        sheet("en_30", "Hi", 8);
        GameGlyphs.Use(_folder, english: true);
        var letters = GameGlyphs.Current!;
        RgbaTextSurface draw(string text, uint width, uint height = 40, int scale = 1, TextStyle? style = null) =>
            letters.Render("30", text, style ?? White, smallest: 4, moved: 0, scale, width, height)!;

        // Its own width per letter; the line (16) is centred, its letters at the top of it.
        Assert.Equal((34, 12, 32, 8), ink(draw("HiHi", 100)));
        Assert.Equal((68, 24, 64, 16), ink(draw("HiHi", 200, 80, scale: 2)));
        // A letter only the Japanese sheet has takes the whole text there.
        Assert.Equal((34, 12, 32, 8), ink(draw("Hあ", 100)));
        // Twice too wide: half the size, both ways.
        Assert.Equal((0, 16, 32, 4), ink(draw("HiHiHiHi", 32)));
        // Lines are a font size (20) apart: 16 + 20 tall in all.
        Assert.Equal((42, 2, 16, 28), ink(draw("Hi\nHi", 100)));
        // An outline of 2 reaches 2 further on every side.
        Assert.Equal((32, 10, 36, 12), ink(draw("HiHi", 100, style: White with { Layers = [TextLayer.Solid(0x000000ff, 2), TextLayer.Solid(0xffffffff)] })));
        Assert.Null(letters.Render("30", "H国", White, 4, 0, 1, 100, 40));

        // In Japanese the Latin letters are the Japanese font's.
        GameGlyphs.Use(_folder, english: false);
        letters = GameGlyphs.Current!;
        Assert.Equal((18, 12, 64, 8), ink(draw("HHHH", 100)));
    }

    [NativeTextureFact]
    public void TheOutlineDoesNotGrowOutOfTheSheetsFaintNoise()
    {
        sheet("jp_30", "H", 16, faint: true);
        GameGlyphs.Use(_folder, english: false);
        var drawn = GameGlyphs.Current!.Render("30", "H", White with { Layers = [TextLayer.Solid(0x000000ff, 3)] }, 4, 0, 1, 100, 40)!;
        Assert.False(drawn.Pixels.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void AMissingOrBrokenSheetLeavesTheTextToOurFont()
    {
        GameGlyphs.Use(Path.Combine(_folder, "none"), english: true);
        Assert.Null(GameGlyphs.Current);
        sheet("jp_30", "H", 16);
        File.WriteAllBytes(Path.Combine(_folder, "jp_30.nutexb"), new byte[100]);
        GameGlyphs.Use(_folder, english: false);
        Assert.Null(GameGlyphs.Current!.Render("30", "H", White, 4, 0, 1, 100, 40));
    }
}
