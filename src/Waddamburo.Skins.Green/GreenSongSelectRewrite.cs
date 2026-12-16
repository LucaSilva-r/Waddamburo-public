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
    private const string Movie = "song_select/song_select.lm";

    /// <summary>Our script's path when the rewrite is on, else null (Bandai's song select).</summary>
    public static string? Script { get; set; }

    /// <summary>Our script in place of the movie's code, when the rewrite is on and this is Green's song select.</summary>
    public static bool Apply(LumenMovieContent content)
    {
        if (Script is not { } path || content.Name != Movie)
            return false;
        content.Replace(MovieRescript.Apply(content.Definition, File.ReadAllText(path), Path.GetFileName(path)), content.Textures);
        return true;
    }
}
