namespace Waddamburo.Game.SongSelect;

/// <summary>What a song select movie can list (Green's sets it).</summary>
public static class SongSelectLimits
{
    /// <summary>
    /// The most songs one folder holds: its count label has three digits, so a bigger group is split into numbered
    /// parts (SongSelectCatalogView.SplitFolders) and a search lists no more.
    /// </summary>
    public const int MaxFolderSongs = 999;
}
