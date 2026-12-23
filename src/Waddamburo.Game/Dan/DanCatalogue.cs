using System.Text.Json;
using Waddamburo.Catalog;

namespace Waddamburo.Game.Dan;

/// <summary>TaikOnline's dan dojo catalogue (GET api/wdb/dan): every series' courses, as served.</summary>
public sealed record DanCatalogue(List<DanSeries> Series)
{
    /// <summary>The catalogue saved at <paramref name="path"/> (null: none yet, or unreadable).</summary>
    public static DanCatalogue? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), DanJson.Default.DanCatalogue);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Keeps the catalogue for offline starts; a failed save only costs that.</summary>
    public void Save(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, DanJson.Default.DanCatalogue));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Could not save the dan courses: {exception.Message}");
        }
    }
}

/// <summary>One game version's list of courses.</summary>
public sealed record DanSeries(string Id, string Name, List<DanCourse> Courses);

/// <summary>
/// A course: its level is the list's slot (1-25 ranks, above them extras). <paramref name="Hash"/> changes
/// with its songs or requirements, so a pass never carries over to a changed course.
/// </summary>
public sealed record DanCourse(int Level, string Name, string Hash, List<DanRequirement> Requirements, List<DanCourseSong> Songs, string? Rules = null)
{
    /// <summary>Nijiiro's series ("nijiiro" rules), whose gauge differs from Green's and before.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ExactGauge => Rules == "nijiiro";

    /// <summary>The course's board in the movies: every series' ranks use Green's.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Rank => DanRanks.Of(Name);
}

/// <summary>
/// One requirement: red and gold hold a value for the whole course, or one per song. 0 = none at that level
/// or for that song. "bads" and "oks" must stay under their value, the rest reach it.
/// </summary>
public sealed record DanRequirement(string Type, int[] Red, int[] Gold);

/// <summary>A course's song: the game's song id and course, and the chart hashes that count for it.</summary>
public sealed record DanCourseSong(string SongKey, int Course, string? Title, int Notes, List<string> Charts);

/// <summary>A chart of the player's library, for matching against the catalogue.</summary>
public sealed record DanLibraryChart(string SongKey, int Course, ChartKey Chart, string Sha256);

public enum DanSongState
{
    /// <summary>The library has a chart that counts for this song.</summary>
    Playable,
    /// <summary>The library has this song and course, but as a chart that does not count.</summary>
    DifferentChart,
    Missing,
}

/// <summary>A course song against the library: <see cref="Chart"/> is what to play when playable.</summary>
public sealed record DanSongStatus(DanCourseSong Song, DanSongState State, ChartKey? Chart, string? Sha256 = null)
{
    /// <summary>The stars of the chart played in <paramref name="song"/>, else of its chart in the course's difficulty.</summary>
    public int? LevelIn(SongDescriptor? song) =>
        (song?.Charts.FirstOrDefault(chart => chart.Key == Chart) ?? song?.Charts.FirstOrDefault(chart => (int?)chart.Course == Song.Course))?.Level;
}

/// <summary>A course is playable only when all its songs are: a play that could not count is never offered.</summary>
public sealed record DanCourseStatus(DanCourse Course, IReadOnlyList<DanSongStatus> Songs)
{
    public bool Playable => Songs.All(static song => song.State == DanSongState.Playable);

    /// <summary>The player's charts against a course. A chart counts by its hash alone, whatever its song id.</summary>
    public static DanCourseStatus Of(DanCourse course, IReadOnlyCollection<DanLibraryChart> library)
    {
        ArgumentNullException.ThrowIfNull(course);
        ArgumentNullException.ThrowIfNull(library);
        return new DanCourseStatus(course, course.Songs.Select(song =>
        {
            // Identical charts can accompany distinct recordings in an embedded course.
            var counted = library.FirstOrDefault(chart => chart.SongKey == song.SongKey && song.Charts.Contains(chart.Sha256, StringComparer.Ordinal))
                ?? library.FirstOrDefault(chart => song.Charts.Contains(chart.Sha256, StringComparer.Ordinal));
            if (counted is not null)
                return new DanSongStatus(song, DanSongState.Playable, counted.Chart, counted.Sha256);
            return new DanSongStatus(song, library.Any(chart => chart.Course == song.Course
                && string.Equals(chart.SongKey, song.SongKey, StringComparison.Ordinal))
                ? DanSongState.DifferentChart : DanSongState.Missing, null);
        }).ToList());
    }
}

/// <summary>The dan movies' rank numbers (their DANI_LABEL), which every series shares: older names go on Green's boards.</summary>
public static class DanRanks
{
    /// <summary>A course that is no rank: a challenge board, named by the host.</summary>
    public const int Challenge = 29;

    private static readonly Dictionary<string, int> Ranks = new(StringComparer.Ordinal)
    {
        ["初級"] = 0, ["十級"] = 1, ["九級"] = 2, ["八級"] = 3, ["七級"] = 4, ["六級"] = 5, ["五級"] = 6, ["四級"] = 7, ["三級"] = 8,
        ["二級"] = 9, ["一級"] = 10, ["４級"] = 7, ["３級"] = 8, ["２級"] = 9, ["１級"] = 10,
        ["初段"] = 11, ["二段"] = 12, ["三段"] = 13, ["四段"] = 14, ["五段"] = 15, ["六段"] = 16, ["七段"] = 17, ["八段"] = 18, ["九段"] = 19,
        ["十段"] = 20, ["玄人"] = 21, ["名人"] = 22, ["超人"] = 23, ["達人"] = 24,
        // Katsu-Don's five: no art of their own, user's call to use Green's first five dan.
        ["先鋒"] = 11, ["次鋒"] = 12, ["中堅"] = 13, ["副将"] = 14, ["大将"] = 15,
    };

    public static int Of(string name) => Ranks.GetValueOrDefault(name, Challenge);
}
