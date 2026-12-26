using System.Diagnostics;
using Waddamburo.App.Home;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Platform.Sdl;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Online;

/// <summary>The lobby's page: what it is showing, whoever draws it.</summary>
internal enum LobbyPage { Warning, Share, Home, Rooms, Prompt, Searching, Room }

/// <summary>What a lobby prompt types.</summary>
internal enum LobbyPrompt { None, RoomName, NewPassword, JoinPassword, Code }

/// <summary>
/// The online lobby's state and actions, drawn by whoever shows it (Green's <see cref="RoomOverlay"/> over Song Select,
/// or a skin's lobby screen): the first time's warning and the share question, Quick Play, hosting, joining by code and
/// the public rooms (refreshed while shown), a text prompt for a room's name, password or code, and the room itself.
/// For testing, WADDAMBURO_ONLINE_SERVER and WADDAMBURO_ONLINE_TOKEN play online on another server or account, leaving the
/// player's settings and logins alone, WADDAMBURO_ONLINE_LAN=1 shares LAN addresses with strangers, for two games on
/// one machine, and WADDAMBURO_ONLINE_RELAY_ONLY=1 connects through the relay alone.
/// </summary>
internal sealed class OnlineLobby(GameShell shell) : IDisposable
{
    public const int CodeLength = 6, TextLength = 32;
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(5);

    private OnlineSession? _session;
    private Task<bool>? _start;
    private bool _quickPlay;
    private string? _joining;
    private bool _joiningListed;
    private IReadOnlyList<ListedRoom> _rooms = [];
    private Task<IReadOnlyList<ListedRoom>>? _listing;
    private long _listedAt;
    private OverlayTextField _field = new();

    /// <summary>The room the player is in, once they're in it.</summary>
    public OnlineSession? Session => _start is { IsCompletedSuccessfully: true, Result: true } ? _session : null;

    /// <summary>The room being had or had (joining, searching, in it); null out of one.</summary>
    public OnlineSession? Current => _session;

    /// <summary>A room is being had or is had (joining, searching, in it).</summary>
    public bool InRoom => _session is not null;

    /// <summary>Whether this player can play online: alone at home, with an account, and a server to meet on.</summary>
    public bool Available => shell.Arcade.Home && shell.Players.JoinedSides.Count == 1
        && (DiagnosticSwitches.OnlineLocal || server() is not null && token() is not null);

    /// <summary>The first time: playing online shows the player's IP address. Asked until accepted (see <see cref="Arm"/>).</summary>
    public bool Warning { get; private set; }

    /// <summary>Why a room could not be had, or is gone, while <see cref="ShowsProblems"/>.</summary>
    public string? Problem { get; private set; }
    /// <summary>The page says so itself (lobby.problem) rather than a notice.</summary>
    public bool ShowsProblems { get; set; }
    /// <summary>The public rooms are being asked for.</summary>
    public bool Refreshing => _listing is { IsCompleted: false };
    public void DismissProblem() => Problem = null;

    /// <summary>The first time a song of the player's is sent: whether they may share it (the answer is called).</summary>
    public Action<bool>? Share { get; private set; }

    /// <summary>The public rooms' page is up (out of a room).</summary>
    public bool Browsing { get; private set; }

    public LobbyPrompt Prompt { get; private set; }

    /// <summary>The player is typing: the keyboard's letters and Backspace aren't shortcuts now.</summary>
    public bool Typing => Prompt != LobbyPrompt.None;

    /// <summary>What the prompt holds so far, a password as stars (null without a prompt): a skin draws its own field.</summary>
    public string? Typed => !Typing ? null : Prompt is LobbyPrompt.NewPassword or LobbyPrompt.JoinPassword
        ? new string('*', _field.Text.Length) : _field.Text;

    public IReadOnlyList<ListedRoom> Rooms => _rooms;

    public bool QuickPlaying => _quickPlay;

    public LobbyPage Page => Warning ? Share is null ? LobbyPage.Warning : LobbyPage.Share
        : Typing ? LobbyPage.Prompt : Under;

    /// <summary>The page a prompt is typed over (the page itself while none is up).</summary>
    public LobbyPage Under => _session is null ? Browsing ? LobbyPage.Rooms : LobbyPage.Home
        : _quickPlay && !PartnerConnected ? LobbyPage.Searching
        : LobbyPage.Room;

    public bool PartnerConnected => _session is { Partner: not null, Link.State: PeerLinkState.Direct or PeerLinkState.Relayed };

    /// <summary>The lobby is shown: the first time's warning comes first, the public rooms are fetched afresh.</summary>
    public void Arm()
    {
        Problem = null;
        Warning = !shell.Arcade.OnlineWarningAccepted;
        Browsing = false;
        _listedAt = 0;
    }

