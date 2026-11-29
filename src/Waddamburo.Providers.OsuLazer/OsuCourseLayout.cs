namespace Waddamburo.Providers.OsuLazer;

/// <summary>
/// How osu! difficulties show as Taiko charts: every one is an Oni chart (osu! difficulties follow no Taiko course
/// scheme, and they are judged as Oni), its stars osu!'s star rating. A song select with one chart a course deals a set's
/// charts out itself (Green's: SongSelectLimits.Entries).
/// </summary>
public static class OsuCourseLayout
{
    /// <summary>The star level shown (1-10): osu!'s own star rating, rounded.</summary>
    public static int Level(double stars) =>
        double.IsFinite(stars) && stars >= 0 ? (int)Math.Clamp(Math.Round(stars, MidpointRounding.AwayFromZero), 1, 10) : 1;
}
