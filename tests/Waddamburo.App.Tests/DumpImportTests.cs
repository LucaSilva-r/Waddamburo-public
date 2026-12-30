using System.IO.Compression;
using Waddamburo.App.Cli;

namespace Waddamburo.App.Tests;

public sealed class DumpImportTests
{
    [Fact]
    public void MatchFindsTheDataFolderAnywhere()
    {
        Assert.Equal("data/config/common/config.xml", GreenData.Match(@"[ARCADE] Green\USRDIR\DATA\config\common\config.xml"));
        Assert.Equal("data/config/common/config.xml", GreenData.Match("USRDIR/data/config/common/config.xml"));
        Assert.Null(GreenData.Match("ARCDIR/data/config/common/nope.xml"));
        Assert.Null(GreenData.Match("PARAM.SFO"));
    }

    [Fact]
    public void MissingPlayedNamesMoviesButNotSongsOrUnusedFiles()
    {
        var root = Directory.CreateTempSubdirectory("green-missing").FullName;
        try
        {
            const string Movie = "data/lumendata/packed/song_select/packeddata.ddp";
            var missing = GreenData.MissingPlayed(root);
            Assert.Contains(Movie, missing);
            Assert.DoesNotContain(missing, GreenData.IsSongFile);
            Assert.DoesNotContain(missing, static path => path.StartsWith("data/libsmart/", StringComparison.Ordinal));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, Movie))!);
            File.WriteAllText(Path.Combine(root, Movie), ""); // a copy cut short
            Assert.Contains(Movie, GreenData.MissingPlayed(root));
            Assert.Contains(Movie, GreenData.Missing(root));
            Assert.Equal(0, GreenData.SetupProgress(root).Installed);
            File.WriteAllText(Path.Combine(root, Movie), "x");
            Assert.DoesNotContain(Movie, GreenData.MissingPlayed(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Imported again over a whole Green: nothing of it changes unless the new files were all read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportAgainChangesGreenOnlyWhenTheDumpIsWhole(bool damaged)
    {
        const string Changed = "data/config/common/config.xml", Movie = "data/lumendata/packed/song_select/packeddata.ddp";
        var root = Directory.CreateTempSubdirectory("green-again").FullName;
        try
        {
            foreach (var path in (string[])[Changed, Movie])
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
                File.WriteAllText(Path.Combine(root, path), "old");
            }
            using var zip = new MemoryStream();
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var path in (string[])[Changed, Movie])
                {
                    using var writer = new StreamWriter(archive.CreateEntry("USRDIR/" + path, CompressionLevel.NoCompression).Open());
                    writer.Write("newer " + path);
                }
            var bytes = zip.ToArray();
            if (damaged) // the second file's own header: the first is read whole before it breaks
                bytes.AsSpan(bytes.AsSpan(4).IndexOf("PK\x03\x04"u8) + 4, 4).Clear();
            var import = new Sync.DeviceImport(root, picked => picked([new Sync.ImportSource("dump.zip", bytes.Length, () => new MemoryStream(bytes))])) { Again = true };
            import.Pick();
            Assert.True(SpinWait.SpinUntil(() => !import.Busy, TimeSpan.FromSeconds(30)));
            Assert.Equal(damaged, import.Message!.Value.Failed);
            Assert.Equal(damaged ? "old" : "newer " + Changed, File.ReadAllText(Path.Combine(root, Changed)));
            Assert.Equal(damaged ? "old" : "newer " + Movie, File.ReadAllText(Path.Combine(root, Movie)));
            Assert.Equal(2, Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count()); // nothing left behind
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ZipImportTakesOnlyGreensFilesAndResumes()
    {
        var root = Directory.CreateTempSubdirectory("green-import").FullName;
        try
        {
            using var zip = new MemoryStream();
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var name in (string[])["Dump/USRDIR/data/config/common/config.xml", "Dump/README.txt"])
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                    writer.Write("x");
                }
            }
            zip.Position = 0;
            var import = new DumpImport(root, GreenData.Match);
            import.Import(zip);
            Assert.Equal(1, import.Files);
            Assert.Equal("x", File.ReadAllText(Path.Combine(root, "data/config/common/config.xml")));
            Assert.Single(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
