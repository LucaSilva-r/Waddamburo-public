using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

/// <summary>What the results screens still need from the engine beside their translators: the song titles.</summary>
public static class ResultScreen
{
    /// <summary>result.lm's song_name slot (the same as gameplay song_info's: its title texture).</summary>
    public static void FillTitle(LumenGameSceneInstance scene, LumenNativeSurfaceKey title)
    {
        var index = scene.Layers.ToList().FindIndex(layer => Path.GetFileNameWithoutExtension(layer.Definition.MovieId) == "result");
        if (index >= 0)
            scene.Player.Layers[index].Player.SetNativeFill("song_name", title);
    }

    /// <summary>dani_result's song boards (song_name1 to 3), and a challenge's name art.</summary>
    public static void FillBoards(LumenPlayer dani, IReadOnlyList<LumenNativeSurfaceKey> titles, LumenNativeSurfaceKey? challenge)
    {
        if (challenge is { } art)
            dani.SetNativeFill("challenge_short", art);
        for (var index = 0; index < titles.Count; index++)
            dani.SetNativeFill($"song_name{index + 1}", titles[index]);
    }
}
