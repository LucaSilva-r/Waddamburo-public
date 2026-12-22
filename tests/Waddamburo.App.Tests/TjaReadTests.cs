using System.Text;
using System.Text.Json;
using Waddamburo.App.Cli;
using Waddamburo.Catalog;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Tests;

public sealed class TjaReadTests
{
    private const string Song = "TITLE:Song\nTITLEJA:曲\nSUBTITLE:--Band\nBPM:120\nOFFSET:-1\nWAVE:a.ogg\n"
        + "COURSE:Oni\nLEVEL:9\n#START\n1121,\n#END\n#START P1\n1111,\n#END\nCOURSE:Easy\nLEVEL:2\n#START\n1,\n#END\n"
        + "COURSE:Hard\nLEVEL:5\n#START\n11\n#END\nCOURSE:Tower\n#START\n1,\n#END\n";

    private static List<JsonElement> read(params (string Id, string Tja)[] files)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', files.Select(static file =>
            JsonSerializer.Serialize(new { id = file.Id, tja = Convert.ToBase64String(Encoding.UTF8.GetBytes(file.Tja)) })))));
        using var output = new MemoryStream();
        Assert.Equal(0, TjaRead.Run(input, output));
        return [.. Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => JsonDocument.Parse(line).RootElement.Clone())];
    }

    [Fact]
    public void ReadsTheSinglePlayerChartsWithTheGamesHashes()
    {
        var file = Assert.Single(read(("one", Song)));

        Assert.Equal("曲", file.GetProperty("title").GetString());
        Assert.Equal("Song", file.GetProperty("title_en").GetString());
        Assert.Equal("Band", file.GetProperty("subtitle").GetString());
        var charts = file.GetProperty("charts").EnumerateArray().ToList();
        Assert.Equal([3, 0], charts.Select(static chart => chart.GetProperty("course").GetInt32())); // no P1, no tower
        Assert.Equal([4, 1], charts.Select(static chart => chart.GetProperty("note_count").GetInt32()));
        Assert.Contains("Hard", Assert.Single(file.GetProperty("skipped").EnumerateArray()).GetString(), StringComparison.Ordinal);
        var played = TjaCatalogProvider.ReadChart(Encoding.UTF8.GetBytes(Song), new ChartKey(new SongKey(SongSourceKind.Tja, "x"), "x"), TaikoCourse.Oni);
        Assert.Equal(ChartHash.Compute(played, TaikoCourse.Oni), charts[0].GetProperty("sha256").GetString());
    }

    [Fact]
    public void ABadFileDoesNotStopTheRest()
    {
        var files = read(("bad", "COURSE:Oni\n"), ("good", Song));

        Assert.True(files[0].TryGetProperty("error", out _));
        Assert.Equal("good", files[1].GetProperty("id").GetString());
    }
}
