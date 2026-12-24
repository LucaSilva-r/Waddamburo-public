using Waddamburo.Game.Flow;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Lua;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>GameConnectStatus, as the scripts compare it.</summary>
public enum NijiiroConnectStatus
{
    None,
    Wait,
    Doing,
    Success,
    Error,
}

/// <summary>
/// The cabinet's card touch as the scripts poll it (BanaPass): the attract starts it, and a card read there is still the
/// one the entry finds, so the flow keeps it across the screens.
/// </summary>
public sealed class NijiiroCardTouch
{
    public NijiiroConnectStatus Status { get; private set; }

    /// <summary>The card read (its player); null: none, or it was rejected.</summary>
    public ScoreProfile? Card { get; private set; }

    /// <summary>The reader waits for this touch's card.</summary>
    public bool Waiting => Status is NijiiroConnectStatus.Wait or NijiiroConnectStatus.Doing;

    /// <summary>The touch ended, with a card or a rejected one.</summary>
    public bool Ended => Status is NijiiroConnectStatus.Success or NijiiroConnectStatus.Error;

    public void Start() => (Status, Card) = (NijiiroConnectStatus.Wait, null);

    public void Finish() => (Status, Card) = (NijiiroConnectStatus.None, null);

    /// <summary>A card is on the reader, its player being looked up.</summary>
    public void Read()
    {
        if (Waiting) Status = NijiiroConnectStatus.Doing;
    }

    public void Accept(ScoreProfile card)
    {
        if (Waiting) (Status, Card) = (NijiiroConnectStatus.Success, card);
    }

    public void Reject()
    {
        if (Waiting) Status = NijiiroConnectStatus.Error;
    }
}

public sealed partial class NijiiroLuaScreen
{
    // The game's own card window (NetAccessWindow), over the entry's movies.
    private const string CardWindowMovie = "000_default/common/banapass_load";
    private LumenPlayer? _cardWindow;
    private string _cardWindowPart = "loading_instance";

    private void installCards(LuaTable g)
    {
        var touch = _players?.Card;
        int status() => (int)(touch?.Status ?? NijiiroConnectStatus.None);
        g["BanaPass"] = stub("BanaPass", LuaValue.Nil,
            ("StartCardTouch", fn("StartCardTouch", _ => touch?.Start())),
            ("FinishCardTouch", fn("FinishCardTouch", _ => touch?.Finish())),
            ("GetCardTouchStatus", fn("GetCardTouchStatus", c => c.Return(status()))),
            // The one failure we tell apart from a card already playing: no player has the card.
            ("GetCardTouchError", fn("GetCardTouchError", c => c.Return(touch?.Status == NijiiroConnectStatus.Error
                ? g["CardTouchError"].Table!["kDataFail"] : 0))),
            ("GetCardTouchType", constant(0))); // BanapassCardType.kCard
        g["NetAccess"] = stub("NetAccess", LuaValue.Nil,
            ("GetStatus", constant(0)),
            // The card's player came with the touch: the server has answered by the time the script asks.
            ("GetNetAccessStatus", constant((int)NijiiroConnectStatus.Success)),
            ("ProcQRCheck", constant((int)NijiiroConnectStatus.Success)));

        LuaHostFunction start(string name, string label) => fn(name, c =>
        {
            if (_cardWindow is not { } window) return;
            _cardWindowPart = label + "_instance";
            window.TryGotoLabel("", label, true);
            window.TryGotoLabel(_cardWindowPart, "in", true);
            // The mascot bounces once: its clip has been running, unseen, since the movie loaded.
            window.TryGotoLabel($"{_cardWindowPart}/chara_{label}_instance", "anim", true);
            var texts = _cardWindowPart + (label == "loading" ? "/text_title_instance/" : "/text_instance/");
            window.SetInstanceText(texts + "text_title", words(c[0]));
            if (label != "loading")
                window.SetInstanceText(texts + "text_sub", words(c[1]));
        });
        string words(LuaValue key) => key.String is { Length: > 0 } text ? _catalog.Wordlist.GetValueOrDefault(text, "") : "";
        g["NetAccessWindow"] = stub("NetAccessWindow", LuaValue.Nil,
            ("StartLoading", start("StartLoading", "loading")),
            ("StartSuccess", start("StartSuccess", "success")),
            ("StartError", start("StartError", "error")),
            ("StartAttention", start("StartAttention", "attention")),
            ("Wait", fn("Wait", _ => _cardWindow?.TryGotoLabel("", "wait", true))),
            ("Close", fn("Close", _ => _cardWindow?.TryGotoLabel(_cardWindowPart, "out", true))),
            ("CloseAll", fn("CloseAll", _ => _cardWindow?.TryGotoLabel("", "out", true))),
            ("IsPlay", fn("IsPlay", c => c.Return(_cardWindow is { } window && Moving(window, _cardWindowPart)))),
            ("IsPlayAll", fn("IsPlayAll", c => c.Return(_cardWindow?.InstanceFrame("")?.Playing == true))));
    }

    /// <summary>A part of the card window slides in or out (its "keep" frames stand).</summary>
    internal static bool Moving(LumenPlayer window, string part) =>
        window.InstanceFrame(part) is { Playing: true } at
        && !(window.TryGetLabelFrame(part, "keep", out var keep) && window.TryGetLabelFrame(part, "out", out var leaving)
            && at.Frame >= keep && at.Frame < leaving);

    /// <summary>
    /// PlayDataManager.Entry: a guest (type 1) needs the credits; a card (type 2) takes its drum without them too, and a
    /// later guest entry on that drum pays for it. A paid guest's drum still takes a card, for nothing.
    /// </summary>
    internal static void BindCredits(LuaTable manager, LuaTable[] players, CoinBank? coins, Action<int> seat, Action<int>? claimCard = null)
    {
        manager["IsFreePlay"] = constant(coins is null);
        manager["GetNowCoin"] = fn("GetNowCoin", c => c.Return(coins?.Credits ?? 0));
        manager["GameCost1"] = coins?.Settings.CreditsOnePlayer ?? 1;
        manager["GameCost2"] = coins?.Settings.CreditsTwoPlayers ?? 2;
        manager["Entry"] = fn("Entry", c => c.Return(enter(c.OptNumber(0, 0), c.OptNumber(1, 1))));

        bool enter(double side, double type)
        {
            if (side is not (0 or 1) || type is not (1 or 2))
                return false;
            var player = players[(int)side];
            // The script compares the data it was given before this entry: that table stays as it was.
            player = players[(int)side] = player.Clone();
            var before = player["user_type"].IsNumber ? player["user_type"].Number : 0;
            if (player["is_use_credit"].IsTruthy)
            {
                if (before == 2 || type == 1)
                    return false;
            }
            else if (coins?.TryJoin(players.Count(static p => p["is_use_credit"].IsTruthy)) != false)
                player["is_use_credit"] = true;
            else if (type == 1)
                return false;
            if (before == 2 || before == type)
                return true;
            player["user_type"] = type;
            if (type == 2)
                claimCard?.Invoke((int)side);
            seat((int)side);
            return true;
        }
    }

    // GetCardReadData: the player of the card just read, before a drum takes it.
    private LuaTable cardReadData()
    {
        var data = makePlayData();
        if (_players?.Card?.Card is not { } card)
            return data;
        data["user_type"] = 2;
        data["is_new_data"] = false;
        var user = data["user_data"].Table!;
        user["title"] = card.Title ?? "";
        user["title_base_id"] = card.TitlePlate;
        return data;
    }
}
