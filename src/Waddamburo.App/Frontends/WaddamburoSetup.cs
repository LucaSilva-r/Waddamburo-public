using Waddamburo.App.Home;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Waddamburo's "who's playing?" at home: each drum chooses on its own (PlayerSetupFlow, the home player setup's model:
/// Guest, the stored accounts, Join with code for a friend, Sign in to add a TaikOnline account). The engine reads the
/// drums; our entry movie shows each drum's choice from seat.* (per drum) and its avatar in the "seat&lt;drum&gt;/avatar"
/// fill. Confirmed players join the entry; from Song Select (a second player's join) the songs come back after.
/// </summary>
internal sealed class WaddamburoSetup : IDisposable
{
    private readonly GameShell shell;
    private readonly PlayerSetupFlow _flow;
    private int _shownTicks;
    private const int IntroTicks = 30; // the hit that opened it, and a few more, pick nothing
    private bool _toSongs;
    private ScoreProfile?[]? _before;   // the players before a Song Select join (Escape keeps them)
    private int[]? _beforeJoined;

    public WaddamburoSetup(GameShell shell, AccountBook book, string? scoresPath)
    {
        this.shell = shell;
        _flow = new PlayerSetupFlow(book, Online.UpdateGate.Server(shell.Arcade), shell.Arcade.ServerInsecure, shell.Sync.ClientFor,
            Path.Combine(Path.GetDirectoryName(scoresPath) ?? ".", "avatars"));
        _flow.IdleOnGuest = true;
        _flow.Confirmed += confirmed;
        _flow.Refused += () => shell.Sounds?.Play("player.refused");
        _flow.Cancelled += cancelled;
    }

    public bool IsOpen => _flow.IsOpen;

    /// <inheritdoc cref="PlayerSetupFlow.SeatFirst"/>
    public bool SeatFirst { get => _flow.SeatFirst; init => _flow.SeatFirst = value; }

    public SetupColumn[] Columns() => _flow.Columns();

    public IReadOnlyList<SetupChoice> Choices => _flow.Choices;

    /// <summary>The sign-in under way (its code is not a column's) and its drum.</summary>
    public (PendingSignIn SignIn, int Side)? SignIn => _flow.SignIn is { } pending ? (pending, _flow.WorkSide) : null;

    /// <summary>After the choice: the mode dial (a new session), or straight back to the songs (a join from Song Select).</summary>
    public string Next => _toSongs ? "songs" : "modes";

    /// <summary>A new session: <paramref name="starter"/> starts on the default account (or Guest).</summary>
    public void Open(int starter)
    {
        _toSongs = false;
        _shownTicks = 0;
        _flow.Open(starter, touched: false); // nobody has hit a drum yet: only a drum that chooses plays
    }

    /// <summary>Back to the title: nobody is chosen.</summary>
    public void Close() => _flow.Close();

    /// <summary>
    /// A drum joins later (on the modes, or from Song Select: <paramref name="toSongs"/>): the setup again with the players
    /// in and that drum choosing; then the modes, or the songs.
    /// </summary>
    public void Rejoin(int joining, bool toSongs)
    {
        remember(toSongs);
        // The joining drum starts on Guest, touched: it plays unless it chooses otherwise.
        _flow.Reopen(_before!, [.. _beforeJoined!, joining], ready: SeatFirst ? 1 - joining : -1);
    }

    /// <summary>Back from the modes: the players in choose again.</summary>
    public void Reopen()
    {
        remember(toSongs: false);
        _flow.Reopen(_before!, _beforeJoined!);
    }

    private void remember(bool toSongs)
    {
        _toSongs = toSongs;
        _shownTicks = 0;
        _before = [.. TaikoGuest.Profiles];
        _beforeJoined = [.. shell.Players.JoinedSides];
    }

    /// <summary>One tick: the flow takes the drums while it is up (true: the keys are spent).</summary>
    public bool Tick(Waddamburo.Platform.Sdl.SdlKeyboardSnapshot keys)
    {
        if (!_flow.IsOpen)
            return false;
        if (shell.Active.Id == FlowScenes.Entry && !shell.Overlay.IsShown)
            _shownTicks++;
        _flow.InputEnabled = _shownTicks >= IntroTicks;
        _flow.Tick(keys);
        return true;
    }

    /// <summary>
    /// seat.press(drum, part): the pointer on a seat, as that drum's hit (part "left" or "right": a rim, "don": the
    /// centre). Null when taken, else why not.
    /// </summary>
    public string? Press(IReadOnlyList<LumenHostValue> arguments) => PressSeat(_flow, arguments);

