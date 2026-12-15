using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Game.Tests;

public sealed class NijiiroTextTests
{
    [Theory]
    [InlineData("dani_result_detail", 36, 12)]
    [InlineData("dani_result_detail", 26, -7, 54)]
    [InlineData("dani_result", 40, 12)]
    [InlineData("dani_result", 20, -3)]
    [InlineData("dani_result", 24, -2)]
    [InlineData("dani_result", 26, -7, 54)]
    [InlineData("dani_select", 40, 12)]
    [InlineData("dani_enso_detail", 36, 12)]
    [InlineData("tamashii_gauge", 36, 12)]
    [InlineData("dani_select", 30, -5)]
    [InlineData("dani_select", 36, 12)]
    [InlineData("dani_select", 20, -2)]
    [InlineData("dani_select", 22, -5, 54)]
    [InlineData("dani_select", 28, -5, 54)]
    [InlineData("dani_select", 16, -7, 54)]
    [InlineData("dani_enso_detail", 26, -5, 54)]
    [InlineData("other", 40, -2)]
    public void DanTextPlacementPreservesFieldHeight(string name, float size, float top, float height = 64)
    {
        static uint bits(float value) => BitConverter.SingleToUInt32Bits(value);
        var file = TestMovies.Lmb(
            TestMovies.Record(LmbTags.StringPool, TestMovies.StringPool("Example")),
            TestMovies.Words(LmbTags.BoundsPool, 1, bits(0), bits(-2), bits(300), bits(height - 2)),
            TestMovies.Words(LmbTags.DefineText, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, bits(size), 0, 0, 0, 0));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, name + ".nulm");
            using (var stream = File.Create(path))
                file.WriteTo(stream);
            var movie = LumenMovieContent.LoadNulm(path).Definition;
            var bounds = movie.Bounds[(int)Assert.Single(movie.Texts).BoundsIndex];
            Assert.Equal(top, bounds.Top);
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
            if (outline is null)
                Assert.Null(settings);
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
