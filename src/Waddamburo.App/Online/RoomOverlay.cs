using Waddamburo.App.Home;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Online;

/// <summary>
/// Green's look of the online lobby (<see cref="OnlineLobby"/>): the home menu's buttons over Song Select, then the room's
/// own page. Song Select's own Don-chans and name boards stay in view at the sides, both players'. A hit on the Online
/// spine opens it before the movie decides that spine. Closed, a banner says how the room is doing. Rims, Up/Down or the
/// mouse wheel (as in the Settings menu) move, a centre hit or Enter picks, Escape closes.
/// </summary>
internal sealed class RoomOverlay(GameShell shell, OverlayPainter painter) : IInputOverlay, IDisposable
{
    private enum Action { QuickPlay, Host, Rooms, Code, Join, Back, ChooseSong, Choice, Visibility, Password, Leave, Accept, Refuse, Direct, Relay }

    private sealed record Row(string Text, Action Action, ListedRoom? Room = null);

    private const int BannerWidth = 520, BannerHeight = 50, BannerTop = 658;

    private OnlineLobby lobby => shell.Lobby;
    private bool _panel;
    private LobbyPage? _shownPage; // the selection goes back to the top when the page changes
    // The lobby and its text prompts in the overlay look (Home/OverlayMenu): the lobby's page, a prompt's on top of it.
    private Home.OverlayMenu? _menu;
    private Home.OverlayPage? _lobbyPage, _promptPage;

    private Home.OverlayMenu menu()
    {
        _menu ??= new Home.OverlayMenu(shell.Application, shell.Options.ServiceFontPath ?? shell.Options.FontPath)
        {
            Sound = don => (don ? (System.Action)decide : step)(),
        };
        _lobbyPage ??= new(lobbyTitle, () => [.. rows().Select(row => new Home.OverlayRow(row.Text, Enter: () => pick(row)))],
            Centred: true, Message: lobbyMessage, Back: back, Legend: false);
        _promptPage ??= new(() => lobby.PromptText().Line, () => [], Centred: true, Message: () => lobby.PromptText().Hint, Legend: false);
        if (_panel && !_menu.IsOpen)
            _menu.Open(_lobbyPage, home: true);
        if (lobby.Typing && _menu.Page != _promptPage)
            _menu.Push(_promptPage);
        else if (!lobby.Typing && _menu.Page == _promptPage)
            _menu.Pop();
        if (_menu.IsOpen && _shownPage != lobby.Page)
            (_shownPage, _menu.Selection) = (lobby.Page, 0);
        return _menu;
    }

    // Escape: out of the share question (refused), the public rooms, then the lobby (not while the other player picks).
    private void back()
    {
        if (lobby.Share is not null)
            answer(false);
        else if (lobby.Browsing && !lobby.InRoom)
            lobby.Browse(false);
        else if (!shell.Match.WaitingForTheirPick)
            ClosePanel();
    }

    private string lobbyTitle() => lobby.Warning ? lobby.Share is null ? T("online.warning_title") : T("online.share_title")
        : lobby.Session?.Room is { IsQuick: true } ? T("online.quick_play") : lobby.Session?.Room?.Name ?? T("online.lobby");

    // What's going on: the first time's warning, or the status and, in the host's own room, its code to give out.
    private string lobbyMessage() => lobby.Warning
        ? string.Join('\n', lobby.Share is null ? [T("online.warning_direct"), T("online.warning_ip"), T("online.warning_ok")]
            : (string[])[T("online.share_sent"), T("online.share_authorized"), T("online.share_memory")])
        : lobby.Session is { IsHost: true, Room: { IsQuick: false } room } ? $"{lobby.Status()}\n{T("online.room_code", room.Code)}" : lobby.Status();

    private ScoreProfile? _shownPartner;

    public bool IsOpen => _panel || lobby.Typing;

    /// <summary>The lobby shades Song Select (the shell draws its players again over <see cref="Shade"/>).</summary>
    public bool ShadesScene => _panel;

    public IEnumerable<RenderQuad> Shade() => shell.Application.BlursBackdrop ? []
        : [painter.Rect(0, 0, 1280, 720, new RenderColor(0, 0, 0, 0.8f))];

    /// <summary>The room the player is in, once they're in it.</summary>
    public OnlineSession? Session => lobby.Session;

    /// <summary>The player is typing: the keyboard's letters and Backspace aren't shortcuts now.</summary>
    public bool Typing => lobby.Typing;

    /// <summary>Whether this player can play online: alone at home, with an account, and a server to meet on.</summary>
    public bool Available => lobby.Available;

    /// <summary>
    /// The Online spine was decided after all (the movie took the hit): the lobby opens, and Song Select reloads on that
    /// spine once it goes (see listDanDojo; not under it, where the rainbow would cover the lobby).
    /// </summary>
    public void OpenLobby()
    {
        open();
        _relayout = true;
        shell.SelectMemory.ReturnToOnline();
    }

    private void open()
    {
        _panel = true;
        lobby.Arm();
        _shownPage = null;
        decide();
    }

    private void decide() => shell.Sounds?.Menu(don: true);

