using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Waddamburo's frontend's screens: its own movies (the packages in movies/), each screen only the layers it shows. No
/// attract loop, no legend or countdown parts, no Waiwai or AI battle screens. A package that does not exist yet shows
/// as a placeholder (DirectoryLumenMovieContentSource.PackagesOnly); none of the game's movies ever loads.
/// </summary>
internal sealed class WaddamburoScreens : IScreenCompositions
{
    public static WaddamburoScreens Instance { get; } = new();

    /// <summary>The skin's scenes.json (null: none, every screen as below). A screen the file has replaces the one here.</summary>
    public SkinScenes? Skin
    {
        get;
        set
        {
            field = value;
            _made.Clear();
            Waddamburo.Game.Gameplay.NoteGeometry.NarrowCentred = value?.NarrowCentred == true;
        }
    }

    // A screen stays the same object while the skin does (overlays and the catalog may hold on to one); per drum ones are new each time.
    private readonly Dictionary<string, SceneDefinition> _made = new(StringComparer.Ordinal);

    private SceneDefinition skin(string key, SceneDefinition builtIn, IReadOnlyList<int>? sides = null)
    {
        if (sides is not null)
            return Skin?.Scene(key, sides) ?? builtIn;
        lock (_made)
            return _made.TryGetValue(key, out var made) ? made : _made[key] = Skin?.Scene(key) ?? builtIn;
    }

    // Packages keep the folder layout the movie editor and free_movies use (<area>/<movie>).
    private static SceneLayerDefinition movie(string area, string name, string host, float x = 0, float y = 0) =>
        new($"{area}/packeddata.ddp", $"{name}/{name}.lm", LumenMatrix.Identity with { X = x, Y = y }, host);

    // A player's name board: bottom left for the left drum, bottom right for the right one (FlowScenes.BoardSide).
    // In the bottom bar (Song Select's), at its ends.
    private static SceneLayerDefinition board(int side) =>
        movie("indicator", "player_name", LayerRoles.IndicatorPart, side == 1 ? 976 : 32, 674) with { Side = side, Ui = side == 1 ? (1280, 720) : (0, 720) };

    // The entry's name boards: top left, the left drum's first.
    private static SceneLayerDefinition topBoard(int side) =>
        movie("indicator", "player_name", LayerRoles.IndicatorPart, side == 1 ? 316 : 32, 12) with { Anchor = Lumen.Rendering.LumenAnchor.Left, Side = side, Ui = (0, 0) };

    private static SceneDefinition screen(SceneId id, params SceneLayerDefinition[] layers) => new(SceneDefinition.CurrentVersion, id, layers);

