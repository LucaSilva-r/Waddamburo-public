using Waddamburo.Formats.Package;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green;

/// <summary>
/// Green's song select rewritten: the installed song_select.lm's timelines driven by our script
/// (skins/green/song_select/main.as) on the engine's song-select providers instead of the movie's own code.
/// ponytail: a developer switch while the list is being written (WADDAMBURO_GREEN_SONG_SELECT=1); it becomes the
/// only song select once the list is done.
/// </summary>
public static class GreenSongSelectRewrite
{
    private static readonly string[] Movies =
        ["song_select/song_select.lm", "waiwai_song_select/waiwai_song_select.lm", "ghost_song_select/ghost_song_select.lm"];

    // Diagnostic: WADDAMBURO_ICON_GALLERY=1 gives the n-th song of a folder the n-th frame label of the
    // board icon clip (mod their count), to see every icon the boards can show.
    internal static readonly string[]? IconGallery = DiagnosticSwitches.IconGallery
        ? ["time_new", "present_1P", "present_2P", "present", "usercup_1P", "usercup_2P", "usercup", "officialcup_1P",
            "officialcup_2P", "officialcup", "vs_1P", "vs_2P", "vs", "time_limited", "character_1", "feature", "entry2players"]
        : null;

    /// <summary>Diagnostic song icon for the given position in a folder.</summary>
    public static string? GalleryIcon(int position) => IconGallery is { } labels ? labels[position % labels.Length] : null;

    /// <summary>Exercise the ten song rank badges alongside the diagnostic icons.</summary>
    public static int? GalleryRank(int position) => IconGallery is null ? null : position % 10 + 1;

    /// <summary>Our script's path when the rewrite is on, else null (Bandai's song select).</summary>
    public static string? Script { get; set; }

    /// <summary>Our script in place of the movie's code, when the rewrite is on and this is Green's song select (normal or Waiwai).</summary>
    public static bool Apply(LumenMovieContent content)
    {
        if (Script is not { } path || !Movies.Contains(content.Name, StringComparer.Ordinal))
            return false;
        content.Replace(MovieRescript.Apply(content.Definition, File.ReadAllText(path), Path.GetFileName(path)), content.Textures);
        return true;
    }
}
