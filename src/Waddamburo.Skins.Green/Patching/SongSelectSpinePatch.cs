using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>
/// Lets a song board's spine show another genre's colours than the folder band behind it (search results show their
/// library's colours). A copy <c>spine_</c> of the board's <c>base_</c> is placed directly above it; our song select
/// script drives it.
/// </summary>
public static class SongSelectSpinePatch
{
    /// <summary>Patches a song select movie <paramref name="content"/> that has Green's boards.</summary>
    public static void Apply(LumenMovieContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var editor = new LumenMovieEditor(content);
        if (!editor.InsertPlacementCopy("base_", "backword_", "spine_"))
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no song board; search results keep the folder's colour.");
            return;
        }
        editor.Commit();
    }
}
