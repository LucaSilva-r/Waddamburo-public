using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock.Tests;

public sealed class NijiiroCatalogProviderTests
{
    [Fact]
    public void EnsoPositionsSeparateRepeatedPartsByTargetAndPlayer()
    {
        var install = Directory.CreateTempSubdirectory();
        try
        {
            var data = install.CreateSubdirectory("Data/x64/datatable");
            File.WriteAllBytes(Path.Combine(data.FullName, "enso_post.bin"), gzip("""
                {"items":[
                    {"target":1,"playerNo":1,"part":10,"x":33,"y":66,"lumenPath":"bottom"},
                    {"target":0,"part":10,"y":99,"lumenPath":"solo"},
                    {"target":1,"playerNo":0,"part":10,"y":22,"lumenPath":"top"},
                    {"target":1,"playerNo":0,"part":16,"lumenPath":"shared"}
                ]}
                """));
            var provider = new NijiiroCatalogProvider(install.FullName);
            Assert.Equal("solo", provider.ReadEnsoPositions()[10].LumenPath);
            Assert.Equal("top", provider.ReadEnsoPositions(1)[10].LumenPath);
            Assert.Equal(new NijiiroEnsoPartLayout(10, "bottom", 33, 66), Assert.Single(provider.ReadEnsoPositions(1, 1)).Value);
        }
        finally
        {
            install.Delete(recursive: true);
        }
    }

    [Fact]
    public void AiRewardsComeByWinCountWithTheirNames()
    {
        var install = Directory.CreateTempSubdirectory();
        try
        {
            var data = install.CreateSubdirectory("Data/x64/datatable").FullName;
            Assert.Empty(new NijiiroCatalogProvider(install.FullName).ReadAiRewards());
            File.WriteAllBytes(Path.Combine(data, "reward.bin"), gzip("""
                {"items":[
                    {"releaseType":42,"value":10,"rewardType":0,"rewardUniqueId":5},
                    {"releaseType":39,"value":1,"rewardType":0,"rewardUniqueId":5},
                    {"releaseType":42,"value":2,"rewardType":6,"rewardUniqueId":9},
                    {"releaseType":42,"value":3,"rewardType":6,"rewardUniqueId":404},
                    {"releaseType":42,"value":1,"rewardType":4,"rewardUniqueId":7}
                ]}
                """));
            File.WriteAllBytes(Path.Combine(data, "shougou.bin"), gzip("""{"items":[{"uniqueId":5,"rarity":4}]}"""));
            File.WriteAllBytes(Path.Combine(data, "musicinfo.bin"), gzip("""{"items":[{"id":"abc","uniqueId":9}]}"""));
            Assert.Equal([(1, 4, 7, "costume_puchi_7", 0), (2, 6, 9, "song_abc", 0), (10, 0, 5, "syougou_5", 4)],
                new NijiiroCatalogProvider(install.FullName).ReadAiRewards());
        }
        finally
        {
            install.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanDecryptsTablesWithTheConfiguredKeyAndListsInstalledCourses()
    {
        var install = Directory.CreateTempSubdirectory("nijiiro-test").FullName;
        try
        {
            var data = Path.Combine(install, "Data", "x64");
            Directory.CreateDirectory(Path.Combine(data, "datatable"));
            Directory.CreateDirectory(Path.Combine(data, "fumen", "abc"));
            Directory.CreateDirectory(Path.Combine(data, "sound"));
            var key = RandomNumberGenerator.GetBytes(32);
            var keys = NijiiroKeys.Parse(Convert.ToHexString(key), null);
            File.WriteAllBytes(Path.Combine(data, "datatable", "musicinfo.bin"), encrypt(key, gzip(
                """{"items":[{"id":"abc","genreNo":3,"starEasy":2,"starMania":8},{"id":"nosound","genreNo":0}]}""")));
            File.WriteAllBytes(Path.Combine(data, "datatable", "wordlist.bin"), gzip(
                """{"items":[{"key":"song_abc","japaneseText":"テスト","englishUsText":"Test"}]}"""));
            File.WriteAllBytes(Path.Combine(data, "fumen", "abc", "abc_e.bin"), []);
            File.WriteAllBytes(Path.Combine(data, "fumen", "abc", "abc_m.bin"), []);
            File.WriteAllBytes(Path.Combine(data, "sound", "song_abc.nus3bank"), []);

            var cache = new CatalogMetadataCache(Path.Combine(install, "metadata.db"));
            var provider = new NijiiroCatalogProvider(install, keys: keys) { MetadataCache = cache };
            await provider.ScanAsync(null, default);
            provider = new NijiiroCatalogProvider(install, keys: keys) { MetadataCache = cache };
            Assert.True(provider.Exists);
            var contribution = await provider.ScanAsync(null, default);

            var song = Assert.Single(contribution.Songs);
            Assert.Equal("テスト", song.Title.Japanese);
            Assert.Equal("Test", song.Title.English);
            Assert.Equal([TaikoCourse.Easy, TaikoCourse.Oni], song.Charts.Select(static chart => chart.Course!.Value));
            Assert.Equal([2, 8], song.Charts.Select(static chart => chart.Level!.Value));
            Assert.Equal("Vocaloid", Assert.Single(contribution.Categories).Name);

            // Usable with the configured key; without it (or with a malformed one) nothing decrypts, and it says so.
            Assert.Null(provider.Problem);
            Assert.Contains("nijiiro_datatable_key", new NijiiroCatalogProvider(install).Problem);
            Assert.Contains("nijiiro_datatable_key", new NijiiroCatalogProvider(install, keys: NijiiroKeys.Parse("zz", null)).Problem);
            Assert.Equal("No Nijiiro data there.", new NijiiroCatalogProvider(Path.Combine(install, "nothing")).Problem);
            await cache.Revalidations; // the warm scan's background check writes the cache: done before the folder goes
        }
        finally
        {
            Directory.Delete(install, recursive: true);
        }
    }

    private static byte[] gzip(string text)
    {
        using var output = new MemoryStream();
        using (var stream = new GZipStream(output, CompressionMode.Compress))
            stream.Write(Encoding.UTF8.GetBytes(text));
        return output.ToArray();
    }

    private static byte[] encrypt(byte[] key, byte[] plain)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var iv = RandomNumberGenerator.GetBytes(16);
        return [.. iv, .. aes.EncryptCbc(plain, iv, PaddingMode.PKCS7)];
    }
}
