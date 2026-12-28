using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Screens;

/// <summary>
/// The indicator overlays the game keeps over every scene: network status, the card prompt and the
/// coin/free-play message. Loaded once; the game drives them with per-frame callbacks and shows or
/// hides them per scene (traced, research/traces/session1.md). Depths -3000 / -950: msg_coins sits
/// under the intermission (-2000), the other two above everything.
/// </summary>
public sealed class SystemIndicators : ISystemIndicators
{
    public const string HostId = LayerRoles.SystemIndicators;
    private static readonly string[] IndicatorMovies = ["network_icon", "msg_banapass", "msg_coins"];

    private readonly LumenPlayer _network;
    private readonly LumenPlayer _card;
    private readonly LumenPlayer _coins;
    private bool _cardVisible;
    private bool _coinsVisible;
    private bool _online;
    private bool _joined;
    private ScreenKind _scene;
    private int _messageDelay = -1;

    public SystemIndicators(LumenGameSceneInstance scene)
    {
        Scene = scene;
        LumenPlayer movie(string name) => scene.Player.Layers[scene.Layers.ToList().FindIndex(layer =>
            Path.GetFileNameWithoutExtension(layer.Definition.MovieId) == name)].Player;
        _network = movie("network_icon");
        _card = movie("msg_banapass");
        _coins = movie("msg_coins");
    }

    public LumenGameSceneInstance Scene { get; }

    /// <summary>The server connection for the network indicator (see ServerHealth); null: none configured.</summary>
    public Func<int>? NetworkIcon { get; set; }

    /// <summary>The cabinet's credits in coin mode; null in free play.</summary>
    public CoinBank? Coins { get; set; }

    /// <summary>True hides the coin/free-play line (home without the arcade HUD); the join prompts stay.</summary>
    public Func<bool>? HideCoinType { get; set; }

    /// <summary>Home: no card reader, and the entry's top-right buttons stand where the card prompt would.</summary>
    public Func<bool>? HideCard { get; set; }

    /// <summary>The (expected) player's drum: 0 left, 1 right. The panels mirror for the right one (traced).</summary>
    public int Side { get; set; }

    /// <summary>Both drums have a player: nobody is left to prompt (traced session9-2p).</summary>
    public bool TwoPlayers { get; set; }

    /// <summary>A drum has a player (a drum start joins before the entry shows; a card start nobody yet).</summary>
    public bool AnyJoined { get; set; }

    public void SetPlayers(int side, bool two, bool any, bool aiBattle) =>
        (Side, TwoPlayers, AnyJoined, AiBattle) = (side, two, any, aiBattle);

    /// <summary>AI battle: the other drum is AI-don's, nobody is asked to join it (traced SetMsgNum(n, -1) both sides).</summary>
    public bool AiBattle { get; set; }

