using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's system indicators, its own movies as the game hosts them: common/neticon (top right) and common/credit
/// (free play or coins, bottom). The players' join messages are the screens' own (CreditSide.tlb), not ours.
/// </summary>
internal sealed class NijiiroIndicators(LumenGameSceneInstance scene, Func<int, int?> missingCredits) : ISystemIndicators
{
    private const float Scale = 1280f / 1920;
    private static readonly string[] Movies = ["000_default/common/neticon.nulm", "000_default/common/credit.nulm"];
    private static readonly string[] NetworkLabels = ["ok", "warning", "ng"];

    // The word list (credit_freeplay, credit_rest), once Nijiiro's data is open.
    public static IReadOnlyDictionary<string, string>? Words { get; set; }

    public static SceneDefinition Definition(SceneId id) => new(SceneDefinition.CurrentVersion, id,
        Movies.Select(static path => new SceneLayerDefinition(path, Path.GetFileNameWithoutExtension(path),
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), LayerRoles.SystemIndicators)));

    private Func<int>? _network;
    private int _shownNetwork = -1;
    private string? _shownCredit;
    private bool _creditsShown = true;
    private bool _creditStarted;

    public LumenGameSceneInstance Scene => scene;

    public Func<int>? NetworkIcon { set => _network = value; }

    public bool Rejoin => false;

    // ponytail: no credit line in gameplay (the game's own placement there is not traced); elsewhere always.
    public void SetScene(ScreenKind screen) => _creditsShown = screen is not (ScreenKind.Play or ScreenKind.Boot);

    public void Advance()
    {
        var layers = scene.Player.Layers;
        var network = _network?.Invoke() ?? -1;
        if (network != _shownNetwork && network is >= 0 and < 3)
            layers[0].Player.TryGotoLabel("allnet_icon_instance", NetworkLabels[network]);
        _shownNetwork = network;
        var credit = missingCredits(0) is { } missing
            ? (Words?.GetValueOrDefault("credit_rest") ?? "%s").Replace("%s", missing.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : Words?.GetValueOrDefault("credit_freeplay") ?? "";
        if (credit != _shownCredit)
        {
            // The credit line slides in (init -> main); its text field exists once main has played a frame.
            if (!_creditStarted)
                _creditStarted = layers[1].Player.TryGotoLabel("attract_credit_instance", "main");
            if (layers[1].Player.SetInstanceText("attract_credit_instance/credit_text_instance", credit))
                _shownCredit = credit;
        }
        foreach (var layer in layers)
            layer.Player.Advance();
    }

    // Drawn every frame: each snapshot reuses its own quad list.
    private readonly LumenQuadBuffer _quads = new(), _networkQuads = new();

    public LumenRenderSnapshot CreateSnapshot(bool overIntermission, float interpolation)
    {
        var layers = scene.Player.Layers;
        LumenSceneLayer[] shown = overIntermission ? _shownNetwork >= 0 ? [layers[0]] : [] : _creditsShown ? [layers[1]] : [];
        return new LumenScenePlayer(1280, 720, shown).CreateRenderSnapshot(interpolation, buffer: _quads);
    }

    public LumenRenderSnapshot CreateNetworkSnapshot(float interpolation) =>
        new LumenScenePlayer(1280, 720, _shownNetwork >= 0 ? [scene.Player.Layers[0]] : []).CreateRenderSnapshot(interpolation, buffer: _networkQuads);

    public void SetupPanels(bool left, bool right)
    {
    }

    public void EntryJoined()
    {
    }

    public void CardDialog(bool open)
    {
    }

    public void CoinsChanged()
    {
    }
}
