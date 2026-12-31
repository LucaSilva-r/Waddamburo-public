using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Tja.Tests;

public sealed class TjaCatalogProviderTests
{
    [Fact]
    public async Task EmbeddedDanKeepsOrderAudioTimingAndBalloonQuotasAcrossCacheHits()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Set/test.tja", """
            TITLE:Trial
            BPM:120
            COURSE:Dan
            BALLOON:5,12,
            EXAM1:g,90,100,m
            EXAM2:jb,8,4,l
            #START
            #NEXTSONG First,,Genre,a.ogg,1000,0,3,7
            ]#BARLINEON
            #DELAY 1.25
            1708,
            #NEXTSONG Second,,Genre,b.ogg,900,0,2,5
            #BPMCHANGE 170
            2708,
            #END
            """);
        library.WriteBytes("Set/a.ogg", [1]);
        library.WriteBytes("Set/b.ogg", [2]);
        var provider = new TjaCatalogProvider(library.Path)
            { MetadataCache = new CatalogMetadataCache(Path.Combine(library.Path, "metadata.db")) };
        await provider.ScanAsync(null, default);
        var scan = await provider.ScanAsync(null, default);
        Assert.Empty(scan.Categories);
        var songs = scan.Songs.OrderBy(song => song.Dan!.Index).ToArray();
        Assert.Equal(["First", "Second"], songs.Select(song => song.Title.Primary));
        Assert.Equal([("soul_gauge", 90, 100), ("bads", 8, 4)], songs[0].Dan!.Exams.Select(exam => (exam.Type, exam.Red.Single(), exam.Gold.Single())));
        for (var i = 0; i < songs.Length; i++)
        {
            using var audio = await provider.OpenReadAsync(songs[i].AudioAsset!);
            Assert.Equal(i + 1, audio.ReadByte());
            var chart = Assert.Single(songs[i].Charts);
            Assert.True(provider.UploadBlocked(chart.ChartAsset));
            Assert.Equal(i == 0 ? TaikoCourse.Oni : TaikoCourse.Hard, chart.Course);
            var playable = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);
            Assert.Equal(i == 0 ? 5 : 12, Assert.Single(playable.LongNotes).RequiredHits);
            Assert.Equal(i == 0 ? 1.25 : 0, Assert.Single(playable.HitObjects).StartTime.TotalSeconds);
        }
    }

    [Fact]
    public async Task DanExamsAfterNextSongCountForThatSongAlone()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("dan.tja", """
            TITLE:Trial
            BPM:120
            COURSE:Dan
            BALLOON:5,12
            EXAM1:g,99,100,m
            EXAM4:r,50,60,m
            #START
            #NEXTSONG First,,Genre,a.ogg,1000,0,3,7
            EXAM4:r,89,97,m
            1708,
            #NEXTSONG Second,,Genre,b.ogg,900,0,2,5
            2708,
            EXAM4:r,10,11,m
            EXAM5:jb,3,1,l
            #END
            """);
        var provider = new TjaCatalogProvider(library.Path);
        var songs = (await provider.ScanAsync(null, default)).Songs.OrderBy(song => song.Dan!.Index).ToArray();
        Assert.Equal(["soul_gauge 99 100", "rolls 89,10 97,11", "bads 0,3 0,1"], songs[0].Dan!.Exams
            .Select(exam => $"{exam.Type} {string.Join(',', exam.Red)} {string.Join(',', exam.Gold)}"));
        // The digits in an exam line are no balloons.
        var hits = new List<int?>();
        foreach (var song in songs)
            hits.Add(Assert.Single((await provider.LoadChartAsync(song.Charts[0].Key, song.Charts[0].ChartAsset)).LongNotes).RequiredHits);
        Assert.Equal([5, 12], hits);
    }

    [Theory]
    [InlineData("unknown,1,2,m", "A,,Genre,a.ogg,100,0,3,7")]
    [InlineData("g,90,100,m", "Incomplete")]
    public async Task InvalidDanDoesNotHideOrdinaryCharts(string exam, string next)
    {
        using var library = new TemporaryLibrary();
        library.WriteText("bad.tja", $"TITLE:X\nBPM:120\nCOURSE:6\nEXAM1:{exam}\n#START\n#NEXTSONG {next}\n1,\n#END");
        library.WriteText("good.tja", "TITLE:Y\nBPM:120\nCOURSE:Oni\n#START\n1,\n#END");
        var scan = await new TjaCatalogProvider(library.Path).ScanAsync(null, default);
        Assert.Equal("Y", Assert.Single(scan.Songs).Title.Primary);
        Assert.Contains(scan.Diagnostics, diagnostic => diagnostic.Code == "TJA_FILE_INVALID");
    }

    [Fact]
    public async Task PersistentMetadataPreservesChartLoadingAndInvalidatesEditsAndAudioRemoval()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Mine/song.tja", "title:First\nbpm:120\nwave:song.wav\nCOURSE:Oni\nLEVEL:8\n#START\n1000,\n#END\n");
        library.WriteBytes("Mine/song.wav", [0]);
        library.WriteText("Mine/box.def", "#TITLE:My songs\n");
        var database = Path.Combine(library.Path, "metadata.db");
        TjaCatalogProvider provider() => new(library.Path) { MetadataCache = new CatalogMetadataCache(database) };
        await provider().ScanAsync(null, default);
        var warm = provider();
        var result = await warm.ScanAsync(null, default);
        var song = Assert.Single(result.Songs);
        Assert.Equal("First", song.Title.Primary);
        Assert.NotNull(song.AudioAsset);
        Assert.Equal("My songs", Assert.Single(result.Categories).Name);
        var chart = Assert.Single(song.Charts);
        Assert.Single((await warm.LoadChartAsync(chart.Key, chart.ChartAsset)).HitObjects);
        library.WriteText("Mine/song.tja", "TITLE:Edited song\nBPM:120\nCOURSE:Easy\n#START\n1100,\n#END\n");
        library.WriteText("Mine/box.def", "#TITLE:Renamed folder\n");
        File.Delete(Path.Combine(library.Path, "Mine", "song.wav"));
        var edited = await provider().ScanAsync(null, default);
        Assert.Equal("Edited song", Assert.Single(edited.Songs).Title.Primary);
        Assert.Null(edited.Songs[0].AudioAsset);
        Assert.Equal("Renamed folder", Assert.Single(edited.Categories).Name);
        Assert.Equal(TaikoCourse.Easy, Assert.Single(edited.Songs[0].Charts).Course);
    }

    [Fact]
    public async Task DecimalAndPlusLevelsKeepTheirWholeStars()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("A/song.tja", "TITLE:A\nBPM:120\nCOURSE:Hard\nLEVEL:9+\n#START\n1000,\n#END\n"
            + "COURSE:Oni\nLEVEL:10.7\n#START\n1000,\n#END\nCOURSE:Edit\nLEVEL:12.888\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var song = Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs);
        Assert.Equal([(TaikoCourse.Hard, 9), (TaikoCourse.Oni, 10), (TaikoCourse.Ura, 10)],
            song.Charts.OrderBy(static chart => chart.Course).Select(static chart => (chart.Course!.Value, chart.Level ?? 0)));
        var ura = song.Charts.Single(static chart => chart.Course == TaikoCourse.Ura);
        Assert.Equal(12, (await provider.LoadChartAsync(ura.Key, ura.ChartAsset)).Level);
    }

    [Fact]
    public async Task LyricsComeFromLyricCommandsOrTheLrcFileInChartTime()
    {
        using var library = new TemporaryLibrary();
        // 120 BPM: a measure is 2 s. #LYRIC at the second measure; "\n" breaks the line; an empty one clears.
        library.WriteText("A/song.tja", "TITLE:A\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#LYRIC first\\nsecond\n1000,\n#LYRIC\n1000,\n#END\n");
        // OFFSET -1: chart time = audio time - 1 s; [offset:500] moves the lines half a second sooner.
        library.WriteText("B/song.tja", "TITLE:B\nBPM:120\nOFFSET:-1\nLYRICS:song.lrc\nCOURSE:Oni\n#START\n1000,\n#END\n");
        library.WriteText("B/song.lrc", "[ar:someone]\n[offset:500]\n[00:03.50][00:05.00]chorus\nno time here\n[00:04.00]verse\n");
        // C: lyrics in the Ura course only; the Oni chart shows them too.
        library.WriteText("C/song.tja", "TITLE:C\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\nCOURSE:Edit\n#START\n#LYRIC only here\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var songs = (await provider.ScanAsync(null, CancellationToken.None)).Songs.OrderBy(static song => song.Title.Primary).ToArray();
        async Task<ChartLyric[]> lyrics(int song)
        {
            var chart = Assert.Single(songs[song].Charts);
            return [.. (await provider.LoadChartAsync(chart.Key, chart.ChartAsset)).Lyrics];
        }

        Assert.Equal([new(TimeSpan.FromSeconds(2), "first\nsecond"), new(TimeSpan.FromSeconds(4), "")], await lyrics(0));
        Assert.Equal([new(TimeSpan.FromSeconds(2), "chorus"), new(TimeSpan.FromSeconds(2.5), "verse"), new(TimeSpan.FromSeconds(3.5), "chorus")],
            await lyrics(1));
        foreach (var chart in songs[2].Charts)
            Assert.Equal([new(TimeSpan.Zero, "only here")], [.. (await provider.LoadChartAsync(chart.Key, chart.ChartAsset)).Lyrics]);
    }

    [Fact]
    public async Task FolderPrivacyIsCheckedFreshForEveryChartWithoutChangingChartContent()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Drafts/Nested/song.tja", "TITLE:Draft\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var chart = Assert.Single(Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs).Charts);
        var before = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);
        Assert.False(provider.UploadBlocked(chart.ChartAsset));
        library.WriteText("Drafts/donotupload", "");
        Assert.True(provider.UploadBlocked(chart.ChartAsset));
        var after = await provider.LoadChartAsync(chart.Key, chart.ChartAsset);
        Assert.Equal(ChartHash.Compute(before, TaikoCourse.Oni), ChartHash.Compute(after, TaikoCourse.Oni));
        File.Delete(Path.Combine(library.Path, "Drafts", "donotupload"));
        Assert.False(provider.UploadBlocked(chart.ChartAsset));
    }

    [Fact]
    public async Task ASelectedFileCanBeReinspectedAfterSavingWithoutScanningTheRestOfTheLibrary()
    {
        using var library = new TemporaryLibrary();
        const string first = "TITLE:Authoring\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n";
        library.WriteText("Authoring.tja", first);
        library.WriteText("Other.tja", "TITLE:Other\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");
        var path = Path.Combine(library.Path, "Authoring.tja");
        var provider = new TjaCatalogProvider(library.Path);
        var song = Assert.Single((await provider.InspectFileAsync(path)).Songs);
        var chart = Assert.Single(song.Charts);
        Assert.Single((await provider.LoadChartAsync(chart.Key, chart.ChartAsset)).HitObjects);
        Assert.Equal(path, provider.ChartPath(chart.ChartAsset));
        library.WriteText("Authoring.tja", first.Replace("1000,", "1100,", StringComparison.Ordinal)
            + "COURSE:Easy\n#START\n1000,\n#END\n");
        await Assert.ThrowsAsync<InvalidDataException>(async () => await provider.LoadChartAsync(chart.Key, chart.ChartAsset));
        var updated = Assert.Single((await provider.InspectFileAsync(path)).Songs);
        Assert.Equal(2, updated.Charts.Length);
        var oni = Assert.Single(updated.Charts, c => c.Course == TaikoCourse.Oni);
        Assert.Equal(2, (await provider.LoadChartAsync(oni.Key, oni.ChartAsset)).HitObjects.Length);
    }

    [Fact]
    public async Task BoxDefNamesAndColoursItsFolder()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Mine/box.def", "\uFEFF#TITLE:My Songs\n#GENRE:Custom\n#BACKCOLOR:#8ED41E\n#FORECOLOR:#3c6800\n#BOXEXPLANATION1:First line\n#SPINEIMAGE:art\\spine.png\n#BOXIMAGE:missing.png\n");
        library.WriteBytes("Mine/art/spine.png", [1]);
        library.WriteText("Mine/song.tja", "TITLE:Song\nBPM:120\nCOURSE:Oni\nLEVEL:8\n#START\n1000,\n#END\n");

        var category = Assert.Single((await new TjaCatalogProvider(library.Path).ScanAsync(null, CancellationToken.None)).Categories);

        Assert.Equal("My Songs", category.Name);
        Assert.Equal("Custom", category.Genre);
        Assert.Equal(0x8ED41Eu, category.Colour);
        Assert.Equal(0x3C6800u, category.OutlineColour);
        Assert.Equal("First line", Assert.Single(category.Description));
        Assert.Equal(Path.Combine(library.Path, "Mine", "art", "spine.png"), category.SpineImage);
        Assert.Null(category.BoxImage);
    }

    [Fact]
    public async Task ScenePresetHeaderListsTheRequestedBackgrounds()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Game/song.tja", "TITLE:Song\nSCENEPRESET: IMAS_SIDEM ,A3\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");

        var song = Assert.Single((await new TjaCatalogProvider(library.Path).ScanAsync(null, CancellationToken.None)).Songs);

        Assert.Equal(["IMAS_SIDEM", "A3"], song.ScenePresets.ToArray());
    }

    [Fact]
    public async Task FolderLibraryPublishesMetadataCoursesAndReadableAudio()
    {
        using var library = new TemporaryLibrary();
        library.WriteBytes("Pop/audio/song.ogg", [1, 2, 3, 4]);
        library.WriteText(
            "Pop/song.tja",
            """
            TITLE:Synthetic title
            TITLEJA:合成曲
            TITLEEN:Synthetic Song
            SUBTITLE:--Fixture subtitle
            ARTIST:Fixture Artist
            BPM:120
            WAVE:audio\song.ogg
            DEMOSTART:12.5
            COURSE:Easy
            LEVEL:2
            #START
            1000,
            #END
            COURSE:Oni
            LEVEL:8
            #START
            1000,
            #END
            """);
        var provider = new TjaCatalogProvider(library.Path);

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        var song = Assert.Single(contribution.Songs);
        Assert.Equal("合成曲", song.Title.Primary);
        Assert.Equal("Synthetic Song", song.Title.English);
        Assert.Equal("Fixture subtitle", song.Subtitle);
        Assert.Equal("Fixture Artist", song.Artist);
        Assert.Equal(TimeSpan.FromSeconds(12.5), song.PreviewStart);
        Assert.Collection(
            song.Charts,
            chart =>
            {
                Assert.Equal(TaikoCourse.Easy, chart.Course);
                Assert.Equal(2, chart.Level);
            },
            chart =>
            {
                Assert.Equal(TaikoCourse.Oni, chart.Course);
                Assert.Equal(8, chart.Level);
            });
        var category = Assert.Single(contribution.Categories);
        Assert.Equal("Pop", category.Name);
        Assert.Equal(song.Key, Assert.Single(category.Songs));
        Assert.DoesNotContain("song.ogg", song.AudioAsset!.StableId, StringComparison.Ordinal);

        await using var audio = await provider.OpenReadAsync(song.AudioAsset);
        using var memory = new MemoryStream();
        await audio.CopyToAsync(memory);
        Assert.Equal([1, 2, 3, 4], memory.ToArray());
    }

    [Fact]
    public async Task ShiftJisAndUppercaseExtensionAreSupported()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var library = new TemporaryLibrary();
        var text = "TITLE:テスト曲\nGENRE:ゲームミュージック\nBPM:120\nCOURSE:3\nLEVEL:7\n#START\n1000,\n#END\n";
        library.WriteBytes("song.TJA", Encoding.GetEncoding(932).GetBytes(text));
        var provider = new TjaCatalogProvider(library.Path);

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        Assert.Equal("テスト曲", Assert.Single(contribution.Songs).Title.Primary);
        Assert.Equal("ゲームミュージック", Assert.Single(contribution.Categories).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Utf16ByteOrdersAreSupported(bool bigEndian)
    {
        using var library = new TemporaryLibrary();
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true, throwOnInvalidBytes: true);
        var text = "TITLE:UTF-16 song\nBPM:120\nCOURSE:Easy\nLEVEL:1\n#START\n1000,\n#END\n";
        library.WriteBytes("song.tja", [.. encoding.GetPreamble(), .. encoding.GetBytes(text)]);
        var provider = new TjaCatalogProvider(library.Path);

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        Assert.Equal("UTF-16 song", Assert.Single(contribution.Songs).Title.Primary);
    }

    [Fact]
    public async Task PlayerAliasesLevelsAndNegativePreviewAreNormalized()
    {
        using var library = new TemporaryLibrary();
        library.WriteText(
            "Duet/song.tja",
            "TITLE:Duet\nBPM:120\nDEMOSTART:-2\nCOURSE:Oni\nLEVEL:99\n#START 1P\n1000,\n#END\n#START 2P\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        var song = Assert.Single(contribution.Songs);
        Assert.Equal(TimeSpan.Zero, song.PreviewStart);
        Assert.Collection(
            song.Charts,
            chart =>
            {
                Assert.Equal("Oni (P1)", chart.DifficultyName);
                Assert.Equal(10, chart.Level);
            },
            chart => Assert.Equal("Oni (P2)", chart.DifficultyName));
    }

    [Fact]
    public async Task DifficultyFilesSharingAudioBecomeOneBrowserSong()
    {
        using var library = new TemporaryLibrary();
        library.WriteBytes("Anime/Grouped/audio.ogg", [1, 2, 3]);
        library.WriteText(
            "Anime/Grouped/easy.tja",
            "TITLE:Grouped song\nBPM:120\nWAVE:audio.ogg\nCOURSE:Easy\nLEVEL:2\n#START\n1000,\n#END\n");
        library.WriteText(
            "Anime/Grouped/oni.tja",
            "TITLE:Grouped song\nBPM:120\nWAVE:audio.ogg\nCOURSE:Oni\nLEVEL:8\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        var song = Assert.Single(contribution.Songs);
        Assert.Equal("Grouped song", song.Title.Primary);
        Assert.Equal([TaikoCourse.Easy, TaikoCourse.Oni], song.Charts.Select(static chart => chart.Course));
        Assert.Equal(song.Key, Assert.Single(Assert.Single(contribution.Categories).Songs));
    }

    [Fact]
    public async Task BadFilesAndMissingAudioDoNotDiscardHealthySongs()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Good/healthy.tja", "TITLE:Healthy\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");
        library.WriteText("Bad/no-chart.tja", "TITLE:No chart\nBPM:120\nWAVE:missing.ogg\n");
        library.WriteText("Bad/no-course.tja", "TITLE:No course\nBPM:120\n#START\n1000,\n#END\n");
        library.WriteText("Bad/zero-bpm.tja", "TITLE:Zero BPM\nBPM:0\nCOURSE:Oni\n#START\n1000,\n#END\n");
        library.WriteBytes("Bad/oversized.tja", new byte[65]);
        var provider = new TjaCatalogProvider(
            library.Path,
            options: new TjaProviderOptions { MaximumChartBytes = 64 });

        var contribution = await provider.ScanAsync(null, CancellationToken.None);

        Assert.Equal("Healthy", Assert.Single(contribution.Songs).Title.Primary);
        Assert.Contains(contribution.Diagnostics, diagnostic => diagnostic.Code == "TJA_AUDIO_UNSPECIFIED");
        Assert.Contains(contribution.Diagnostics, diagnostic => diagnostic.Code == "TJA_NO_SUPPORTED_CHARTS");
        Assert.Contains(contribution.Diagnostics, diagnostic => diagnostic.Code == "TJA_FILE_INVALID" && diagnostic.Message.Contains("zero-bpm"));
        Assert.Contains(contribution.Diagnostics, diagnostic => diagnostic.Code == "TJA_FILE_TOO_LARGE");
    }

    [Fact]
    public async Task HiddenFoldersAreNotPartOfTheLibrary()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("Pop/song.tja", "TITLE:Song\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");
        library.WriteText(".cache/tool/generated.tja", "TITLE:Generated\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");

        var contribution = await new TjaCatalogProvider(library.Path).ScanAsync(null, CancellationToken.None);

        Assert.Equal("Song", Assert.Single(contribution.Songs).Title.Primary);
        Assert.Equal("Pop", Assert.Single(contribution.Categories).Name);
    }

    [Fact]
    public async Task MovingLibraryDoesNotChangeStableIdentities()
    {
        using var first = new TemporaryLibrary();
        using var second = new TemporaryLibrary();
        const string chart = "TITLE:Movable\nBPM:120\nWAVE:song.ogg\nCOURSE:Hard\nLEVEL:5\n#START\n1000,\n#END\n";
        foreach (var library in new[] { first, second })
        {
            library.WriteText("Genre/chart.tja", chart);
            library.WriteBytes("Genre/song.ogg", [9, 8, 7]);
        }
        var id = new CatalogProviderId("portable-tja");

        var firstContribution = await new TjaCatalogProvider(first.Path, id).ScanAsync(null, CancellationToken.None);
        var secondContribution = await new TjaCatalogProvider(second.Path, id).ScanAsync(null, CancellationToken.None);

        var firstSong = Assert.Single(firstContribution.Songs);
        var secondSong = Assert.Single(secondContribution.Songs);
        Assert.Equal(firstSong.Key, secondSong.Key);
        Assert.Equal(Assert.Single(firstSong.Charts).Key, Assert.Single(secondSong.Charts).Key);
        Assert.Equal(firstSong.AudioAsset, secondSong.AudioAsset);
        Assert.Equal(Assert.Single(firstContribution.Categories).Key, Assert.Single(secondContribution.Categories).Key);
    }

    [Fact]
    public async Task ResolverRejectsForeignAndEscapingAssetKeys()
    {
        using var library = new TemporaryLibrary();
        var provider = new TjaCatalogProvider(library.Path);
        var encodedEscape = Convert.ToBase64String(Encoding.UTF8.GetBytes("../outside.ogg"))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await provider.OpenReadAsync(new CatalogAssetKey(new CatalogProviderId("foreign"), "relative:eA")));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await provider.OpenReadAsync(new CatalogAssetKey(provider.Id, $"relative:{encodedEscape}")));
    }

    [Fact]
    public async Task ConcreteProviderPublishesThroughGlobalCatalog()
    {
        using var library = new TemporaryLibrary();
        library.WriteText(
            "Game/song.tja",
            "TITLE:Catalog song\nBPM:120\nCOURSE:Normal\nLEVEL:4\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        using var catalog = new GlobalSongCatalog([provider]);

        var snapshot = await catalog.RefreshAsync();

        Assert.Equal(1, snapshot.Revision);
        Assert.Equal("Catalog song", Assert.Single(snapshot.Songs).Value.Title.Primary);
        Assert.True(Assert.Single(snapshot.Providers).Succeeded);
        Assert.Equal("Game", Assert.Single(snapshot.Categories).Name);
    }

    [Fact]
    public async Task PlayableChartLoadsTheSelectedSectionWithAbsoluteTimelineEvents()
    {
        using var library = new TemporaryLibrary();
        library.WriteText(
            "Game/timeline.tja",
            """
            TITLE:Timeline
            BPM:120
            OFFSET:-0.25
            COURSE:Easy
            LEVEL:2
            #START
            1000,
            #END
            COURSE:Oni
            LEVEL:8
            #START
            3000,
            #BPMCHANGE 240
            #MEASURE 3/4
            #SCROLL 2
            #GOGOSTART
            0100,
            #DELAY 0.5
            #BARLINEOFF
            0010,
            #END
            """);
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var descriptor = Assert.Single(contribution.Songs).Charts.Single(chart => chart.Course == TaikoCourse.Oni);

        var chart = await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset);

        Assert.Equal(TimeSpan.FromSeconds(-0.25), chart.AuthoredOffset);
        Assert.Equal(TimeSpan.FromSeconds(4), chart.Duration);
        Assert.Collection(
            chart.HitObjects,
            note =>
            {
                Assert.Equal(TimeSpan.Zero, note.StartTime);
                Assert.Equal(PlayableNoteKind.BigDon, note.Kind);
                Assert.True(note.IsStrong);
            },
            note =>
            {
                Assert.Equal(TimeSpan.FromSeconds(2.1875), note.StartTime);
                Assert.Equal(PlayableNoteKind.Don, note.Kind);
            },
            note =>
            {
                Assert.Equal(TimeSpan.FromSeconds(3.625), note.StartTime);
                Assert.Equal(PlayableNoteKind.Don, note.Kind);
            });
        Assert.Collection(
            chart.TimingPoints,
            point => Assert.Equal((TimeSpan.Zero, 120d, 4, 4),
                (point.Time, point.BeatsPerMinute, point.BeatsPerMeasure, point.BeatUnit)),
            point => Assert.Equal((TimeSpan.FromSeconds(2), 240d, 3, 4),
                (point.Time, point.BeatsPerMinute, point.BeatsPerMeasure, point.BeatUnit)));
        Assert.Collection(
            chart.ScrollPoints,
            point => Assert.Equal((TimeSpan.Zero, 1d), (point.Time, point.Multiplier)),
            point => Assert.Equal((TimeSpan.FromSeconds(2), 2d), (point.Time, point.Multiplier)));
        Assert.Collection(
            chart.EffectPoints,
            point => Assert.Equal((TimeSpan.Zero, false), (point.Time, point.IsGoGo)),
            point => Assert.Equal((TimeSpan.FromSeconds(2), true), (point.Time, point.IsGoGo)));
        Assert.Collection(
            chart.BarLines,
            line => Assert.Equal((TimeSpan.Zero, true), (line.Time, line.IsVisible)),
            line => Assert.Equal((TimeSpan.FromSeconds(2), true), (line.Time, line.IsVisible)),
            line => Assert.Equal((TimeSpan.FromSeconds(3.25), false), (line.Time, line.IsVisible)));

        await using var stream = await provider.OpenReadAsync(descriptor.ChartAsset);
        Assert.True(stream.Length > 0);
    }

    [Fact]
    public async Task PlayableChartRejectsAFileChangedAfterCatalogScan()
    {
        using var library = new TemporaryLibrary();
        const string path = "Game/song.tja";
        library.WriteText(path, "TITLE:Song\nBPM:120\nCOURSE:Oni\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var descriptor = Assert.Single(Assert.Single(contribution.Songs).Charts);
        library.WriteText(path, "TITLE:Changed\nBPM:120\nCOURSE:Oni\n#START\n2000,\n#END\n");

        var exception = await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset));

        Assert.Contains("rescan", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlayableChartRetainsLongNotesWithoutChangingTapTiming()
    {
        using var library = new TemporaryLibrary();
        library.WriteText(
            "Game/song.tja",
            "TITLE:Roll\nBPM:120\nCOURSE:Oni\n#START\n1508,\n2639,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var descriptor = Assert.Single(Assert.Single(contribution.Songs).Charts);

        var chart = await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset);

        Assert.Equal(TimeSpan.FromSeconds(4), chart.Duration);
        Assert.Equal(3, chart.LongNotes.Length);
        Assert.Equal(TimeSpan.FromSeconds(0.5), chart.LongNotes[0].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(1.5), chart.LongNotes[0].EndTime);
        Assert.Equal(PlayableLongNoteKind.BigRoll, chart.LongNotes[1].Kind);
        Assert.Equal(TimeSpan.FromSeconds(4), chart.LongNotes[2].EndTime);
        Assert.Collection(
            chart.HitObjects,
            note => Assert.Equal((TimeSpan.Zero, PlayableNoteKind.Don), (note.StartTime, note.Kind)),
            note => Assert.Equal((TimeSpan.FromSeconds(2), PlayableNoteKind.Ka), (note.StartTime, note.Kind)),
            note => Assert.Equal((TimeSpan.FromSeconds(3), PlayableNoteKind.BigDon), (note.StartTime, note.Kind)));
    }

    [Fact]
    public async Task PlayableChartRetainsCourseScoreHeaders()
    {
        var chart = await loadSynthetic("1000,", "SCOREINIT:1200,1600\nSCOREDIFF:240\n");
        Assert.Equal(1200, chart.ScoreInit);
        Assert.Equal(240, chart.ScoreDiff);
    }

    [Fact]
    public async Task ScoreHeadersDoNotLeakBetweenCourses()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("synthetic.tja", "TITLE:Synthetic\nBPM:120\nCOURSE:Easy\nSCOREINIT:900\nSCOREDIFF:90\n#START\n1000,\n#END\nCOURSE:Oni\n#START\n1000,\n#END\n");
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var charts = Assert.Single(contribution.Songs).Charts;
        var easy = await provider.LoadChartAsync(charts[0].Key, charts[0].ChartAsset);
        var oni = await provider.LoadChartAsync(charts[1].Key, charts[1].ChartAsset);
        Assert.Equal(900, easy.ScoreInit);
        Assert.Equal(90, easy.ScoreDiff);
        Assert.Null(oni.ScoreInit);
        Assert.Null(oni.ScoreDiff);
    }

    [Fact]
    public async Task CommandsWithinMeasuresPreserveSubdivisionsAndTheirExactPositions()
    {
        var chart = await loadSynthetic("10\n#BPMCHANGE 240\n#SCROLL 2\n#GOGOSTART\n1\n#DELAY 0.25\n2,\n#SECTION\n#LEVELHOLD\n#SENOTECHANGE 1\n#LYRIC synthetic\n1,");
        Assert.Equal([0d, 1d, 1.5d, 1.75d], chart.HitObjects.Select(n => n.StartTime.TotalSeconds));
        Assert.Equal(2.75, chart.Duration.TotalSeconds);
        Assert.Equal(TimeSpan.FromSeconds(1), chart.TimingPoints[1].Time);
        Assert.Equal(TimeSpan.FromSeconds(1), chart.ScrollPoints[1].Time);
        Assert.True(chart.EffectPoints[1].IsGoGo);
        Assert.Equal(TimeSpan.FromSeconds(1.75), chart.BarLines[1].Time);
    }

    [Fact]
    public async Task GimmickScrollAndJudgeMovesLoad()
    {
        // 120 BPM: a measure is 2 s. Complex scroll in every spelling; the first #JPOSSCROLL (4 s, direction 0:
        // the way notes travel) is cut short by the next one a measure later, halfway.
        var chart = await loadSynthetic(
            "#SCROLL -1\n1,\n#SCROLL 1+1i\n#JPOSSCROLL 4 100 0\n1,\n#SCROLL -i\n#JPOSSCROLL 0.5 0-100i 1\n1,\n#SCROLL 2.5e-1-4i\n1,");
        Assert.Equal([(-1d, 0d), (1d, 1d), (0d, -1d), (0.25d, -4d)],
            chart.ScrollPoints.Select(point => (point.Multiplier, point.Imaginary)));
        Assert.Equal([new ChartJudgeMove(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), -50, 0),
            new ChartJudgeMove(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(0.5), 0, -100)], chart.Effects.JudgeMoves.AsEnumerable());
        Assert.Equal((-25d, 0d), chart.Effects.JudgeOffsetAt(TimeSpan.FromSeconds(3)));
        Assert.Equal((-50d, -100d), chart.Effects.JudgeOffsetAt(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task DirectionSuddenAndNoteTextShapeTheScrollAndLabels()
    {
        var chart = await loadSynthetic("#SCROLL 2\n#DIRECTION 3\n1,\n#SUDDEN 1.5 0.5\n#SENOTECHANGE 3\n12,\n#DIRECTION 5\n#SCROLL 1+2i\n1,");
        Assert.Equal([(2d, -2d), (2d, -2d), (-1d, 2d)], chart.ScrollPoints.Select(point => (point.Multiplier, point.Imaginary)));
        Assert.Equal(TimeSpan.FromSeconds(1.5), chart.ScrollPoints[1].Show);
        Assert.Equal(TimeSpan.FromSeconds(0.5), chart.ScrollPoints[1].Wait);
        Assert.Null(chart.ScrollPoints[0].Show);
        Assert.Equal([null, "ko", null, null], chart.HitObjects.Select(note => note.Text));
    }

    [Fact]
    public async Task BeatScrollModesCountBeatsThatADelayStops()
    {
        // 120 BPM: a measure is 2 s and 4 beats. #DELAY 1 stops the count for a second, then 240 BPM counts 4 a second.
        var chart = await loadSynthetic("1,\n#DELAY 1\n#BPMCHANGE 240\n#SCROLL 2\n1,\n#BMSCROLL\n1,\n#NMSCROLL\n1,", "#HBSCROLL\n");
        Assert.Equal([(true, 1d), (true, 2d), (true, 1d), (false, 2d)], chart.ScrollPoints.Select(point => (point.ByBeat, point.Multiplier)));
        Assert.Equal(2, chart.Effects.BeatAt(TimeSpan.FromSeconds(1)));
        Assert.Equal(4, chart.Effects.BeatAt(TimeSpan.FromSeconds(2.5)));
        Assert.Equal(6, chart.Effects.BeatAt(TimeSpan.FromSeconds(3.5)));
        Assert.Equal(TimeSpan.FromSeconds(3.5), chart.Effects.TimeAtBeat(6));
    }

    [Fact]
    public async Task AModchartFileBesideTheChartEasesAlongItsBeats()
    {
        // A course replaces the wildcard track; unknown targets and easings skip their entries.
        var chart = await loadSynthetic("1,\n#DELAY 1\n1,", modchart: """
            { "wddmod": 1, // comments are allowed
              "courses": {
                "*": { "tracks": { "don.scale": [{ "beat": 0, "value": 9 }],
                                      "clouds.x": [{ "beat": 0, "value": 1 }] } },
                "oni": { "tracks": {
                    "don.scale": [{ "beat": 0, "value": 1 }, { "beat": 4, "value": 2, "ease": "outQuad" },
                                  { "beat": 6, "value": 0 }, { "beat": 8, "value": 3, "ease": "wobble" }],
                    "notes.drunk": [{ "beat": 1, "value": 1 }] } },
                "easy": { "tracks": { "camera.x": [{ "beat": 0, "value": 9 }] } } } }
            """);
        var scale = chart.Effects.Mods.Where(change => change.Property == "scale").ToArray();
        Assert.Equal(3, scale.Length);
        Assert.Equal((TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1)), (scale[2].Start, scale[2].Length));
        Assert.Equal(1.75, ChartMods.ValueAt(scale, TimeSpan.FromSeconds(1.5), 1), 9);
        Assert.Equal(1, ChartMods.ValueAt(scale, TimeSpan.FromSeconds(3.5), 1));
        Assert.Contains(chart.Effects.Mods, change => change.Target == "notes" && change.Value == 1);

        // A broken file is skipped: the chart plays plain.
        Assert.True((await loadSynthetic("1,", modchart: "{ not json")).Effects.IsEmpty);
        Assert.True((await loadSynthetic("1,", modchart: """{ "wddmod": 99 }""")).Effects.IsEmpty);
    }

    [Fact]
    public void APlayersModchartTimesItsBeatsAlongAnyChartsTempo()
    {
        // A chart with tempo points only (stock, osu!): 120 BPM, then 240 from 4 s (beat 8).
        var chart = new PlayableChart(new ChartKey(new SongKey(SongSourceKind.Stock, "song"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(10), [],
            [new ChartTimingPoint(TimeSpan.Zero, 120, 4, 4), new ChartTimingPoint(TimeSpan.FromSeconds(4), 240, 4, 4)],
            [new ChartScrollPoint(TimeSpan.Zero, 1)], [new ChartEffectPoint(TimeSpan.Zero, false)], []);
        // A player's own file for this one chart: keyframe tracks.
        var cues = ChartModFile.Read("""{ "wddmod": 1, "tracks": { "camera.rotation": [{ "beat": 6, "value": 0 }, { "beat": 10, "value": 90 }] } }"""u8,
            TaikoCourse.Oni);

        var change = ChartModFile.Apply(chart, cues).Effects.Mods[1];
        Assert.Equal((TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1.5)), (change.Start, change.Length)); // 1 s to beat 8, then 0.5 s
    }

    [Fact]
    public async Task OpenTaikoExtrasLoadWithoutTheirEffects()
    {
        // Camera/object commands, scroll modes and typos are skipped; ADLIB (F) and mines (C) are left out; a Kadon (G) is a big
        // note; a fuse roll (D) is a balloon.
        var chart = await loadSynthetic("#HBSCROLL\n#CAMZOOMSTART 1,2,linear\n#ADDOBJECT a,0,0,a.png\n#BARLIENOFF\n1FCG,\nD008,", "BALLOON:5\n");
        Assert.Equal([(PlayableNoteKind.Don, false), (PlayableNoteKind.BigDon, true)], chart.HitObjects.Select(note => (note.Kind, note.IsKadon)));
        var balloon = Assert.Single(chart.LongNotes);
        Assert.Equal((PlayableLongNoteKind.Balloon, 5), (balloon.Kind, balloon.RequiredHits));
        await Assert.ThrowsAsync<NotSupportedException>(() => loadSynthetic("#GAMETYPE Konga\n1,"));
    }

    [Fact]
    public async Task NegativeTempoAndMeasureKeepTheirPaceAndReverseTheScroll()
    {
        // YataiDON/OpenTaiko: -120 BPM over -4/4 lasts a 4/4 measure at 120. By time the notes come from the other
        // side; by beat (#HBSCROLL/#BMSCROLL) the count runs down, so the lane slides back.
        var chart = await loadSynthetic("#MEASURE -4/4\n#BPMCHANGE -120\n1,\n#MEASURE 4/4\n#BPMCHANGE 120\n1,\n"
            + "#HBSCROLL\n#MEASURE -4/4\n#BPMCHANGE -120\n1,\n#MEASURE 4/4\n#BPMCHANGE 120\n1,");
        Assert.Equal([0d, 2d, 4d, 6d], chart.HitObjects.Select(n => n.StartTime.TotalSeconds));
        Assert.Equal([(0d, -1d, false), (2d, 1d, false), (4d, 1d, true)], chart.ScrollPoints.Select(p => (p.Time.TotalSeconds, p.Multiplier, p.ByBeat)));
        Assert.Equal(-4, chart.Effects.BeatAt(TimeSpan.FromSeconds(2)));
        Assert.Equal(-4, chart.Effects.BeatAt(TimeSpan.FromSeconds(6)));
        Assert.Equal(0, chart.Effects.BeatAt(TimeSpan.FromSeconds(8)));
    }

    [Fact]
    public async Task CameraCommandsBecomeCameraChanges()
    {
        // 120 BPM: a measure is 2 s. A START sets its from value, then eases to its to value until its END.
        var chart = await loadSynthetic("#BORDERCOLOR 255,128,0\n#CAMZOOM 2\n#CAMROTATIONSTART 0,90,OUT,CUBIC\n1,\n#CAMROTATIONEND\n"
            + "#CAMHMOVESTART 10,-20\n1,\n#CAMRESET\n#CAMVSCALE oops\n1,");
        var mods = chart.Effects.Mods;
        Assert.All(mods, change => Assert.Equal("camera", change.Target));
        Assert.Equal(2, ChartMods.ValueAt([.. mods.Where(m => m.Property == "scale")], TimeSpan.FromSeconds(1), 1));
        var rotation = mods.Where(m => m.Property == "rotation").ToArray();
        Assert.Equal((TimeSpan.FromSeconds(2), ChartEase.OutCubic), (rotation[1].Length, rotation[1].Ease));
        Assert.Equal(90 * 0.875, ChartMods.ValueAt(rotation, TimeSpan.FromSeconds(1), 0), 9);
        // No #CAMHMOVEEND: the move ends at once; #CAMRESET puts every property back, a bad value is skipped.
        Assert.Equal(-20, ChartMods.ValueAt([.. mods.Where(m => m.Property == "x")], TimeSpan.FromSeconds(3), 0));
        Assert.Equal(1, ChartMods.ValueAt([.. mods.Where(m => m.Property == "scale")], TimeSpan.FromSeconds(5), 1));
        Assert.DoesNotContain(mods, m => m.Property == "scaley" && m.Value != 1);
        // #BORDERCOLOR outlives #CAMRESET.
        Assert.Equal(128, ChartMods.ValueAt([.. mods.Where(m => m.Property == "bordergreen")], TimeSpan.FromSeconds(5), 0));
    }

    [Fact]
    public async Task NegativeDelayOffsetsOneNoteAndKeepsEventsOrdered()
    {
        // Editors' per-note "time offset": #DELAY x before the note, #DELAY -x after it.
        var chart = await loadSynthetic("10\n#DELAY 0.1\n2\n#DELAY -0.1\n0,\n1\n#DELAY -1.5\n1,");
        Assert.Equal([0d, 1.1d, 1.5d, 2d], chart.HitObjects.Select(n => n.StartTime.TotalSeconds));
    }

    [Fact]
    public async Task DelayCheckSampleLoadsWithEveryNoteWhereItsCommentSays()
    {
        var sample = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(System.IO.Path.Combine(sample.FullName, "samples")))
            sample = sample.Parent!;
        var provider = new TjaCatalogProvider(System.IO.Path.Combine(sample.FullName, "samples", "delay-check"));
        var descriptor = Assert.Single(Assert.Single((await provider.ScanAsync(null, CancellationToken.None)).Songs).Charts);
        var chart = await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset);

        // Section n starts on bar line 4n - 2 s (from section 8 on, 4n s); section 2 leaves everything after it 16 ms late until section 3.
        double[] expected =
        [
            2, 2.5, 3, 3.5,
            6, 6.516, 7.016, 7.516,
            10.016, 10.5, 11, 11.5,
            14, 14.75, 15, 15.5,
            18, 18.25, 19, 19.5,
            21.75, 22, 23, 23.5,
            27, 27.5, 28, 28.5, // section 7 runs over two measures, so later sections start 2 s later
            40, 40.125, 40.25, 40.375, 40.5625, 40.6875, 40.8125, 40.9375, // 8 and 9 are long notes
            44, 44.5, 45, 45.5,
        ];
        Assert.Equal(expected, chart.HitObjects.Select(n => Math.Round(n.StartTime.TotalSeconds, 4)));
        Assert.Equal([(32d, 34d), (36d, 36.75d)], chart.LongNotes.Select(n => (n.StartTime.TotalSeconds, n.EndTime.TotalSeconds)));
        Assert.Equal(0.5, chart.ScrollPoints.Single(p => p.Time == TimeSpan.FromSeconds(44)).Multiplier);
    }

    [Fact]
    public async Task BranchesKeepEveryRouteTaggedAndTakeTimingFromNormal()
    {
        var chart = await loadSynthetic("#SECTION\n#BRANCHSTART p,50,80\n#N\n1,\n#E\n#BPMCHANGE 999\n2,\n#M\n#DELAY 10\n3,\n#BRANCHEND\n4,");
        Assert.Equal(new (PlayableNoteKind, ChartBranch?, double)[]
            {
                (PlayableNoteKind.Don, ChartBranch.Normal, 0), (PlayableNoteKind.Ka, ChartBranch.Expert, 0),
                (PlayableNoteKind.BigKa, null, 2), (PlayableNoteKind.BigDon, ChartBranch.Master, 10),
            },
            chart.HitObjects.Select(n => (n.Kind, n.Branch, n.StartTime.TotalSeconds)));
        Assert.Single(chart.TimingPoints);
        Assert.Equal(2, chart.BarLines.Length); // the normal route's measure and the one after
        Assert.Single(chart.Branching!.Checks);
    }

    [Fact]
    public async Task EachRouteKeepsItsOwnScrollAndTempoInsideItsBlock()
    {
        // 120 BPM: a measure takes 2 seconds, so the block runs from 2 s to 4 s.
        var chart = await loadSynthetic("#SECTION\n1,\n#BRANCHSTART p,50,80\n#N\n#SCROLL 4\n1,\n#E\n1,\n#M\n#SCROLL 0.5\n#BPMCHANGE 240\n1,1,\n#BRANCHEND\n#SCROLL 2\n1,");
        var inBlock = TimeSpan.FromSeconds(3);
        Assert.Equal(4, chart.ScrollAt(inBlock));
        Assert.Equal(4, chart.ScrollAt(inBlock, ChartBranch.Normal));
        Assert.Equal(1, chart.ScrollAt(inBlock, ChartBranch.Expert));
        Assert.Equal(0.5, chart.ScrollAt(inBlock, ChartBranch.Master));
        Assert.Equal(240, chart.BeatsPerMinuteAt(inBlock, ChartBranch.Master));
        Assert.Equal(chart.BeatsPerMinuteAt(inBlock), chart.BeatsPerMinuteAt(inBlock, ChartBranch.Expert));
        foreach (var route in Enum.GetValues<ChartBranch>())
        {
            Assert.Equal(1, chart.ScrollAt(TimeSpan.FromSeconds(1), route));
            Assert.Equal(2, chart.ScrollAt(TimeSpan.FromSeconds(5), route));
            Assert.Equal(chart.BeatsPerMinuteAt(TimeSpan.FromSeconds(5)), chart.BeatsPerMinuteAt(TimeSpan.FromSeconds(5), route));
        }
        // They only change how notes move: the chart's identity does not depend on them.
        Assert.Equal(ChartHash.Compute(chart, TaikoCourse.Oni), ChartHash.Compute(chart with
            { RouteControls = [.. chart.RouteControls.Select(static route => route with { Timing = [], Scroll = [] })] }, TaikoCourse.Oni));
    }

    [Fact]
    public async Task CommandsRightBeforeABranchAreEveryRoutes()
    {
        // 120 BPM, then 240 from 2.5 s: half a second late, a measure of the block takes a second.
        var chart = await loadSynthetic("1,\n#DELAY 0.5\n#BPMCHANGE 240\n#SCROLL 2\n#GOGOSTART\n#BARLINEOFF\n#BRANCHSTART p,50,80\n#N\n11,\n#E\n22,\n#M\n#SCROLL 3\n33,\n#BRANCHEND\n1,");
        Assert.Equal(TimeSpan.FromSeconds(2.5), Assert.Single(chart.Branching!.Checks).Start);
        foreach (var route in Enum.GetValues<ChartBranch>())
        {
            Assert.Equal([2.5, 3], chart.HitObjects.Where(note => note.Branch == route).Select(static note => note.StartTime.TotalSeconds));
            var inside = TimeSpan.FromSeconds(2.75);
            Assert.Equal(240, chart.BeatsPerMinuteAt(inside, route));
            Assert.Equal(route == ChartBranch.Master ? 3 : 2, chart.ScrollAt(inside, route));
            Assert.True(chart.IsGoGoAt(inside, route));
            Assert.Equal([true, false, false], chart.BarLinesOn(route).Select(static bar => bar.IsVisible));
        }
        // The same chart with the commands written in every route.
        const string commands = "#BPMCHANGE 240\n#SCROLL 2\n#GOGOSTART\n#BARLINEOFF\n";
        var spelled = await loadSynthetic($"1,\n#DELAY 0.5\n#BRANCHSTART p,50,80\n#N\n{commands}11,\n#E\n{commands}22,\n#M\n{commands}#SCROLL 3\n33,\n#BRANCHEND\n1,");
        Assert.Equal(ChartHash.Compute(spelled, TaikoCourse.Oni), ChartHash.Compute(chart, TaikoCourse.Oni));
    }

    [Fact]
    public async Task PercentConditionsBecomePointsOfTheMeasuresBeforeTheCheck()
    {
        // Judged at the bar line before the branch (2 s) over the four notes before it: 80 points at most.
        var chart = await loadSynthetic("1111,\n0,\n#BRANCHSTART p,50,100\n#N\n1,\n#E\n2,\n#M\n3,\n#BRANCHEND\n4,");
        var check = Assert.Single(chart.Branching!.Checks);
        Assert.Equal((TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), (check.Time, check.Start));
        Assert.Equal(new ChartBranchThreshold(40, 80), check.FromNormal);
        Assert.Equal(new ChartBranchThreshold(40, 80), check.FromMaster);
        Assert.Equal(0, chart.Branching.Points.Roll); // percent conditions only: rolls earn nothing
        Assert.Equal(20, chart.Branching.Points.Great);
    }

    [Fact]
    public async Task RollConditionsLevelHoldAndScoreConditions()
    {
        var chart = await loadSynthetic(
            "5008,\n#BRANCHSTART r,3,6\n#N\n1,\n#E\n#LEVELHOLD\n2,\n#M\n3,\n#BRANCHEND\n#BRANCHSTART s,1,2\n#N\n1,\n#E\n2,\n#M\n3,");
        var (rolls, held) = (chart.Branching!.Checks[0], chart.Branching.Checks[1]);
        Assert.Equal(new ChartBranchThreshold(3, 6), rolls.FromNormal);
        Assert.Equal(new ChartBranchThreshold(0, int.MaxValue), held.FromExpert); // #LEVELHOLD on expert stays there
        Assert.Equal(ChartBranchThreshold.Stay, held.FromNormal); // ponytail: score conditions keep the route
        Assert.Equal(ChartBranchPoints.Default, chart.Branching.Points); // roll and other conditions mixed: every weight
    }

    [Fact]
    public async Task ConsecutiveAndEmptyBranchesAndFallbackRoutesLoad()
    {
        var chart = await loadSynthetic("#BRANCHSTART p,0,0\n#BRANCHEND\n#BRANCHSTART p,50,80\n#N\n1,\n#E\n2,\n#BRANCHSTART p,-1,-1\n#M\n3,");
        // A route a block lacks plays the main route's notes: master copies normal, then normal and expert copy master.
        Assert.Equal(new (PlayableNoteKind, ChartBranch?)[]
            {
                (PlayableNoteKind.Don, ChartBranch.Normal), (PlayableNoteKind.Ka, ChartBranch.Expert), (PlayableNoteKind.Don, ChartBranch.Master),
                (PlayableNoteKind.BigDon, ChartBranch.Master), (PlayableNoteKind.BigDon, ChartBranch.Normal), (PlayableNoteKind.BigDon, ChartBranch.Expert),
            },
            chart.HitObjects.Select(n => (n.Kind, n.Branch)));
        Assert.Equal(TimeSpan.FromSeconds(4), chart.Duration);
        Assert.Equal(3, chart.Branching!.Checks.Length);
    }

    [Fact]
    public async Task EachRouteKeepsItsOwnGoGoAndBarLines()
    {
        // Measures of two seconds. Expert goes Go-Go at the route's start, Master halves its measures.
        var chart = await loadSynthetic("#BRANCHSTART p,50,80\n#N\n1,\n#E\n#GOGOSTART\n1,\n#GOGOEND\n#M\n#MEASURE 2/4\n1,\n1,\n#MEASURE 4/4\n#BRANCHEND\n1,");
        var (start, next) = (chart.Branching!.Checks[0].Start, chart.Branching.Checks[0].Start + TimeSpan.FromSeconds(2));
        Assert.False(chart.IsGoGoAt(start, ChartBranch.Normal));
        Assert.True(chart.IsGoGoAt(start, ChartBranch.Expert));
        Assert.False(chart.IsGoGoAt(next, ChartBranch.Expert));
        Assert.True(chart.RouteControls[(int)ChartBranch.Expert].Bars.IsEmpty);
        Assert.Equal([start, start + TimeSpan.FromSeconds(1), next],
            chart.BarLinesOn(ChartBranch.Master).Select(static bar => bar.Time));

        var bytes = ChartHash.Serialize(chart, TaikoCourse.Oni);
        var (stored, _) = ChartHash.Deserialize(bytes, SongSourceKind.Tja);
        Assert.Equal(bytes, ChartHash.Serialize(stored, TaikoCourse.Oni));
        Assert.True(stored.IsGoGoAt(start, ChartBranch.Expert));
        Assert.False(stored.IsGoGoAt(start, ChartBranch.Normal));
        Assert.Equal(chart.BarLinesOn(ChartBranch.Master).ToArray(), stored.BarLinesOn(ChartBranch.Master).ToArray());
    }

    [Fact]
    public async Task RoutesWithTheSameGoGoLeaveTheHashAlone()
    {
        var chart = await loadSynthetic("#BRANCHSTART p,50,80\n#N\n#GOGOSTART\n1,\n#E\n#GOGOSTART\n2,\n#M\n#GOGOSTART\n3,\n#BRANCHEND\n1,");
        Assert.All(chart.RouteControls, static route => Assert.True(route.Effects.IsEmpty));
        Assert.True(chart.IsGoGoAt(chart.Branching!.Checks[0].Start, ChartBranch.Master));
    }

    [Fact]
    public async Task LongNotesSpanMeasuresAndConsumeBalloonQuotas()
    {
        var chart = await loadSynthetic("50,\n08,\n7080,\n9090,\n6080,", "BALLOON:3,5\n");
        Assert.Empty(chart.HitObjects);
        Assert.Equal(4, chart.LongNotes.Length);
        Assert.Equal(TimeSpan.FromSeconds(3), chart.LongNotes[0].EndTime);
        Assert.Equal(3, chart.LongNotes[1].RequiredHits);
        Assert.Equal(5, chart.LongNotes[2].RequiredHits);
        Assert.Equal(TimeSpan.FromSeconds(7), chart.LongNotes[2].EndTime);
        Assert.Equal(PlayableLongNoteKind.BigRoll, chart.LongNotes[3].Kind);
    }

    [Theory]
    [InlineData("", new[] { 2, 3, 4, 5 })] // file order: expert, normal, master, after the block
    [InlineData("BALLOONNOR:8\n", new[] { 1, 8, 1, 2 })] // per-route lists; a route without one gets 1
    public async Task BranchBalloonsTakeTheirRoutesOrTheGlobalListInFileOrder(string branchHeader, int[] expectedHits)
    {
        var chart = await loadSynthetic("#BRANCHSTART p,50,80\n#E\n7080,\n#N\n7080,\n#M\n7080,\n#BRANCHEND\n7080,", "BALLOON:2,3,4,5\n" + branchHeader);
        Assert.Equal(expectedHits, chart.LongNotes.Select(n => n.RequiredHits));
        Assert.Equal(new ChartBranch?[] { ChartBranch.Expert, ChartBranch.Normal, ChartBranch.Master, null }, chart.LongNotes.Select(n => n.Branch));
        Assert.Equal(TimeSpan.FromSeconds(4), chart.Duration);
    }

    [Fact]
    public async Task PartnerNotesUseSinglePlayerBigNoteSemantics()
    {
        var chart = await loadSynthetic("ABab,");
        Assert.Equal(new[] { PlayableNoteKind.BigDon, PlayableNoteKind.BigKa,
            PlayableNoteKind.BigDon, PlayableNoteKind.BigKa }, chart.HitObjects.Select(n => n.Kind));
    }

    [Fact]
    public async Task EmptyMeasuresAndTrailingCommandsRetainDuration()
    {
        var chart = await loadSynthetic("#MEASURE 3/4\n,\n#DELAY 0.5\n#BARLINEOFF\n,\n#DELAY 0.25");
        Assert.Equal(TimeSpan.FromSeconds(3.75), chart.Duration);
        Assert.False(chart.BarLines[1].IsVisible);
    }

    [Theory]
    [InlineData("#NEXTSONG a,b,c,d.ogg,1,2\n1,", typeof(NotSupportedException))]
    [InlineData("H,", typeof(NotSupportedException))] // OpenTaiko Konga notes
    [InlineData("1", typeof(InvalidDataException))]
    [InlineData("#BPMCHANGE 0\n1,", typeof(InvalidDataException))]
    [InlineData("#MEASURE 0/4\n1,", typeof(InvalidDataException))]
    [InlineData("#DELAY -1\n1,", typeof(InvalidDataException))] // before chart start
    public async Task MalformedAndGimmickChartsStillReportAnExplicitFailure(string body, Type exception)
    {
        await Assert.ThrowsAsync(exception, async () => await loadSynthetic(body));
    }

    [Fact]
    public async Task LongNotesCountTowardsTheSafetyLimit()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("limit.tja", "TITLE:Limit\nBPM:120\nCOURSE:Oni\n#START\n50805080,\n#END");
        var provider = new TjaCatalogProvider(library.Path, options: new TjaProviderOptions { MaximumNotes = 1 });
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var descriptor = Assert.Single(Assert.Single(contribution.Songs).Charts);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset));
    }

    [Fact]
    public async Task ModchartDestinationIsResolvedByTheOwningProviderBesideTheChart()
    {
        using var library = new TemporaryLibrary();
        library.WriteText("nested/synthetic.tja", "TITLE:Synthetic\nBPM:120\nCOURSE:Oni\n#START\n1,\n#END");
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var chart = Assert.Single(Assert.Single(contribution.Songs).Charts);
        Assert.Equal(Path.Combine(library.Path, "nested", "synthetic.wddmod"), provider.ModchartPath(chart.ChartAsset));
        Assert.Throws<ArgumentException>(() => provider.ModchartPath(new(new("foreign"), chart.ChartAsset.StableId)));
    }

    [Fact]
    public async Task SeveralFoldersAreOneLibrary()
    {
        using var first = new TemporaryLibrary();
        using var second = new TemporaryLibrary();
        static string chart(string title, string notes = "1") =>
            $"TITLE:{title}\nBPM:120\nWAVE:song.ogg\nBGIMAGE:back.png\nCOURSE:Oni\n#START\n{notes},\n#END";
        static void write(TemporaryLibrary library, string folder, string text)
        {
            library.WriteText(folder + "/song.tja", text);
            library.WriteBytes(folder + "/song.ogg", [0]);
            library.WriteText(folder + "/back.png", text);
        }
        write(first, "Pop/Edited", chart("Edited"));
        write(first, "Pop/Shared", chart("Shared"));
        write(second, "Pop/Edited", chart("Edited, older", "2")); // at the same place: the first folder's stands
        write(second, "Best of/My copy", chart("Shared")); // the same file elsewhere: one song, in both folders
        write(second, "Pop/Mine", chart("Mine"));
        write(first, "Vocaloid/One", chart("One"));
        write(second, "03 Vocaloid/Two", chart("Two")); // another folder name, the same title: one folder, with the titled one's genre
        second.WriteText("03 Vocaloid/box.def", "#TITLE:Vocaloid\n#GENRE:VOCALOID\n");
        var merged = new MergedCatalogProvider([new TjaCatalogProvider(first.Path), new TjaCatalogProvider(second.Path)]) { Content = TjaCatalogProvider.Content };

        var contribution = await merged.ScanAsync(null, CancellationToken.None);

        Assert.Equal(["Edited", "Mine", "One", "Shared", "Two"], contribution.Songs.Select(static song => song.Title.Primary).Order());
        var titles = contribution.Songs.ToDictionary(static song => song.Key, static song => song.Title.Primary);
        Assert.Equal(["Best of: Shared", "Pop: Edited Shared Mine", "Vocaloid:VOCALOID One Two"], contribution.Categories.OrderBy(static category => category.Name)
            .Select(category => $"{category.Name}:{category.Genre} {string.Join(' ', category.Songs.Select(key => titles[key]))}"));
        foreach (var song in contribution.Songs)
        {
            Assert.Equal(song.Charts[0].Key, (await merged.LoadChartAsync(song.Charts[0].Key, song.Charts[0].ChartAsset)).Key);
            using var background = new StreamReader(await merged.OpenReadAsync(song.BackgroundAsset!));
            Assert.Contains($"TITLE:{song.Title.Primary}\n", await background.ReadToEndAsync());
        }
    }

    private static async Task<PlayableChart> loadSynthetic(string body, string headers = "", string? modchart = null)
    {
        using var library = new TemporaryLibrary();
        library.WriteText("synthetic.tja", "TITLE:Synthetic\nBPM:120\nCOURSE:Oni\n" + headers + "#START\n" + body + "\n#END");
        if (modchart is not null)
            library.WriteText("synthetic.wddmod", modchart);
        var provider = new TjaCatalogProvider(library.Path);
        var contribution = await provider.ScanAsync(null, CancellationToken.None);
        var descriptor = Assert.Single(Assert.Single(contribution.Songs).Charts);
        return await provider.LoadChartAsync(descriptor.Key, descriptor.ChartAsset);
    }

    private sealed class TemporaryLibrary : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("waddamburo-tja-");

        public string Path => _directory.FullName;

        public void WriteText(string relativePath, string content) =>
            WriteBytes(relativePath, new UTF8Encoding(false).GetBytes(content));

        public void WriteBytes(string relativePath, byte[] content)
        {
            var path = System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }

        public void Dispose() => _directory.Delete(recursive: true);
    }
}
