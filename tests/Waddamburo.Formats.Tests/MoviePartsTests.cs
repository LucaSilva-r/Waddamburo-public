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
                       "gallery": { "frames": 1 } } }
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
    public void LeavesPlainMoviesAloneAndNamesAMissingPart()
    {
        const string plain = """{ "format": 2, "root": "main", "sprites": { "main": { "frames": 1 } } }""";
        Assert.Same(plain, MovieParts.Resolve(plain, () => throw new InvalidOperationException("not asked")));
        var missing = """{ "format": 2, "root": "main", "sprites": { "main": { "frames": 1, "layers": [ { "character": "parts:nope", "keys": [ { "frame": 0 } ] } ] } } }""";
        Assert.Contains("nope", Assert.Throws<FormatException>(() => MovieParts.Resolve(missing, () => Parts)).Message);
        Assert.Throws<FormatException>(() => MovieParts.Resolve(missing, () => null));
    }
}
