using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's system indicators, its own movies as the game hosts them: common/neticon and common/credit (free play or
/// coins, bottom), the card reader's and the QR camera's icons (top right) and the message bar over the credits.
/// The players' join messages are the screens' own (CreditSide.tlb), not ours.
/// </summary>
/// <param name="scene">The movies, in <see cref="Movies"/>' order.</param>
/// <param name="balance">The cabinet's coins; null: free play.</param>
/// <param name="cards">Cards are taken (the icons' OK or NG); null: a home game, without the icons.</param>
/// <param name="message">The bar's message: TaikOnline's banner or the cabinet's own (null: none).</param>
internal sealed class NijiiroIndicators(LumenGameSceneInstance scene, Func<int?> balance, Func<bool?>? cards = null,
    Func<string?>? message = null) : ISystemIndicators
{
    private const float Scale = 1280f / 1920;
    private static readonly string[] Movies = ["000_default/common/neticon.nulm", "000_default/common/credit.nulm",
        "000_default/common/banapass__check.nulm", "000_default/common/qr__check.nulm", "000_default/common/news_telop.nulm"];
    private static readonly string[] NetworkLabels = ["ok", "warning", "ng"];

    // The word list (credit_freeplay, credit_coin), once Nijiiro's data is open.
    public static IReadOnlyDictionary<string, string>? Words { get; set; }

    public static SceneDefinition Definition(SceneId id) => new(SceneDefinition.CurrentVersion, id,
        Movies.Select(static path => new SceneLayerDefinition(path, Path.GetFileNameWithoutExtension(path),
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), LayerRoles.SystemIndicators)));

    private Func<int>? _network;
    private int _shownNetwork = -1;
    private string? _shownCredit;
    private bool _creditsShown = true;
    private bool _creditStarted;

    private bool? _shownCards;
    private bool _attract, _qr, _demo;
    private string _shownMessage = "";
    private float?[] _messageAt = [null, null]; // the bar's two copies of the message, one after the other

    public LumenGameSceneInstance Scene => scene;

    public Func<int>? NetworkIcon { set => _network = value; }

    public bool Rejoin => false;

    // ponytail: no credit line in gameplay (the game's own placement there is not traced); elsewhere always.
    // The icons and the bar come with the title; the attract's other screens and the entry leave them as they are, the
    // song select keeps the QR icon alone, every other screen shows none.
    public void SetScene(ScreenKind screen)
    {
        _creditsShown = screen is not (ScreenKind.Play or ScreenKind.Boot);
        _demo = screen == ScreenKind.Demo;
        if (screen is ScreenKind.Attract or ScreenKind.Entry or ScreenKind.Demo)
            return;
        _attract = screen == ScreenKind.Title;
        _qr = screen is ScreenKind.Title or ScreenKind.Select;
    }

    public void Advance()
    {
        var layers = scene.Player.Layers;
        var network = _network?.Invoke() ?? -1;
        if (network != _shownNetwork && network is >= 0 and < 3)
            layers[0].Player.TryGotoLabel("allnet_icon_instance", NetworkLabels[network]);
        _shownNetwork = network;
        var credit = balance() is { } credits
            ? (Words?.GetValueOrDefault("credit_coin") ?? "%s").Replace("%s", credits.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : Words?.GetValueOrDefault("credit_freeplay") ?? "";
        if (credit != _shownCredit)
        {
            // The credit line slides in (init -> main); its text field exists once main has played a frame.
            if (!_creditStarted)
                _creditStarted = layers[1].Player.TryGotoLabel("attract_credit_instance", "main");
            if (layers[1].Player.SetInstanceText("attract_credit_instance/credit_text_instance", credit))
                _shownCredit = credit;
        }
        var taken = cards?.Invoke();
        if (taken != _shownCards)
        {
            show(layers[2].Player, taken == true ? "ok" : "ng");
            // ponytail: no QR camera yet, so its icon says so.
            show(layers[3].Player, "ng");
            _shownCards = taken;
        }
        advanceMessage(layers[4].Player);
        foreach (var layer in layers)
            layer.Player.Advance();

        static void show(LumenPlayer icon, string state)
        {
            icon.TryGotoLabel("", state);
            icon.SetInstanceText($"{state}_instance/text_message", state.ToUpperInvariant());
        }
    }

    // The bar as the game runs it: a pixel a tick from the right edge; the other copy follows once this one is at the
    // left edge, or, longer than the screen, once its end is at the middle. A cabinet without its server says so.
    private void advanceMessage(LumenPlayer player)
    {
        var text = (_shownCards is not null && _shownNetwork == 2 ? Words?.GetValueOrDefault("telop_not_available") : message?.Invoke())?.ReplaceLineEndings(" ") ?? "";
        if (!_attract)
            text = "";
        if (text != _shownMessage)
        {
            _shownMessage = text;
            player.SolidShapes = true; // the bar itself
            player.TryGotoLabel("news_instance", text.Length > 0 ? "main" : "out");
            for (var copy = 0; copy < 2; copy++)
                player.SetInstanceText(Copies[copy], text);
            _messageAt = [text.Length > 0 ? StageWidth : null, null];
        }
        // ponytail: the length from the font's usual letter widths, not its glyphs.
        StepMessage(_messageAt, text.Sum(static letter => letter < 0x2e80 ? 15 : 28) > StageWidth);
        for (var copy = 0; copy < 2; copy++)
            player.SetInstanceOffset(Copies[copy], (_messageAt[copy] ?? StageWidth) - StageWidth, 0);
    }

    /// <summary>One tick of the bar's two copies (their left edges; null: waiting off screen).</summary>
    internal static void StepMessage(float?[] at, bool wide)
    {
        for (var copy = 0; copy < 2; copy++)
            if (at[copy] is { } x)
            {
                at[copy] = --x;
                if (x < (wide ? -StageWidth / 2 : 0))
                    at[1 - copy] ??= StageWidth;
                if (x < -StageWidth)
                    at[copy] = null;
            }
    }

    private const float StageWidth = 1920;
    private static readonly string[] Copies = ["news_instance/news_text_move_mc_instance/news_text_mc_instance_0",
        "news_instance/news_text_move_mc_instance/news_text_mc_instance_1"];

    // Drawn every frame: each snapshot reuses its own quad list.
    private readonly LumenQuadBuffer _quads = new(), _networkQuads = new();

    public LumenRenderSnapshot CreateSnapshot(bool overIntermission, float interpolation)
    {
        var layers = scene.Player.Layers;
        var icons = _shownCards is not null && !_demo;
        var bar = _shownMessage.Length > 0 && !_demo;
        LumenSceneLayer[] shown = overIntermission ? _shownNetwork >= 0 ? [layers[0]] : []
            : [.. _creditsShown ? layers[1..2] : [], .. icons && _attract ? layers[2..3] : [], .. icons && _qr ? layers[3..4] : [],
                .. bar ? layers[4..5] : []];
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
