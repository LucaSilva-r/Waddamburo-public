using System.Buffers.Binary;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock.Tests;

public sealed class StockCatalogProviderTests
{
    [Fact]
    public void StockMetadataGivesSubtitlesAndEnglishTitles()
    {
        var ppap = StockCatalogProvider.StockMetadata.Value["ppap"];
        Assert.Equal("ピコ太郎", ppap.Subtitle);
        Assert.Equal("Pen-Pineapple-Apple-Pen", ppap.EnglishTitle);
        Assert.True(StockCatalogProvider.StockMetadata.Value.Count > 900);
    }

    [Fact]
    public async Task ScanListsInstalledSongsInMetadataOrderByGenre()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("config/REV/musicinfo.xml",
            ("beta", "ベータ", "アニメ"), ("alpha", "アルファ", "J-POP"), ("gamma", "ガンマ", "アニメ"), ("absent", "なし", "J-POP"));
        data.WriteMusicInfo("musicinfo.xml", ("alpha", "Old", "J-POP")); // older revision: fewer installed songs
        foreach (var (id, course) in new[] { ("alpha", 'm'), ("alpha", 'x'), ("beta", 'e'), ("gamma", 'n') })
            data.WriteBytes($"fumen/{id}/solo/{id}_{course}.bin", Fumen(new Measure(120, 0, [N(1, 0)])));
        data.WriteBytes("sound/bgm/nub/SONG_ALPHA.nub", new byte[600_000]);
        data.WriteBytes("sound/bgm/nub/SONG_GAMMA.nub", new byte[164_352]); // a withdrawn song's placeholder music
        data.WriteBytes("sound/bgm/nsh/SONG_ALPHA.nsh", Nsh(previewMs: 48_500));

