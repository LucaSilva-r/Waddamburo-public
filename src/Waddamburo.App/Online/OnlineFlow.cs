using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Game.Gameplay;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Online;

/// <summary>
/// Online play as a mode (Waddamburo's frontend): the skin's lobby screen over <see cref="OnlineLobby"/>. The movie reads
/// the lobby's page and the room (online.*, room.*, rooms.*, partner.*, match.*) and asks for what the player picks; the
/// engine types into the prompt (the keyboard goes to <see cref="RoomOverlay"/> while one is up) and decides. The back
/// button steps back a page, out of the room, then to the entry. docs/development/online-mode-plan.md.
/// </summary>
internal class OnlineFlow(GameShell shell) : FlowScene(shell)
{
    private LumenPlayer[] _asking = [];
    private AudioPlaybackHandle? _bgm;
    private int _guideSide = -2;
    private string? _partnerShown; // the partner whose name board is up (festival room)
    private int _roomsShown;
    private int _chartsShown;

    private OnlineLobby lobby => Shell.Lobby;

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Online;

    public override void Prepare(SceneId scene, LumenPlayer movie)
    {
        if (movie.UsesProvider) Publish(movie);
    }

    public override void Enter(SceneId scene)
    {
        _asking = [];
        lobby.Arm();
        lobby.ShowsProblems = ShowsProblems;
        if (Shell.Audio is { } audio && Shell.FindJingle("JINGLE_ENTRY.nub") is { } music)
            _bgm = audio.PlayLoop(music, AudioBus.Bgm);
        (_roomsShown, _chartsShown) = (0, 0);
        // Back from a song together: one player again.
        if (Shell.Players.OnlineTwoPlayers)
            Shell.Players.PlayOnlineAsTwoPlayers(false);
        if (OwnMascots && Shell.Don is { } don)
        {
            don.Reset(Waddamburo.Skins.Green.Don.DonPresentationLayout.Standard);
            don.SetLook(side(), TaikoGuest.Profiles[side()]?.Look);
            don.SetIdle(side(), Idle);
        }
    }

    public override void Exit(SceneId scene)
    {
        lobby.ShowsProblems = false;
        lobby.CancelPrompt();
        if (_bgm is { } music)
            Shell.Audio?.Mixer.Stop(music, TimeSpan.FromMilliseconds(20));
        _bgm = null;
    }

    public override void Advance(LumenInputSnapshot input)
    {
        var movies = Shell.Active.Player.Layers.Select(static layer => layer.Player).ToArray();
        if (!movies.SequenceEqual(_asking))
        {
            Requests().Install(movies);
            if (OwnMascots)
            {
                _guideSide = -2;
                Shell.LobbyArt.InstallMotion(movies[0]);
                if (Shell.Don is { } don)
                {
                    movies[0].SetNativeFill("mascot", don.GetSurface(side()));
                    movies[0].SetNativeFill("mascotPartner", don.GetSurface(1 - side()));
                }
            }
            _asking = movies;
        }
        if (OwnMascots)
            updateEntryIndicators(movies);
        foreach (var movie in movies)
            if (movie.UsesProvider)
                Publish(movie);
        base.Advance(input);
    }

    // The festival pages (home, Find a room, a room before a song is picked): the movie draws them on the entry scene.
    // A prompt counts as the page it's typed over.
    private LobbyPage shownPage => lobby.Page == LobbyPage.Prompt ? lobby.Under : lobby.Page;

    private const string Idle = "don_entry_loop"; // Don-chan's motion while he waits here

    private bool festive => shownPage is LobbyPage.Home or LobbyPage.Rooms or LobbyPage.Searching
        || shownPage == LobbyPage.Room && Shell.Match.TheirSong is null && !Shell.Match.WaitingForTheirCourse;

    /// <summary>This flow dresses the players' Don-chans and puts them in the lobby movie; else another movie of the screen shows them.</summary>
    protected virtual bool OwnMascots => Shell.Frontend.Mascot;

    /// <summary>The lobby's page shows a failed join itself (lobby.problem).</summary>
    protected virtual bool ShowsProblems => false;

