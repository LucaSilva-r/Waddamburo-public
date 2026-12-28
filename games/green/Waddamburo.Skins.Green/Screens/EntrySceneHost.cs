using Waddamburo.Game.Don;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.Skins.Green;

/// <summary>
/// Player entry (traced free-play guest flow, research/traces) for our entry script on the movie's timelines
/// (games/green/skin/entry/main.as): what it reads from the provider and asks for, its countdown (shown by the indicator
/// parts) and what the game does when a player joins. One instance per loaded entry scene.
/// </summary>
public sealed class EntrySceneHost : IEntryScreen, ILumenHostBinding, IDisposable
{
    private const int EntrySeconds = 50;

    private LumenPlayer? _entry;
    // A changed Don flashes (seat.change) on the next tick.
    private readonly HashSet<int> _costumeEffectPending = [];

    public EntrySceneHost(IndicatorParts parts, EntrySession session)
    {
        Parts = parts ?? throw new ArgumentNullException(nameof(parts));
        Session = session;
        session.Joined += joined;
        session.CardClaimed += (side, card) => Don?.SetLook(side, card.Look);
        session.CountdownStarted += seconds =>
        {
            _timerCues.Reset();
            Parts.StartCountdown(seconds);
        };
        session.CountdownResumed += Parts.ResumeCountdown;
    }

    public IndicatorParts Parts { get; }

    /// <summary>The engine's entry this movie shows.</summary>
    public EntrySession Session { get; }

    /// <summary>Costume picker icon (name: false) or name plate (true) for (ICONTYPE 0 costume / 1 head / 2 body, id).</summary>
    public Func<int, int, bool, LumenNativeSurfaceKey?>? CostumeIcon { get; init; }

    /// <summary>The entry movie on stage (null before it is attached).</summary>
    public LumenPlayer? Movie => _entry;

    /// <summary>Whether the mode select offers the reward shop (a card's shop has loaded).</summary>
    public Func<bool>? ShopAvailable { get; init; }

    /// <summary>Whether the mode select lists the Online board.</summary>
    public Func<bool>? OnlineAvailable { get; init; }

    /// <summary>Starts online play from the Online board; true when it starts.</summary>
    public Func<bool>? StartOnline { get; init; }

    /// <summary>Whether the mode select offers AI battle: its movies are installed (a Green from before the update
    /// that added it has none).</summary>
    public bool AiBattleAvailable { get; init; } = true;

    private CoinBank? Coins => Session.Coins;

    /// <summary>Plays a VO_ENTRY cue the game itself requests (join and coin-mode prompts).</summary>
    public Action<int>? PlayVoice { get; init; }

    /// <summary>Stops the voice (as the entry leaves).</summary>
    public Action? StopVoice { get; init; }

    /// <summary>Plays a cue the game itself plays (countdown ticks and voices, the card band).</summary>
    public Action<string, int>? PlayCue { get; init; }

    // The entry countdown and the card dialog's own 20 s count (the movie shows it; the game plays its cues).
    private const int CardDialogSeconds = 20;
    private readonly CountdownCues _timerCues = new(), _dialogCues = new();
    private int _dialogAt = -1;

    private void play(IEnumerable<(string Bank, int Cue)> cues)
    {
        foreach (var (bank, cue) in cues)
            PlayCue?.Invoke(bank, cue);
    }

    /// <summary>
    /// A card the server rejected: the red band (error_reading_ng) with the card error sound (SE_COM 12,
    /// SE_COM_COM_CARD_ERROR), for 2 s. ponytail: the game's handling of an unregistered card is untraced.
    /// </summary>
    public void RejectCard()
    {
        if (_entry is null)
        {
            _rejectOnLoad = true;
            return;
        }
        Parts.ShowCard("failed");
        PlayCue?.Invoke("SE_COM", 12);
        _rejectUntil = _ticks + 120;
    }

    /// <summary>
    /// Leave the entry for the attract loop: a rejected card with nobody joined and no credits would
    /// otherwise leave it waiting for coins (user-requested).
    /// </summary>
    public Action? ReturnToAttract { get; init; }

    private bool _rejectOnLoad;
    private int _rejectUntil = -1;

