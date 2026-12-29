namespace Waddamburo.App.Sync;

/// <summary>
/// What an import on this device left in the folder it fills: the archive it is from, and once it ended whole, that. A
/// folder with the first alone was cancelled or cut midway, and is not to be played from.
/// </summary>
public static class ImportMark
{
    private const string Songs = "songs", Screens = "screens";

    /// <summary>Names the archive the folder is being filled from: another one starts over.</summary>
    public static string Source(string folder) => Path.Combine(folder, "import-source.txt");

    private static string whole(string folder) => Path.Combine(folder, "import-whole.txt");

    /// <summary>The import ended with these parts there; those an earlier one finished stay finished.</summary>
    public static void Finish(string folder, bool screens, bool songs) =>
        File.WriteAllLines(whole(folder), parts(folder).Concat([.. screens ? [Screens] : Array.Empty<string>(), .. songs ? [Songs] : Array.Empty<string>()]).Distinct().ToArray());

    /// <summary>Whether a folder's screens, or its songs, can be used. What no import filled always can.</summary>
    public static bool Finished(string folder, bool songs) => !File.Exists(Source(folder)) || parts(folder).Contains(songs ? Songs : Screens);

    private static string[] parts(string folder) => File.Exists(whole(folder)) ? File.ReadAllLines(whole(folder)) : [];
}