    // A drum's name board: a player's, or none.
    private void showBoard(int side, Waddamburo.Game.Scores.ScoreProfile? profile)
    {
        if (Shell.Active.Movie($"online-board-{side}") is not { } board)
            return;
        if (profile is not null)
            Waddamburo.Skins.Green.GuestNameBoard.Show(board, side, profile.DisplayName, profile: profile);
        else
            board.TryInvokeCallback("SetVisible", [LumenHostValue.FromBoolean(false)]);
    }

    private void updateEntryIndicators(LumenPlayer[] movies)
    {
        var active = festive ? side() : -1;
        var partner = active >= 0 && shownPage == LobbyPage.Room && lobby.PartnerConnected ? lobby.Current?.Partner : null;
        if (_guideSide == active && _partnerShown == partner?.DisplayName) return;
        // The partner's Don-chan on the other drum, dressed as their profile has it.
        if (_partnerShown != partner?.DisplayName && Shell.Don is { } don && active >= 0)
        {
            don.SetLook(1 - active, partner?.Look);
            if (partner is not null)
                don.SetIdle(1 - active, Idle);
        }
        for (var i = 0; i < movies.Length; i++)
        {
            var player = movies[i];
            var role = Shell.Active.Layers[i].Definition.HostId;
            if (role == "online-guide")
            {
                if (_guideSide == -2)
                {
                    player.TryInvokeCallback("SetScene", [LumenHostValue.FromNumber(1)]);
                    for (var drum = 0; drum < 2; drum++)
                        player.TryInvokeCallback("SetType", [LumenHostValue.FromNumber(drum), LumenHostValue.FromNumber(0)]);
                }
                else if (_guideSide >= 0)
                    player.TryInvokeCallback("SetType", [LumenHostValue.FromNumber(_guideSide), LumenHostValue.FromNumber(0)]);
                if (active >= 0)
                    player.TryInvokeCallback("SetType", [LumenHostValue.FromNumber(active), LumenHostValue.FromNumber(2)]);
            }
        }
        // This player's board on their side; in a room the partner's on the other.
        for (var board = 0; board < 2; board++)
            showBoard(board, active == board ? lobby.Me : active == 1 - board ? partner : null);
        _guideSide = active;
        _partnerShown = partner?.DisplayName;
    }

    /// <summary>The back button: a page back, out of the room, then to the entry.</summary>
    public override bool Back()
    {
        back();
        return true;
    }

    private string? back()
    {
        if (lobby.Problem is not null)
            lobby.DismissProblem();
        else if (lobby.Typing)
            lobby.CancelPrompt();
        else if (lobby.Share is not null)
            lobby.Answer(false);
        else if (lobby.Browsing && !lobby.InRoom)
            lobby.Browse(false);
        // A pick waiting for the other's course: back takes it back (the room stays).
        else if (Shell.Match.WaitingForTheirCourse)
            Shell.Match.Cancel();
        else if (lobby.InRoom)
            Shell.Room.Leave();
        else
            return Shell.BackToEntry();
        return null;
    }