    /// <summary>
    /// The card of a player already in (traced session-samecard2): the already-read band and the card error sound,
    /// gone 2.5 s later. False while another card is being read.
    /// </summary>
    public bool RefuseCardInUse()
    {
        if (Card is not null || _refuseAt >= 0 || _entry is null)
            return false;
        _refuseAt = _ticks;
        Parts.ShowCard("playing");
        PlayCue?.Invoke("SE_COM", 12);
        return true;
    }

    private const int RefuseReplyTicks = 151;
    private int _refuseAt = -1;

    /// <summary>A card is being read or refused: the reader takes no other meanwhile.</summary>
    public bool CardBusy => Card is not null || _refuseAt >= 0;

    /// <summary>A card being read or waiting for a drum (from the attract loop or read during entry).</summary>
    public ScoreProfile? Card { get => Session.Card; set => Session.Card = value; }

    /// <summary>
    /// A card read while the entry runs (traced session14-card-entry): the same sequence as one read in the attract
    /// loop, from the next tick. One card at a time; false while one is pending.
    /// </summary>
    public bool InsertCard(ScoreProfile card)
    {
        if (Card is not null || _entry is null)
            return false;
        Card = card;
        return true;
    }

    /// <summary>The name of an account chosen for a drum before the entry (home setup); null: a guest or a card.</summary>
    public Func<int, string?>? PlayerName { get; init; }

    /// <summary>The look of the player about to join a drum (a card or the home account); null: a guest.</summary>
    public Func<int, DonLook?>? PlayerLook { get; init; }

    /// <summary>
    /// The costumes a profile player may pick: (side, set 0 kigurumi / 1 head / 2 body) → ids, or null for a guest (the
    /// traced guest lists).
    /// </summary>
    public Func<int, int, IReadOnlyList<int>?>? OwnedCostumes { get; init; }

    /// <summary>The dialog's Don (slot 2) and the players' costume-loaded Dons.</summary>
    public IDonPresentationController? Don { get; init; }

    // Traced after Wait_AccessServer: the dialog Don's costume loads at 0.3 s, the band turns green at
    // 0.7 s, ReplyServer(true) at 1.1-1.3 s (the player data round trip).
    private const int DialogDonTicks = 18, BandOkTicks = 42, ServerReplyTicks = 68;
    private int _cardReadAt = -1;

    private const int PromptDelayTicks = 50;     // traced 0.83 s after entry loads
    private const int PromptRepeatTicks = 300;   // traced 5.0 s between "insert coins" prompts
    private int _ticks;

    /// <summary>Ticks since the entry movie attached (its intro plays over the first ones).</summary>
    public int Ticks => _ticks;

    /// <summary>
    /// Per-tick coin-mode prompts before anyone joins: VO_ENTRY cue 0 when the credits already pay
    /// for a player, else cue 1 ("insert coins"), which repeats (traced session2-coins, session8).
    /// </summary>
    /// <summary>
    /// Home player setup: the entry is the setup screen. Both stands show (DON_BOTH), but nobody really
    /// joins (no voice, coins or Entered), the mode panels are hidden, and the host decides per
    /// side whether its Don and name board show.
    /// </summary>
    public bool SetupMode { get => Session.SetupMode; set => Session.SetupMode = value; }

    public bool Arcade { get; init; }

    /// <summary>
    /// Back from Song Select to join the other drum: this drum's player is already in (traced session28:
    /// InitInfo's SetPlayer(side, true, true, true); the credits were paid at the first join).
    /// </summary>
    public int? PreJoined { get; init; }

    internal int Starter { get; init; }

    private readonly bool[] _boardShown = new bool[2];
    private readonly ScoreProfile?[] _setupProfiles = new ScoreProfile?[2];

    /// <summary>Setup: the profile on a side's stand; its title and plate go on that side's name board.</summary>
    public void SetSetupProfile(int side, ScoreProfile? profile)
    {
        if (side is not (0 or 1))
            return;
        _setupProfiles[side] = profile;
        if (_boardShown[side])
            Parts.RetitleEntryName(side, profile ?? ScoreProfile.LocalGuest);
    }

