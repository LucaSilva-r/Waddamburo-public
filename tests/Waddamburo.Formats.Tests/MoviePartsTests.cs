using System.Text.Json.Nodes;
using Waddamburo.Formats.Package;

namespace Waddamburo.Formats.Tests;

/// <summary>A skin's shared parts ("parts:name") are copied into the movie that places them, with what they use.</summary>
public sealed class MoviePartsTests
{
    private const string Parts = """
        // parts
        { "format": 2, "root": "gallery",
          "textures": { "pill": "textures/pill.svg", "unused": "textures/unused.svg" },
          "shapes": { "pill": { "texture": "pill", "rect": [0, 0, 48, 52] }, "lone": { "rect": [0, 0, 1, 1] } },
          "sprites": { "button": { "frames": 1, "scripts": { "0": "scripts/button.as" },
                                   "layers": [ { "character": "pill", "keys": [ { "frame": 0 } ] } ] },
                       "widget": { "frames": 1, "export": "parts:widget" },
                       "gallery": { "frames": 1 } },
          "classes": [ "scripts/widgets.as" ] }
        """;

    [Fact]
    public void CopiesUsedPartsAndWhatTheyUse()
    {
        var json = MovieParts.Resolve("""
            { "format": 2, "root": "main",
              "sprites": { "main": { "frames": 1, "layers": [ { "character": "parts:button", "keys": [ { "frame": 0 } ] } ] } } }
            """, () => Parts);
        var movie = JsonNode.Parse(json)!;

        Assert.Equal("parts:pill", movie["sprites"]!["parts:button"]!["layers"]![0]!["character"]!.GetValue<string>());
        Assert.Equal("parts:scripts/button.as", movie["sprites"]!["parts:button"]!["scripts"]!["0"]!.GetValue<string>());
        Assert.Equal("parts:pill", movie["shapes"]!["parts:pill"]!["texture"]!.GetValue<string>());
        Assert.Equal("parts:textures/pill.svg", movie["textures"]!["parts:pill"]!.GetValue<string>());
        Assert.Null(movie["shapes"]!["parts:lone"]);
        Assert.Null(movie["sprites"]!["parts:gallery"]);
        Assert.Null(movie["textures"]!["parts:unused"]);
        MoviePackage.Assemble(json, _ => "");
    }

    [Fact]
    public void BringsInScriptAttachedPartsWithTheirClasses()
    {
        var json = MovieParts.Resolve("""
            { "format": 2, "root": "main", "uses": [ "parts:widget" ], "classes": [ "scripts/own.as" ],
              "sprites": { "main": { "frames": 1 } } }
            """, () => Parts);
        var movie = JsonNode.Parse(json)!;

        Assert.Equal("parts:widget", movie["sprites"]!["parts:widget"]!["export"]!.GetValue<string>());
        Assert.Equal(["scripts/own.as", "parts:scripts/widgets.as"], movie["classes"]!.AsArray().Select(static file => file!.GetValue<string>()));
        Assert.Null(movie["uses"]);
        Assert.Throws<FormatException>(() => MovieParts.Resolve("""{ "format": 2, "root": "main", "uses": [ "widget" ], "sprites": { "main": { "frames": 1 } } }""", () => Parts));
    }

    [Fact]
    public void LeavesPlainMoviesAloneAndNamesAMissingPart()
    {
        const string plain = """{ "format": 2, "root": "main", "sprites": { "main": { "frames": 1 } } }""";
        Assert.Same(plain, MovieParts.Resolve(plain, () => throw new InvalidOperationException("not asked")));
        var missing = """{ "format": 2, "root": "main", "sprites": { "main": { "frames": 1, "layers": [ { "character": "parts:nope", "keys": [ { "frame": 0 } ] } ] } } }""";
        Assert.Contains("nope", Assert.Throws<FormatException>(() => MovieParts.Resolve(missing, () => Parts)).Message);
        Assert.Throws<FormatException>(() => MovieParts.Resolve(missing, () => null));
    }
}