    internal static string? PressSeat(PlayerSetupFlow flow, IReadOnlyList<LumenHostValue> arguments)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Number } drum, { Kind: LumenHostValueKind.Text } part]
            || drum.AsNumber() is not (1 or 2) || part.AsString() is not ("left" or "right" or "don"))
            return "seat.press takes a drum (1 or 2) and left, right or don";
        if (flow.IsOpen)
            flow.Press((int)drum.AsNumber() - 1, part.AsString());
        return null;
    }

    /// <summary>Tells our entry movie each drum's choice (seat.*, per drum) and the chosen accounts' avatars.</summary>
    public void Feed(LumenPlayer movie) => FeedSeats(movie, _flow, Next, shell);

    internal static void FeedSeats(LumenPlayer movie, PlayerSetupFlow flow, string next, GameShell shell)
    {
        movie.Publish("seat.open", LumenHostValue.FromBoolean(flow.IsOpen));
        movie.Publish("seat.next", LumenHostValue.FromString(next));
        if (!flow.IsOpen)
            return;
        var choices = flow.Choices;
        movie.Publish("seat.picks", LumenHostValue.FromNumber(choices.Count));
        for (var index = 0; index < choices.Count; index++)
            movie.PublishItem("seat.picks.kind", index, LumenHostValue.FromString(kind(choices[index])));
        var columns = flow.Columns();
        var signIn = flow.SignIn;
        static LumenHostValue text(string? value) => value is null ? LumenHostValue.Undefined : LumenHostValue.FromString(value);
        for (var side = 0; side < 2; side++)
        {
            var column = columns[side];
            var drum = side + 1;
            var signing = signIn is not null && flow.WorkSide == side;
            movie.Publish("seat.pick", LumenHostValue.FromNumber(flow.Position(side)), drum);
            movie.Publish("seat.choice", LumenHostValue.FromString(kind(column.Choice)), drum);
            movie.Publish("seat.label", LumenHostValue.FromString(column.Choice.Label), drum);
            movie.Publish("seat.ready", LumenHostValue.FromBoolean(column.Ready), drum);
            movie.Publish("seat.waiting", LumenHostValue.FromBoolean(column.Waiting), drum);
            var code = signing ? $"{signIn!.Code[..3]}-{signIn.Code[3..]}" : column.Code;
            movie.Publish("seat.code", text(code), drum);
            movie.Publish("seat.codeSeconds", signing ? LumenHostValue.FromNumber(Math.Max(0, (int)(signIn!.Deadline - DateTime.UtcNow).TotalSeconds))
                : column.Seconds is { } seconds ? LumenHostValue.FromNumber(seconds) : LumenHostValue.Undefined, drum);
            movie.Publish("seat.codeUrl", text(signing ? $"{signIn!.Url.Host}{signIn.Url.AbsolutePath}" : column.QrUrl), drum);
            movie.Publish("seat.message", text(column.Message), drum);
            if (shell.AvatarOf(column.Choice.Profile) is { } avatar)
                movie.SetNativeFill($"seat{drum}/avatar", avatar);
            movie.Publish("seat.avatar", LumenHostValue.FromBoolean(shell.AvatarOf(column.Choice.Profile) is not null), drum);
        }
    }

    private static string kind(SetupChoice choice) => choice.Kind switch
    {
        SetupChoiceKind.Account => "account",
        SetupChoiceKind.Friend => choice.Baid != 0 ? "friend" : "code",
        SetupChoiceKind.AddAccount => "signIn",
        _ => "guest",
    };

    // The players chosen: their profiles first, then they join the entry on screen (the movie goes on from there).
    private void confirmed(ScoreProfile?[] profiles, bool[] playing)
    {
        shell.Players.Reset();
        shell.Credit.SongsPlayed = _toSongs ? shell.Credit.SongsPlayed : 0;
        for (var side = 0; side < 2; side++)
        {
            if (!playing[side])
            {
                shell.Hosts.Entry?.Session?.Leave(side); // in before, and no longer
                continue;
            }
            TaikoGuest.Profiles[side] = profiles[side];
            if (profiles[side] is { } profile)
            {
                shell.Sync.RefreshBests(profile);
                shell.FetchShop(side, profile);
                shell.RefreshPlayer(side);
            }
            // A drum the entry already has (it joined before, the other drum joins now) is put back among the players
            // as it is; a new one joins the entry (which tells the players).
            if (shell.Hosts.Entry?.Session is { } session && !session.IsJoined(side))
                Flow.EntryFlow.join(session, side);
            else
                shell.Players.Join(side);
        }
        Console.WriteLine($"Who's playing: 1P {describe(0)}, 2P {describe(1)}.");
        string describe(int side) => !playing[side] ? "not playing" : profiles[side] is { } profile ? $"{profile.Name} (baid {profile.Baid})" : "guest";
    }

    // Escape: a new session plays as a guest on the left drum; a Song Select join is called off (the songs come back).
    private void cancelled()
    {
        if (_toSongs && _before is { } before && _beforeJoined is { } joined)
        {
            confirmed(before, [joined.Contains(0), joined.Contains(1)]);
            return;
        }
        confirmed([null, null], [true, false]);
    }

    public void Dispose() => _flow.Dispose();
}