    /// <summary>
    /// Setup: whether a side's Don and name board show (an option replaces the Don with text; a drum
    /// not playing has neither). A board that appears fades in the entry's way.
    /// </summary>
    public void SetSetupSide(int side, bool don, bool board)
    {
        if (_entry is not { } movie || side is not (0 or 1))
            return;
        movie.Publish("seat.model", LumenHostValue.FromBoolean(don), side + 1);
        if (board && !_boardShown[side] && _ticks >= 16 && Parts.PollReady())
        {
            Parts.SetIndicator(side, 2);
            Parts.ShowEntryName(side, "", joined: true, _setupProfiles[side] ?? ScoreProfile.LocalGuest);
            _boardShown[side] = true;
        }
    }

    /// <summary>Home: the setup's players join the running entry (no reload, so its intro and music carry on).</summary>
    public void FinishSetup(IReadOnlyList<bool> playing)
    {
        if (!SetupMode || _entry is null)
            return;
        SetupMode = false;
        // The stands preview choices without joining either drum.
        for (var side = 0; side < 2; side++)
        {
            if (!playing[side])
            {
                Parts.HideEntryBoard(side);
                Parts.SetIndicator(side, 0);
                continue;
            }
            Session.TryJoin(side);
        }
    }

    public void Advance()
    {
        if (_entry is null)
            return;
        _ticks++;
        foreach (var side in _costumeEffectPending)
        {
            _entry.EmitFor(side + 1, "seat.change");
            PlayCue?.Invoke("SE_COM", 19 + side);
        }
        _costumeEffectPending.Clear();
        if (Arcade)
        {
            if (!Parts.Countdown) Session.PauseCountdown();
            advanceCabinet();
            var left = _dialogAt >= 0 ? number(dialogSeconds) : CardBusy ? number(-1) : LumenHostValue.Undefined;
            _entry.Publish("card.dialog", left);
        }
    }

    private int dialogSeconds => Math.Max(0, CardDialogSeconds - (_ticks - _dialogAt) / 60);

    private void advanceCabinet()
    {
        if (_rejectOnLoad && Parts.PollReady())
        {
            _rejectOnLoad = false;
            RejectCard();
        }
        if (_ticks == _rejectUntil)
        {
            Parts.ShowCard(null);
            if (Session.JoinedCount == 0 && Card is null && !canPay())
                ReturnToAttract?.Invoke();
        }
        if (Session.CountdownSet && Parts.Countdown)
            play(_timerCues.Advance(Session.RemainingSeconds));
        if (_dialogAt >= 0)
            play(_dialogCues.Advance(dialogSeconds));
        if (Card is not null && _cardReadAt < 0 && _dialogAt < 0)
            beginRead();
        if (_refuseAt >= 0 && _ticks - _refuseAt == RefuseReplyTicks)
        {
            _refuseAt = -1;
            Parts.ShowCard(null);
        }
        if (_cardReadAt >= 0)
        {
            var since = _ticks - _cardReadAt;
            if (since == DialogDonTicks)
                Don?.SetDialogDon(true);
            else if (since == BandOkTicks)
            {
                Parts.ShowCard("read");
                PlayCue?.Invoke("SE_COM", 16); // traced with the green band
            }
            else if (since == ServerReplyTicks)
            {
                _cardReadAt = -1;
                Parts.ShowCard(null);
                if (Card is not null)
                    openCardDialog();
            }
        }
        if (Coins is null || Session.JoinedCount != 0)
            return;
        var affordable = Coins.Missing(0) == 0;
        if (_ticks == PromptDelayTicks)
            PlayVoice?.Invoke(affordable ? 0 : 1);
        // ponytail: only the unaffordable prompt was seen repeating; the affordable one plays once.
        else if (_ticks > PromptDelayTicks && !affordable && (_ticks - PromptDelayTicks) % PromptRepeatTicks == 0)
            PlayVoice?.Invoke(1);
    }