        var cache = new CatalogMetadataCache(Path.Combine(data.Path, "metadata.db"));
        var provider = new StockCatalogProvider(data.Path) { MetadataCache = cache };
        await provider.ScanAsync(null, CancellationToken.None);
        provider = new StockCatalogProvider(data.Path) { MetadataCache = cache };
        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        Assert.Equal(["beta", "alpha", "gamma"], contribution.Songs.Select(static song => song.Key.StableId));
        Assert.Collection(contribution.Categories,
            category => { Assert.Equal("Anime", category.Name); Assert.Equal(2, category.Songs.Length); },
            category => { Assert.Equal("J-POP", category.Name); Assert.Single(category.Songs); });
        var alpha = contribution.Songs[1];
        Assert.Equal("アルファ", alpha.Title.Primary);
        Assert.Equal([TaikoCourse.Oni, TaikoCourse.Ura], alpha.Charts.Select(static chart => chart.Course!.Value));
        Assert.Equal(TimeSpan.FromMilliseconds(48_500), alpha.PreviewStart);
        await using var audio = await provider.OpenReadAsync(alpha.AudioAsset!);
        Assert.Equal(600_000, audio.Length);
        Assert.Null(contribution.Songs[0].AudioAsset);
        Assert.Null(contribution.Songs[2].AudioAsset);
        Assert.Contains(contribution.Diagnostics, static diagnostic => diagnostic.Code == "STOCK_AUDIO_MISSING");
        await cache.Revalidations; // the warm scan's background check writes the cache: done before the folder goes
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // thresholds over three equal routes: the lane changes route, but it plays and hashes as one
    public async Task BranchedFumensKeepEachRouteAndCheckAtThePreviousBarLine(bool masterDiffers)
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "曲", "J-POP"));
        int[] none = [-1, -1, -1, -1, -1, -1];
        data.WriteBytes("fumen/song/solo/song_m.bin", Fumen(
            new Measure(120, 0, [N(1, 0)], Thresholds: none),
            new Measure(120, 2000, [N(1, 0)], Thresholds: none),
            new Measure(120, 4000, [N(1, 0)], Thresholds: [20, 40, 20, 40, -1, -1], MasterNotes: masterDiffers ? [N(7, 0)] : null)));
        var provider = new StockCatalogProvider(data.Path);
        var chart = Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs[0].Charts);

        var playable = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);

        if (!masterDiffers)
        {
            Assert.True(playable.Branching!.SameNotes);
            Assert.Single(playable.Branching.Checks);
            Assert.Equal(3, playable.NoteCount);
            Assert.All(playable.HitObjects, static note => Assert.Null(note.Branch));
            Assert.Equal(ChartHash.Compute(playable with { Branching = null }, TaikoCourse.Oni), ChartHash.Compute(playable, TaikoCourse.Oni));
            return;
        }
        var check = Assert.Single(playable.Branching!.Checks);
        Assert.Equal((4000d, 6000d), (check.Time.TotalMilliseconds, check.Start.TotalMilliseconds));
        Assert.Equal(new ChartBranchThreshold(20, 40), check.FromExpert);
        Assert.Equal(ChartBranchThreshold.Stay, check.FromMaster);
        Assert.Equal(9, playable.NoteCount); // three per measure, one per route
        Assert.Equal(PlayableNoteKind.BigDon, playable.OnRoute(ChartBranch.Master).HitObjects[2].Kind);
    }

    [Fact]
    public async Task ChartConvertsMeasuresNotesAndLongNotes()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "曲", "J-POP"));
        // 120 BPM: a measure lasts 2000 ms and is hit 2000 ms after its offset.
        data.WriteBytes("fumen/song/solo/song_m.bin", Fumen(
            new Measure(120, 0, [N(1, 0), N(4, 500), N(7, 1000), N(6, 1500, 250)]),
            new Measure(120, 2000, [N(0xA, 0, 400, 5)], GoGo: true, Speed: 1.5f)));
        var provider = new StockCatalogProvider(data.Path);
        var chart = Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs[0].Charts);

        var playable = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);

        Assert.Equal(TimeSpan.Zero, playable.AuthoredOffset);
        Assert.Equal([2000d, 2500, 3000], playable.HitObjects.Select(static note => note.StartTime.TotalMilliseconds));
        Assert.Equal([PlayableNoteKind.Don, PlayableNoteKind.Ka, PlayableNoteKind.BigDon], playable.HitObjects.Select(static note => note.Kind));
        Assert.Collection(playable.LongNotes,
            roll => { Assert.Equal(PlayableLongNoteKind.Roll, roll.Kind); Assert.Equal(3750, roll.EndTime.TotalMilliseconds); },
            balloon => { Assert.Equal(PlayableLongNoteKind.Balloon, balloon.Kind); Assert.Equal(5, balloon.RequiredHits); Assert.Equal(4000, balloon.StartTime.TotalMilliseconds); });
        Assert.Equal([false, true], playable.EffectPoints.Select(static point => point.IsGoGo));
        Assert.Equal([1d, 1.5], playable.ScrollPoints.Select(static point => point.Multiplier));
        Assert.Equal(120, Assert.Single(playable.TimingPoints).BeatsPerMinute);
        Assert.Equal(6000, playable.Duration.TotalMilliseconds);
        Assert.Equal(1000, playable.ScoreInit);
        Assert.Equal(25, playable.ScoreDiff);
    }

    [Fact]
    public async Task ANoteOnItsMeasuresEndKeepsThatMeasuresScroll()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "曲", "J-POP"));
        // A quarter measure at scroll 0.5 whose don sits on its end, 4 µs past the next measure's start (きたさいたま2000's
        // float offsets), then a measure at 0.8 with its own don at its start.
        data.WriteBytes("fumen/song/solo/song_e.bin", Fumen(
            new Measure(120, 0, [N(1, 500.004f)], Speed: 0.5f),
            new Measure(120, 500, [N(1, 0)], Speed: 0.8f)));
        var provider = new StockCatalogProvider(data.Path);
        var chart = Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs[0].Charts);

        var playable = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);

        // The end note sorts after the next measure's don; drawing reads its speed at its own measure's start
        // (NoteGeometry.ScrollTime).
        var end = Assert.Single(playable.HitObjects, static note => note.ScrollFrom is not null);
        var next = Assert.Single(playable.HitObjects, static note => note.ScrollFrom is null);
        Assert.True(end.StartTime > next.StartTime);
        Assert.Equal(0.5, playable.ScrollAt(end.ScrollFrom!.Value), 6);
        Assert.Equal(0.8, playable.ScrollAt(end.StartTime), 6);
        Assert.Equal(0.8, playable.ScrollAt(next.StartTime), 6);
    }

    [Fact]
    public async Task EarlyFirstMeasureShiftsChartTimeThroughTheAuthoredOffset()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "曲", "J-POP"));
        data.WriteBytes("fumen/song/solo/song_e.bin", Fumen(new Measure(120, -2500, [N(1, 1000)])));
        var provider = new StockCatalogProvider(data.Path);
        var chart = Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs[0].Charts);

        var playable = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);

        // Measure hit at audio -500 ms, note at audio 500 ms.
        Assert.Equal(TimeSpan.FromMilliseconds(500), playable.AuthoredOffset);
        Assert.Equal(1000, Assert.Single(playable.HitObjects).StartTime.TotalMilliseconds);
    }

    [Fact]
    public async Task DuetChartsAreOfferedPerDrumWithHandNotes()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "曲", "J-POP"));
        data.WriteBytes("fumen/song/solo/song_n.bin", Fumen(new Measure(120, 0, [N(7, 0)])));
        data.WriteBytes("fumen/song/solo/song_e.bin", Fumen(new Measure(120, 0, [N(1, 0)])));
        data.WriteBytes("fumen/song/duet/song_n_1.bin", Fumen(new Measure(120, 0, [N(0xB, 0)])));
        data.WriteBytes("fumen/song/duet/song_n_2.bin", Fumen(new Measure(120, 0, [N(0xD, 0), N(1, 500)])));
        data.WriteBytes("fumen/song/duet/song_e_1.bin", Fumen(new Measure(120, 0, [N(1, 0)]))); // no right-drum file
        var provider = new StockCatalogProvider(data.Path);
        var charts = (await provider.ScanAsync(null, CancellationToken.None)).Songs[0].Charts;

        Assert.Empty(charts.Single(static chart => chart.Course == TaikoCourse.Easy).DuetChartAssets);
        var normal = charts.Single(static chart => chart.Course == TaikoCourse.Normal);
        var left = await provider.LoadChartAsync(normal.Key, normal.DuetChartAssets[0]);
        var right = await provider.LoadChartAsync(normal.Key, normal.DuetChartAssets[1]);
        var solo = await provider.LoadChartAsync(normal.Key, normal.ChartAsset);

        Assert.True(Assert.Single(left.HitObjects).IsHand);
        Assert.Equal([PlayableNoteKind.BigKa, PlayableNoteKind.Don], right.HitObjects.Select(static note => note.Kind));
        Assert.True(right.HitObjects[0].IsHand);
        Assert.False(Assert.Single(solo.HitObjects).IsHand);
    }

    [Theory]
    [InlineData("duet:song:n:3")]
    [InlineData("chart:../x:m")]
    [InlineData("chart:song:q")]
    [InlineData("audio:song/../../etc")]
    public async Task MalformedAssetKeysAreRejected(string stableId)
    {
        using var data = new TemporaryData();
        var provider = new StockCatalogProvider(data.Path);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await provider.OpenReadAsync(new CatalogAssetKey(provider.Id, stableId)));
    }

    [Fact]
    public void PreviewCueNeedsTheStreamEntry()
    {
        Assert.Equal(TimeSpan.FromSeconds(12), StockCatalogProvider.PreviewStart(Nsh(12_000)));
        var broken = Nsh(12_000);
        broken[0x30] = 0; // not an "at3" entry
        Assert.Null(StockCatalogProvider.PreviewStart(broken));
        Assert.Null(StockCatalogProvider.PreviewStart(new byte[8]));
    }

    [Fact]
    public void StarsComeFromCourseEntriesAndTheUraRecord()
    {
        var stars = StockCatalogProvider.ReadStars(Tuning(
            ("song", [("song1p_e", 3), ("song1p_m", 8), ("song2p_m", 9)]),
            ("ex_song", [("ex_song1p_m", 10)])));

        Assert.Equal([3, 0, 0, 8, 10], stars["song"]);
    }

    [Fact]
    public void StarsOfThe2011ReleaseComeFromItsShorterCourseEntries()
    {
        var stars = StockCatalogProvider.ReadStars(Tuning(0x7C,
            [("song", [("song1p_e", 3), ("song1p_m", 8)]), ("other", [("other1p_h", 5)]), ("ex_song", [("ex_song1p_m", 10)])]));

        Assert.Equal([3, 0, 0, 8, 10], stars["song"]);
        Assert.Equal([0, 0, 5, 0, 0], stars["other"]);
    }

    [Fact]
    public async Task WarmCacheRestoresTuningAndDetectsChangedAndDeletedCharts()
    {
        using var data = new TemporaryData();
        data.WriteMusicInfo("musicinfo.xml", ("song", "Song", "J-POP"));
        data.WriteBytes("fumen/song/solo/song_m.bin", Fumen(new Measure(120, 0, [N(1, 0)])));
        data.WriteBytes("fumen/tuning.bin", Tuning(("song", [("song1p_m", 8)])));
        var cache = new CatalogMetadataCache(Path.Combine(data.Path, "metadata.db"));
        StockCatalogProvider provider() => new(data.Path) { MetadataCache = cache };
        await provider().ScanAsync(null, default);
        var warm = provider();
        var chart = Assert.Single(Assert.Single((await warm.ScanAsync(null, default)).Songs).Charts);
        Assert.Equal(8, chart.Level);
        Assert.Single((await warm.LoadChartAsync(chart.Key, chart.ChartAsset)).HitObjects);
        data.WriteBytes("fumen/tuning.bin", Tuning(("song", [("song1p_m", 9)])));
        File.SetLastWriteTimeUtc(Path.Combine(data.Path, "fumen", "tuning.bin"), DateTime.UtcNow.AddMinutes(1));
        // An installation starts from its last inventory: a change shows once the background check has seen it.
        Assert.Equal(8, Assert.Single(Assert.Single((await provider().ScanAsync(null, default)).Songs).Charts).Level);
        await cache.Revalidations;
        Assert.Equal(9, Assert.Single(Assert.Single((await provider().ScanAsync(null, default)).Songs).Charts).Level);
        File.Delete(Path.Combine(data.Path, "fumen", "song", "solo", "song_m.bin"));
        await provider().ScanAsync(null, default);
        await cache.Revalidations;
        Assert.Empty((await provider().ScanAsync(null, default)).Songs);
        await cache.Revalidations;
    }

    // tuning.bin: count, 0x90C-byte records (three string offsets, then 0x80-byte course
    // entries of name offset + stars), then the string pool.
    private static byte[] Tuning(params (string Id, (string Name, int Stars)[] Courses)[] records) => Tuning(0x80, records);

    private static byte[] Tuning(int courseSize, (string Id, (string Name, int Stars)[] Courses)[] records)
    {
        var recordSize = 12 + 18 * courseSize;
        var pool = new MemoryStream();
        uint add(string text)
        {
            var offset = (uint)pool.Length;
            pool.Write(System.Text.Encoding.UTF8.GetBytes(text + "\0"));
            return offset;
        }
        var data = new byte[4 + records.Length * recordSize];
        BinaryPrimitives.WriteUInt32BigEndian(data, (uint)records.Length);
        for (var index = 0; index < records.Length; index++)
        {
            var record = data.AsSpan(4 + index * recordSize);
            BinaryPrimitives.WriteUInt32BigEndian(record, add(records[index].Id));
            for (var course = 0; course < 18; course++)
            {
                var entry = record[(12 + course * courseSize)..];
                BinaryPrimitives.WriteUInt32BigEndian(entry, uint.MaxValue);
                BinaryPrimitives.WriteUInt32BigEndian(entry[4..], uint.MaxValue);
            }
            var courses = records[index].Courses;
            for (var course = 0; course < courses.Length; course++)
            {
                var entry = record[(12 + course * courseSize)..];
                BinaryPrimitives.WriteUInt32BigEndian(entry, add(courses[course].Name));
                BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)courses[course].Stars);
            }
        }
        return [.. data, .. pool.ToArray()];
    }

    private sealed record Measure(float Bpm, float Offset, (int Type, float Position, float Duration, int Hits)[] Notes, bool GoGo = false, float Speed = 1,
        int[]? Thresholds = null, (int Type, float Position, float Duration, int Hits)[]? MasterNotes = null);

    private static (int, float, float, int) N(int type, float position, float duration = 0, int hits = 0) => (type, position, duration, hits);

    // Big-endian fumen: 520-byte header (measure count at 0x200), 40-byte measures, three
    // branches (normal carries the notes), 24-byte notes plus 8 bytes after rolls.
    internal static byte[] OneNoteFumen() => Fumen(new Measure(120, 0, [N(1, 0)], Thresholds: [-1, -1, -1, -1, -1, -1]));

    private static byte[] Fumen(params Measure[] measures)
    {
        using var stream = new MemoryStream();
        var buffer = new byte[4];
        void i32(int value) { BinaryPrimitives.WriteInt32BigEndian(buffer, value); stream.Write(buffer); }
        void u16(int value) { BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)value); stream.Write(buffer, 0, 2); }
        void f32(float value) => i32(BitConverter.SingleToInt32Bits(value));
        stream.Write(new byte[0x200]);
        i32(measures.Length);
        i32(0);
        foreach (var measure in measures)
        {
            f32(measure.Bpm);
            f32(measure.Offset);
            stream.WriteByte(measure.GoGo ? (byte)1 : (byte)0);
            stream.WriteByte(1);
            stream.Write(new byte[2]);
            foreach (var threshold in measure.Thresholds ?? [0, 0, 0, 0, 0, 0])
                i32(threshold);
            stream.Write(new byte[4]);
            for (var branch = 0; branch < 3; branch++)
            {
                var notes = branch == 2 && measure.MasterNotes is { } master ? master : measure.Notes;
                u16(notes.Length);
                u16(0);
                f32(measure.Speed);
                foreach (var (type, position, duration, hits) in notes)
                {
                    i32(type);
                    f32(position);
                    i32(0);
                    f32(0);
                    u16(type is 0xA or 0xC ? hits : 1000);
                    u16(type is 0xA or 0xC ? 0 : 100);
                    f32(duration);
                    if (type is 0x6 or 0x9 or 0x62)
                        stream.Write(new byte[8]);
                }
            }
        }
        return stream.ToArray();
    }

    private static byte[] Nsh(uint previewMs)
    {
        var nsh = new byte[0x100];
        BinaryPrimitives.WriteUInt32BigEndian(nsh, 0x00020100);
        BinaryPrimitives.WriteUInt32BigEndian(nsh.AsSpan(0x18), 0x20); // table
        BinaryPrimitives.WriteUInt32BigEndian(nsh.AsSpan(0x20), 0x30); // first entry
        BinaryPrimitives.WriteUInt32BigEndian(nsh.AsSpan(0x30), 0x61743300); // "at3\0"
        BinaryPrimitives.WriteUInt32BigEndian(nsh.AsSpan(0x30 + 0x90), 20);
        BinaryPrimitives.WriteUInt32BigEndian(nsh.AsSpan(0x30 + 0xB0), previewMs);
        return nsh;
    }

    private sealed class TemporaryData : IDisposable
    {
        public TemporaryData()
        {
            Path = Directory.CreateTempSubdirectory("waddamburo-stock-").FullName;
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "fumen"));
        }

        public string Path { get; }

        public void WriteBytes(string relative, byte[] bytes)
        {
            var path = System.IO.Path.Combine(Path, relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }

        public void WriteMusicInfo(string relative, params (string Id, string Title, string Genre)[] songs)
        {
            var data = string.Concat(songs.Select(static song =>
                $"<Data><musicid>{song.Id}</musicid><musicname>{song.Title}</musicname><genrename>{song.Genre}</genrename></Data>"));
            WriteBytes(relative, System.Text.Encoding.UTF8.GetBytes(
                $"""<?xml version="1.0" encoding="UTF-8"?><!DOCTYPE boost_serialization><boost_serialization><MusicInfo>{data}</MusicInfo></boost_serialization>"""));
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
