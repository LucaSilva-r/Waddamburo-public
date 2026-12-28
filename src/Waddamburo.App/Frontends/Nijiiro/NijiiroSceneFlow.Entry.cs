using Waddamburo.App.Home;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

/// <summary>
/// The entry on our own script (skins/nijiiro/entry): its flow is the engine's (EntryFlow) and who plays is chosen in
/// WaddamburoSetup; this adds what is Nijiiro's own there: Don-chan in the looks of whoever a drum shows, the name plates,
/// the account pictures, the music and the guests' outfits; and on a cabinet its card reader, whose cards take a drum
/// before their credits are there.
/// </summary>
internal sealed partial class NijiiroSceneFlow
{
    private bool ownEntry => Shell.Active.Id == FlowScenes.Entry;

    // A second player joining from Song Select: the first one's outfit stays.
    private bool backToSongs => Shell.Setup is { IsOpen: true, Next: "songs" };

    private LumenPlayer? _entryMovie; // the movie told
    private readonly (ScoreProfile? Profile, bool Known)[] _seated = new (ScoreProfile?, bool)[2];
    private readonly int[] _dressAt = new int[2];
    private int _soloSide = -1;
    private Guid _dressedFor; // the credit whose Don-chans wear their looks
    private int _cardOn = -1; // the drum whose Don-chan shows the card just read
    private readonly bool[] _cardChanges = new bool[2];
    private bool _toAttract;
    private int _recordsAt;
    private const int RecordTicks = 120; // a card's plays come from the server after its player

    // The smoke covers Don-chan this long after a choice; then he changes.
    private const int SmokeTicks = 6;

    private void enterEntry()
    {
        _entryMovie = null;
        _cardOn = -1;
        _toAttract = false;
        entry.Requests = entryRequests;
        // A cabinet's entry joins nobody by itself, but the drum that joined from Song Select.
        if (!Shell.Arcade.Home && !_joining)
        {
            Shell.Players.JoinedSides.Clear();
            Shell.Credit.EntryTrigger = 4;
        }
        NijiiroLuaScreen.Don?.Reset();
    }