    /// <summary>The entry as it loads: Don-chan in its slots (ours asks the engine who came in and who is in).</summary>
    public static void Prepare(LumenPlayer player, IDonPresentationController? don)
    {
        if (don is null)
            return;
        // The entry's movie doesn't turn the second player's Don-chan: the mirrored camera faces them inward
        // (user-confirmed with an asymmetric costume; Katsu-chan looks alike either way).
        DonLumenBinding.Attach(player, don);
        player.SetNativeFill("donExM", don.GetSurface(2), DonLumenBinding.Placement);
    }

    public void AttachEntry(LumenPlayer entry) => _entry = entry;

    /// <summary>The voice the entry plays when a drum joins (cue 2 left, 3 right; traced in EntryCoin).</summary>
    public void PlayJoinVoice(int player) => PlayVoice?.Invoke(player == 1 ? 3 : 2);

    /// <summary>A changed Don starts the entry's costume flash on its next tick.</summary>
    public void CostumeChanged(int side)
    {
        if (side is 0 or 1)
            _costumeEffectPending.Add(side);
    }

    private void publishModes(LumenPlayer movie)
    {
        var account = Enumerable.Range(0, 2).Any(side => Session.IsJoined(side)
            && (PlayerLook?.Invoke(side) is not null || Arcade && PlayerName?.Invoke(side) is { Length: > 0 }));
        movie.Publish("entry.battle", LumenHostValue.FromBoolean(account && AiBattleAvailable));
        movie.Publish("entry.shop", LumenHostValue.FromString(ShopAvailable?.Invoke() != true ? "absent" : account ? "open" : "locked"));
    }

    /// <summary>Set up the two entry panels and the opening prompt.</summary>
    public void InitInfo()
    {
        if (_entry is not { } entry) return;
        publishModes(entry);
        if (Arcade && Session.JoinedCount > 0)
        {
            for (var side = 0; side < 2; side++)
            {
                if (!Session.IsJoined(side)) continue;
                Parts.SetIndicator(side, PreJoined.HasValue ? 4 : 2);
                if (PlayerName?.Invoke(side) is { Length: > 0 } name)
                    Parts.ShowEntryName(side, name, joined: true);
                assignCostumes(entry, side, PlayerLook?.Invoke(side));
            }
            Session.StartCountdown(PreJoined.HasValue ? 30 : EntrySeconds);
            if (Parts.Countdown) Session.ResumeCountdown();
        }
        if (!Arcade && Starter is 0 or 1)
            PlayJoinVoice(Starter);
        for (var side = 0; side < 2; side++)
            Don?.SetMotion(new(side, "don_entry_in", "don_entry_loop"));
    }

    /// <summary>The entry's IsReady poll; the game answers 0 until its parts are set up.</summary>
    public bool PollReady() => Parts.PollReady();

