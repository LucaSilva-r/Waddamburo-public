using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Art;

namespace Waddamburo.Skins.Green;

/// <summary>A series' courses for the course list (dojo.*): each with its songs and its panel's requirements.</summary>
public static class DaniSelectBoards
{
    // Embedded charts have no Song Select category. Expanded titles use the same outline for every genre.
    public static LumenNativeSurfaceKey? Title(IReadOnlyList<SongDescriptor?> songs, int index, ISongBoardTextureService textures) =>
        songs.ElementAtOrDefault(index) is { } song
            ? textures.GetSongTitle(SongSelectCatalogView.CreateSong(song), default, SongBoardTextureKind.Expanded)
            : null;

    /// <remarks>
    /// <paramref name="courses"/>: The series' courses and their status against the library.<br/>
    /// <paramref name="bests"/>: The player's best result per course hash.<br/>
    /// <paramref name="song"/>: The library's song for a course song.<br/>
    /// <paramref name="genre"/>: A song's genre as the movie numbers it.<br/>
    /// <paramref name="songs"/>: Filled with every course's songs, in the order of the dojo.song lists (for their titles).<br/>
    /// </remarks>
    public static void Tell(LumenPlayer movie, string series, IReadOnlyList<DanCourseStatus> courses, IReadOnlyDictionary<string, int>? bests,
        Func<DanSongStatus, SongDescriptor?> song, Func<SongDescriptor?, int> genre, List<SongDescriptor?> songs)
    {
        ArgumentNullException.ThrowIfNull(movie);
        songs.Clear();
        var (challenges, exams) = (0, 0);
        for (var index = 0; index < courses.Count; index++)
        {
            var status = courses[index];
            var course = status.Course;
            number("dojo.rank", index, course.Rank);
            movie.PublishItem("dojo.open", index, LumenHostValue.FromBoolean(status.Playable));
            number("dojo.notes", index, course.Songs.Sum(static song => song.Notes));
            if (bests is not null && bests.TryGetValue(course.Hash, out var best))
                text("dojo.medal", index, best switch { 0 => "failed", 1 => "red", _ => "gold" });
            if (course.Rank == DanRanks.Challenge)
            {
                number("dojo.challenge", index, ++challenges);
                DanChallengeArt.Names[(series, challenges)] = course.Name;
                foreach (var kind in new[] { "long", "short" })
                    movie.SetNativeFill($"challenge_{challenges}_{kind}", DanChallengeArt.Key(series, challenges, kind));
            }
            foreach (var part in status.Songs)
            {
                var descriptor = song(part);
                number("dojo.songOf", songs.Count, index);
                number("dojo.songGenre", songs.Count, genre(descriptor));
                text("dojo.songCourse", songs.Count, ((TaikoCourse)part.Song.Course).ToString().ToLowerInvariant());
                number("dojo.songStars", songs.Count, part.LevelIn(descriptor) ?? 0);
                songs.Add(descriptor ?? missing(part.Song));
            }
            // The board's panel holds one value per requirement, the red one (a value only gold asks for has none).
            foreach (var requirement in new DanExams(course).Requirements.Where(static requirement => requirement.Red.Length == 1))
            {
                number("dojo.examOf", exams, index);
                text("dojo.examType", exams, requirement.Type);
                number("dojo.examTarget", exams++, requirement.Red[0]);
            }
        }
        movie.Publish("dojo.count", LumenHostValue.FromNumber(courses.Count));

        void number(string name, int index, int value) => movie.PublishItem(name, index, LumenHostValue.FromNumber(value));
        void text(string name, int index, string value) => movie.PublishItem(name, index, LumenHostValue.FromString(value));
    }

    // A song the library lacks still shows the name the course gives it.
    private static SongDescriptor? missing(DanCourseSong song)
    {
        if (string.IsNullOrWhiteSpace(song.Title))
            return null;
        var key = new SongKey(SongSourceKind.Stock, $"dan-missing:{song.Title}");
        return new SongDescriptor(key, new SongTitle(song.Title), null,
            [new SongChartDescriptor(new ChartKey(key, "missing"), "missing", new CatalogAssetKey(new CatalogProviderId("dan"), "missing"))]);
    }
}
