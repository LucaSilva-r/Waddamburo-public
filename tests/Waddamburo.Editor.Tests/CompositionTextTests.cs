using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor.Tests;

public sealed class CompositionTextTests
{
    [Fact]
    public void LocalStyleLibraryKeepsBundledCaptionOutlines()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var bundled = root.CreateSubdirectory("bundled");
            File.WriteAllText(Path.Combine(bundled.FullName, "text.json"),
                """{"format":1,"styles":{"title":{"layers":[{"grow":4,"color":"#ff0000"},{"color":"#ffffff"}]},"accent":{"size":16}}}""");
            File.WriteAllText(Path.Combine(root.FullName, "text.json"), """{"format":1,"styles":{"accent":{"size":32}}}""");
            var library = SkinText.Find([root.FullName, bundled.FullName]);
            Assert.Equal(0xff0000ffu, library.Resolve("""{"style":"title"}""", 24, 'c', 0xffffff).Style.Layers[0].Top);
            Assert.Equal(32, library.Resolve("""{"style":"accent"}""", 24, 'c', 0xffffff).Style.Size);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void SavedAppearanceTracksGlobalEditsAndKeepsLocalOverrides()
    {
        var previous = SkinText.Current;
        try
        {
            SkinText theme(string color) => SkinText.Parse(
                """{"format":1,"styles":{"accent":{"color":"COLOUR","slant":0.2}}}""".Replace("COLOUR", color),
                Path.GetTempPath());
            SkinText.Current = theme("#ff0000");
            var saved = System.Text.Json.Nodes.JsonNode.Parse("""
                {"Boxes":[{"Settings":{"appearance":"accent","color":"#ff0000","slant":0.4}}]}
                """);
            var composition = TextureTextComposition.Read(saved, 64, 32);
            SkinText.Current = theme("#00ff00");
            var reopened = TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(composition.Encode()), 64, 32);
            var style = Assert.Single(reopened.Boxes).Typography().Style;
            Assert.Equal(0x00ff00ffu, style.Layers[^1].Top);
            Assert.Equal(.4f, style.Slant);
        }
        finally { SkinText.Current = previous; }
    }

    [Fact]
    public void ReplacingHighlightedJapaneseWithLongerTextKeepsFormatting()
    {
        var caption = new CompositionText("Use [color=#ffaa00]カード[/color] now", true, _ => false);
        caption.Edit("Use game card now", 13);
        Assert.Equal("Use [color=#ffaa00]game card[/color] now", caption.Encode());
        caption.Format(9, 13, "i");
        Assert.Equal("Use [color=#ffaa00]game [i]card[/i][/color] now", caption.Encode());
        caption.Format(4, 13, null);
        Assert.Equal("Use game card now", caption.Encode());
    }

    [Fact]
    public void PlainBracketsAndSupplementaryCharactersRoundTrip()
    {
        var caption = new CompositionText("[i] 🥁 hi", false, _ => false);
        caption.Format(4, 6, "style=accent");
        var reopened = new CompositionText(caption.Encode(), true, name => name == "accent");
        Assert.Equal(caption.Text, reopened.Text);
        Assert.Equal(caption.Encode(), reopened.Encode());
    }

    [Fact]
    public void InsertingRepeatedLetterPreservesFormattingAtTheCaret()
    {
        var caption = new CompositionText("a[i]a[/i]a", true, _ => false);
        caption.Edit("aaaa", 1);
        Assert.Equal("aa[i]a[/i]a", caption.Encode());
        caption.Edit("aaaaa", 4);
        Assert.Equal("aa[i]aa[/i]a", caption.Encode());
    }
}
