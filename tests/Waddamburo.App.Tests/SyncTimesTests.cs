using Waddamburo.App.Sync;

namespace Waddamburo.App.Tests;

public sealed class SyncTimesTests
{
    [Fact]
    public void ReceivedFilesKeepTheSendersTimeUntilChanged()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var song = Path.Combine(folder, "song.tja");
            File.WriteAllText(song, "abc");
            var here = new DateTimeOffset(File.GetLastWriteTimeUtc(song)).ToUnixTimeSeconds();
            File.WriteAllText(Path.Combine(folder, ".waddamburo-times"), $"song.tja\t3\t{here}\t12345\n");

            var local = SyncClient.Local(folder);
            Assert.Equal((3L, 12345L), local["song.tja"]);
            Assert.False(local.ContainsKey(".waddamburo-times"));

            File.WriteAllText(song, "abcd"); // changed here: its own time again
            Assert.NotEqual(12345L, SyncClient.Local(folder)["song.tja"].Time);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void WiiSyncLibraryIncludesBootBinWithoutOtherSysFiles()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var files = Path.Combine(root, "files");
            var sys = Path.Combine(root, "sys");
            Directory.CreateDirectory(files);
            Directory.CreateDirectory(sys);
            File.WriteAllText(Path.Combine(files, "song.bin"), "chart");
            File.WriteAllBytes(Path.Combine(sys, "boot.bin"), "S2TJ"u8.ToArray());
            File.WriteAllBytes(Path.Combine(sys, "main.dol"), [1, 2, 3]);

            var library = SyncLibrary.Of("wii", "Wii 2", ("files", files)) with
            {
                Parts = [("files", files), ("sys", sys)],
            };
            var paths = library.Files().Select(static file => file.Path).Order(StringComparer.Ordinal).ToArray();

            Assert.Equal(["files/song.bin", "sys/boot.bin"], paths);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void StockSyncLibraryIncludesParamSfoAndReleaseOfReadsIt()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var data = Path.Combine(root, "USRDIR", "data");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "musicinfo.xml"), "<musicinfo/>");
            var sfo = buildSfo("Taiko no Tatsujin (S101)");
            File.WriteAllBytes(Path.Combine(root, "PARAM.SFO"), sfo);
            File.WriteAllBytes(Path.Combine(root, "ICON0.PNG"), [1, 2, 3]);

            var library = SyncLibrary.Of("stock", "Blue Ver.", ("data", data)) with
            {
                Parts = [("data", data), ("meta", root)],
            };
            var paths = library.Files().Select(static file => file.Path).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(["data/musicinfo.xml", "meta/PARAM.SFO"], paths);

            var received = Path.Combine(root, "received");
            Directory.CreateDirectory(Path.Combine(received, "data"));
            Directory.CreateDirectory(Path.Combine(received, "meta"));
            File.WriteAllBytes(Path.Combine(received, "meta", "PARAM.SFO"), sfo);
            Assert.Equal("Blue Ver.", Waddamburo.App.Cli.GameDataLayout.ReleaseOf(Path.Combine(received, "data")).Name);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] buildSfo(string title)
    {
        var key = "TITLE\0"u8.ToArray();
        var value = System.Text.Encoding.UTF8.GetBytes(title + "\0");
        var keyTable = 36;
        var dataTable = keyTable + key.Length;
        var sfo = new byte[dataTable + value.Length];
        sfo[1] = (byte)'P';
        sfo[2] = (byte)'S';
        sfo[3] = (byte)'F';
        BitConverter.TryWriteBytes(sfo.AsSpan(8), keyTable);
        BitConverter.TryWriteBytes(sfo.AsSpan(12), dataTable);
        BitConverter.TryWriteBytes(sfo.AsSpan(16), 1);
        BitConverter.TryWriteBytes(sfo.AsSpan(20 + 4), value.Length);
        BitConverter.TryWriteBytes(sfo.AsSpan(20 + 8), value.Length);
        key.CopyTo(sfo, keyTable);
        value.CopyTo(sfo, dataTable);
        return sfo;
    }

    // A Nijiiro library received as Ogg Opus stays so; any other takes the music as it is.
    [Fact]
    public void OnlyALibraryReceivedConvertedStaysConverted()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-sync").FullName;
        try
        {
            Assert.False(NijiiroSync.Converted(root));
            var sound = Directory.CreateDirectory(Path.Combine(root, "sound")).FullName;
            File.WriteAllText(Path.Combine(sound, "song_a.nus3bank"), "");
            Assert.False(NijiiroSync.Converted(root));
            File.WriteAllText(Path.Combine(sound, "song_b.ogg"), "");
            Assert.True(NijiiroSync.Converted(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
