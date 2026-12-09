using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's frontend's screens: Waddamburo's, except that boot, entry, Song Select and results load no movie of ours.
/// Nijiiro's Lua scenes draw those themselves (<see cref="NijiiroSceneFlow"/>); the shell keeps an empty scene under them.
/// </summary>
internal sealed class NijiiroScreens : IScreenCompositions
{
    public static NijiiroScreens Instance { get; } = new();

    private static readonly WaddamburoScreens ours = WaddamburoScreens.Instance;

    private static bool scripted(SceneId id) => id == FlowScenes.Boot || id == FlowScenes.Entry || id == FlowScenes.SongSelect
        || id == FlowScenes.Result;

    private static SceneDefinition empty(SceneId id) => new(SceneDefinition.CurrentVersion, id, []);

    public IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults) =>
        [.. ours.Initial(gameplayAndResults).Select(static scene => scripted(scene.Id) ? empty(scene.Id) : scene)];

    public SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false) => empty(FlowScenes.SongSelect);

    public SceneDefinition DaniSelect(int side) => ours.DaniSelect(side);

    public SceneDefinition Gameplay(SceneId id, Random random, Formats.Layout.EnsoLayout layout, GameplaySceneComposition.ThemedSkin? theme = null,
        int side = 0, bool twoPlayers = false, bool dojo = false) =>
        // ponytail: one player only; two players, dojo and a missing layout table play Waddamburo's gameplay.
        Parts is { Count: > 0 } parts && !twoPlayers && !dojo ? NijiiroGameplayScene.Create(id, parts)
            : ours.Gameplay(id, random, layout, theme, side, twoPlayers, dojo);

    /// <summary>enso_post's one-player rows (part -> lumen path, x, y); null: Waddamburo's gameplay.</summary>
    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? Parts { get; set; }

    public SceneDefinition Results => empty(FlowScenes.Result);

    public SceneDefinition DaniResults => ours.DaniResults;

    public SceneDefinition Rainbow => ours.Rainbow;

    public SceneDefinition Shutter => ours.Shutter;

    public SceneDefinition Fade => ours.Fade;

    public SceneDefinition DanCover => ours.DanCover;

    public SceneDefinition DanExitCover => ours.DanExitCover;

    public SceneDefinition DanShutter => ours.DanShutter;
}
