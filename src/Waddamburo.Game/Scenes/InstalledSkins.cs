using Waddamburo.Lumen.Provider;

namespace Waddamburo.Game.Scenes;

public sealed record InstalledSkin(string Folder, SkinInfo? Info, string? Root = null)
{
    public string Name => Info?.Name ?? Folder;
    public bool Compatible => Info?.Contract == WdNames.Contract;
}

public static class InstalledSkins
{
    /// <summary>Where the bundled skins are when not beside the executable (Android: copied out of the APK's assets).</summary>
    public static string? ContentOverride { get; set; }

    // A Windows single-file release extracts its packaged content alongside its managed assemblies.
    // Location is empty in a single-file app: the base directory then (IL3000 is the case handled).
#pragma warning disable IL3000
    public static string ContentDirectory => ContentOverride ?? (Path.GetDirectoryName(typeof(InstalledSkins).Assembly.Location) is { Length: > 0 } path
        ? path : AppContext.BaseDirectory);
#pragma warning restore IL3000
    public static string Bundled => Path.Combine(ContentDirectory, "movies");
    public static string Starter => Path.Combine(ContentDirectory, "skins", "starter");

    /// <summary>The Green frontend's own overlay movies (indicator/scores, notices…), drawn over Green's movies.</summary>
    public static string GreenOverlays => Path.Combine(ContentDirectory, "skins", "green");

    public static InstalledSkin[] List(string home)
    {
        var root = Path.Combine(home, "skins");
        return Directory.Exists(root) ? Directory.GetDirectories(root)
            .Select(path => new InstalledSkin(Path.GetFileName(path), SkinInfo.Read(path)))
            .OrderBy(skin => skin.Name, StringComparer.OrdinalIgnoreCase).ToArray() : [];
    }

    // The skins the settings offer: the player's, then the bundled Starter (a player folder of that name wins).
    public static InstalledSkin[] Choices(string home) => [.. List(home),
        .. Directory.Exists(Starter) && !Directory.Exists(Path.Combine(home, "skins", "starter"))
            ? [new InstalledSkin("starter", SkinInfo.Read(Starter), Starter)] : (InstalledSkin[])[]];

    /// <summary>
    /// The skin's folder: one in development, else the one chosen in the settings. <paramref name="embedded"/>
    /// (Waddamburo's frontend): no choice is the skin bundled with the app, which a movies folder in the user's home does not
    /// override (null: the bundled one alone). Green's frontend: that folder's movie packages replace the game's.
    /// </summary>
    public static (string? Root, bool Rejected) Choose(string? home, string folder, string? development, bool embedded = false)
    {
        var legacy = home is null || embedded ? null : Path.Combine(home, "movies");
        if (development is not null)
            return SkinInfo.Read(development)?.Contract == WdNames.Contract ? (development, false) : (legacy, true);
        if (home is null) return (null, folder.Length > 0);
        if (folder.Length == 0) return (legacy, false);
        if (Choices(home).FirstOrDefault(skin => skin.Folder == folder && skin.Compatible) is { } chosen)
            return (chosen.Root ?? Path.Combine(home, "skins", folder), false);
        return (legacy, true);
    }
}
