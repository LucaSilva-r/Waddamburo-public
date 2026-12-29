using System.Text.Json;
using System.Text.RegularExpressions;

namespace Waddamburo.Architecture.Tests;

public sealed partial class LanguageFileTests
{
    private static readonly string Languages = Path.Combine(FindRoot(), "src", "Waddamburo.App", "Languages");

    private static HashSet<string> keys(string file) => [.. strings(file).Keys];

    // String literals shaped like the English file's keys (its first segments: "menu.", "settings.", ...).
    private static HashSet<string> referenced(HashSet<string> english)
    {
        var prefixes = english.Select(static key => key[..(key.IndexOf('.') + 1)]).ToHashSet();
        // SettingsCatalog.visualRows builds labels from the keys in ArcadeSettings.GreenVisualOptions.
        var visuals = File.ReadAllText(Path.Combine(FindRoot(), "src", "Waddamburo.Game", "Flow", "GreenVisual.cs"));
        return [.. VisualKey().Matches(visuals).Select(static match => "settings." + match.Groups[1].Value),
            .. new[] { Path.Combine("src", "Waddamburo.App"), Path.Combine("games", "green", "app"), Path.Combine("games", "nijiiro", "app") }
            .Select(folder => Path.Combine(FindRoot(), folder)).Where(Directory.Exists)
            .SelectMany(static folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(static path => KeyLiteral().Matches(File.ReadAllText(path)).Select(static match => match.Groups[1].Value))
            // ponytail: file names share the shape ("favourites.txt"); add extensions here as they turn up.
            .Where(literal => prefixes.Any(literal.StartsWith) && !literal.EndsWith(".txt", StringComparison.Ordinal)
                && !literal.EndsWith(".bin", StringComparison.Ordinal) && !literal.EndsWith(".tlb", StringComparison.Ordinal))];
    }

    [Fact]
    public void EveryKeyTheCodeUsesIsInEnglish()
    {
        var english = keys("en.json");
        // Skin-facing Wd names share the shape ("search.revision"): the ones WdNames declares are not language keys.
        var wdNames = KeyLiteral().Matches(File.ReadAllText(Path.Combine(FindRoot(), "src", "Waddamburo.Lumen", "Provider", "WdNames.cs")))
            .Select(static match => match.Groups[1].Value).ToHashSet();
        Assert.DoesNotContain(referenced(english), key => !english.Contains(key) && !wdNames.Contains(key));
    }

    [Fact]
    public void EveryEnglishKeyIsUsed()
    {
        var english = keys("en.json");
        var used = referenced(english);
        // A setting's hint is found through its label's key (key + ".hint").
        Assert.DoesNotContain(english, key => !used.Contains(key) && !(key.EndsWith(".hint", StringComparison.Ordinal) && used.Contains(key[..^5])));
    }

    [Fact]
    public void TranslationsHaveEveryEnglishKeyWithItsValues()
    {
        var english = strings("en.json");
        foreach (var file in Directory.EnumerateFiles(Languages, "*.json").Select(Path.GetFileName))
        {
            var translated = strings(file!);
            Assert.Equal(english.Keys.Order(StringComparer.Ordinal), translated.Keys.Order(StringComparer.Ordinal));
            // The same {0} {1} ... (a missing index would throw when shown).
            foreach (var (key, text) in english)
                Assert.True(indexes(text).SetEquals(indexes(translated[key])), $"{file} {key}");
        }

        static HashSet<string> indexes(string text) => [.. Placeholder().Matches(text).Select(static match => match.Groups[1].Value)];
    }

    private static Dictionary<string, string> strings(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Languages, file)))!;

    [GeneratedRegex(@"\{(\d+)")]
    private static partial Regex Placeholder();

    [GeneratedRegex("\"([a-z_]+(?:\\.[a-z_0-9]+)+)\"")]
    private static partial Regex KeyLiteral();

    [GeneratedRegex("\"(green_show_[a-z_]+)\"")]
    private static partial Regex VisualKey();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Waddamburo.slnx")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
