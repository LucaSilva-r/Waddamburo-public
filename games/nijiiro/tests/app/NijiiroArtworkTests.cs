using Waddamburo.App.Frontends;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Tests;

public sealed class NijiiroArtworkTests
{
    private static readonly string[] PartKinds = ["shapes", "texts", "sprites"];

    [Fact]
    public void ShapesAndPartsOfThemAreNamedInOneString()
    {
        Assert.Equal(("result/result_reward", 79u, null), NijiiroArtwork.Parse("result/result_reward#79"));
        Assert.Equal(("entry/entry", 12u, (0, 40, 1918, 200)), NijiiroArtwork.Parse("entry/entry#12@0,40,1918,200"));
        foreach (var bad in new[] { "", "entry/entry", "#3", "a#b", "a#1@1,2,3", "a#1@1,2,0,4", "a#1@-1,2,3,4", "a#1@1,1,1,1@1" })
            Assert.Null(NijiiroArtwork.Parse(bad));
    }

    [Fact]
    public void ShippedTableNamesRealShapesAndSurvivesAMissingInstallation()
    {
        var folder = NijiiroModule.Scripts;
        var table = NijiiroArtwork.Read(File.ReadAllText(Path.Combine(folder, "art.json")));
        Assert.NotEmpty(table);
        Assert.All(table, static entry => Assert.NotNull(NijiiroArtwork.Parse(entry.Value.Shape)));
        Assert.All(table.Values.Where(static art => art.Frame is not null), art => Assert.True(File.Exists(Path.Combine(folder, art.Frame!)), art.Frame));
        var art = new NijiiroArtwork(folder, Path.Combine(folder, "none"));
        Assert.All(table.Keys, file => Assert.Null(art.Texture(file, 0)));
    }

    [Fact]
    public void ASmallPictureIsNamedWithoutAFrame()
    {
        var table = NijiiroArtwork.Read("""{ "a.svg": { "art": "m/n#1", "sharp": true }, "b.svg": "m/n#2" }""");
        Assert.Equal(new NijiiroArtwork.Art("m/n#1", Sharp: true), table["a.svg"]);
        Assert.Equal(new NijiiroArtwork.Art("m/n#2"), table["b.svg"]);
    }

    [Fact]
    public void NijiirosPartsHaveEveryPartOfGreens()
    {
        // Green's packages play with Nijiiro's parts: one missing there breaks them on that frontend only.
        static HashSet<string> parts(string skin)
        {
            var json = JsonNode.Parse(File.ReadAllText(Path.Combine(skin, "parts", "movie.json")), documentOptions:
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
            return [.. PartKinds.SelectMany(kind => json[kind]!.AsObject().Select(part => $"{kind}/{part.Key}"))];
        }
        Assert.Empty(parts(InstalledSkins.GreenOverlays).Except(parts(NijiiroModule.Scripts)));
    }
}
