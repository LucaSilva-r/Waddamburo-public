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
