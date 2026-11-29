using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

/// <summary>What movie.json declares instead of scripting it: a bound field's format, "show", "on".</summary>
public sealed class DeclaredTests
{
    private const string Movie = """
        {
          "format": 2, "root": "main",
          "textures": { "t": "t.png" },
          "shapes": { "box": { "texture": "t", "rect": [0, 0, 10, 10] } },
          "texts": { "score": { "rect": [0, 0, 200, 30], "bind": "play.score", "format": "{,} pts", "empty": "0" } },
          "sprites": {
            "doors": { "frames": 3, "labels": { "close": 1, "open": 2 },
                       "on": { "transition.phase": { "cover": "close", "reveal": "open" } },
                       "scripts": { "0": "stop.as", "1": "close.as", "2": "open.as" },
                       "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
            "flash": { "frames": 2, "labels": { "hit": 1 }, "on": { "note.judged@1": { "good": "hit" } },
                       "scripts": { "0": "stop.as", "1": "hit.as" },
                       "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
            "main": { "frames": 1, "scripts": { "0": "stop.as" },
                      "layers": [ { "character": "score", "name": "score", "keys": [ { "frame": 0 } ] },
                                  { "character": "box", "name": "gogo", "show": "play.goGo", "keys": [ { "frame": 0 } ] },
                                  { "character": "box", "name": "master", "show": { "play.branch": ["expert", "master"] }, "keys": [ { "frame": 0 } ] },
                                  { "character": "doors", "name": "doors", "keys": [ { "frame": 0 } ] },
                                  { "character": "flash", "name": "flash", "keys": [ { "frame": 0 } ] } ] }
          }
        }
        """;

    private static LumenPlayer load()
    {
        // A labelled frame says it was reached.
        var assembled = MoviePackage.Assemble(Movie, file => file == "stop.as" ? "stop();" : $"_root.at = \"{file[..^3]}\"; stop();");
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(1));
        Assert.Empty(read.Diagnostics);
        return new LumenPlayer(read.Value, 1280, 720)
        {
            Shows = assembled.Shows.ToDictionary(static each => (each.Sprite, (long)each.Depth), static each => each.Show),
            Ons = assembled.Ons.ToDictionary(static each => each.Sprite, static each => each.On),
        };
    }

    [Fact]
    public void ABoundFieldIsFormatted()
    {
        Assert.Equal("1,004,280 pts", LumenFormat.Apply("{,} pts", LumenHostValue.FromNumber(1004280), "1004280"));
        Assert.Equal("92.5%", LumenFormat.Apply("{%.1}", LumenHostValue.FromNumber(0.925), "0.925"));
        Assert.Equal("+12", LumenFormat.Apply("+{}", LumenHostValue.FromNumber(12), "12"));
    }

    [Fact]
    public void LayersShowByStateAndSpritesJumpOnChangesAndEvents()
    {
        var player = load();
        player.Advance();
        Assert.False(player.TryGetInstanceBounds("gogo", out _));
        Assert.False(player.TryGetInstanceBounds("master", out _));
        player.Publish("play.goGo", LumenHostValue.FromBoolean(true));
        player.Publish("play.branch", LumenHostValue.FromString("master"));
        player.Advance();
        Assert.True(player.TryGetInstanceBounds("gogo", out _));
        Assert.True(player.TryGetInstanceBounds("master", out _));
        player.Publish("play.branch", LumenHostValue.FromString("normal"));
        player.Advance();
        Assert.False(player.TryGetInstanceBounds("master", out _));

        player.Publish("transition.phase", LumenHostValue.FromString("cover"));
        player.Advance();
        Assert.Equal("close", player.ReadScriptValue("at"));
        player.Publish("transition.phase", LumenHostValue.FromString("reveal"));
        player.Advance();
        Assert.Equal("open", player.ReadScriptValue("at"));

        player.EmitFor(1, "note.judged", LumenHostValue.FromString("bad")); // no rule for a bad
        Assert.Equal("open", player.ReadScriptValue("at"));
        player.EmitFor(1, "note.judged", LumenHostValue.FromString("good"));
        Assert.Equal("hit", player.ReadScriptValue("at"));
    }
}
