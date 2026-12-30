using Waddamburo.App.Cli;

namespace Waddamburo.App.Tests;

public sealed class GameDataLayoutTests
{
    private const string Before = "/var/mobile/Containers/Data/Application/11111111-2222-3333-4444-555555555555";
    private const string Now = "/var/mobile/Containers/Data/Application/AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE";

    [Fact]
    public void AnIosUpdateKeepsTheLibraries()
    {
        var settings = $"language = en\nnijiiro_folder = {Before}/Documents/Nijiiro|/private{Before}/Documents/Nijiiro 2\nvolume = 1\n";
        Assert.Equal($"language = en\nnijiiro_folder = {Now}/Documents/Nijiiro|{Now}/Documents/Nijiiro 2\nvolume = 1\n",
            GameDataLayout.inContainer(settings, Now + "/Documents/Waddamburo"));
    }

    [Fact]
    public void ElsewhereTheSettingsStayAsTheyAre()
    {
        var settings = $"nijiiro_folder = {Before}/Documents/Nijiiro|/home/player/Nijiiro\n";
        Assert.Same(settings, GameDataLayout.inContainer(settings, "/home/player/USRDIR/waddamburo"));
    }

    // Until v0.39.0 Waddamburo kept its folders inside the Green it made beside itself; they move up at the first start.
    [Fact]
    public void ItsFoldersMoveOutOfGreen()
    {
        using var place = new Place();
        place.File("Green/waddamburo/scores.db", "scores");
        place.File("Green/custom_songs/Pop/Song/Song.tja", "song");

        Assert.Equal(place.At("waddamburo"), GameDataLayout.moveUp(place.At("Green"), place.At(""), "waddamburo"));
        Assert.Equal(place.At("custom_songs"), GameDataLayout.moveUp(place.At("Green"), place.At(""), "custom_songs"));

        Assert.Equal("scores", File.ReadAllText(place.At("waddamburo/scores.db")));
        Assert.Equal("song", File.ReadAllText(place.At("custom_songs/Pop/Song/Song.tja")));
        Assert.Empty(Directory.GetFileSystemEntries(place.At("Green")));
        // The next start finds them there.
        Assert.Equal(place.At("waddamburo"), GameDataLayout.moveUp(place.At("Green"), place.At(""), "waddamburo"));
    }

    [Fact]
    public void NothingIsWrittenOver()
    {
        using var place = new Place();
        place.File("Green/waddamburo/scores.db", "old");
        place.File("waddamburo/scores.db", "new");
        place.File("Green/custom_songs/Pop/a.tja", "old");
        place.File("Green/custom_songs/Anime/b.tja", "old");
        place.File("custom_songs/Pop/a.tja", "new");

        GameDataLayout.moveUp(place.At("Green"), place.At(""), "waddamburo");
        GameDataLayout.moveUp(place.At("Green"), place.At(""), "custom_songs");

        Assert.Equal("new", File.ReadAllText(place.At("waddamburo/scores.db")));
        Assert.Equal("old", File.ReadAllText(place.At("Green/waddamburo/scores.db")));
        Assert.Equal("new", File.ReadAllText(place.At("custom_songs/Pop/a.tja")));
        Assert.Equal("old", File.ReadAllText(place.At("Green/custom_songs/Pop/a.tja")));
        Assert.Equal("old", File.ReadAllText(place.At("custom_songs/Anime/b.tja"))); // the songs only Green had join
    }

    [Fact]
    public void AFolderThatDoesNotMoveStaysInUse()
    {
        using var place = new Place();
        place.File("Green/waddamburo/scores.db", "scores");
        // The nightly's start: the stable build beside it may be older.
        Assert.Equal(place.At("Green/waddamburo"), GameDataLayout.moveUp(place.At("Green"), place.At(""), "waddamburo", move: false));
        if (OperatingSystem.IsWindows())
            return; // links need rights there
        place.File("Songs/a.tja", "song");
        Directory.CreateSymbolicLink(place.At("Green/custom_songs"), "../Songs");
        Assert.Equal(place.At("Green/custom_songs"), GameDataLayout.moveUp(place.At("Green"), place.At(""), "custom_songs"));
        Assert.True(File.Exists(place.At("Green/custom_songs/a.tja")));
    }

    [Fact]
    public void TheSettingsFollowTheMovedFolders()
    {
        using var place = new Place();
        place.File("waddamburo/config.cfg", "");
        place.File("custom_songs/a.tja", "");
        place.File("Green/waddamburo-nightly/config.cfg", "");
        string green = place.At("Green"), top = place.At("");
        var settings = $"tja_folder = {Path.Combine(green, "custom_songs")}\ncache_folder = {Path.Combine(green, "waddamburo", "cache")}\r\n"
            + $"stock_folders = {Path.Combine(green, "waddamburo-nightly")}|{Path.Combine(green, "data")}";
        Assert.Equal($"tja_folder = {Path.Combine(top, "custom_songs")}\ncache_folder = {Path.Combine(top, "waddamburo", "cache")}\r\n"
            + $"stock_folders = {Path.Combine(green, "waddamburo-nightly")}|{Path.Combine(green, "data")}", GameDataLayout.movedUp(settings, green, top));
    }

    private sealed class Place : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("waddamburo-layout-").FullName;
        public string At(string path) => path.Length == 0 ? _root : Path.Combine([_root, .. path.Split('/')]);
        public void File(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            System.IO.File.WriteAllText(At(path), text);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
