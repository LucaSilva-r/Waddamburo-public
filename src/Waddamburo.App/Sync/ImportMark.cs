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

    /// <summary>The import ended with everything there. Songs an earlier one finished stay finished.</summary>
    public static void Finish(string folder, bool songs)
    {
        if (songs || !Finished(folder, songs: true))
            File.WriteAllText(whole(folder), songs ? Songs : Screens);
    }

    /// <summary>Whether a folder can be played from (its songs too, when asked). One no import filled always can.</summary>
    public static bool Finished(string folder, bool songs) => !File.Exists(Source(folder))
        || File.Exists(whole(folder)) && File.ReadAllText(whole(folder)) is var what && (what == Songs || !songs && what == Screens);
}
