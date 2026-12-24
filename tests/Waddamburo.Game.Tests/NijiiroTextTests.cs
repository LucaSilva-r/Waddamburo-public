using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Game.Tests;

public sealed class NijiiroTextTests
{
    [Fact]
    public void AMovieTakesTheNewerSheetFromTheTexturesFolder()
    {
        var data = Directory.CreateTempSubdirectory("waddamburo-nutexb").FullName;
        try
        {
            var movies = Path.Combine(data, "lumen", "000_default", "onpu");
            var newer = Directory.CreateDirectory(Path.Combine(data, "textures", "onpu")).FullName;
            File.WriteAllBytes(Path.Combine(newer, "onp_all.nutexb"), []);
            Assert.Equal(Path.Combine(newer, "onp_all.nutexb"), LumenMovieContent.NutexbOf(Path.Combine(movies, "onp_all.nulm")));
            Assert.Equal(Path.Combine(movies, "onp_jump.nutexb"), LumenMovieContent.NutexbOf(Path.Combine(movies, "onp_jump.nulm")));
        }
        finally { Directory.Delete(data, recursive: true); }
    }

    // onp_all's "Don" (shape 37, placed 4 left of centre) and the widest word, DRUM ROLL!; other shapes stay.
    [Fact]
    public void EnglishNoteWordsReadTheNewerSheetsColumn()
    {
        static LmbShapeDefinition shape(uint id) => new(id, 1, [], [new([new(0, 0, 0, 0), new(196, 0, 1, 0), new(196, 44, 1, 1), new(0, 44, 0, 1)],
            0, 0, default)], default);
        var movie = LmbSemanticReader.Read(TestMovies.Lmb(TestMovies.Record(LmbTags.StringPool, TestMovies.StringPool("x"))),
            Waddamburo.Formats.ParserLimits.Default, new LmbSemanticValidationContext(1)).Value with { Shapes = [shape(37), shape(225), shape(14)] };
        var words = LumenMovieContent.EnglishNoteWords(movie).Shapes;
        Assert.Equal([-2, 206], corners(words[0], static v => v.X));
        Assert.Equal([1816, 2024], corners(words[0], static v => v.U * 2048));
        Assert.Equal([2, 46], corners(words[0], static v => v.V * 2048));
        Assert.Equal([402, 446], corners(words[1], static v => v.V * 2048));
        Assert.Equal(movie.Shapes[2], words[2]);

        static float[] corners(LmbShapeDefinition shape, Func<LmbVertex, float> of) =>
            [shape.Geometry[0].Vertices.Min(of), shape.Geometry[0].Vertices.Max(of)];
    }

    // The brush sits below its box's centre, the plain fonts above, whatever the box's height; an unknown font is the plain one.
    [Theory]
    [InlineData("0", 64, 96, 16.5f)]
    [InlineData("0", 64, 64, 16.5f)]
    [InlineData("1", 30, 54, -6.5f)]
    [InlineData("2", 32, 64, -4.5f)]
    [InlineData("3", 32, 64, -4.5f)]
    [InlineData("4", 32, 64, -6.5f)]
    [InlineData("?", 30, 54, -6.5f)]
    public void TextSitsWhereTheFieldsFontPutsIt(string font, float size, float height, float top)
    {
        static uint bits(float value) => BitConverter.SingleToUInt32Bits(value);
        var file = TestMovies.Lmb(
            TestMovies.Record(LmbTags.StringPool, TestMovies.StringPool("Example", font)),
            TestMovies.Words(LmbTags.BoundsPool, 1, bits(0), bits(-2), bits(300), bits(height - 2)),
            TestMovies.Words(LmbTags.FontTable, 1, 7, 1, 0, 0, 0),
            TestMovies.Words(LmbTags.DefineText, 1, 0, 0, 7, 0, 0, 0, 0, 0, 0, 0, bits(size), 0, 0, 0, 0));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "text.nulm");
            using (var stream = File.Create(path))
                file.WriteTo(stream);
            var movie = LumenMovieContent.LoadNulm(path).Definition;
            var bounds = movie.Bounds[(int)Assert.Single(movie.Texts).BoundsIndex];
            Assert.Equal(top, bounds.Top, 0.001f);
            Assert.Equal(height, bounds.Bottom - bounds.Top);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("plain", 1, 3, 0xffffff, "#000000")]
    [InlineData("plain", 0, 3, 0x123456, "#ffffff")]
    [InlineData("plain", 0, 0, 0x123456, null)]
    [InlineData("<font color=\"#000000\"></font>", 1, 3, 0, "#ffffff")]
    [InlineData("plain", 99, 3, 0, "#ffffff")]
    public void FillComesFromMarkupThenTheMoviePalette(string markup, int index, float stroke, int expected, string? outline)
    {
        var file = TestMovies.Lmb(
            TestMovies.Record(LmbTags.StringPool, TestMovies.StringPool(markup)),
            TestMovies.Words(LmbTags.ColorTransformPool, 2, 0x00120034, 0x005600ff, 0x00ff00ff, 0x00ff00ff),
            TestMovies.Words(LmbTags.DefineText, 1, 0, 0, 0, (uint)index, 0, 0, 0, 0, 0, 0,
                BitConverter.SingleToUInt32Bits(24), 0, 0, 0, BitConverter.SingleToUInt32Bits(stroke)));
        var path = Path.GetTempFileName();
        try
        {
            using (var stream = File.Create(path))
                file.WriteTo(stream);
            var movie = LumenMovieContent.LoadNulm(path).Definition;
            var html = movie.Strings[(int)Assert.Single(movie.Texts).HtmlStringIndex].Value;
            Assert.Equal((uint)expected, LumenTextSurface.Colour(html));
            var settings = LumenTextSurface.SettingsOf(html);
            Assert.Contains("\"gameFit\":[", settings, StringComparison.Ordinal);
            if (outline is null)
                Assert.DoesNotContain("layers", settings, StringComparison.Ordinal);
            else
            {
                using var style = System.Text.Json.JsonDocument.Parse(Assert.IsType<string>(settings));
                var layers = style.RootElement.GetProperty("layers");
                Assert.Equal(outline, layers[0].GetProperty("color").GetString());
                Assert.Equal($"#{expected:x6}", layers[1].GetProperty("color").GetString());
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
