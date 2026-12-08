using Waddamburo.Game.Scenes;

namespace Waddamburo.Game.Tests;

public sealed class InstalledSkinsTests
{
    [Fact]
    public void OnlyInstalledCompatibleFoldersCanOverrideTheDefault()
    {
        var home = Directory.CreateTempSubdirectory();
        try
        {
            var skin = home.CreateSubdirectory("skins/my-skin");
            File.WriteAllText(Path.Combine(skin.FullName, "skin.json"), """{"name":"My skin","contract":2}""");
            Assert.Equal((skin.FullName, false), InstalledSkins.Choose(home.FullName, skin.Name, null));
            Assert.Equal((skin.FullName, false), InstalledSkins.Choose(home.FullName, "missing", skin.FullName));
            Assert.True(InstalledSkins.Choose(home.FullName, "../my-skin", null).Rejected);
            // Waddamburo's frontend with no choice: the bundled skin alone, never the home's movies folder.
            Assert.Equal(((string?)null, false), InstalledSkins.Choose(home.FullName, "", null, embedded: true));
            Assert.Equal((Path.Combine(home.FullName, "movies"), false), InstalledSkins.Choose(home.FullName, "", null));
            File.WriteAllText(Path.Combine(skin.FullName, "skin.json"), """{"contract":1}""");
            Assert.Equal((Path.Combine(home.FullName, "movies"), true), InstalledSkins.Choose(home.FullName, skin.Name, null));
        }
        finally { home.Delete(true); }
    }
}
