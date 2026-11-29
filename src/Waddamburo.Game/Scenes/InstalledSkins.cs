using Waddamburo.Lumen.Provider;

namespace Waddamburo.Game.Scenes;

public sealed record InstalledSkin(string Folder, SkinInfo? Info)
{
    public string Name => Info?.Name ?? Folder;
    public bool Compatible => Info?.Contract == WdNames.Contract;
}

public static class InstalledSkins
{
    public static InstalledSkin[] List(string home)
    {
        var root = Path.Combine(home, "skins");
        return Directory.Exists(root) ? Directory.GetDirectories(root)
            .Select(path => new InstalledSkin(Path.GetFileName(path), SkinInfo.Read(path)))
            .OrderBy(skin => skin.Name, StringComparer.OrdinalIgnoreCase).ToArray() : [];
    }

    public static (string? Root, bool Rejected) Choose(string? home, string folder, string? development)
    {
        if (development is not null) return (development, false);
        if (home is null) return (null, folder.Length > 0);
        var legacy = Path.Combine(home, "movies");
        if (folder.Length == 0) return (legacy, false);
        if (List(home).Any(skin => skin.Folder == folder && skin.Compatible))
            return (Path.Combine(home, "skins", folder), false);
        return (legacy, true);
    }
}
