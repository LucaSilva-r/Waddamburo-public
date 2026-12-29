using Waddamburo.Game;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's entry on our own script (games/nijiiro/skin/entry/main.as), put together as Song Select is
/// (<see cref="NijiiroSongSelectRewrite"/>): the small movies the game loads into the main one's clips are there for good.
/// </summary>
public static class NijiiroEntryRewrite
{
    /// <summary>The scene's movie, under lumen/.</summary>
    public const string Movie = "000_default/entry/entry.nulm";

    /// <summary>Our script's path; null: the game's Lua runs the screen.</summary>
    public static string? Script { get; set; }

    private const string Common = "000_default/common/", Here = "000_default/entry/",
        Folders = "000_default/common_songselect/common_song_select_main_genre_board_character_";

    private static readonly (string Movie, string[] Clips)[] Main =
    [
        (Here + "mode_select", [.. Enumerable.Range(1, 8).Select(static slot => $"mode_select_instance/mode_select_list_instance/kanban_{slot}")]),
        (Here + "setting_base", ["setting_base_instance"]),
        (Here + "costume", ["cosutume_select_instance"]), // (the game's own spelling)
        (Common + "control_guide", ["controlguide_instance"]),
        (Common + "name_plate", ["nameplate_instance_1", "nameplate_instance_2"]),
        (Common + "credit_player_side", ["credit_side_instance_1", "credit_side_instance_2"]),
        // A cabinet's: the credits, the card window and its drum dialog, the clock and the card players' records.
        (Here + "entry_credit", ["entrycredit_instance"]),
        (Here + "banapass_entry", ["taiko_select_instance"]),
        (Common + "banapass_load", ["banapassload_instance"]),
        (Common + "timer", ["timer_instance"]),
        (Common + "player_board", ["playerinfo_instance_1", "playerinfo_instance_2"]),
    ];

    private static readonly Dictionary<string, (string Movie, string[] Clips)[]> Parts = new()
    {
        // The song folders' side characters, for the boards of ours, in clips our script has no other use for.
        [Here + "mode_select"] = [(Folders + "l", ["board_main_instance/board_tiral_instance"]), (Folders + "r", ["board_main_instance/banner_instance"])],
        [Here + "costume"] = [(Common + "control_guide_s",
            ["costume_1p_instance/board_instance/guide_instance", "costume_2p_instance/board_instance/guide_instance"])],
        [Here + "banapass_entry"] = [(Common + "control_guide_s", ["main_instance/guide_instance"]),
            (Common + "name_plate", ["main_instance/info_instance/nameplate_instance"])],
    };

    /// <summary>The whole screen as one movie with our script on it; any other movie as it is.</summary>
    /// <param name="archive">The movie's path under lumen/.</param>
    /// <param name="content">It, as read.</param>
    /// <param name="load">Reads another movie by its path.</param>
    public static LumenMovieContent Compose(string archive, LumenMovieContent content, Func<string, LumenMovieContent> load) =>
        Script is { } script && archive.Equals(Movie, StringComparison.OrdinalIgnoreCase)
            ? NijiiroSongSelectRewrite.Assemble(content, Main, Parts, script, load) : content;
}
