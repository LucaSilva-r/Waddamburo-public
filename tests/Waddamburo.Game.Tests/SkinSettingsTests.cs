using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Game.Tests;

public sealed class SkinSettingsTests
{
    private const string Manifest = """
        { "name": "Test", "contract": 2, "settings": [
          { "key": "clock", "label": "Clock", "type": "toggle", "default": true },
          { "key": "accent", "label": "Accent", "type": "choice", "choices": ["red", "blue"] },
          { "key": "dim", "label": "Dim", "type": "number", "min": 0, "max": 100, "step": 10, "default": 50, "unit": "%" }
        ] }
        """;

    [Fact]
    public void SkinSettingsStepSaveAndReload()
    {
        var home = Directory.CreateTempSubdirectory("waddamburo-skin").FullName;
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(home, "skins", "test")).FullName;
            File.WriteAllText(Path.Combine(root, "skin.json"), Manifest);
            var settings = SkinSettings.Load([null, root], home);
            Assert.Equal("Test", settings.Name);
            Assert.Equal(["clock", "accent", "dim"], settings.Options.Select(static o => o.Key));
            Assert.True(settings.Get("clock")!.GetValue<bool>());
            Assert.Equal("red", settings.Get("accent")!.GetValue<string>());
            Assert.Null(settings.Get("missing"));

            var dim = settings.Options[2];
            settings.Set(dim, dim.Stepped(settings.Get("dim")!, 1));
            settings.Set(dim, dim.Stepped(settings.Get("dim")!, 1));
            Assert.Equal("70%", dim.Show(settings.Get("dim")!));
            var accent = settings.Options[1];
            settings.Set(accent, accent.Stepped(settings.Get("accent")!, 1));
            settings.Set(accent, accent.Stepped(settings.Get("accent")!, 1)); // stays at the last choice

            var again = SkinSettings.Load([root], home);
            Assert.Equal(70, again.Get("dim")!.GetValue<double>());
            Assert.Equal("blue", again.Get("accent")!.GetValue<string>());
            Assert.True(again.Get("clock")!.GetValue<bool>());
            Assert.True(File.Exists(Path.Combine(home, "skin_settings", "test.json")));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void BadSettingsAreRefused()
    {
        Assert.Throws<InvalidDataException>(() => SkinOption.Parse(JsonNode.Parse("""[{ "key": "a", "type": "slider" }]""")));
        Assert.Throws<InvalidDataException>(() => SkinOption.Parse(JsonNode.Parse("""[{ "key": "a", "type": "choice" }]""")));
        Assert.Throws<InvalidDataException>(() => SkinOption.Parse(JsonNode.Parse("""[{ "key": "a", "type": "toggle", "default": 3 }]""")));
    }
}
