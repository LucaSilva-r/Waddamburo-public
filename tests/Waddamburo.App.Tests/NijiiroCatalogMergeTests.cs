using Waddamburo.App.Frontends;
using Waddamburo.Game.Flow;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroCatalogMergeTests
{
    private static NijiiroSongEntry song(int number, string id, int genre) => new(number, id, genre, [1, 2, 3, 4, 0], new bool[5], false, "song_" + id);

    [Fact]
    public void AnotherInstallationsMissingSongsJoinTheirGenresFolders()
    {
        var newer = new NijiiroCatalogData(new Dictionary<string, string> { ["song_a"] = "A new" }, [song(1, "a", 0), song(5, "e", 1)])
        {
            Folders = [new("pops", 100, "", [1], []), new("anime", 101, "", [5], []), new("recent", 1001, "", [], [])],
        };
        // "clash" has a number the newer one uses for another song.
        var older = new NijiiroCatalogData(new Dictionary<string, string> { ["song_a"] = "A old", ["song_b"] = "B" },
            [song(1, "a", 0), song(2, "b", 0), song(5, "clash", 0)]);

        var merged = newer.WithMissingSongsOf(older);

        Assert.Equal(["a", "e", "b"], merged.Songs.Select(static entry => entry.Id));
        Assert.Equal([1, 2], merged.Folders[0].Songs);
        Assert.Equal([5], merged.Folders[1].Songs);
        Assert.Empty(merged.Folders[2].Songs);
        Assert.Equal(("A new", "B"), (merged.Wordlist["song_a"], merged.Wordlist["song_b"]));
    }

    [Fact]
    public void TheScreensComeFromTheInstallationWithScripts()
    {
        var root = Directory.CreateTempSubdirectory("nijiiro-order").FullName;
        try
        {
            foreach (var name in new[] { "old", "new" })
                Directory.CreateDirectory(Path.Combine(root, name, "Data", "x64", "lumen"));
            var data = Path.Combine(root, "new", "Data", "x64");
            Directory.CreateDirectory(Path.Combine(data, "script", "attract"));
            File.WriteAllBytes(Path.Combine(data, "script", "attract", "title.tlb"), []);
            Assert.Equal(data, NijiiroSceneFlow.DataFolder(ArcadeSettings.Parse("") with
            {
                NijiiroFolder = Path.Combine(root, "old") + "|" + Path.Combine(root, "new"),
            }));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
