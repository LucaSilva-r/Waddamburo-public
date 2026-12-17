using Waddamburo.Catalog;

namespace Waddamburo.Skins.Green.Screens;

/// <summary>What Green's song select movie can list.</summary>
public static class SongSelectLimits
{
    /// <summary>
    /// The most songs one folder holds: its count label has three digits, so a bigger group is split into numbered
    /// parts (SongSelectCatalogView.SplitFolders) and a search lists no more.
    /// </summary>
    public const int MaxFolderSongs = 999;

    private static readonly TaikoCourse[] Slots = [TaikoCourse.Easy, TaikoCourse.Normal, TaikoCourse.Hard, TaikoCourse.Oni];

    /// <summary>
    /// A song as Green's song select lists it: one chart a course. An osu! set (any number of Oni charts, in star order)
    /// is dealt into entries of four, its charts filling Easy, Normal, Hard and Oni (only slots: every osu! chart is still
    /// judged as Oni); Ura is never used, the song select only reveals it by pressing right on Oni. Other songs as they are.
    /// The rewritten song select (<see cref="GreenSongSelectRewrite"/>) pages a set's charts itself: one entry.
    /// </summary>
    public static IEnumerable<SongDescriptor> Entries(SongDescriptor song)
    {
        if (!song.Key.Source.IsOsu() || GreenSongSelectRewrite.Script is not null)
            return [song];
        return song.Charts.Chunk(Slots.Length).Select(entry => song.WithCharts(entry.Select(static (chart, slot) => chart.InCourse(Slots[slot]))));
    }
}