    private void step() => shell.Sounds?.Menu(don: false);

    private static bool decidePressed(SdlKeyboardSnapshot keys)
    {
        var pads = SdlInputBindings.Pads;
        return new[] { SdlKeyboardKey.Enter, pads[1], pads[2], pads[5], pads[6] }.Any(keys.IsDown);
    }

    /// <summary>The panel goes (the room stays): the host's song is coming, or the player goes to choose one.</summary>
    public void ClosePanel()
    {
        lobby.CancelPrompt();
        _panel = false;
        _menu?.Close();
    }

    public bool Tick(SdlKeyboardSnapshot keys, bool escape)
    {
        showPartner();
        listDanDojo();
        // The other player is choosing: the lobby stays over Song Select until their song comes.
        if (!IsOpen && shell.Match.WaitingForTheirPick && shell.Active.Id == FlowScenes.SongSelect && !shell.Reload.Busy)
            (_panel, _shownPage) = (true, null);
        if (!IsOpen)
        {
            // The host under the rainbow, the guest not picking: Escape stops waiting.
            if (escape && shell.Match.WaitingForPartner)
            {
                shell.Match.Cancel();
                return true;
            }
            // A hit on the Online spine: the lobby, without the movie ever deciding the spine.
            if (shell.Active.Id != FlowScenes.SongSelect || shell.Reload.Busy || shell.Hosts.SongSelect?.OnlineSpineUnderCursor != true
                || !decidePressed(keys))
                return false;
            open();
            return true;
        }
        if (lobby.Typing)
        {
            lobby.Type(keys, escape);
            return true;
        }
        menu().Tick(keys, keys, escape);
        return true;
    }

    /// <summary>Leaves any room, without waiting on the network.</summary>
    public void Leave()
    {
        // In Song Select, showPartner() takes the partner off as it lays Song Select out again.
        if (_shownPartner is not null && shell.Active.Id != FlowScenes.SongSelect)
            showPartnerAs(null);
        lobby.Leave();
        _shownPage = null;
    }

    public void Dispose() => lobby.Dispose();

    public IEnumerable<RenderQuad> Quads()
    {
        var quads = new List<RenderQuad>();
        if (IsOpen)
            quads.AddRange(menu().Quads());
        else if (lobby.Banner() is { } text && (shell.Active.Id == FlowScenes.SongSelect || shell.Match.HoldsReveal && shell.Active.Id == FlowScenes.Gameplay))
        {
            // Over the free play line, between the name boards.
            float x = (OverlayPainter.StageWidth - BannerWidth) / 2;
            quads.AddRange(painter.Panel(x, BannerTop, BannerWidth, BannerHeight, (254, 205, 1), (0, 0, 0), radius: 14, outlineWidth: 3));
            quads.Add(painter.Text(text, OverlayPainter.StageWidth / 2, BannerTop + BannerHeight / 2, BannerWidth - 36, 30, slot: _bannerSlot));
        }
        return quads;
    }

    private readonly object _bannerSlot = new();

    private List<Row> rows()
    {
        if (lobby.Warning)
            return lobby.Share is null ? [new(T("online.connect_direct"), Action.Direct), new(T("online.connect_relay"), Action.Relay), new(T("online.refuse"), Action.Refuse)]
                : [new(T("online.share_accept"), Action.Accept), new(T("online.share_refuse"), Action.Refuse)];
        if (lobby.Current is not { } session)
        {
            if (!lobby.Browsing)
                return [new(T("online.quick_play"), Action.QuickPlay), new(T("online.host"), Action.Host), new(T("online.rooms"), Action.Rooms),
                    new(T("online.join_code"), Action.Code),
                    lobby.RelayOnly ? new(T("online.connection_relay"), Action.Direct) : new(T("online.connection_direct"), Action.Relay),
                    new(T("menu.back"), Action.Back)];
            List<Row> rooms = [.. lobby.Rooms.Select(room => new Row(room.HasPassword ? $"{room.Name} ({T("online.locked")})" : room.Name, Action.Join, room))];
            rooms.Add(new(T("menu.back"), Action.Back));
            return rooms;
        }
        // Quick play still looking: only a way out.
        if (lobby.QuickPlaying && !lobby.PartnerConnected)
            return [new(T("online.stop_search"), Action.Leave)];
        List<Row> choose = shell.Match.MyTurn ? [new(T("online.choose_song"), Action.ChooseSong)] : [];
        // Waiting on the other's pick: nothing to go back to.
        List<Row> back = shell.Match.WaitingForTheirPick ? [] : [new(T("menu.back"), Action.Back)];
        if (!session.IsHost || session.Room is not { } current)
            return [.. choose, new(T("online.leave"), Action.Leave), .. choose.Count == 0 ? back : []];
        List<Row> host = choose;
        if (!current.IsQuick)
        {
            host.Add(new(shell.Match.Choice switch
            {
                SongChoice.Host => T("online.choice_host"),
                SongChoice.Guest => T("online.choice_guest"),
                _ => T("online.choice_turns"),
            }, Action.Choice));
            host.Add(new(current.IsPublic ? T("online.visibility_public") : T("online.visibility_private"), Action.Visibility));
            host.Add(new(current.HasPassword ? T("online.password_on") : T("online.password_off"), Action.Password));
        }
        host.Add(new(T("online.leave"), Action.Leave));
        if (choose.Count == 0)
            host.AddRange(back);
        return host;
    }

