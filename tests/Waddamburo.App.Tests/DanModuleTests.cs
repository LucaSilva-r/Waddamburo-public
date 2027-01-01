using Waddamburo.Catalog;
using Waddamburo.Features;
using Waddamburo.Features.Dan;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Flow;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Tests;

public sealed class DanModuleTests
{
    private sealed class Fixed(params DanSeries[] series) : IDanCourseProvider
    {
        public IReadOnlyList<DanSeries> Saved => series;

        public Task<IReadOnlyList<DanSeries>> LoadAsync(DanLibrary library) => Task.FromResult<IReadOnlyList<DanSeries>>(series);
    }

    [Fact]
    public async Task ProvidersSeriesListInOrderWithTheirNames()
    {
        static DanSeries series(string id, string name) =>
            new(id, name, [new DanCourse(1, "5級", id + "-1", [], [new DanCourseSong("missing", 3, "?", 100, [])])]);
        var dan = new DanModule(new CreditState(), static () => null, static () => false);
        Assert.False(dan.Available);

        dan.Load(new DanLibrary(new GlobalSongCatalog([]).Current, new ChartHashes(null, static (_, _, _) => throw new InvalidDataException()),
                static (_, _, _) => throw new InvalidDataException()),
            new Fixed(series("green", "")), new Fixed(series(TjaDanCourses.Prefix + "mine", "My courses")));

        Assert.Equal([("green", "Green"), (TjaDanCourses.Prefix + "mine", "My courses")], dan.AllSeries);
        for (var tries = 0; !dan.Ready && tries < 100; tries++)
            await Task.Delay(10);
        Assert.True(dan.Ready);
        // A song the library lacks locks its course.
        Assert.False(Assert.Single(dan.Courses("green")).Playable);
    }

    [Fact]
    public void NijiiroTakesItsNewestCompleteYear()
    {
        static DanSeries year(string id, params DanCourseSong[] songs) => new(id, "", [new DanCourse(7, "五級", id, [], [.. songs])]);
        static string picked(params DanSeries[] series)
        {
            var dan = new DanModule(new CreditState(), static () => null, static () => false);
            Assert.Equal("green", dan.NijiiroSeries()); // (the answer is kept: not past a change)
            dan.Load(new DanLibrary(new GlobalSongCatalog([]).Current, new ChartHashes(null, static (_, _, _) => throw new InvalidDataException()),
                static (_, _, _) => throw new InvalidDataException()), new Fixed(series));
            return dan.NijiiroSeries();
        }
        var missing = new DanCourseSong("missing", 3, "?", 100, []);
        Assert.Equal("nijiiro-2022", picked(year("green"), year("nijiiro-2021"), year("nijiiro-2022"), year("nijiiro-2023", missing)));
        Assert.Equal("green", picked(year("green"), year("nijiiro-2023", missing)));
    }

    // A community chart has its own song id: it counts for the course's song by its hash alone.
    [Fact]
    public async Task ACourseSongIsFoundByHashInAnotherLibrary()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-dan").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Pop"));
            File.WriteAllText(Path.Combine(root, "Pop", "song.tja"),
                "TITLE:Song\nBPM:120\nWAVE:song.ogg\nCOURSE:Oni\nLEVEL:5\n#START\n1111,\n#END\n");
            File.WriteAllBytes(Path.Combine(root, "Pop", "song.ogg"), []);
            var provider = new TjaCatalogProvider(root);
            var catalog = new GlobalSongCatalog([provider]);
            await catalog.RefreshAsync();
            var chart = Assert.Single(Assert.Single(catalog.Current.Songs.Values).Charts);
            var hashes = new ChartHashes(null, provider.LoadChartAsync);
            var hash = await hashes.HashAsync(chart);
            var dan = new DanModule(new CreditState(), static () => null, static () => false);

            dan.Load(new DanLibrary(catalog.Current, hashes, provider.LoadChartAsync), new Fixed(new DanSeries("green", "",
                [new DanCourse(1, "5級", "course", [], [new DanCourseSong("official-id", 3, "Song", 4, [hash!])])])));
            for (var tries = 0; !dan.Ready && tries < 100; tries++)
                await Task.Delay(10);

            var course = Assert.Single(dan.Courses("green"));
            Assert.True(course.Playable);
            // The course list names that song and shows its stars, though its id is not the course's.
            var status = Assert.Single(course.Songs);
            Assert.Equal("Song", dan.SongOf(status)?.Title.Primary);
            Assert.Equal(5, status.LevelIn(dan.SongOf(status)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
