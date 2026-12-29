using Waddamburo.Formats.Package;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green;

/// <summary>
/// Green's song select rewritten: the installed song_select.lm's timelines driven by our script
/// (games/green/skin/song_select/main.as) on the engine's song-select providers instead of the movie's own code.
/// </summary>
public static class GreenSongSelectRewrite
{
    private static readonly string[] Movies =
        ["song_select/song_select.lm", "waiwai_song_select/waiwai_song_select.lm", "ghost_song_select/ghost_song_select.lm"];

    /// <summary>Our script's path (Green only; null on other frontends).</summary>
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
