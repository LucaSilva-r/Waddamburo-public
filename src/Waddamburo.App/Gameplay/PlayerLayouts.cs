using Waddamburo.Catalog;

namespace Waddamburo.App.Gameplay;

/// <summary>
/// The player's gameplay layouts: &lt;modcharts&gt;/layouts/&lt;name&gt;.wddmod for one player, layouts-2p for two (applied
/// alike to both lanes), one of each active (the settings' layout and layout_2p). Those are Green's; Nijiiro's are in
/// layouts-nijiiro and layouts-nijiiro-2p. Waiwai has none.
/// </summary>
internal static class PlayerLayouts
{
    // A slash cannot occur in a saved layout's file name on any platform.
    public const string FourThree = "builtin/4x3";

    public const string Green = "layouts", Nijiiro = "layouts-nijiiro";

    /// <summary>Every game's folders, one player's and two players'.</summary>
    public static readonly string[] FolderNames = [Name(Green, false), Name(Green, true), Name(Nijiiro, false), Name(Nijiiro, true)];

    public static string Name(string game, bool twoPlayers) => twoPlayers ? game + "-2p" : game;

    /// <summary>The folder of one player's (or two players') layouts for a game; the functions below take it.</summary>
    public static string Folder(string modcharts, bool twoPlayers = false, string game = Green) => Path.Combine(modcharts, Name(game, twoPlayers));

    public static void EnsureFolders(string modcharts)
    {
        foreach (var name in FolderNames) Directory.CreateDirectory(Path.Combine(modcharts, name));
    }

    public static string PathOf(string folder, string name) => Path.Combine(folder, name + ChartModFile.Extension);

    /// <summary>The saved layouts' names, in name order.</summary>
    public static IReadOnlyList<string> Names(string folder) => Directory.Exists(folder)
        ? [.. Directory.EnumerateFiles(folder, "*" + ChartModFile.Extension)
            .Select(static path => Path.GetFileNameWithoutExtension(path)).Order(StringComparer.CurrentCultureIgnoreCase)]
        : [];

    /// <summary>A new empty layout ("Layout n", the first free n); its name.</summary>
    public static string Create(string folder)
    {
        var name = Enumerable.Range(1, 999).Select(static n => $"Layout {n}").First(name => !File.Exists(PathOf(folder, name)));
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(PathOf(folder, name), ChartModFile.Write(new Dictionary<string, System.Collections.Immutable.ImmutableArray<ChartModKeyframe>>()));
        return name;
    }

    public static void Remove(string folder, string name)
    {
        if (name != FourThree && File.Exists(PathOf(folder, name))) File.Delete(PathOf(folder, name));
    }

    /// <summary>
    /// Renames a layout; null when <paramref name="name"/> can't be a file name or is taken (the old one is kept).
    /// </summary>
    public static string? Rename(string folder, string from, string name)
    {
        name = name.Trim();
        if (from == FourThree || name.Length == 0 || name.Length > 64 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
            return null;
        if (name == from) return name;
        if (File.Exists(PathOf(folder, name))) return null;
        File.Move(PathOf(folder, from), PathOf(folder, name));
        return name;
    }

    /// <summary>
    /// The single layout of earlier versions (modcharts/layout.wddmod) moved in as "My layout"; its name, or null when
    /// there was none.
    /// </summary>
    public static string? Migrate(string modcharts)
    {
        var legacy = Path.Combine(modcharts, "layout" + ChartModFile.Extension);
        if (!File.Exists(legacy)) return null;
        var folder = Folder(modcharts);
        Directory.CreateDirectory(folder);
        var name = Enumerable.Range(1, 999).Select(static n => n == 1 ? "My layout" : $"My layout {n}")
            .First(name => !File.Exists(PathOf(folder, name)));
        File.Move(legacy, PathOf(folder, name));
        return name;
    }
}

/// <summary>Read-only layout mirrors. Saved selections refer to a sender and name, never an absolute path.</summary>
internal sealed class SyncedLayouts
{
    private readonly Dictionary<string, Dictionary<string, string>> _paths = // by folder name
        PlayerLayouts.FolderNames.ToDictionary(static name => name, static _ => new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);

    public SyncedLayouts(IEnumerable<string> libraries)
    {
        foreach (var library in libraries)
        {
            var device = Directory.GetParent(library)!.Name;
            foreach (var file in Sync.SyncLibrary.ForLayouts(library).Files())
            {
                _paths[file.Path[..file.Path.IndexOf('/')]][$"sync/{device}/{Path.GetFileNameWithoutExtension(file.Full)}"] = file.Full;
            }
        }
    }

    public static bool IsSynced(string key) => key.StartsWith("sync/", StringComparison.Ordinal);

    public static string Display(string key) => IsSynced(key) ? Strings.T("layouts.synced", Path.GetFileName(key)) : key;

    public IEnumerable<string> Keys(string localFolder) => _paths[Path.GetFileName(localFolder)].Keys
        .OrderBy(static key => Path.GetFileName(key), StringComparer.CurrentCultureIgnoreCase);

    public string? Resolve(string localFolder, string key) =>
        IsSynced(key) ? _paths[Path.GetFileName(localFolder)].GetValueOrDefault(key)
        : Path.GetFileName(key) == key ? PlayerLayouts.PathOf(localFolder, key) : null;
}
