using Waddamburo.App.Flow.SongSelect;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Tests;

public sealed class SongSelectMemoryTests
{
    [Fact]
    public void ASearchLastsThroughItsSongsAndNoFurther()
    {
        var memory = new SongSelectMemory(null!, static () => new ArcadeSettings());
        var search = new SongSearchResults("tokyo", []);
        memory.Search = search;
        foreach (var scene in new[] { FlowScenes.SongSelect, FlowScenes.Gameplay, FlowScenes.Result, FlowScenes.SongSelect })
        {
            memory.Entered(scene);
            Assert.Same(search, memory.Search);
        }
        foreach (var scene in new[] { FlowScenes.Entry, FlowScenes.GameOver, FlowScenes.Online })
        {
            memory.Search = search;
            memory.Entered(scene);
            Assert.Null(memory.Search);
        }
    }

    [Fact]
    public async Task ASongPickedByDifficultyIsComeBackToInThatFolderFilledAsItWas()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-stars").FullName;
        try
        {
            foreach (var (name, level) in new[] { ("a", 5), ("b", 7), ("c", 7) })
            {
                Directory.CreateDirectory(Path.Combine(root, "Pop", name));
                File.WriteAllText(Path.Combine(root, "Pop", name, name + ".tja"),
                    $"TITLE:{name}\nBPM:120\nWAVE:{name}.ogg\nCOURSE:Oni\nLEVEL:{level}\n#START\n1111,\n#END\n");
                File.WriteAllBytes(Path.Combine(root, "Pop", name, name + ".ogg"), []);
            }
            using var catalog = new GlobalSongCatalog([new TjaCatalogProvider(root)]);
            var snapshot = await catalog.RefreshAsync();
            SongSelectCatalogView view() => new(snapshot, courseStar: true);
            var memory = new SongSelectMemory(snapshot, static () => new ArcadeSettings());
            var before = view();
            before.SelectCourseStar((int)TaikoCourse.Oni, 7, order: 2, drum: 1);
            var folder = before.CourseStarCategory;
            var song = before.Categories[folder].Songs[1].Descriptor.Key;
            var picked = (before.HomeOf(folder, song), song);

            var back = view();
            Assert.Equal((folder, 1), memory.Start(back, picked, before.CourseStarOf(folder)));
            Assert.Equal(new CourseStarChoice((int)TaikoCourse.Oni, 7, 2, 1), back.CourseStarShown);
            Assert.Equal(2, back.Categories[folder].Songs.Length);
            Assert.Equal((folder, 1), memory.Start(view(), null)); // nothing picked since: still there

            // Picked in its genre afterwards, or a new credit: the folder is empty again.
            var genre = view();
            Assert.Equal(genre.Find(picked.Item1, song), memory.Start(genre, picked));
            Assert.Null(genre.CourseStarShown);
            memory.Start(view(), picked, before.CourseStarOf(folder));
            memory.ForgetLastSong();
            Assert.Equal((0, -1), memory.Start(view(), null));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
