using Waddamburo.App.Home;
using Waddamburo.Game.Flow;

namespace Waddamburo.App.Tests;

/// <summary>The language is the whole process's: no other test reads texts meanwhile.</summary>
[CollectionDefinition(nameof(SettingsLanguageTests), DisableParallelization = true)]
public sealed class SettingsLanguageGroup;

[Collection(nameof(SettingsLanguageTests))]
public sealed class SettingsLanguageTests
{
    /// <summary>The labels follow a language set after the catalog was first touched (v0.41.0 kept them in English).</summary>
    [Fact]
    public void LabelsFollowTheLanguage()
    {
        var before = Strings.Language;
        try
        {
            foreach (var language in new[] { "en", "ja", "en" })
            {
                Strings.Use(language);
                Assert.Contains(SettingsCatalog.On(SettingsPage.General, new ArcadeSettings()), static setting => setting.Label == Strings.T("settings.language"));
            }
            Assert.NotEqual("言語", Strings.T("settings.language"));
        }
        finally
        {
            Strings.Use(before);
        }
    }
}
