using Waddamburo.Game.Flow;
namespace Waddamburo.Game.Scenes;

/// <summary>
/// A frontend's screens: which movies make each screen the flow shows (scene ids are the flow's, <see cref="FlowScenes"/>).
/// Green's frontend composes them as the game did (traced); Waddamburo's from its own movies only. Screens only one
/// frontend has (AI battle, Waiwai, the reward shop, game over) stay on <see cref="FlowScenes"/>.
/// </summary>
public interface IScreenCompositions
{
    /// <summary>Every screen as first loaded, with the gameplay and results compositions the shell made.</summary>
    IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults);

    /// <summary>Song Select for the drums playing (<paramref name="sides"/>, the boards' order).</summary>
    SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false);

    /// <summary>The dan dojo's course list for the player on <paramref name="side"/>.</summary>
    SceneDefinition DaniSelect(int side);

    /// <summary>
    /// A song's gameplay screen (<paramref name="id"/>: gameplay, calibration or benchmark) at the layout's places;
    /// <paramref name="theme"/>: the song's skin, where the frontend has skins.
    /// </summary>
    SceneDefinition Gameplay(SceneId id, Random random, Formats.Layout.EnsoLayout layout, GameplaySceneComposition.ThemedSkin? theme = null,
        int side = 0, bool twoPlayers = false, bool dojo = false);

    /// <summary>AI battle's gameplay screen: the player's lane, AI-don's and what is between them.</summary>
    SceneDefinition AiBattle(SceneId id, Formats.Layout.EnsoLayout layout) => GameplaySceneComposition.CreateAiBattle(id, layout);

    /// <summary>Both screens are the same movies: the one on screen goes on as the other, with no cover and no load.</summary>
    bool Continues(SceneId shown, SceneId coming) => false;

    SceneDefinition Results { get; }

    SceneDefinition DaniResults { get; }

    // Intermissions: over the screens, between them.
    SceneDefinition Rainbow { get; }

    SceneDefinition Shutter { get; }

    SceneDefinition Fade { get; }

    SceneDefinition DanCover { get; }

    SceneDefinition DanExitCover { get; }

    SceneDefinition DanShutter { get; }

    /// <summary>The intermission a song starts under: a dan course's, an AI battle's, or the rainbow.</summary>
    SceneDefinition SongCover(bool dan, bool aiBattle) => Rainbow;

    /// <summary>The song cover shows a dan course's rank (told as dan.rank).</summary>
    bool CoverShowsDanRank => false;

    /// <summary>Intermissions beyond the ones above, loaded up front with them.</summary>
    IEnumerable<SceneDefinition> OwnIntermissions => [];
}