    // The Don-chan room: a screen of its own, back here when it closes.
    private string? donRoom()
    {
        if (!Shell.DonRoom.Available)
        {
            Shell.Sync.Notices.AddLocal(Strings.T("don.sign_in_first"), NoticeSeverity.Info);
            return "the Don-chan room needs one player signed in (and Green's movies)";
        }
        if (Shell.Reload.Busy || Shell.Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        Shell.Reload.Start(static () => { }, FlowScenes.DonRoom, Shell.Screens.Fade);
        return null;
    }

    // True when the picture is there (downloaded), else the slot is emptied.
    // WADDAMBURO_FAKE_ROOMS: what Find a room shows without a server (layout checks only).
    private static readonly Waddamburo.Services.Online.ListedRoom[] s_fakeRooms =
    [
        new("FAKE01", "Senbonzakura ura only", "LAWN Red", false),
        new("FAKE02", "Chill dons", "Kiko", true),
        new("FAKE03", "A room name that goes on and on and on well past the edge of its bar", "[LAWN] Red", true),
        new("FAKE04", "Practice partners", "Testing", false),
        new("FAKE05", "千本桜 裏 のみ", "どんちゃん", false),
        new("FAKE06", "Seventh row: the list scrolls", "katsu", true),
    ];

    private bool avatar(Waddamburo.Lumen.Runtime.LumenPlayer movie, string slot, Waddamburo.Game.Scores.ScoreProfile? profile)
    {
        if (Shell.AvatarOf(profile) is { } picture)
        {
            movie.SetNativeFill(slot, picture);
            return true;
        }
        movie.RemoveNativeFill(slot);
        return false;
    }

    protected virtual WdRequests Requests() => new WdRequests("online")
        .Handle("lobby.answer", arguments => arguments is [{ Kind: LumenHostValueKind.Boolean } yes]
            ? answer(yes.AsBoolean()) : "lobby.answer takes true or false")
        .Handle("lobby.connect", arguments => arguments is [{ Kind: LumenHostValueKind.Text } how] && how.AsString() is "direct" or "relay"
            ? lobby.Share is not null ? "the share question is up (lobby.answer)" : run(() => lobby.Connect(how.AsString() == "direct"))
            : "lobby.connect takes direct or relay")
        .Handle("lobby.quickPlay", _ => outOfRoom() ?? run(lobby.QuickPlay))
        .Handle("room.host", _ => outOfRoom() ?? run(lobby.Host))
        .Handle("room.joinCode", _ => outOfRoom() ?? run(lobby.JoinByCode))
        .Handle("rooms.show", arguments => outOfRoom() ?? run(() => lobby.Browse(arguments is not [{ Kind: LumenHostValueKind.Boolean } on] || on.AsBoolean())))
        .Handle("room.join", arguments => outOfRoom() ?? (arguments is [{ Kind: LumenHostValueKind.Number } index]
                && (int)index.AsNumber() is var i && i >= 0 && i < lobby.Rooms.Count
            ? run(() => lobby.Join(lobby.Rooms[i])) : "room.join takes a listed room's index"))
        .Handle("lobby.submit", _ => lobby.Typing ? run(lobby.Submit) : "no prompt is up")
        .Handle("lobby.cancel", _ => lobby.Typing ? run(lobby.CancelPrompt) : "no prompt is up")
        .Handle("room.set", roomSet)
        .Handle("room.leave", _ => lobby.InRoom ? run(Shell.Room.Leave) : "not in a room")
        .Handle("lobby.back", _ => back())
        .Handle("lobby.donRoom", _ => outOfRoom() ?? donRoom())
        .Handle("lobby.chooseSong", _ => chooseSong())
        .Handle("pick.cancel", _ => Shell.Match.WaitingForTheirCourse ? run(Shell.Match.Cancel) : "no pick of this player's is waiting")
        .Handle("options.step", arguments => arguments is [{ Kind: LumenHostValueKind.Text } option, { Kind: LumenHostValueKind.Number } step, ..]
            && TaikoGuest.Options[side()].Step(option.AsString(), (int)step.AsNumber()) is { } next
            ? run(() => TaikoGuest.Options[side()] = next) : "options.step takes an option (speed, doron, abekobe, random, shinuchi) and a step")
        .Handle("pick.play", arguments => arguments is [{ Kind: LumenHostValueKind.Number } index]
            ? Shell.Match.PlayTheirs((int)index.AsNumber()) : "pick.play takes a chart's index");

    // The side this player plays on (one player online).
    private int side() => Shell.Players.JoinedSides.Count > 0 ? Shell.Players.JoinedSides.Min : 0;

    private static string? run(Action action)
    {
        action();
        return null;
    }

    private string? outOfRoom() => lobby.InRoom ? "already in a room (room.leave first)"
        : lobby.Warning ? "the warning is up (lobby.answer)" : null;

    private string? answer(bool yes)
    {
        if (!lobby.Warning)
            return "nothing is asked";
        var refusedWarning = !yes && lobby.Share is null;
        lobby.Answer(yes);
        // Refusing to be seen online: back to the entry.
        return refusedWarning ? Shell.BackToEntry() : null;
    }

    private string? roomSet(LumenHostValue[] arguments)
    {
        if (lobby.Session is not { IsHost: true, Room: { IsQuick: false } })
            return "only the host of a room (not quick play) changes it";
        switch (arguments)
        {
            case [{ Kind: LumenHostValueKind.Text } key, { Kind: LumenHostValueKind.Text } value] when key.AsString() == "choice":
                if (value.AsString() switch { "host" => SongChoice.Host, "guest" => SongChoice.Guest, "turns" => SongChoice.Turns, _ => (SongChoice?)null }
                    is not { } choice)
                    return "choice is host, guest or turns";
                Shell.Match.Choice = choice;
                return null;
            case [{ Kind: LumenHostValueKind.Text } key, { Kind: LumenHostValueKind.Boolean } value] when key.AsString() == "public":
                if (lobby.Session.Room!.IsPublic != value.AsBoolean())
                    lobby.TogglePublic();
                return null;
            case [{ Kind: LumenHostValueKind.Text } key] when key.AsString() == "password":
                lobby.SetPassword();
                return null;
            default:
                return "room.set takes (\"choice\", host|guest|turns), (\"public\", bool) or (\"password\")";
        }
    }

    // ponytail: phase 2 hands the pick to the shared Song Select as it is; phase 3 makes it the mode's own.
    private string? chooseSong()
    {
        if (!Shell.Match.MyTurn)
            return "it is not this player's turn";
        if (Shell.Reload.Busy || Shell.Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        Shell.Catalog.Replace(Shell.Screens.SongSelect(Shell.Players.SongSelectSides));
        Shell.Reload.Start(static () => { }, FlowScenes.SongSelect);
        return null;
    }

    public override void Tick(FlowInput input)
    {
        // A course picked for the other player's song: the rainbow and the song, as from Song Select.
        if (Shell.PlayRequests.Pending is not null || Shell.Match.InSong)
        {
            Shell.SongSelectFlow.CoverPending();
            return;
        }
        if (Shell.Overlay.IsShown && !Shell.Reload.Busy)
            Shell.Overlay.Clear();
    }

    protected virtual void Publish(LumenPlayer movie)
    {
        static LumenHostValue text(string? value) => value is null ? LumenHostValue.Undefined : LumenHostValue.FromString(value);
        static LumenHostValue flag(bool value) => LumenHostValue.FromBoolean(value);
        var page = lobby.Page;
        movie.Publish("player.side", LumenHostValue.FromNumber(side()));
        movie.Publish("lobby.page", text(page.ToString().ToLowerInvariant()));
        movie.Publish("lobby.under", text(lobby.Under.ToString().ToLowerInvariant()));
        movie.Publish("lobby.status", text(lobby.Status()));
        movie.Publish("lobby.problem", text(lobby.Problem));
        movie.Publish("rooms.refreshing", flag(lobby.Refreshing));
        movie.Publish("lobby.connection", text(lobby.RelayOnly ? "relay" : "direct"));
        var (line, hint) = lobby.PromptText();
        movie.Publish("lobby.prompt", text(lobby.Typing ? lobby.Prompt switch
        {
            LobbyPrompt.RoomName => "name",
            LobbyPrompt.Code => "code",
            _ => "password",
        } : null));
        movie.Publish("lobby.field", text(lobby.Typing ? line : null));
        movie.Publish("lobby.fieldHint", text(lobby.Typing ? hint : null));
        movie.Publish("lobby.typed", text(lobby.Typed));
        movie.Publish("lobby.cancelChosen", LumenHostValue.FromBoolean(lobby.Typing && lobby.CancelChosen));

        var session = lobby.Current;
        var room = session?.Room;
        movie.Publish("room.name", text(room is null ? null : room.IsQuick ? Strings.T("online.quick_play") : room.Name));
        movie.Publish("room.code", text(session is { IsHost: true } && room is { IsQuick: false } ? room.Code : null));
        movie.Publish("room.isHost", room is null ? LumenHostValue.Undefined : flag(session!.IsHost));
        movie.Publish("room.isQuick", room is null ? LumenHostValue.Undefined : flag(room.IsQuick));
        movie.Publish("room.public", room is null ? LumenHostValue.Undefined : flag(room.IsPublic));
        movie.Publish("room.locked", room is null ? LumenHostValue.Undefined : flag(room.HasPassword));
        movie.Publish("room.choice", text(room is null ? null : Shell.Match.Choice.ToString().ToLowerInvariant()));

        var rooms = page != LobbyPage.Rooms ? [] : DiagnosticSwitches.FakeRooms ? s_fakeRooms : lobby.Rooms;
        for (var i = 0; i < Math.Max(rooms.Count, _roomsShown); i++)
        {
            movie.PublishItem("rooms.name", i, i < rooms.Count ? text(rooms[i].Name) : LumenHostValue.Undefined);
            movie.PublishItem("rooms.locked", i, i < rooms.Count ? flag(rooms[i].HasPassword) : LumenHostValue.Undefined);
            movie.PublishItem("rooms.host", i, i < rooms.Count ? text(rooms[i].Host) : LumenHostValue.Undefined);
        }
        movie.Publish("rooms.count", LumenHostValue.FromNumber(rooms.Count));
        _roomsShown = rooms.Count;

        var linked = lobby.PartnerConnected;
        var partner = linked ? session!.Partner : null;
        movie.Publish("partner.joined", flag(linked));
        var me = lobby.Me;
        movie.Publish("lobby.name", text(me.DisplayName));
        movie.Publish("lobby.title", text(me.Title is { Length: > 0 } myTitle ? myTitle : null));
        movie.Publish("lobby.dan", me is { DisplayDanRank: > 0 and var myDan } ? LumenHostValue.FromNumber(myDan) : LumenHostValue.Undefined);
        // The two players' account pictures: clips named me and them hold an "avatar" slot each.
        movie.Publish("lobby.avatar", flag(avatar(movie, "me/avatar", me)));
        movie.Publish("partner.avatar", flag(avatar(movie, "them/avatar", partner)));
        movie.Publish("partner.name", text(partner?.DisplayName));
        movie.Publish("partner.title", text(partner?.Title is { Length: > 0 } title ? title : null));
        movie.Publish("partner.dan", partner is { DisplayDanRank: > 0 and var dan } ? LumenHostValue.FromNumber(dan) : LumenHostValue.Undefined);
        movie.Publish("partner.link", text(!linked ? null : session!.Link.State == PeerLinkState.Relayed ? "relayed" : "direct"));
        movie.Publish("partner.ping", linked && session!.Link.RoundTrip is { } trip ? LumenHostValue.FromNumber(Math.Round(trip.TotalMilliseconds)) : LumenHostValue.Undefined);
        movie.Publish("match.turn", text(!linked ? null : Shell.Match.MyTurn ? "mine" : "theirs"));
        // This player's pick waiting for the other's course; then the play options, as Song Select tells them.
        var mine = linked ? Shell.Match.MyPick : null;
        movie.Publish("match.waiting", flag(linked && Shell.Match.WaitingForTheirCourse));
        movie.Publish("match.song", text(mine?.Song?.Descriptor.Title.Primary));
        movie.Publish("match.course", text(mine?.Course.ToString().ToLowerInvariant()));
        Flow.SongSelect.SongSelectFlow.publishOptions(movie, side(), 0);
        // Their song, picked: this player's course for it.
        var song = Shell.Match.TheirSong?.Descriptor;
        movie.Publish("pick.title", text(song is null ? null : song.Title.English ?? song.Title.Primary));
        movie.Publish("pick.subtitle", text(song?.Subtitle is { Length: > 0 } subtitle ? subtitle : null));
        movie.Publish("pick.course", text(Shell.Match.TheirCourse?.ToString().ToLowerInvariant()));
        var charts = song?.Charts ?? [];
        for (var i = 0; i < Math.Max(charts.Length, _chartsShown); i++)
        {
            var chart = i < charts.Length ? charts[i] : null;
            movie.PublishItem("pick.chartName", i, text(chart?.DifficultyName));
            movie.PublishItem("pick.chartCourse", i, text(chart?.Course?.ToString().ToLowerInvariant()));
            movie.PublishItem("pick.chartStars", i, chart?.Level is { } level ? LumenHostValue.FromNumber(level) : LumenHostValue.Undefined);
        }
        movie.Publish("pick.count", LumenHostValue.FromNumber(charts.Length));
        _chartsShown = charts.Length;

        var browse = linked ? Shell.Match.TheirBrowse : null;
        movie.Publish("preview.kind", text(browse?.Kind));
        movie.Publish("preview.title", text(browse?.Title));
        movie.Publish("preview.subtitle", text(browse?.Subtitle));
        movie.Publish("preview.levels", text(browse?.Levels));
        movie.Publish("preview.path", text(browse?.Path));
    }
}
