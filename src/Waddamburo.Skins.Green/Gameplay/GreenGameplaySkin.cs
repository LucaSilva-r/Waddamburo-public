using Waddamburo.Game;
using Waddamburo.Game.Don;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Gameplay;

/// <summary>The game's gameplay movies and Don-chan's model behind the lanes.</summary>
public sealed class GreenGameplaySkin : IGameplaySkin
{
    // OpenTaiko's Kadon (TJA G) has no art in the game's files: the big ka and its flight, their blue turned purple.
    public LumenSceneLayer? KadonCopy(LumenSceneLayer layer, LumenMovieContent content)
    {
        var player = content.CreatePlayer();
        player.SetShader("kadon");
        return layer with { Player = player };
    }

    public INoteFlights Flights(IEnumerable<LumenSceneLayer> layers, IEnumerable<LumenSceneLayer>? kadonLayers, LumenSceneLayer sceneOwn) =>
        new TaikoHitFlights(layers, kadonLayers, sceneOwn);

    public ILaneMovies LaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments,
        LumenSceneLayer? kusudama) => new GreenLaneMovies(layers);

    /// <summary>Don-chan's 3D presentation (null without Green's Don data: no character).</summary>
    public IDonPresentationController? Don { get; set; }

    public ILaneCharacter? Character(LumenSceneLayer layer, int lane, bool stage,
        (LumenPlayer Balloon, LumenPlayer? Kusudama) overlays) => Don is { } don ? new TaikoDonPresentation(don, layer, lane, stage, overlays) : null;
}