    /// <summary>What our entry script asks of the game's side, beyond the engine's own requests of an entry.</summary>
    public void Take(WdRequests requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        GreenScreenHosts.TakeMotions(requests, Don);
        requests
            .Handle("timer.set", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Number } seconds])
                    return "timer.set takes the seconds";
                Session.StartCountdown(seconds.AsNumber()); // runs from timer.run, as the counter does
                return null;
            })
            .Handle("timer.run", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Boolean } on])
                    return "timer.run takes true or false";
                if (!on.AsBoolean())
                {
                    Session.PauseCountdown();
                    Parts.PauseCountdown();
                }
                else if (Parts.Countdown) Session.ResumeCountdown();
                else Parts.ResumeCountdown();
                return null;
            })
            .Handle("legend.set", arguments =>
            {
                if (arguments is not [var drum, { Kind: LumenHostValueKind.Number } legend] || sideOf(drum) is not { } side)
                    return "legend.set takes a drum (1 or 2) and a legend's number";
                Parts.SetIndicator(side, Session.IsJoined(side) ? (int)legend.AsNumber() : 0);
                return null;
            })
            .Handle("costume.wear", arguments =>
            {
                if (arguments is not [var drum, ..] || sideOf(drum) is not { } side || integers(arguments.AsSpan(1)) is not [var whole, var head, var body, var paint, var puchi])
                    return "costume.wear takes a drum (1 or 2) and the ids of a whole costume, a head, a body, a paint and an accessory";
                Don?.SetCostume(side, whole > 0 ? DonCostume.FromWhole(whole) : new DonCostume(null, head, body, paint));
                Don?.SetAccessory(side, puchi);
                CostumeChanged(side);
                return null;
            })
            .Handle("costume.icon", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Text } slot, { Kind: LumenHostValueKind.Text } part, { Kind: LumenHostValueKind.Number } id, ..]
                    || Array.IndexOf(CostumeParts, part.AsString()) is var type && type < 0)
                    return "costume.icon takes a fill slot, a part (whole, head or body) and a costume's id";
                var name = arguments is [_, _, _, { Kind: LumenHostValueKind.Boolean } plate, ..] && plate.AsBoolean();
                if (CostumeIcon?.Invoke(type, (int)id.AsNumber(), name) is { } surface)
                    _entry?.SetNativeFill(slot.AsString(), surface);
                return null;
            })
            .Handle("card.take", arguments =>
            {
                if (arguments is [{ Kind: LumenHostValueKind.Number } none] && none.AsNumber() == 0)
                {
                    dropCard();
                    return null;
                }
                if (arguments is not [var drum] || sideOf(drum) is not { } side)
                    return "card.take takes a drum (1 or 2), or 0";
                if (Card is not { } card)
                    return "no card is read";
                takeCard(side, card);
                return null;
            });
    }

    private static readonly string[] CostumeParts = ["whole", "head", "body"];

    private static int? sideOf(LumenHostValue drum) =>
        drum.Kind == LumenHostValueKind.Number && drum.AsNumber() is 1 or 2 ? (int)drum.AsNumber() - 1 : null;

    private static int[]? integers(ReadOnlySpan<LumenHostValue> values)
    {
        var ids = new int[values.Length];
        for (var i = 0; i < ids.Length; i++)
        {
            if (values[i].Kind != LumenHostValueKind.Number || !double.IsInteger(values[i].AsNumber()))
                return null;
            ids[i] = (int)values[i].AsNumber();
        }
        return ids;
    }

    // The card is only given up when an open dialog closes without a drum taking it (つかわない or its countdown).
    private void dropCard()
    {
        if (_dialogAt < 0 && Card is not null)
            return;
        if (Card is not null)
            closeCardDialog();
        Card = null;
        Parts.HideNameBoards();
    }

    // The drum hit that takes the read card (traced session13-card). ponytail: a side that already joined as a guest takes
    // the card as it is (the replace is untraced).
    private void takeCard(int side, ScoreProfile card)
    {
        Session.ClaimCard(side); // the drum's Don takes the card player's look (constructor)
        Parts.ShowEntryName(side, TaikoPlayerName(card), Session.IsJoined(side), Arcade ? card : null);
        if (Arcade && _entry is { } movie)
            publishModes(movie);
        _cardNames[side] = TaikoPlayerName(card);
        closeCardDialog();
        if (_entry is { } entry)
            assignCostumes(entry, side, card.Look);
    }

    void ILumenHostBinding.Install(LumenHostContext context) { } // our script needs no object of the game's

    /// <summary>The entry leaves: its voice stops.</summary>
    public void Dispose() => StopVoice?.Invoke();

    // A drum joined the session: what the game does inside EntryCoin before answering 1.
    private void joined(int player)
    {
        if (_entry is not { } entry)
            return;
        // A confirmed seat keeps its name board.
        Parts.SetIndicator(player, 2);
        if (Arcade)
        {
            PlayJoinVoice(player);
            if (_cardNames.Remove(player, out var name))
                Parts.UncoverEntryName(player, name);
        }
        else if (!_boardShown[player])
            Parts.ShowEntryName(player, "", joined: true);
        publishModes(entry);
        assignCostumes(entry, player, PlayerLook?.Invoke(player));
    }

    private void beginRead()
    {
        if (Card is { } card && _entry is not null)
        {
            Parts.ShowCard("reading");
            Parts.ShowCardName(TaikoPlayerName(card), card);
            Don?.SetLook(2, card.Look); // the dialog's Don, before its costume "loads"
            _cardReadAt = _ticks; // Advance: dialog Don, green band, ReplyServer
        }
    }

    private void openCardDialog()
    {
        Parts.FadeInCardName();
        _dialogAt = _ticks + (Arcade ? 14 : 0); // The provider first paints two ticks into the 16-tick fade.
        _dialogCues.Reset();
    }

    private void closeCardDialog()
    {
        _dialogAt = -1;
        if (Arcade && _entry is { } movie)
            movie.Publish("card.dialog", LumenHostValue.Undefined);
        Don?.SetDialogDon(false);
    }

    private readonly Dictionary<int, string> _cardNames = []; // drums holding a card, until they join

    private bool canPay() => Session.CanPay;

    // The account name: Don-chan names are not used by Waddamburo (DisplayName falls back to the card's).
    private static string TaikoPlayerName(ScoreProfile card) => card.DisplayName.Length > 0 ? card.DisplayName : $"#{card.Baid}";

    /// <summary>
    /// The costume lists and slots of a drum's player; the movie then puts on slot 0. The game does it
    /// when a card is given to a drum (EntryData, before the movie dresses its Don) and at the join
    /// (traced session13-card).
    /// </summary>
    private void assignCostumes(LumenPlayer entry, int player, DonLook? look)
    {
        // ponytail: traced guest costume set and lists. A profile player's slots are their costume sets
        // (TaikOnline presets, the worn one first; ponytail: confirm by trace whether the game's slot 0 is
        // the current outfit), else their current look in slot 0, which the movie then puts on (traced:
        // slot 0 head 5 body 6 acce 5, then ChangeDivideCostume(0, 5, 6, 0) and ChangeAccessory(0, 5, 0)).
        // A profile player's lists are what their account owns (OwnedCostumes, a real card's are as long: traced 28
        // kigurumi), a guest's the traced ones; both plus what the slots wear. The sets keep no face paint (the worn
        // one is used); acce is the puchi chara.
        (int Whole, int Head, int Body, int Puchi) wornLook = look?.Costume is [var wornWhole, var wornHead, var wornBody, ..]
            ? (wornWhole, wornHead, wornBody, look.Puchi) : (0, 0, 0, 0);
        var paint = look?.Costume is [_, _, _, var wornPaint, ..] ? wornPaint : 0;
        (int Whole, int Head, int Body, int Puchi)[] slots = look?.Presets is { Length: 3 } presets && presets.All(static set => set.Length >= 4)
            ? [.. presets.Select(static set => (set[0], set[1], set[2], set[3]))
                .OrderBy(set => set != wornLook)] // the worn set first: the movie puts on slot 0
            : look is not null ? [wornLook, (0, 21, 20, 0), (0, 10, 2, 0)]
            : [(0, 22, 21, 0), (0, 21, 20, 0), (0, 10, 2, 0)];
        IEnumerable<int> owned(int set, int[] guest) => look is not null && OwnedCostumes?.Invoke(player, set) is { } ids ? ids : guest;
        void choices(string part, IEnumerable<int> ids)
        {
            var count = 0;
            foreach (var id in ids)
                entry.PublishItem("costume." + part, count++, number(id), player + 1);
            entry.Publish("costume." + part + ".count", number(count), player + 1);
        }

        choices("whole", owned(0, [0, 4, 7, 14]).Append(wornLook.Whole).Concat(slots.Select(static s => s.Whole)).Distinct());
        choices("head", owned(1, [0, 10, 21, 22]).Append(wornLook.Head).Concat(slots.Select(static s => s.Head)).Distinct());
        choices("body", owned(2, [0, 2, 20, 21]).Append(wornLook.Body).Concat(slots.Select(static s => s.Body)).Distinct());

        void outfit(int index, (int Whole, int Head, int Body, int Puchi) set, int make)
        {
            var offset = index * 5;
            foreach (var id in new[] { set.Whole, set.Head, set.Body, make, set.Puchi })
                entry.PublishItem("costume.outfit", offset++, number(id), player + 1);
        }
        outfit(0, wornLook, paint);
        for (var i = 0; i < slots.Length; i++)
            outfit(i + 1, slots[i], paint);
        outfit(4, (0, 5, 21, 0), 7);
    }

    private static LumenHostValue number(double value) => LumenHostValue.FromNumber(value);

}