    /// <summary>The other player went (they left, the link dropped, or the room closed): this player is alone again.</summary>
    public event Action? Alone;

    private bool _hadPartner;

    /// <summary>Each tick: a room that went is left; the public rooms kept fresh while <paramref name="shown"/>.</summary>
    public void Tick(bool shown)
    {
        watchRoom();
        var partner = PartnerConnected;
        if (_hadPartner && !partner)
            Alone?.Invoke();
        _hadPartner = partner;
        if (shown && Browsing && !Typing)
            refreshRooms();
    }

    // Actions.

    public void QuickPlay()
    {
        _quickPlay = true;
        // Local: join the local room if one is open, else open it.
        if (DiagnosticSwitches.OnlineLocal)
            begin(async session => await session.LocalAsync(self(), host: false).ConfigureAwait(false)
                || await retryAsHost(session).ConfigureAwait(false));
        else
            begin(session => session.QuickPlayAsync());
    }

    public void Host()
    {
        if (DiagnosticSwitches.OnlineLocal)
            begin(session => session.LocalAsync(self(), host: true));
        else
            ask(LobbyPrompt.RoomName);
    }

    public void JoinByCode()
    {
        if (DiagnosticSwitches.OnlineLocal)
        {
            begin(session => session.LocalAsync(self(), host: false));
            return;
        }
        (_joining, _joiningListed) = (null, false);
        ask(LobbyPrompt.Code);
    }

    // A local quick play found no room: this game hosts one, in a fresh session (the failed join's link is spent).
    private Task<bool> retryAsHost(OnlineSession failed)
    {
        _ = failed.DisposeAsync().AsTask();
        _quickPlay = false;
        var session = newSession();
        _session = session;
        return session.LocalAsync(self(), host: true);
    }

    // This player as the other game sees them (local rooms): their profile, else a guest named by WADDAMBURO_NAME or the process.
    /// <summary>This player as the other one sees them (their profile, or a named guest).</summary>
    public ScoreProfile Me => self();

    private ScoreProfile self()
    {
        var side = shell.Players.JoinedSides.Count > 0 ? shell.Players.JoinedSides.Min : 0;
        var profile = TaikoGuest.Profiles[side] ?? ScoreProfile.LocalGuest;
        return profile.DisplayName.Length > 0 ? profile
            : profile with { Name = DiagnosticSwitches.Name is { Length: > 0 } name ? name : $"Player {Environment.ProcessId % 1000}" };
    }

    public void Browse(bool on)
    {
        Browsing = on;
        _listedAt = 0;
    }

    public void Join(ListedRoom room)
    {
        (_joining, _joiningListed) = (room.Code, true);
        if (room.HasPassword)
            ask(LobbyPrompt.JoinPassword);
        else
            join(null);
    }

    public void TogglePublic()
    {
        if (_session is { Room: { } current } session && session.IsHost)
            _ = change(session.UpdateAsync(isPublic: !current.IsPublic));
    }

    public void SetPassword()
    {
        if (_session is { IsHost: true })
            ask(LobbyPrompt.NewPassword);
    }

    /// <summary>The first time's warning (true: accepted, kept in config.cfg) or the share question.</summary>
    public void Answer(bool yes)
    {
        if (Share is { } answer)
        {
            (Share, Warning) = (null, false);
            if (yes)
                save(shell.Arcade with { ShareWarningAccepted = true });
            answer(yes);
            return;
        }
        if (!Warning)
            return;
        // ponytail: a refusal leaves the warning up; whoever draws it closes the lobby.
        if (yes)
        {
            Warning = false;
            save(shell.Arcade with { OnlineWarningAccepted = true });
        }
    }

    /// <summary>Online songs go through the relay only (no IP address shared); the next room uses it.</summary>
    public bool RelayOnly => shell.Arcade.OnlineRelayOnly;

    /// <summary>
    /// How online songs connect (kept in config.cfg): <paramref name="direct"/> straight between the games, else through the
    /// relay only. Answering the warning with it accepts the warning; a room already open keeps its connection.
    /// </summary>
    public void Connect(bool direct)
    {
        var accept = Warning && Share is null;
        if (accept)
            Warning = false;
        save(shell.Arcade with { OnlineRelayOnly = !direct, OnlineWarningAccepted = shell.Arcade.OnlineWarningAccepted || accept });
    }

    /// <summary>
    /// The other player lacks the host's custom song: the first time, the host confirms they may share it (kept in
    /// config.cfg); after that it goes at once. <paramref name="answer"/> says whether it may be sent. Returns whether the
    /// question is now up (whoever draws the lobby shows it).
    /// </summary>
    public bool AskShare(Action<bool> answer)
    {
        if (shell.Arcade.ShareWarningAccepted)
        {
            answer(true);
            return false;
        }
        CancelPrompt();
        (Share, Warning) = (answer, true);
        return true;
    }

