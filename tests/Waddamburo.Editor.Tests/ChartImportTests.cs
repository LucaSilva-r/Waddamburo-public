using System.IO.Compression;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor.Tests;

public sealed class ChartImportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("chart-import-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string file(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static (double Start, string Value, double Seconds)[] notes(TjaTimeline timeline, double songStart) =>
        [.. timeline.Items.Where(static item => item.Row == TjaRow.Notes).Select(item => (Math.Round(timeline.TimeAt(item.Start.Value) - songStart, 3), item.Value, Math.Round(timeline.TimeAt(item.End.Value) - timeline.TimeAt(item.Start.Value), 3)))];

    private const string Osu = """
        osu file format v14
        [General]
        AudioFilename: song.mp3
        PreviewTime: 2500
        Mode: 1
        [Metadata]
        Title:A song
        Artist:Somebody
        Creator:Me
        Version:Oni
        [Difficulty]
        OverallDifficulty:5
        SliderMultiplier:1.4
        [Events]
        0,0,"back.jpg",0,0
        [TimingPoints]
        1000,500,4,1,0,100,1,0
        2000,-50,4,1,0,100,0,1
        4100,400,3,1,0,100,1,0
        [HitObjects]
        256,192,500,1,0
        256,192,1000,1,8
        256,192,1250,1,4
        256,192,2000,2,4,L|300:192,1,140
        256,192,3000,8,0,3500
        256,192,4100,1,12
        256,192,4300,1,0
        """;

    [Fact]
    public void AnOsuMapKeepsItsTimes()
    {
        var document = ChartImport.Convert([file("a.osu", Osu)], out var skipped);
        Assert.Equal(0, skipped);
        Assert.Equal(("A song", "--Somebody", "Me", "2.5", "Oni"), (document.Header(0, "TITLE"), document.Header(0, "SUBTITLE"), document.Header(0, "MAKER"), document.Header(0, "DEMOSTART"), document.Header(0, "COURSE")));
        Assert.Equal(Path.Combine(_folder, "song.mp3"), document.Header(0, "WAVE"));
        var timeline = new TjaTimeline(TjaDocument.Read(document.ToBytes()), 0);
        Assert.Equal([(.5, "1", 0), (1, "2", 0), (1.25, "3", 0), (2, "6", .25), (3, "7", .5), (4.1, "4", 0), (4.3, "1", 0)], notes(timeline, ChartValues.Number(document.Header(0, "OFFSET"))!.Value));
        Assert.Equal("2", timeline.ValueAt(TjaRow.Scroll, timeline.Items.First(static item => item.Value == "7").Start));
        Assert.Single(timeline.Items, static item => item.Row == TjaRow.GoGo);
        // Its new section starts a measure of three.
        Assert.Contains(timeline.Bars, bar => bar.Length == 3 && Math.Abs(timeline.TimeAt(bar.Start.Value) - 1 - 4.1) < .001);
    }

    [Fact]
    public void AnArchiveIsOneSong()
    {
        var path = Path.Combine(_folder, "set.osz");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach (var (name, text) in ((string, string)[])[("a.osu", Osu), ("b.osu", Osu.Replace("Version:Oni", "Version:Kantan").Replace("256,192,4300,1,0", "")), ("c.osu", Osu.Replace("Mode: 1", "Mode: 0")), ("../out.osu", Osu)])
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        var folder = ChartImport.Extract(path);
        try
        {
            var charts = ChartImport.Find(folder);
            Assert.Equal(["a.osu", "b.osu", "c.osu"], charts.Select(Path.GetFileName));
            var document = ChartImport.Convert(charts, out var skipped);
            Assert.Equal((1, 2, "Oni", "Easy"), (skipped, document.Charts.Length, document.Header(0, "COURSE"), document.Header(1, "COURSE")));
            Assert.Equal(document.Header(0, "OFFSET"), document.Header(1, "OFFSET"));
        }
        finally { Directory.Delete(folder, true); }
        Assert.Throws<InvalidDataException>(() => ChartImport.Convert([file("d.osu", "osu file format v14")], out _));
    }

    [Fact]
    public void AMalodyChartIsRead()
    {
        var document = ChartImport.Convert([file("a.mc", """
            {"meta":{"mode":5,"creator":"Me","version":"Muzukashii Lv.6","song":{"title":"B","artist":"C"}},
             "time":[{"beat":[0,0,1],"bpm":120},{"beat":[4,0,1],"bpm":240}],
             "effect":[{"beat":[4,0,1],"hs":1.5,"sign":3},{"beat":[4,1,2],"ggt":1},{"beat":[7,0,1],"ggt":0}],
             "note":[{"beat":[0,0,1],"type":1,"sound":"b.ogg","offset":100},{"beat":[0,1,2],"style":0},{"beat":[1,0,1],"style":3},{"beat":[4,0,1],"style":6,"endbeat":[5,0,1],"hits":7},{"beat":[7,2,3],"style":2}]}
            """)], out _);
        var timeline = new TjaTimeline(document, 0);
        Assert.Equal(("Hard", "6", "0.1"), (document.Header(0, "COURSE"), document.Header(0, "LEVEL"), document.Header(0, "OFFSET")));
        Assert.Equal([(.25, "1", 0), (.5, "4", 0), (2, "7", .25), (2.917, "2", 0)], notes(timeline, 0));
        Assert.Equal(7, timeline.Items.Single(static item => item.Value == "7").Hits);
        Assert.Equal([4, 3, 3], timeline.Bars.Take(3).Select(static bar => (int)bar.Length.Value));
    }
}
