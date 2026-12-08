using System.Buffers.Binary;
using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock.Tests;

public sealed class WiiLibraryProviderTests
{
    [Fact]
    public async Task MultipleWiiDiscsWithoutBootBinAndWithMissingAudioStillScan()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var discA = createDisc(Path.Combine(root, "disc-a"), gameId: null,
                ("shared", "Shared Song", 0, chart(1)),
                ("onlya", "Only A", 0, chart(1)));
            var discB = createDisc(Path.Combine(root, "disc-b"), gameId: null,
                ("shared", "Shared Song", 0, chart(24)),
                ("onlyb", "Only B", 0, chart(1)));

            using var catalog = new GlobalSongCatalog([new WiiLibraryProvider([new WiiCatalogProvider(discA), new WiiCatalogProvider(discB)])]);
            var snapshot = await catalog.RefreshAsync();

            var status = Assert.Single(snapshot.Providers);
            Assert.True(status.Succeeded);
            Assert.Equal(4, snapshot.Songs.Count);
            Assert.Single(snapshot.Categories, static category => category.Key.StableId == $"{WiiLibraryProvider.ReleasePrefix}Wii");
            Assert.All(snapshot.Diagnostics, diagnostic => Assert.Equal(new CatalogProviderId("wii"), diagnostic.Provider));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WiiDiscsWithBootBinKeepDistinctReleases()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var disc1 = createDisc(Path.Combine(root, "wii1"), gameId: "R2JJ", ("song1", "Song 1", 0, chart(1)));
            var disc2 = createDisc(Path.Combine(root, "wii2"), gameId: "S2TJ", ("song2", "Song 2", 0, chart(1)));

            using var catalog = new GlobalSongCatalog([new WiiLibraryProvider([new WiiCatalogProvider(disc1), new WiiCatalogProvider(disc2)])]);
            var snapshot = await catalog.RefreshAsync();

            var status = Assert.Single(snapshot.Providers);
            Assert.True(status.Succeeded);
            Assert.Equal(2, snapshot.Songs.Count);
            Assert.Contains(snapshot.Categories, static category => category.Key.StableId == $"{WiiLibraryProvider.ReleasePrefix}Wii");
            Assert.Contains(snapshot.Categories, static category => category.Key.StableId == $"{WiiLibraryProvider.ReleasePrefix}Wii 2");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string createDisc(string discRoot, string? gameId, params (string Id, string Title, int Genre, byte[] Chart)[] songs)
    {
        var files = Path.Combine(discRoot, "files");
        var musicInfoDir = Path.Combine(files, "sheet", "musicinfo", "bin");
        var chartsDir = Path.Combine(files, "sheet", "sht", "bin");
        Directory.CreateDirectory(musicInfoDir);
        Directory.CreateDirectory(chartsDir);
        if (gameId is not null)
        {
            var sys = Path.Combine(discRoot, "sys");
            Directory.CreateDirectory(sys);
            File.WriteAllBytes(Path.Combine(sys, "boot.bin"), Encoding.ASCII.GetBytes(gameId));
        }
        File.WriteAllBytes(Path.Combine(musicInfoDir, "musicinfo.bin"), buildMusicInfo(songs));
        foreach (var song in songs)
            File.WriteAllBytes(Path.Combine(chartsDir, $"{song.Id}1p_e.bin"), song.Chart);
        return files;
    }

    private static byte[] buildMusicInfo((string Id, string Title, int Genre, byte[] Chart)[] songs)
    {
        const int HeaderSize = 12;
        const int RecordSize = 108;
        var pool = new List<byte>();
        int addString(string value)
        {
            var offset = pool.Count;
            pool.AddRange(Encoding.ASCII.GetBytes(value));
            pool.Add(0);
            return offset;
        }

        var records = new byte[songs.Length * RecordSize];
        for (var index = 0; index < songs.Length; index++)
        {
            var at = index * RecordSize;
            BinaryPrimitives.WriteInt32BigEndian(records.AsSpan(at), addString(songs[index].Id));
            BinaryPrimitives.WriteInt32BigEndian(records.AsSpan(at + 4), addString(songs[index].Title));
            BinaryPrimitives.WriteInt32BigEndian(records.AsSpan(at + 8), songs[index].Genre);
        }

        var output = new byte[HeaderSize + records.Length + pool.Count];
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(0), songs.Length);
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(4), HeaderSize);
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(8), HeaderSize + records.Length);
        records.CopyTo(output, HeaderSize);
        pool.CopyTo(output, HeaderSize + records.Length);
        return output;
    }

    private static byte[] chart(int noteType)
    {
        var data = new byte[16 + 140 + 16];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(0), 1);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), 16 + 140);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), 1);
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(16), 0f);
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(20), 120f);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(24), 1);
        for (var value = 0; value < 7; value++)
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(32 + 4 * value), -1);
        for (var scroll = 0; scroll < 6; scroll++)
            BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(60 + 4 * scroll), 1f);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(84), 0);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(88), 1);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(156), noteType);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(160), 0);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(164), -1);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(168), -1);
        return data;
    }
}
