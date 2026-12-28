using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// The system indicators over every screen: the network icon, the card prompt, the credit line, and what else a frontend
/// has there. Ours or a game's with their translators, they read the provider (app scope: credits, network, screen) and
/// decide themselves what shows. They are only advanced and drawn.
/// </summary>
internal sealed class SystemIndicators(LumenGameSceneInstance scene, FrontendIndicators which)
{
    public LumenGameSceneInstance Scene => scene;

    public void Advance()
    {
        foreach (var layer in scene.Player.Layers)
            layer.Player.Advance();
    }

    // Drawn every frame: each snapshot reuses its own quad list.
    private readonly LumenQuadBuffer _quads = new(), _networkQuads = new();

    // Their stages too, made at first use (the scene's layers never change).
    private LumenScenePlayer? _over, _under, _network;

    private LumenScenePlayer stage(IEnumerable<int> layers) => new(1280, 720, [.. layers.Select(index => scene.Player.Layers[index])]);

    /// <summary>What stands under (credits) or over (network, card prompt) the intermission.</summary>
    public LumenRenderSnapshot CreateSnapshot(bool overIntermission, float interpolation) =>
        (overIntermission ? _over ??= stage(which.Over) : _under ??= stage(which.Under)).CreateRenderSnapshot(interpolation, buffer: _quads);

    /// <summary>The network icon alone, for the black screen between scene loads.</summary>
    public LumenRenderSnapshot CreateNetworkSnapshot(float interpolation) =>
        (_network ??= stage([0])).CreateRenderSnapshot(interpolation, buffer: _networkQuads);
}

/// <summary>A frontend's system indicators.</summary>
/// <param name="Movies">Their movies, the network icon first.</param>
/// <param name="Over">The places in <paramref name="Movies"/> of those over the intermission, bottom first.</param>
/// <param name="Under">Those under it.</param>
/// <param name="ResumeTimer">The countdown out of a paused song and the sound of a second; null: Waddamburo's.</param>
internal sealed record FrontendIndicators(IReadOnlyList<SceneLayerDefinition> Movies, int[] Over, int[] Under,
    (SceneLayerDefinition Movie, string Tick)? ResumeTimer = null)
{
    /// <summary>Waddamburo's, whose movies Green's have the names of.</summary>
    public static FrontendIndicators Waddamburo { get; } = new([.. new[] { "network_icon", "msg_banapass", "msg_coins" }
        .Select(static name => new SceneLayerDefinition("indicator/packeddata.ddp", $"{name}/{name}.lm", LumenMatrix.Identity,
            LayerRoles.SystemIndicators))], Over: [0, 1], Under: [2]);
}