    /// <summary>Leaves any room, without waiting on the network.</summary>
    public void Leave()
    {
        CancelPrompt();
        if (_session is { } session)
            _ = leaveAsync(session, _start);
        _session = null;
        _start = null;
        _quickPlay = false;
        _listedAt = 0;
    }

    public void Dispose()
    {
        CancelPrompt();
        // The room goes now rather than when it runs out; a dead line doesn't hold up closing.
        if (_session is { } session)
            leaveAsync(session, _start).Wait(TimeSpan.FromSeconds(1));
        _session = null;
    }

    // The prompt.

    /// <summary>The prompt's line (what's typed, with its cursor) and hint.</summary>
    public (string Line, string Hint) PromptText() => Prompt switch
    {
        LobbyPrompt.RoomName => (T("online.type_name", _field.Shown(typing: true, blink: false)), T("online.name_hint")),
        LobbyPrompt.NewPassword => (T("online.type_password", _field.Shown(typing: true, new string('*', _field.Text.Length), blink: false)), T("online.password_hint")),
        LobbyPrompt.JoinPassword => (T("online.type_password", _field.Shown(typing: true, new string('*', _field.Text.Length), blink: false)), T("online.type_hint")),
        LobbyPrompt.Code => (T("online.type_code", _field.Text.PadRight(CodeLength, '_')), T("online.type_hint")),
        _ => ("", ""),
    };

    /// <summary>The prompt's Cancel is chosen instead of OK (Enter then cancels).</summary>
    public bool CancelChosen { get; private set; }

    /// <summary>Typing into the prompt: Up, Down or Tab choose OK or Cancel (letters type, Left/Right move the caret),
    /// Enter answers the chosen one (OK: a code once whole), Escape cancels.</summary>
    public void Type(SdlKeyboardSnapshot keys, bool escape)
    {
        _field.Edit(shell.Application.TakeTypedText(), keys);
        if (!escape && _field.OpenSystemKeyboard(shell.Application, "", keys))
            return;
        if (keys.IsDown(SdlKeyboardKey.Up) || keys.IsDown(SdlKeyboardKey.Down) || keys.IsDown(SdlKeyboardKey.Tab))
            CancelChosen = !CancelChosen;
        if (escape || keys.IsDown(SdlKeyboardKey.Enter) && CancelChosen)
            CancelPrompt();
        else if (keys.IsDown(SdlKeyboardKey.Enter))
            Submit();
    }

    public void CancelPrompt()
    {
        if (Prompt != LobbyPrompt.None)
            shell.Application.StopTextInput();
        Prompt = LobbyPrompt.None;
    }

    public void Submit()
    {
        var (prompt, typed) = (Prompt, _field.Text);
        if (prompt == LobbyPrompt.Code && typed.Length != CodeLength)
            return;
        CancelPrompt();
        switch (prompt)
        {
            case LobbyPrompt.RoomName:
                begin(session => session.HostAsync(typed.Trim().Length == 0 ? null : typed.Trim()));
                break;
            case LobbyPrompt.NewPassword when _session is { } session:
                _ = change(session.UpdateAsync(password: typed));
                break;
            case LobbyPrompt.Code:
                _joining = typed;
                join(null);
                break;
            case LobbyPrompt.JoinPassword:
                join(typed);
                break;
        }
    }

    private void ask(LobbyPrompt prompt)
    {
        (Prompt, CancelChosen) = (prompt, false);
        // A room code: letters and digits, upper-cased.
        _field = prompt == LobbyPrompt.Code
            ? new OverlayTextField(CodeLength, static letter => char.IsAsciiLetterOrDigit(letter) ? char.ToUpperInvariant(letter) : null)
            : new OverlayTextField(TextLength);
        shell.Application.TakeTypedText();
        shell.Application.StartTextInput();
    }

    // Status.

    /// <summary>What the lobby says under its title: a hint out of a room, else how the room is doing.</summary>
    public string Status() => _session is null
        ? Browsing && _rooms.Count == 0 ? T("online.no_rooms") : T("online.lobby_hint")
        : Banner() ?? T("online.starting");