    private void pick(Row row)
    {
        switch (row.Action)
        {
            case Action.QuickPlay:
                lobby.QuickPlay();
                break;
            case Action.Host:
                lobby.Host();
                break;
            case Action.Rooms:
                lobby.Browse(true);
                break;
            case Action.Back when lobby.Browsing && !lobby.InRoom:
                lobby.Browse(false);
                break;
            case Action.Code:
                lobby.JoinByCode();
                break;
            case Action.Join when row.Room is { } room:
                lobby.Join(room);
                break;
            case Action.Visibility:
                lobby.TogglePublic();
                break;
            case Action.Choice:
                shell.Match.Choice = (SongChoice)(((int)shell.Match.Choice + 1) % 3);
                break;
            case Action.Password:
                lobby.SetPassword();
                break;
            case Action.Leave:
                Leave();
                break;
            case Action.Accept or Action.Refuse when lobby.Share is not null:
                answer(row.Action == Action.Accept);
                break;
            case Action.Accept:
                lobby.Answer(true);
                break;
            case Action.Direct or Action.Relay:
                lobby.Connect(row.Action == Action.Direct);
                break;
            case Action.Back or Action.ChooseSong or Action.Refuse:
                ClosePanel();
                break;
        }
    }

    private void answer(bool yes)
    {
        ClosePanel();
        lobby.Answer(yes);
    }

    /// <summary>
    /// The other player lacks the host's custom song: the first time, the host confirms they may share it (kept in
    /// config.cfg); after that it goes at once. <paramref name="answer"/> says whether it may be sent.
    /// </summary>
    public void AskShare(Action<bool> answer)
    {
        if (lobby.AskShare(answer))
            (_panel, _shownPage) = (true, null);
    }

    // Someone joined the room, or left it: Song Select shows them, Don-chan and name board, on the other side.
    private void showPartner()
    {
        var partner = lobby.Session?.Partner;
        // Out of the room off Song Select: the partner goes at once (Song Select lays itself out without them).
        if (partner is null && _shownPartner is not null && !lobby.InRoom && shell.Active.Id != FlowScenes.SongSelect)
        {
            showPartnerAs(null);
            return;
        }
        if (ReferenceEquals(partner, _shownPartner) || shell.Active.Id != FlowScenes.SongSelect || shell.Reload.Busy
            || shell.Coordinator.Flow.State != Waddamburo.Game.Flow.GameFlowState.Active)
            return;
        showPartnerAs(partner);
        // Someone came: shown at once on the side waiting for them. Someone left: Song Select lays itself out again
        // (once the lobby is gone, see listDanDojo).
        if (partner is not null && shell.Hosts.SongSelect is { } songSelect)
            songSelect.ShowPartner(shell.Credit.PartnerSide);
        else
            (_relayout, _partnerLeft) = (true, true);
    }

    // In a room Song Select has no dan dojo (a course is played alone): it lays itself out again on joining and leaving.
    // Not under the lobby (its rainbow would cover the lobby, Don-chan and the name boards): once the lobby goes, as the
    // host goes to choose a song. A reload for anything else (the guest's coming to the host's song) lays it out too.
    private bool _roomListed;
    private bool _relayout;
    // A partner who left stays on screen (Don-chan, name board) until Song Select lays itself out again, so that
    // reload can't wait for the lobby: the lobby steps aside for its rainbow and comes back after it.
    private bool _partnerLeft;
    private bool _lobbyAside;

    private void listDanDojo()
    {
        var inRoom = Session is not null;
        if (shell.Reload.Busy)
        {
            (_roomListed, _relayout, _partnerLeft) = (inRoom, false, false);
            return;
        }
        if (_lobbyAside)
            (_panel, _lobbyAside) = (true, false);
        if (inRoom == _roomListed && !_relayout || _panel && !_partnerLeft || shell.Active.Id != FlowScenes.SongSelect)
            return;
        var aside = _panel;
        _panel = false;
        shell.Reload.Start(static () => { });
        if (shell.Reload.Busy)
            (_roomListed, _relayout, _partnerLeft, _lobbyAside) = (inRoom, false, false, aside);
        else
            _panel = aside; // a scene switch under way: next tick
    }

    private void showPartnerAs(ScoreProfile? partner)
    {
        _shownPartner = partner;
        var side = shell.Players.JoinedSides.Count == 0 ? 1 : 1 - shell.Players.JoinedSides.Min;
        TaikoGuest.Profiles[side] = partner;
        shell.Don?.SetLook(side, partner?.Look);
        // The side the player didn't join on (a host on the right drum has their partner on the left). Set before the
        // reload: it lays Song Select out for these sides as it starts.
        shell.Credit.PartnerSide = partner is null ? null : side;
        if (shell.Indicators is Waddamburo.Skins.Green.Screens.SystemIndicators indicators)
            indicators.Partner = partner is not null;
    }
}
