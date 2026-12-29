using Waddamburo.Formats.Package;
using Waddamburo.Game;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's song select on our own script (games/nijiiro/skin/song_select/main.as): the installed movies' timelines, driven
/// by the engine's song-select providers, as Green's is. The game loads some forty small movies into the main one's
/// clips; here they are put there for good (<see cref="MovieMerge"/>), so one script reaches them all by name.
/// </summary>
public static class NijiiroSongSelectRewrite
{
    /// <summary>The scene's movie, under lumen/.</summary>
    public const string Movie = "000_default/enso_normal/song_select/song_select_main_genre.nulm";

    /// <summary>AI battle's: the same clips in another room, with AI-Don's.</summary>
    public const string AiMovie = "000_default/enso_ai/song_select/ai_song_select_main_genre.nulm";

    /// <summary>Our script's path; null: the game's Lua runs the screen.</summary>
    public static string? Script { get; set; }

    private const string Shared = "000_default/common_songselect/common_song_select_", Common = "000_default/common/",
        Here = "000_default/enso_normal/song_select/", Ai = "000_default/enso_ai/song_select/ai_song_select_", AiShared = "000_default/common_ai_songselect/ai_song_select_";

    // Every movie with the clips it goes into: a movie in this list with parts of its own (Parts) gets them first.
    private static readonly (string Movie, string[] Clips)[] Main =
    [
        (Here + "song_select_bg", ["main/bg_instance_1", "main/bg_instance_2"]),
        (Shared + "main_genre_board", [.. Enumerable.Range(1, 8).Select(static slot => $"main/kanban/kanban_genre_{slot}")]),
        (Shared + "main_song_board", [.. Enumerable.Range(1, 8).Select(static slot => $"main/kanban/kanban_song_{slot}")]),
        (Shared + "main_diff", ["main/course_select"]),
        (Here + "song_select_main_diff_option", ["main/option"]),
        (Shared + "sort_window", ["main/dummy_select_sort_window"]),
        (Shared + "number_of_songs", ["main/song_of_number_instance"]),
        (Common + "option", ["main/dummy_option_icon_1p", "main/dummy_option_icon_2p"]),
        (Common + "timer", ["main/timer_instance"]),
        (Common + "control_guide", ["main/control_guide_instance"]),
        (Common + "name_plate", ["main/plate_1p_instance", "main/plate_2p_instance"]),
        (Common + "player_board", ["main/playerinfo_instance_1", "main/playerinfo_instance_2"]),
        (Common + "credit_player_side", ["main/credit_side_instance_1", "main/credit_side_instance_2"]),
    ];

    // AI battle: its own room, options and records boards, and no second player to invite.
    private static readonly (string Movie, string[] Clips)[] AiMain =
    [
        (Ai + "bg", ["main/bg_instance_1"]),
        .. Main.Where(static part => !part.Movie.StartsWith(Here, StringComparison.Ordinal)
            && part.Movie is not (Common + "player_board" or Common + "credit_player_side" or Common + "option")),
        (AiShared + "main_diff_option", ["main/option"]),
        (Common + "option", ["main/dummy_option_icon_1p"]),
        (AiShared + "player_board", ["main/playerinfo_instance_1"]),
        (Ai + "win_count", ["main/totalwins_instance"]),
        (Ai + "tension", ["main/tension_instance"]),
        (Ai + "before_load", ["main/derivation_instance"]),
    ];

    private static readonly Dictionary<string, (string Movie, string[] Clips)[]> Parts = new()
    {
        [Shared + "main_genre_board"] =
        [
            .. new[] { "character_l", "character_r", "top", "center", "bottom" }.Select(static part => (Shared + "main_genre_board_" + part,
                new[] { "main/board/instance_" + (part.StartsWith("character", StringComparison.Ordinal) ? part : "board_" + part) })),
            (Shared + "main_genre_board_pattern", ["main/board/instance_board_pattern"]),
        ],
        [Shared + "main_song_board"] =
        [
            (Shared + "balloon_info", ["main/board/instance_balloon_info"]),
            (Shared + "song_board_icon", ["main/board/instance_icon"]),
            (Shared + "song_board_top", ["main/board/instance_board_top"]),
            (Shared + "song_board_center", ["main/board/instance_board_center"]),
            (Shared + "song_board_bottom", ["main/board/instance_board_bottom"]),
        ],
        [Shared + "sort_window"] = [(Common + "control_guide_s", ["main_instance/dummy_control_guide"])],
        [Shared + "main_diff"] =
        [
            (Shared + "main_diff_backboard", ["main/board/instance_backboard"]),
            (Shared + "main_diff_other_board", ["main/board/instance_return_board", "main/board/instance_option_board"]),
            (Shared + "main_diff_mark", ["main/board/instance_mark_1p", "main/board/instance_mark_2p"]),
            (Shared + "main_diff_board", [.. Enumerable.Range(1, 4).Select(static board => $"main/board/instance_board_{board}")]),
            (Common + "control_guide_s", ["main/board/instance_guide"]),
        ],
        [Shared + "main_diff_board"] =
            [(Shared + "main_diff_icon", ["main/instance_icon", "oni_main/board_oni/instance_icon", "oni_main/board_ura/instance_icon"])],
    };

    /// <summary>The whole screen as one movie with our script on it; any other movie as it is.</summary>
    /// <param name="archive">The movie's path under lumen/.</param>
    /// <param name="content">It, as read.</param>
    /// <param name="load">Reads another movie by its path.</param>
    public static LumenMovieContent Compose(string archive, LumenMovieContent content, Func<string, LumenMovieContent> load)
    {
        var ai = archive.Equals(AiMovie, StringComparison.OrdinalIgnoreCase);
        if (Script is not { } script || !ai && !archive.Equals(Movie, StringComparison.OrdinalIgnoreCase))
            return content;
        return Assemble(content, ai ? AiMain : Main, Parts, script, load);
    }

    /// <summary>A movie with <paramref name="main"/>'s movies in its clips (each with its own <paramref name="parts"/>) and our script on it.</summary>
    internal static LumenMovieContent Assemble(LumenMovieContent content, (string Movie, string[] Clips)[] main,
        Dictionary<string, (string Movie, string[] Clips)[]> parts, string script, Func<string, LumenMovieContent> load)
    {
        var whole = with(content, main);
        return whole.WithDefinition(MovieRescript.Apply(whole.Definition, File.ReadAllText(script), Path.GetFileName(script)));

        LumenMovieContent with(LumenMovieContent movie, (string Movie, string[] Clips)[] list) =>
            movie.WithMovies(list.AsParallel().AsOrdered().Select(part =>
            {
                var loaded = load(part.Movie + ".nulm");
                return (parts.TryGetValue(part.Movie, out var inner) ? with(loaded, inner) : loaded, part.Clips);
            }).ToArray());
    }
}
