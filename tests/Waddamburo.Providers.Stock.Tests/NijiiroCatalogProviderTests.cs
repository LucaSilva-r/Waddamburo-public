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
    public void GuestCostumesKeepTheirStyles()
    {
        var install = Directory.CreateTempSubdirectory();
        try
        {
            var data = install.CreateSubdirectory("Data/x64/datatable");
            Assert.Empty(new NijiiroCatalogProvider(install.FullName).ReadGuestCostumes());
            File.WriteAllBytes(Path.Combine(data.FullName, "don_cos.bin"), gzip("""
                {"items":[{"cosType":"head","dataId":4,"cool":true,"cute":false,"joke":false,"choice":true,"collabo":false}]}
                """));
            var (part, id, styles) = Assert.Single(new NijiiroCatalogProvider(install.FullName).ReadGuestCostumes());
            Assert.Equal(("head", 4), (part, id));
            Assert.Equal([true, false, false, true], styles);
        }
        finally
        {
            install.Delete(recursive: true);
        }
    }

    [Fact]
    public void FoldersFollowTheTablesOrderAndASongMayBeInSeveral()
    {
        var install = Directory.CreateTempSubdirectory();
        try
        {
            var data = install.CreateSubdirectory("Data/x64/datatable").FullName;
            Assert.Empty(new NijiiroCatalogProvider(install.FullName).ReadFolders());
            File.WriteAllBytes(Path.Combine(data, "genre_folderinfo.bin"), gzip("""
                {"items":[
                    {"id":"pops","uniqueId":100,"order":7000,"vo_toneId":"p"},
                    {"id":"anime","uniqueId":101,"order":2000,"vo_toneId":"a"},
                    {"id":"event2","uniqueId":2,"order":3600,"vo_toneId":"i"},
                    {"id":"event3","uniqueId":3,"order":9000,"vo_toneId":"r"}
                ]}
                """));
            File.WriteAllBytes(Path.Combine(data, "music_order.bin"), gzip("""
                {"items":[
                    {"genreNo":0,"uniqueId":8,"closeDispType":0},{"genreNo":0,"uniqueId":5,"closeDispType":0},
                    {"genreNo":1,"uniqueId":5,"closeDispType":1},{"genreNo":1,"uniqueId":2,"closeDispType":0}
                ]}
                """));
            File.WriteAllBytes(Path.Combine(data, "music_attribute.bin"), gzip("""
                {"items":[{"uniqueId":2,"new":true,"tag1":""},{"uniqueId":5,"new":false,"tag1":"x","tag2":"imas"}]}
                """));
            var provider = new NijiiroCatalogProvider(install.FullName);
            Assert.Equal(["anime a: 5,2 / 5", "event2 i: 5 / ", "pops p: 8,5 / ", "event3 r:  / "], provider.ReadFolders()
                .Select(static f => $"{f.Id} {f.Voice}: {string.Join(',', f.Songs)} / {string.Join(',', f.Swapped)}"));
            Assert.Equal([2], provider.ReadNewSongs());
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
                """{"items":[{"id":"abc","genreNo":3,"starEasy":2,"starMania":8,"shinutiMania":1230,"shinutiManiaDuet":1240},{"id":"nosound","genreNo":0}]}""")));
            File.WriteAllBytes(Path.Combine(data, "datatable", "wordlist.bin"), gzip(
                """{"items":[{"key":"song_abc","japaneseText":"テスト","englishUsText":"Test"}]}"""));
            File.WriteAllBytes(Path.Combine(data, "fumen", "abc", "abc_e.bin"), []);
            File.WriteAllBytes(Path.Combine(data, "fumen", "abc", "abc_m.bin"), StockCatalogProviderTests.OneNoteFumen());
            File.WriteAllBytes(Path.Combine(data, "sound", "song_abc.nus3bank"), []);

            var read = Assert.Single(new NijiiroCatalogProvider(install, keys: keys).ReadMusicEntries());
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
            // What the table says a note is worth, alone and in a two player chart.
            var oni = song.Charts[1];
            Assert.Equal(1230, (await provider.LoadChartAsync(oni.Key, oni.ChartAsset)).NijiiroNoteScore);
            Assert.Equal(1240, (await provider.LoadChartAsync(oni.Key, oni.DuetChartAssets[0])).NijiiroNoteScore);
            // After a scan the screens' songs come from what it found, the same as from the files.
            var again = Assert.Single(provider.ReadMusicEntries());
            Assert.Equal((read.Id, 2, 8), (again.Id, again.Stars[0], again.Stars[3]));
            Assert.Equal(read.Stars, again.Stars);

            // Usable with the configured key; without it (or with a malformed one) nothing decrypts, and it says so.
            Assert.Null(provider.Problem);
            Assert.Contains("nijiiro_datatable_key", new NijiiroCatalogProvider(install).Problem);
            Assert.Contains("nijiiro_datatable_key", new NijiiroCatalogProvider(install, keys: NijiiroKeys.Parse("zz", null)).Problem);
            Assert.Equal("No Nijiiro data there.", new NijiiroCatalogProvider(Path.Combine(install, "nothing")).Problem);

            // A song whose files came after the last start's inventory is listed at once.
            await cache.Revalidations;
            Directory.CreateDirectory(Path.Combine(data, "fumen", "nosound"));
            File.WriteAllBytes(Path.Combine(data, "fumen", "nosound", "nosound_e.bin"), []);
            File.WriteAllBytes(Path.Combine(data, "sound", "song_nosound.nus3bank"), []);
            Assert.Equal(2, (await new NijiiroCatalogProvider(install, keys: keys) { MetadataCache = cache }.ScanAsync(null, default)).Songs.Length);
            await cache.Revalidations; // the warm scan's background check writes the cache: done before the folder goes
        }
        finally
        {
            Directory.Delete(install, recursive: true);
        }
    }

    /// <summary>Charts whose key is missing or wrong are told apart from a damaged chart, and from no charts at all.</summary>
    [Fact]
    public void ChartsNoKeyOpensAreLocked()
    {
        var root = Directory.CreateTempSubdirectory("nijiiro-locked-").FullName;
        try
        {
            byte[] key = RandomNumberGenerator.GetBytes(32);
            bool locked(byte[]? given) => new NijiiroCatalogProvider(root, keys: NijiiroKeys.None with { Fumen = given }).ChartsLocked();
            Assert.False(locked(null)); // no charts
            var folder = Directory.CreateDirectory(Path.Combine(root, "fumen", "a")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "a_e.bin"), encrypt(key, gzip("not a chart")));
            Assert.True(locked(null));
            Assert.True(locked(RandomNumberGenerator.GetBytes(32)));
            Assert.False(locked(key)); // it opens: damaged, not locked
        }
        finally
        {
            Directory.Delete(root, recursive: true);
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

    /// <summary>A song's preview start is found wherever its bank has it; a zero, or none, is the song's beginning.</summary>
    [Theory]
    [InlineData(0, 50_536u, 50_536)]
    [InlineData(60, 11_084u, 11_084)]
    [InlineData(0, 0u, null)]
    public void APreviewStartIsFoundByTheBanksOwnTable(int before, uint cue, int? expected)
    {
        var bank = new byte[0x400];
        void write(int at, uint value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bank.AsSpan(at), value);
        "NUS3"u8.CopyTo(bank);
        write(0x10, 4 + 2 * 8);
        write(0x14, 2);
        "PROP"u8.CopyTo(bank.AsSpan(0x18));
        write(0x1C, (uint)before);
        "TONE"u8.CopyTo(bank.AsSpan(0x20));
        write(0x24, 0x140);
        var tone = 0x14 + 20 + 8 + before;
        write(tone + 8 + 0x40, uint.MaxValue); // one that describes no sound
        foreach (var (index, value) in new[] { cue, uint.MaxValue, 48_000u, 2u, 5_000_000u }.Index())
            write(tone + 8 + 0xD0 + index * 4, value);
        Assert.Equal(expected, NijiiroCatalogProvider.PreviewCue(bank)?.TotalMilliseconds);
        Assert.Null(NijiiroCatalogProvider.PreviewCue(bank.AsSpan(0, 0x100)));
    }
}
