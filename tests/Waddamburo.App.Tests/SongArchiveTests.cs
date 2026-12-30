using System.IO.Compression;
using System.Text;
using Waddamburo.App.Cli;
using Waddamburo.App.Flow.Cabinet;
using Waddamburo.App.Home;
using Waddamburo.App.Sync;
using Waddamburo.Game.Flow;
using Page = Waddamburo.App.Home.SettingsPage;

namespace Waddamburo.App.Tests;

public sealed class SongArchiveTests
{
    [Theory]
    // One song, loose or in its folder.
    [InlineData("Song.zip", "a.tja|a.ogg", "Added Songs/Song/a.tja|Added Songs/Song/a.ogg")]
    [InlineData("x.zip", @"My Song\a.tja|My Song\a.ogg|My Song\readme.txt", "Added Songs/My Song/a.tja|Added Songs/My Song/a.ogg|")]
    // A pack of songs: the pack's name is the category.
    [InlineData("Pack.zip", "A/a.tja|B/b.tja|B/b.ogg", "Pack/A/a.tja|Pack/B/b.tja|Pack/B/b.ogg")]
    [InlineData("x.zip", "Pack/box.def|Pack/A/a.tja|Pack/B/b.tja", "Pack/box.def|Pack/A/a.tja|Pack/B/b.tja")]
    // A whole library, with or without folders around it.
    [InlineData("x.zip", "Pop/A/a.tja|Anime/B/b.tja|Anime/box.def", "Pop/A/a.tja|Anime/B/b.tja|Anime/box.def")]
    [InlineData("x.zip", "Songs/Pop/A/a.tja|Songs/Anime/B/b.tja|notes.png", "Pop/A/a.tja|Anime/B/b.tja|")]
    // Nothing leaves the library; no hidden folders, no program, no name phones refuse.
    [InlineData("x.zip", "../../a.tja|__MACOSX/A/._a.tja|A/a.tja|A/run.exe", "||Added Songs/A/a.tja|")]
    [InlineData("x.zip", "Who?/a.tja|Who?/a: b.ogg", "Added Songs/Who_/a.tja|Added Songs/Who_/a_ b.ogg")]
    [InlineData("x.zip", "A/a.osu|A/a.ogg", "|")]
    public void SongsLandAsCategoryAndSong(string archive, string names, string expected)
    {
        var files = names.Split('|');
        var places = SongArchive.Places(files, archive);
        Assert.Equal(expected.Split('|'), files.Select(file => places.GetValueOrDefault(file, "")));
    }

    [Fact]
    public void AJapaneseZipKeepsItsNamesAndNothingThereIsWrittenOver()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var library = Directory.CreateTempSubdirectory("song-archive").FullName;
        try
        {
            using var zip = new MemoryStream();
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true, Encoding.GetEncoding(932)))
                foreach (var name in (string[])["千本桜/千本桜.tja", "千本桜/千本桜.ogg"])
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                    writer.Write("from the archive");
                }
            var chart = Path.Combine(library, "Added Songs", "千本桜", "千本桜.tja");
            Directory.CreateDirectory(Path.GetDirectoryName(chart)!);
            File.WriteAllText(chart, "mine");
            var added = SongArchive.Added;
            Assert.Equal(1, SongArchive.Add(new ImportSource("x.zip", zip.Length, () => new MemoryStream(zip.ToArray())), library, static _ => { }, default));
            Assert.Equal("mine", File.ReadAllText(chart));
            Assert.Equal("from the archive", File.ReadAllText(Path.ChangeExtension(chart, ".ogg")));
            Assert.True(SongArchive.Added > added);
        }
        finally
        {
            Directory.Delete(library, recursive: true);
        }
    }

    [Fact]
    public void GamesAndSongsAreOnOnePageAndGeneralHasNoImport()
    {
        using var service = new ServiceMenu(null!, "", new Bookkeeping(null)) { ImportGreen = static _ => { }, ImportGame = static (_, _) => { } };
        var root = service.Root(new ArcadeSettings { Home = true }, openDevices: static () => { });
        OverlayRow[] rows(Page page) => Assert.Single(root.Rows().Where(static row => row.Opens != null).Select(static row => row.Opens!()), p => Equals(p.Tag, page)).Rows();
        Assert.DoesNotContain(rows(Page.General), static row => row.Label == Strings.T("service.import_green") || row.Label == Strings.T("service.import_nijiiro"));
        var games = rows(Page.Libraries);
        var green = Assert.Single(games, static row => row.Label == Strings.T("service.frontend.green"));
        // Not there yet: picking it goes to its import.
        var nijiiro = Assert.Single(games, static row => row.Label == Strings.T("service.frontend.nijiiro"));
        Assert.Equal(Strings.T("service.game.not_installed"), nijiiro.Value!());
        service.Menu.Open(root, home: true);
        nijiiro.Enter!();
        Assert.Equal(Strings.T("service.import_nijiiro"), service.Menu.Page!.Title());
        service.Menu.Pop();
        // Installed: its songs and its import, nothing else.
        green.Enter!();
        Assert.Equal([Strings.T("settings.green_songs"), Strings.T("service.import_again"), Strings.T("service.exit")],
            service.Menu.Page!.Rows().Select(static row => row.Label));
        service.Menu.Pop();
        Assert.Single(games, static row => row.Label == Strings.T("service.add_songs")).Enter!();
        var from = service.Menu.Page!.Rows();
        foreach (var way in (string[])["service.add_archive", "service.add_official", "service.add_from_pc"])
            Assert.Contains(from, row => row.Label == Strings.T(way) && row.Selectable);
    }
}
