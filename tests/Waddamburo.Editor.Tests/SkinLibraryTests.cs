using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor.Tests;

public sealed class SkinLibraryTests
{
    [Fact]
    public void NewSkinsAreIndependentAndKeepTheirPreviews()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var source = root.CreateSubdirectory("template");
            File.WriteAllText(Path.Combine(source.FullName, ".git"), "private");
            File.WriteAllText(Path.Combine(source.CreateSubdirectory("previews").FullName, "entry.json"), "{}");
            var library = new SkinLibrary(root.FullName, source.FullName, source.FullName);
            var first = library.Create("My Skin", "Player", true);
            Assert.Equal("my-skin", Path.GetFileName(first));
            Assert.Equal("my-skin-2", Path.GetFileName(library.Create("My Skin", "Player", false)));
            Assert.Equal(new SkinInfo("My Skin", "Player", "0.1.0", 2), SkinInfo.Read(first));
            Assert.False(File.Exists(Path.Combine(first, ".git")));
            Assert.True(File.Exists(Path.Combine(first, "previews", "entry.json")));
            Assert.False(File.Exists(Path.Combine(source.FullName, "skin.json")));
        }
        finally { root.Delete(true); }
    }
}
