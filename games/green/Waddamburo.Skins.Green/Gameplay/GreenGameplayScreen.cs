using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Gameplay;

/// <summary>What the engine draws into the game's gameplay movies outside the lanes: the song's title and the mode; the rest is their translators'.</summary>
public sealed class GreenGameplayScreen(LumenGameSceneInstance scene) : IGameplayScreen
{
    public LumenGameSceneInstance Scene => scene;

    // A movie of the scene by name (its first layer); null when the scene has none. Asked every frame: names indexed once.
    private Dictionary<string, int>? _byName;

    private LumenPlayer? movie(string name)
    {
        if (_byName is null)
        {
            _byName = [];
            var index = 0;
            foreach (var entry in scene.Layers)
                _byName.TryAdd(Path.GetFileNameWithoutExtension(entry.Definition.MovieId), index++);
        }
        return _byName.TryGetValue(name, out var found) ? scene.Player.Layers[found].Player : null;
    }

    // Both movies share the song_name, main/genre and main/stage slots.
    private LumenPlayer? songInfo => movie("song_info") ?? movie("ai_song_info");

    public void ShowMode(LumenNativeSurfaceKey? text)
    {
        if (songInfo is { } info)
            TaikoSongInfoPresentation.ShowMode(info, text);
    }

    public void ShowTitle(Func<LumenNativeSurfaceKey> title)
    {
        if (songInfo is { } info)
            TaikoSongInfoPresentation.SetTitle(info, title());
    }

    public void ShowCourseCard(LumenNativeSurfaceKey title)
    {
        movie("between")?.SetNativeFill("next_song_name", title);
    }

    public void UpdateVisibility(bool showStage, bool showInfo)
    {
        if (songInfo is { } info)
            TaikoSongInfoPresentation.UpdateVisibility(info, showStage, showInfo);
    }

    private static readonly string[] BattleMovies = ["ai_enso_bg", "ai_hit_effect", "time", "section_win_icon"];

    // Their callbacks register on their first frame: nothing is told before.
    public void StartAiBattle(AiBattleProgress battle) =>
        battle.Ready = () => !BattleMovies.Any(name => movie(name) is { HasCallbacks: false });
}
