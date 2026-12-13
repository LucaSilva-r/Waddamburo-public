using Waddamburo.App.Gameplay;
using Waddamburo.App.Sync;
using Waddamburo.Catalog;

namespace Waddamburo.App.Tests;

public sealed class LayoutSyncTests
{
    [Fact]
    public void OnlyLayoutsAreOfferedAndLocalNamesCanCoexistWithBothSyncedPlayerCounts()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sender = Path.Combine(root.FullName, "sender", "modcharts");
            var local = Path.Combine(root.FullName, "receiver", "modcharts");
            var mirror = Path.Combine(root.FullName, "received", "desktop", "layouts");
            PlayerLayouts.EnsureFolders(local);
            var library = SyncLibrary.ForLayouts(sender);
            Assert.Empty(library.Files());
            foreach (var two in new[] { false, true })
            {
                var folder = PlayerLayouts.Folder(sender, two);
                PlayerLayouts.Create(folder);
                File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a layout");
                PlayerLayouts.Create(Path.Combine(folder, "backup"));
            }
            File.WriteAllText(Path.Combine(sender, "chart.wddmod"), "song-specific");
            var files = library.Files().OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
            Assert.Equal(["layouts-2p/Layout 1.wddmod", "layouts/Layout 1.wddmod"], files.Select(file => file.Path));
            foreach (var file in files)
            {
                var path = SyncClient.SafePath(mirror, file.Path)!;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(file.Full, path);
            }

            var synced = new SyncedLayouts([mirror]);
            foreach (var two in new[] { false, true })
            {
                var folder = PlayerLayouts.Folder(local, two);
                Assert.True(Directory.Exists(folder));
                var name = PlayerLayouts.Create(folder);
                var key = Assert.Single(synced.Keys(two));
                Assert.Equal(PlayerLayouts.PathOf(folder, name), synced.Resolve(folder, two, name));
                Assert.Equal(PlayerLayouts.PathOf(PlayerLayouts.Folder(mirror, two), name), synced.Resolve(folder, two, key));
                Assert.Null(synced.Resolve(folder, two, "sync/unknown/Layout 1"));
                Assert.Null(synced.Resolve(folder, two, "../other"));
                PlayerLayouts.Remove(folder, name);
                Assert.True(File.Exists(synced.Resolve(folder, two, key)));
            }
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("layouts/example.wddmod", 0)]
    [InlineData("layouts-2p/example.wddmod", ChartModFile.MaxBytes + 1)]
    [InlineData("layouts/backup/example.wddmod", 12)]
    [InlineData("layouts/notes.txt", 12)]
    [InlineData("other/example.wddmod", 12)]
    public void RejectsNonLayoutFiles(string path, long size) => Assert.False(SyncLibrary.IsLayout(path, size));
}