    /// <summary>An online partner holds the other drum's side in Song Select: nobody is asked to join it.</summary>
    public bool Partner
    {
        get => _partner;
        set
        {
            _partner = value;
            // Song Select reloads without starting the indicators over: the message changes now.
            if (_scene == ScreenKind.Select && !TwoPlayers && Coins is null)
            {
                call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(!value && !_cardDialog));
                setSideNumbers(-1, value ? -1 : 0);
            }
        }
    }

    private bool _partner;

    /// <summary>
    /// The next entry is a second player joining from Song Select: its messages stay hidden until they
    /// are in (traced session28: msg_coins SetScene 1, SetVisibieMsg false every frame, then the panel
    /// closes on both sides at the join).
    /// </summary>
    public bool Rejoin { get; set; }

    public static SceneDefinition Definition(SceneId id) => new(SceneDefinition.CurrentVersion, id,
        IndicatorMovies.Select(name => new SceneLayerDefinition(
            "indicator/packeddata.ddp", $"{name}/{name}.lm", LumenMatrix.Identity, HostId)));

    public void SetScene(ScreenKind scene)
    {
        if (scene is ScreenKind.Retry or ScreenKind.GameOver)
            scene = ScreenKind.Result; // one indicator state for the end of a credit
        _setupPanels = null;
        _splitSide = null;
        var attract = scene is ScreenKind.Attract or ScreenKind.Title or ScreenKind.Demo;
        _scene = scene;
        if (scene != ScreenKind.Entry)
            _cardDialog = false; // left the entry mid-dialog (F1)
        _online = scene != ScreenKind.Boot;
        _cardVisible = attract && scene != ScreenKind.Demo || scene == ScreenKind.Entry;
        // The free-play/coin message first appears with the attract title (traced SetVisible* calls);
        // during the boot screens it stays off.
        _coinsVisible = scene is not (ScreenKind.Play or ScreenKind.Boot or ScreenKind.DanSelect);
        call(_card, "SetScene", LumenHostValue.FromNumber(scene == ScreenKind.Entry ? 1 : 0));
        // Song Select shows the unjoined player's message; the authored indicator movie
        // positions it on the available side and runs its fade animation.
        var rejoin = scene == ScreenKind.Entry && Rejoin;
        var prompt = (scene is ScreenKind.Title or ScreenKind.Demo or ScreenKind.Entry
            || scene == ScreenKind.Select && !TwoPlayers && !Partner && !AiBattle) && !rejoin;
        call(_coins, "SetScene", LumenHostValue.FromNumber(scene switch
        {
            ScreenKind.Entry => 1,
            ScreenKind.Select or ScreenKind.Play => 2,
            ScreenKind.Result or ScreenKind.Tutorial => 3,
            _ => 0,
        }));
        // sic, the movie's spelling. A card read as the entry loads opens its dialog before this runs.
        call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(prompt && !_cardDialog));
        call(_coins, "SetVisibleCoinType", LumenHostValue.FromBoolean((!attract || prompt) && HideCoinType?.Invoke() != true));
        _joined = scene is ScreenKind.Select or ScreenKind.Tutorial or ScreenKind.Play or ScreenKind.Result;
        if (Coins is not null)
        {
            // Coin mode (traced session2-coins): coin type 0 (1 for service credits, CoinsChanged), the credit
            // count, and per side the credits still missing (-1 once joined). The split panel only comes with a join.
            CoinsChanged();
            // Both drums already in: a second player back from Song Select joins on the entry's first tick, before this
            // runs, so the panel closes again (it stayed up asking for coins).
            if (scene == ScreenKind.Entry && TwoPlayers)
                EntryJoined();
            return;
        }
        // In Song Select the joined player has no prompt (-1); the unjoined drum uses
        // message 2. The indicator movie positions and animates each side itself.
        var joinedMessage = scene is ScreenKind.Entry or ScreenKind.Select ? -1 : 0;
        if (AiBattle && scene != ScreenKind.Entry)
        {
            setSideNumbers(-1, -1);
            call(_coins, "SetCoinType", LumenHostValue.FromNumber(2));
            return;
        }
        // Free play: the other drum needs no coin (0), as the entry shows it. ponytail: the 1P free-play Song
        // Select join message is not traced (session28 was in coin mode); it was 2 ("2 more coins").
        var otherMessage = 0;
        setSideNumbers(joinedMessage, otherMessage);
        // A card start: nobody has joined, so no split panel until a drum takes the card (traced
        // session-freeplay-pill: SetScene 1 only, the panel with EntryCoin).
        if (scene == ScreenKind.Entry && !rejoin && AnyJoined)
        {
            // The entry then switches the panel to its split (per-player) scene, open on the other side.
            splitPanel();
            // SetScene(4) hides both messages (isMSGVisible off); the game turns them back on before
            // the numbers (traced ~0.9 s later, after Don-chan's entry motion).
            if (!_cardDialog)
                call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(true));
            setSideNumbers(-1, 0);
            // Both drums already in (home player setup): the panel closes as after the second join
            // (traced session9). The entry's own EntryCoin calls ran a tick before this.
            if (TwoPlayers)
                EntryJoined();
        }
        // SetCoinType seeks the authored movie to its scene label. Repeating it every
        // frame restarts the join message before its fade timeline can advance.
        call(_coins, "SetCoinType", LumenHostValue.FromNumber(2)); // free play
    }

    /// <summary>
    /// Home player setup: the split panel's "hit the drum to start" bubble on exactly the drums not
    /// playing yet (the entry's first scene state shows it only opposite the first player).
    /// </summary>
    public void SetupPanels(bool left, bool right)
    {
        if (_setupPanels == (left, right))
            return;
        _setupPanels = (left, right);
        _messageDelay = -1;
        call(_coins, "SetScene", LumenHostValue.FromNumber(4));
        call(_coins, "SetVisibleSplitPanel", LumenHostValue.FromBoolean(left), LumenHostValue.FromBoolean(right));
        call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(left || right));
    }

    private (bool, bool)? _setupPanels;

    /// <summary>A player joined at entry: the split panel and the start message go away.</summary>
    public void EntryJoined()
    {
        if (Coins is not null && !TwoPlayers)
        {
            // Traced: the split panel opens for the other side, whose message stays up with its price.
            _joined = true;
            splitPanel();
            CoinsChanged();
            // SetScene(4) fades both messages out; the game shows the other drum's again after
            // Don-chan's entry motion (traced 0.85 s later), which Advance does.
            _messageDelay = 51;
            return;
        }
        // Free play's first player: the panel opens on the other drum, its message after Don-chan's entry
        // motion (traced session-freeplay-pill: SetScene 4, SetVisibleSplitPanel, SetVisibieMsg 0.87 s later).
        // A drum start opened it with the entry already.
        if (Coins is null && !TwoPlayers && !Rejoin)
        {
            if (_splitSide == Side)
                return;
            _splitSide = Side;
            splitPanel();
            freePlayNumbers();
            _messageDelay = 51;
            return;
        }
        // The second player: the panel closes on both sides.
        Rejoin = false;
        _joined = true;
        _messageDelay = -1;
        call(_coins, "SetScene", LumenHostValue.FromNumber(4));
        call(_coins, "SetVisibleSplitPanel", LumenHostValue.FromBoolean(false), LumenHostValue.FromBoolean(false));
        call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(false));
    }

    /// <summary>
    /// A card is being read at entry: the game hides the coin message until a drum takes the card
    /// (traced session14-card-entry: SetVisibieMsg false at the read, true after EntryData).
    /// </summary>
    public void CardDialog(bool open)
    {
        _cardDialog = open;
        _messageDelay = -1;
        call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(!open));
        if (!open)
            CoinsChanged();
    }

    // A card dialog is open: nothing may bring the coin message back over it (user-confirmed: the
    // game shows none while the dialog is up, even when coins are inserted meanwhile).
    private bool _cardDialog;

    /// <summary>Coin mode: shows the current credits and what each side still needs.</summary>
    public void CoinsChanged()
    {
        if (Coins is not { } bank) return;
        var settings = bank.Settings;
        // Traced session-service-coin: SetCoinType 1 (the service text) with each service credit, 0 for coins.
        call(_coins, "SetCoinType", LumenHostValue.FromNumber(bank.Service ? 1 : 0));
        call(_coins, "SetCoinNum", LumenHostValue.FromNumber(bank.Credits));
        if (_cardDialog)
            return;
        // Before anyone joins, P2's number is the full two-player price (traced 2 / 4 at 0 credits).
        if (_joined)
            setSideNumbers(-1, bank.Missing(1));
        else
            setMessageNumbers(Math.Max(0, settings.CreditsOnePlayer - bank.Credits),
                Math.Max(0, settings.CreditsTwoPlayers - bank.Credits));
    }

    // SetScene(4) + SetVisibleSplitPanel(left, right): the panel opens on the drum without a player
    // (traced (false, true) for a left player, (true, false) for a right one).
    private int? _splitSide; // the joined drum the split panel was last opened for

    private void splitPanel()
    {
        _splitSide = Side;
        call(_coins, "SetScene", LumenHostValue.FromNumber(4));
        call(_coins, "SetVisibleSplitPanel", LumenHostValue.FromBoolean(Side == 1), LumenHostValue.FromBoolean(Side == 0));
    }

    /// <summary>
    /// Message numbers for the joined player's drum and the other one. SetMsgNum indexes the drum
    /// (traced Song Select: (0, -1), (1, 2) for a left player, (0, 2), (1, -1) for a right one), except
    /// on entry's split panel, which gets the left player's numbers whichever drum joined.
    /// </summary>
    private void setSideNumbers(int own, int other)
    {
        if (Side == 1 && _scene != ScreenKind.Entry) setMessageNumbers(other, own);
        else setMessageNumbers(own, other);
    }

    // Free play after a join: the coin type, then the other drum's "hit the drum" message (traced
    // session-freeplay-pill, with the split panel and again with the message).
    private void freePlayNumbers()
    {
        call(_coins, "SetCoinType", LumenHostValue.FromNumber(2));
        setSideNumbers(-1, 0);
    }

    private void setMessageNumbers(int player1, int player2 = 0)
    {
        // SetMsgNum(player, coins still needed); -1 = enough.
        call(_coins, "SetMsgNum", LumenHostValue.FromNumber(0), LumenHostValue.FromNumber(player1));
        call(_coins, "SetMsgNum", LumenHostValue.FromNumber(1), LumenHostValue.FromNumber(player2));
    }

    /// <summary>Per-frame state push, as the game does every tick.</summary>
    public void Advance()
    {
        if (_messageDelay >= 0 && _messageDelay-- == 0 && !_cardDialog)
        {
            call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(true));
            if (Coins is null)
                freePlayNumbers();
            else
                CoinsChanged();
        }
        // The tutorial, and an entry a second player is joining from Song Select, keep the join messages
        // off (traced SetVisibieMsg(false) every frame).
        if (_scene == ScreenKind.Tutorial || _scene == ScreenKind.Entry && Rejoin)
            call(_coins, "SetVisibieMsg", LumenHostValue.FromBoolean(false));
        // 0 good, 1 warning, 2 disconnected (network_icon LABEL); no server configured: disconnected.
        // Every tick: the argument lists are kept (the values are a few constants).
        call(_network, "SetType", Numbers[Math.Clamp(NetworkIcon?.Invoke() ?? 2, 0, 2)]);
        call(_card, "SetOnline", Numbers[_online ? 1 : 0]);
        call(_card, "SetCamera", Numbers[0]);
        call(_card, "SetBncoin", Numbers[0]);
        call(_card, "SetBurst", NoBurst);
        _network.Advance();
        _card.Advance();
        _coins.Advance();
    }

    /// <summary>Visible overlays under (msg_coins) or over (network, card prompt) the intermission.</summary>
    public LumenRenderSnapshot CreateSnapshot(bool overIntermission, float interpolation)
    {
        var layers = Scene.Player.Layers;
        // Every frame: one kept array (layers are values).
        var visible = _visible;
        var count = 0;
        if (overIntermission)
        {
            visible[count++] = layers[0];
            if (_cardVisible && HideCard?.Invoke() != true)
                visible[count++] = layers[1];
        }
        else if (_coinsVisible)
            visible[count++] = layers[2];
        // Into a reused buffer each (the two are composed one after the other): no quad array per frame.
        return LumenScenePlayer.Render(1280, 720, visible.AsSpan(0, count), interpolation,
            buffer: _buffers[overIntermission ? 1 : 0]);
    }

    private readonly LumenSceneLayer[] _visible = new LumenSceneLayer[2];
    private readonly LumenQuadBuffer[] _buffers = [new(), new()];

    /// <summary>The network icon alone, for the black screen between scene loads.</summary>
    public LumenRenderSnapshot CreateNetworkSnapshot(float interpolation) =>
        new LumenScenePlayer(1280, 720, [Scene.Player.Layers[0]]).CreateRenderSnapshot(interpolation);

    private static readonly LumenHostValue[][] Numbers = [[LumenHostValue.FromNumber(0)], [LumenHostValue.FromNumber(1)], [LumenHostValue.FromNumber(2)]];
    private static readonly LumenHostValue[] NoBurst = [LumenHostValue.FromBoolean(false), LumenHostValue.FromNumber(0)];

    private static void call(LumenPlayer player, string name, params LumenHostValue[] arguments)
    {
        if (player.UsesProvider) return; // ours reads the provider (app scope: credits, network, screen)
        if (!player.TryInvokeCallback(name, arguments))
            throw new InvalidDataException($"Indicator movie is missing callback '{name}'.");
    }
}