    /// <summary>How the room is doing, for the banner; null out of a room.</summary>
    public string? Banner()
    {
        if (_session is not { Room: not null } session || _start is { IsCompleted: true } done && !(done.IsCompletedSuccessfully && done.Result))
            return null;
        if (session.Link.State is PeerLinkState.Direct or PeerLinkState.Relayed && shell.Match.Status is { } status)
            return status;
        // The other player left, the link not closed yet: waiting for the next one.
        if (session.Link.State is PeerLinkState.Direct or PeerLinkState.Relayed && session.Partner is null)
            return session.IsHost ? T("online.waiting_guest") : T("online.peer_left");
        return session.Link.State switch
        {
            PeerLinkState.Idle => _quickPlay ? T("online.searching") : session.IsHost ? T("online.waiting_guest") : T("online.waiting_host"),
            PeerLinkState.Connecting => T("online.connecting"),
            PeerLinkState.Direct or PeerLinkState.Relayed => T("online.connected", session.Link.RoundTrip?.TotalMilliseconds ?? 0),
            PeerLinkState.Failed => T("online.failed"),
            _ => T("online.peer_left"),
        };
    }

    // The room.

    private void join(string? password)
    {
        var (code, listed) = (_joining!, _joiningListed);
        begin(session => session.JoinAsync(code, password, listed));
    }

    private void begin(Func<OnlineSession, Task<bool>> start)
    {
        if (_session is { } previous)
            _ = leaveAsync(previous, _start);
        var session = newSession();
        _session = session;
        _start = Task.Run(() => start(session));
    }

    private OnlineSession newSession()
    {
        // Local rooms never reach a server: any address does for the unused client.
        if (DiagnosticSwitches.OnlineLocal)
            return new OnlineSession(new HttpClient { BaseAddress = new Uri("http://127.0.0.1/") });
        var insecure = insecureServer();
        return new OnlineSession(ScoreClient.CreateHttp(server()!, insecure, token()), insecure)
        {
            ShareLanWithStrangers = DiagnosticSwitches.OnlineLan,
            RelayOnly = DiagnosticSwitches.OnlineRelayOnly || shell.Arcade.OnlineRelayOnly,
        };
    }

    // A room setting changed: the room's page shows it once the server agrees.
    private async Task change(Task update)
    {
        try
        {
            await update.ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine($"Warning ONLINE: {exception.Message}");
            warn(T("online.no_server"));
        }
    }

    // A room that couldn't be had, or is gone: back to the lobby, saying why.
    private void watchRoom()
    {
        if (_session is not { } session || _start is not { IsCompleted: true } start)
            return;
        // A timed-out request cancels the task rather than faulting it: Result would throw.
        if (!start.IsCompletedSuccessfully)
            Console.Error.WriteLine($"Warning ONLINE: {start.Exception?.GetBaseException().Message ?? "request timed out"}");
        var problem = !start.IsCompletedSuccessfully ? T("online.no_server")
            : !start.Result ? session.WrongPassword ? T("online.wrong_password") : T("online.no_room")
            : session.RoomGone ? T("online.room_gone")
            : null;
        if (problem is null)
            return;
        if (ShowsProblems)
            Problem = problem;
        else
            warn(problem);
        Leave();
    }

    // The public rooms, fetched again every few seconds while shown; never waited on.
    private void refreshRooms()
    {
        if (_listing is { IsCompleted: true } done)
        {
            if (done.IsCompletedSuccessfully)
                _rooms = done.Result;
            _listing = null;
        }
        if (_session is not null || _listing is not null || _listedAt != 0 && Stopwatch.GetElapsedTime(_listedAt) < RefreshEvery
            || DiagnosticSwitches.OnlineLocal)
            return;
        _listedAt = Stopwatch.GetTimestamp();
        _listing = new RoomClient(ScoreClient.SharedHttp(server()!, insecureServer(), token())).ListAsync();
    }

    private void save(Waddamburo.Game.Flow.ArcadeSettings settings)
    {
        shell.Arcade = settings;
        if (shell.Options.ArcadePath is not { } path)
            return;
        try
        {
            Waddamburo.Game.Flow.ArcadeSettings.SaveMenuSettings(path, shell.Arcade);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error SETTINGS_SAVE: {exception.Message}");
        }
    }

    private void warn(string message) => shell.Sync.Notices.AddLocal(message, NoticeSeverity.Warning);

    private static string? serverOverride => DiagnosticSwitches.OnlineServer is { Length: > 0 } other ? other : null;

    private Uri? server() => serverOverride is { } other ? new Uri(other) : UpdateGate.Server(shell.Arcade);

    private bool insecureServer() => serverOverride is null && shell.Arcade.ServerInsecure;

    private string? token() => DiagnosticSwitches.OnlineToken is { Length: > 0 } other ? other
        : shell.Players.JoinedSides.Count == 1 ? TaikoGuest.Profiles[shell.Players.JoinedSides.Min]?.Token : null;

    private static async Task leaveAsync(OnlineSession session, Task<bool>? start)
    {
        if (start is not null)
        {
            try
            {
                await start.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                // It never got as far as a room to leave, or the room is left below all the same.
            }
        }
        await session.DisposeAsync().ConfigureAwait(false);
    }
}