    // What the entry's script asks for on both screens it is.
    private WdRequests stageRequests(WdRequests requests) => requests
        .Handle("don.motion", static arguments =>
        {
            if (arguments is not [var motion, var loop, { Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
                return "don.motion takes a motion, the loop after it (either may be undefined) and a drum (1 or 2)";
            NijiiroLuaScreen.MoveDon((int)drum.AsNumber() - 1, text(motion), text(loop));
            return null;
            static string? text(LumenHostValue value) => value.Kind == LumenHostValueKind.Text ? value.AsString() : null;
        })
        .Handle("entry.music", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } name] || name.AsString().Split('/') is not [var bank, var tone])
                return "entry.music takes bank/tone";
            _installation?.Audio.PlayBgm(bank, tone);
            return null;
        })
        .Handle("entry.voice", arguments =>
        {
            const int slot = 0;
            _installation?.Audio.StopSlot(slot);
            if (arguments is [{ Kind: LumenHostValueKind.Text } name] && name.AsString().Split('/') is [var bank, var tone])
                _installation?.Audio.PlaySound(bank, tone, slot);
            return null;
        });

    private void entryRequests(WdRequests requests) => stageRequests(requests)
        .Handle("entry.leave", _ =>
        {
            if (Shell.Arcade.Home)
                return "there is no attract loop at home";
            _toAttract = true;
            Shell.Scenes.FadeTo(FlowScenes.Boot);
            return null;
        })
        .Handle("card.open", _ =>
        {
            if (Shell.Arcade.Home)
                return "there is no card reader at home";
            _card.Start();
            return null;
        })
        .Handle("card.close", arguments =>
        {
            _card.Finish();
            var unpaid = arguments is [{ Kind: LumenHostValueKind.Boolean } drop] && drop.AsBoolean();
            for (var side = 0; side < 2 && unpaid && !Shell.Arcade.Home; side++)
                if (!Shell.Players.JoinedSides.Contains(side))
                    TaikoGuest.Profiles[side] = null;
            return null;
        })
        .Handle("card.show", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (0 or 1 or 2))
                return "card.show takes a drum (1 or 2; 0: none)";
            var before = _cardOn;
            _cardOn = (int)drum.AsNumber() - 1;
            for (var side = 0; side < 2; side++)
            {
                NijiiroLuaScreen.Don?.Reverse(side, side == 1 && side != _cardOn);
                NijiiroLuaScreen.Don?.Pause(side, _cardOn >= 0 && side != _cardOn);
                if (side == _cardOn || side == before)
                    _dressAt[side] = Shell.Tick;
            }
            return null;
        })
        .Handle("card.seat", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
                return "card.seat takes a drum (1 or 2)";
            if (_card.Card is null || Shell.Hosts.Entry?.Session is not { } session)
                return "no card was read";
            var side = (int)drum.AsNumber() - 1;
            var before = seatedLook(side);
            claimCard(side);
            _cardChanges[side] = !sameLook(before, seatedLook(side));
            // Without the credits it holds the drum until somebody pays for it.
            if (session.CanPay)
                session.TryJoin(side);
            return null;
        })
        .Handle("costume.preset", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } preset, { Kind: LumenHostValueKind.Number } drum]
                || preset.AsNumber() is not (0 or 1 or 2 or 3 or 4) || drum.AsNumber() is not (1 or 2))
                return "costume.preset takes an outfit (0 to 4) and a drum (1 or 2)";
            var side = (int)drum.AsNumber() - 1;
            _costumes[side] = (int)preset.AsNumber();
            _dressAt[side] = Shell.Tick + SmokeTicks;
            return null;
        });

    private DonLook? seatedLook(int side) => NijiiroLuaScreen.Preset(TaikoGuest.Profiles[side] is { } profile
        ? _rewards.Apply(profile).Look : guestLook(side, side), _costumes[side]);

    private static bool sameLook(DonLook? one, DonLook? other) => one is null || other is null ? one == other
        : one.Costume.AsSpan().SequenceEqual(other.Costume) && one.Colors == other.Colors;

    // The cabinet's card reader and what its card brought.
    private void tellCards(LumenPlayer movie)
    {
        movie.Publish("timer.frozen", LumenHostValue.FromBoolean(TimerFrozen));
        movie.Publish("card.step", _card.Status switch
        {
            NijiiroConnectStatus.Doing => LumenHostValue.FromString("reading"),
            NijiiroConnectStatus.Success => LumenHostValue.FromString(cardPlaying ? "playing" : "read"),
            NijiiroConnectStatus.Error => LumenHostValue.FromString("failed"),
            _ => LumenHostValue.Undefined,
        });
        // (Its clip is a new one whenever the dialog opens.)
        if (_cardOn >= 0 && _card.Card is { } card)
            NijiiroGameplaySkin.SetNamePlate(movie, _cardOn, card.DisplayName, TaikoGuest.Title(card), card.TitlePlate,
                "taiko_select_instance/main_instance/info_instance/nameplate_instance/main", seated: false);
        for (var side = 0; side < 2; side++)
        {
            movie.Publish("entry.account", LumenHostValue.FromBoolean(TaikoGuest.Profiles[side] is not null), side + 1);
            movie.Publish("card.changes", LumenHostValue.FromBoolean(_cardChanges[side]), side + 1);
        }
        if (Shell.Tick < _recordsAt)
            return;
        _recordsAt = Shell.Tick + RecordTicks;
        for (var side = 0; side < 2; side++)
            tellRecord(movie, side);
    }

    // Who each drum shows, whenever that changes.
    private void tellEntry()
    {
        if (Shell.Hosts.Entry?.Movie is not { UsesProvider: true } movie)
            return;
        var fresh = movie != _entryMovie;
        if (fresh)
        {
            _entryMovie = movie;
            NijiiroLuaScreen.BindDon(movie);
            Array.Clear(_seated);
            // Drawn before anybody gets to them.
            _recordsAt = Shell.Tick;
            foreach (var kind in new[] { SetupChoiceKind.Friend, SetupChoiceKind.AddAccount })
                Shell.Titles.Resolve(NijiiroSeatPictures.Card(Shell.Titles, kind, null, null, Strings.T("nijiiro.press")));
        }
        _soloSide = Shell.Players.JoinedSides is { Count: 1 } joined ? joined.Min : -1;
        var one = Shell.Players.JoinedSides.Count <= 1;
        if (!Shell.Arcade.Home)
        {
            // A cabinet offers them to one player with a card, alone.
            one = Shell.Players.JoinedSides is { Count: 1 } alone && TaikoGuest.Profiles[alone.Min] is not null && TaikoGuest.Profiles[1 - alone.Min] is null;
            tellCards(movie);
        }
        movie.Publish("entry.dan", LumenHostValue.FromBoolean(one && danAvailable));
        movie.Publish("entry.battle", LumenHostValue.FromBoolean(one && aiBattleAvailable));
        var setup = Shell.Setup is { IsOpen: true } open ? open : null;
        var columns = setup?.Columns();
        if (setup is not null)
        {
            var choices = setup.Choices;
            for (var index = 0; index < choices.Count; index++)
            {
                var tile = NijiiroSeatPictures.Tile(Shell.Titles, choices[index]);
                Shell.Titles.Resolve(tile); // drawn before the row gets to it
                movie.SetNativeFill($"seatpic{index}", tile, new(-44, -44, 88, 88));
            }
            for (var side = 0; side < 2; side++)
                tellCard(movie, side, columns![side], setup.SignIn is { } pending && pending.Side == side ? pending.SignIn : null);
        }
        // The players chosen start a new credit, and that undresses every Don-chan: theirs are back on before a frame shows it.
        if (_dressedFor != Shell.Credit.CreditId)
        {
            _dressedFor = Shell.Credit.CreditId;
            Array.Fill(_dressAt, Shell.Tick);
        }
        for (var side = 0; side < 2; side++)
        {
            var profile = columns is not null ? columns[side].Choice.Profile
                : _partner is not null && !Shell.Players.JoinedSides.Contains(side) ? _partner : TaikoGuest.Profiles[side];
            if (!_seated[side].Known || _seated[side].Profile != profile)
            {
                _seated[side] = (profile, true);
                _recordsAt = Shell.Tick;
                _dressAt[side] = Shell.Tick + (fresh || columns is null ? 0 : SmokeTicks); // (no smoke but while choosing)
                var name = profile?.DisplayName is { Length: > 0 } own ? own
                    : _installation?.Catalog.Wordlist.GetValueOrDefault($"name_entry_default_name_0{side + 1}") is { Length: > 0 } guest ? guest : TaikoGuest.Name(side);
                NijiiroGameplaySkin.SetNamePlate(movie, side, name, TaikoGuest.Title(profile), profile?.TitlePlate ?? 0, $"nameplate_instance_{side + 1}/main");
            }
            if (_dressAt[side] >= 0 && Shell.Tick >= _dressAt[side])
            {
                _dressAt[side] = -1;
                Shell.Don?.SetLook(side, side == _cardOn && _card.Card is { } read ? _rewards.Apply(read).Look
                    : NijiiroLuaScreen.Preset(profile is null ? guestLook(side, side) : _rewards.Apply(profile).Look, _costumes[side]));
            }
        }
    }

    // What the window says, and the card a choice without a Don-chan shows.
    private void tellCard(LumenPlayer movie, int side, SetupColumn column, PendingSignIn? signIn)
    {
        var (code, url) = signIn is not null ? (signIn.Code, signIn.Url.ToString()) : (column.Code, column.QrUrl);
        var seconds = signIn is not null ? Math.Max(0, (int)(signIn.Deadline - DateTime.UtcNow).TotalSeconds) : column.Seconds;
        movie.Publish("seat.heading", LumenHostValue.FromString(code is not null && seconds is { } left ? Strings.T("nijiiro.code_seconds", left)
            : column.Choice.Kind == SetupChoiceKind.Friend && !column.Choice.HasDon ? Strings.T("nijiiro.join_phone")
            : column.Choice.Kind == SetupChoiceKind.AddAccount ? Strings.T("nijiiro.sign_in") : Strings.T("picker.title")), side + 1);
        if (!column.Choice.HasDon)
            movie.SetNativeFill($"seat{side + 1}card", NijiiroSeatPictures.Card(Shell.Titles, column.Choice.Kind, code, url,
                column.Message ?? Strings.T(code is null ? "nijiiro.press" : "nijiiro.scan")), new(-300, -160, 600, 320));
    }

    // AI battle seats a lone right-drum player as 1P: the outfit they chose goes with them.
    private void exitEntry()
    {
        entry.Requests = null;
        if (_toAttract)
        {
            Shell.Players.Reset(); // a card that took a drum goes with its credit
            return;
        }
        if (_soloSide < 0 || Shell.Players.JoinedSides is not { Count: 1 } joined || joined.Min == _soloSide)
            return;
        (_costumes[0], _costumes[1]) = (_costumes[1], _costumes[0]);
        (_guestOutfits[0], _guestOutfits[1]) = (_guestOutfits[1], _guestOutfits[0]);
        Shell.Don?.SetLook(joined.Min, Look(joined.Min));
    }
}