    public IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults) =>
    [
        skin("boot", screen(FlowScenes.Boot, movie("attract/kidou", "kidou", "boot"))),
        // The entry (the main menu): who plays, and the mode (normal or dan). Its boards show each drum's player, side
        // by side in the top bar.
        skin("entry", screen(FlowScenes.Entry, movie("entry", "entry", "player-entry"), topBoard(0), topBoard(1))),
        SongSelect([0]),
        .. gameplayAndResults,
        skin("tutorial", screen(FlowScenes.Tutorial, movie("tutorial", "tutorial", "tutorial"))),
        DaniSelect(0),
        Online,
    ];

    /// <summary>The online lobby (online play as a mode): the lobby movie and the player's board, top left as on the entry.</summary>
    public SceneDefinition Online => skin("online", screen(FlowScenes.Online, movie("online", "lobby", "online-lobby"), topBoard(0)));

    // ponytail: one Song Select; Waddamburo's frontend has no Waiwai or AI battle one.
    public SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false) =>
        skin("song-select", screen(FlowScenes.SongSelect, [movie("song_select", "song_select", "song-select"), .. sides.Select(board)]), sides);

    public SceneDefinition DaniSelect(int side) => skin("dani-select",
        screen(FlowScenes.DaniSelect, movie("song_select", "song_select", "dani-select"), movie("indicator", "player_name", side == 1 ? "dani-board-1" : "dani-board-0", side == 1 ? 976 : 32, 674)), [side]);

    /// <summary>
    /// The gameplay roles only (lane, gauge, notes, rolls, balloons, hit effects, combo, song info, name board) at the
    /// layout's places: none of Green's scenery, no song skins. ponytail: the roles and places are still the game's
    /// gameplay contract (Green's composition filtered); our own gameplay composition when our movies outgrow it.
    /// </summary>
    public SceneDefinition Gameplay(SceneId id, Random random, Formats.Layout.EnsoLayout layout, GameplaySceneComposition.ThemedSkin? theme = null,
        int side = 0, bool twoPlayers = false, bool dojo = false, Waddamburo.Catalog.SongKey? song = null)
    {
        var all = Placed(id, random, side, twoPlayers, dojo);
        // The presentation draws skin backgrounds below the layout and decorations above it.
        return new(SceneDefinition.CurrentVersion, id, [.. all, .. (Skin?.Layers("gameplay") ?? []).Select(static layer => layer.Definition())]);
    }

    /// <summary>
    /// Waddamburo's gameplay layout: the standard one with the lane at the left edge, as Green's own data has it (its judge
    /// circle 413 from the left, the panel left of it running off the screen), not 248 in.
    /// </summary>
    public static Formats.Layout.EnsoLayout Layout { get; } = Formats.Layout.EnsoLayout.Standard.With(
        (14, new(0, 271)), (15, new(0, 449)), (16, new(0, 244)), (17, new(0, 422)));

    /// <summary>The gameplay roles at the layout's places, each moved where the skin's places put it (the editor shows these).</summary>
    public IReadOnlyList<SceneLayerDefinition> Placed(SceneId id, Random random, int side = 0,
        bool twoPlayers = false, bool dojo = false) =>
        // Always the standard layout: our movies are made for its places, whatever ensolayout.bin the game data has
        // (Green's moves the lane to (0, 184)); the skin's places go over it. The layout given is Green's frontend's.
        [.. GameplaySceneComposition.Create(id, random, Layout, null, side, twoPlayers, dojo).Layers
            .Where(static layer => !GameplaySceneComposition.IsGreenDecoration(layer))
            // With two players each lane has its own: "lane@1" the top one (else the one-player "lane"), "lane@2" the bottom
            // one (its movies are the 2P variants, placed by their 1P names); a lane left out keeps the layout's places.
            .Select(layer => placeOf(layer, twoPlayers) is { } place
                ? new SceneLayerDefinition(layer.ArchiveId, layer.MovieId, place.Transform, layer.HostId, layer.AnchorId) { Anchor = place.Anchor, Ui = place.Ui } : layer)
            // On a wider stage gameplay stays where a 16:9 screen in the middle has it (the judge circle as far from that
            // screen's left as on Green's), its panel stretching to the left edge and its lane to the right one; on a narrower
            // one it keeps to the left edge (or stays centred: the skin's "narrow": "center"). The song's title holds the right.
            // A skin's place may say otherwise.
            .Select(layer => layer.Anchor != Lumen.Rendering.LumenAnchor.Center ? layer
                : Path.GetFileNameWithoutExtension(layer.MovieId).StartsWith("song_info", StringComparison.Ordinal)
                    ? layer with { Anchor = Lumen.Rendering.LumenAnchor.Right }
                : Skin?.NarrowCentred == true ? layer : layer with { Anchor = Lumen.Rendering.LumenAnchor.LeftWhenNarrow })];

    private SkinScenes.Layer? placeOf(SceneLayerDefinition layer, bool twoPlayers)
    {
        if (Skin is not { } skin)
            return null;
        var second = layer.HostId == GameplaySceneComposition.PlayerTwoHostId;
        if (GameplaySceneComposition.PlaceName(GameplaySceneComposition.FirstPlayerName(Path.GetFileNameWithoutExtension(layer.MovieId))) is not { } name)
            return null;
        if (second)
            return skin.Places.GetValueOrDefault(name + "@2");
        return (twoPlayers ? skin.Places.GetValueOrDefault(name + "@1") : null) ?? skin.Places.GetValueOrDefault(name);
    }

    public SceneDefinition Results => skin("result", BuiltInResults);

    private static readonly SceneDefinition BuiltInResults = screen(FlowScenes.Result, movie("enso_result", "result", "result"));

    public SceneDefinition DaniResults => skin("dani-result", BuiltInDaniResults);

    // A course's results are the results movie's (it reads dan.passed), as scenes.json has them.
    private static readonly SceneDefinition BuiltInDaniResults = screen(FlowScenes.Result, movie("enso_result", "result", "dani-result"));

    public SceneDefinition Rainbow => skin("rainbow", RainbowTransitionComposition.Create(new SceneId("rainbow-transition")));

    public SceneDefinition Shutter => skin("shutter", transition("shutter", "shutter"));

    public SceneDefinition Fade => skin("fade", transition("fade", "scene_change_fade"));

    public SceneDefinition DanCover => skin("dan-cover", transition("dan-cover", "scene_change_rainbow"));

    public SceneDefinition DanExitCover => skin("dan-exit-cover", transition("dan-exit-cover", "scene_change_rainbow"));

    public SceneDefinition DanShutter => skin("dan-shutter", transition("dan-shutter", "shutter"));

    private static SceneDefinition transition(string id, string name) =>
        screen(new SceneId(id), movie("intermission", name, RainbowTransitionComposition.StaticHostId));
}
