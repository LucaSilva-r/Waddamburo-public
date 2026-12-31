using Waddamburo.Catalog;
using Waddamburo.Game.SongSelect;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Tests;

public sealed class CustomSongOrderTests
{
    [Fact]
    public async Task CustomSongsAreListedByTheirRomaji()
    {
        var root = Directory.CreateTempSubdirectory("waddamburo-order-").FullName;
        try
        {
            void write(string folder, string name, string titles)
            {
                Directory.CreateDirectory(Path.Combine(root, folder, "Pop", name));
                File.WriteAllText(Path.Combine(root, folder, "Pop", name, "a.tja"), $"{titles}\nBPM:120\nCOURSE:Oni\n#START\n1,\n#END");
            }
            write("one", "1", "TITLE:Senbonzakura\nTITLEJA:千本桜");
            write("one", "2", "TITLE:alien alien\nTITLEJA:エイリアンエイリアン");
            write("one", "3", "TITLE:しゃんぷー");
            write("two", "4", "TITLE:BORDERLESS");
            write("two", "5", "TITLE:41 no Sorezore no Mirai");
            using var catalog = new GlobalSongCatalog([new MergedCatalogProvider(
                [new TjaCatalogProvider(Path.Combine(root, "one")), new TjaCatalogProvider(Path.Combine(root, "two"))]) { Content = TjaCatalogProvider.Content }]);

            var view = new SongSelectCatalogView(await catalog.RefreshAsync(), library: SongSourceKind.Tja);

            Assert.Equal(["41 no Sorezore no Mirai", "エイリアンエイリアン", "BORDERLESS", "千本桜", "しゃんぷー"],
                view.Categories.Single(static category => category.Name == "Pop").Songs.Select(static song => song.Descriptor.Title.Primary));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
