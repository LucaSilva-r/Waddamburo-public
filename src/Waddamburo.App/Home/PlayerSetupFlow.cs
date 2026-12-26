using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Waddamburo.Game.Scores;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Home;

/// <summary>A device login waiting for approval: its code, the approval page, and whether a browser opened on it.</summary>
internal sealed record PendingSignIn(string Code, Uri Url, DateTime Deadline, bool BrowserOpened);

internal enum SetupChoiceKind { Guest, Account, Friend, AddAccount }

/// <summary>One column's current choice (an account's avatar once it has downloaded).</summary>
internal sealed record SetupChoice(SetupChoiceKind Kind, string Label, long Baid = 0, RgbaTextSurface? Avatar = null,
    bool IsDefault = false)
{
    /// <summary>The Don-chan look on the stand (an account's or a visitor's; null: the default Don).</summary>
    public Waddamburo.Game.Scores.DonLook? Look { get; init; }

    /// <summary>The account's or visitor's profile (its title goes on the stand's name board); null: none.</summary>
    public ScoreProfile? Profile { get; init; }

    /// <summary>Whether a Don stands for this choice (the options show as text instead).</summary>
    public bool HasDon => Kind is SetupChoiceKind.Guest or SetupChoiceKind.Account
        || Kind == SetupChoiceKind.Friend && Baid != 0;
}

/// <summary>What a column shows: its choice, whether it is locked in, and a code or message while pairing.</summary>
internal sealed record SetupColumn(SetupChoice Choice, bool Ready, string? Code, int? Seconds, string? Message)
{
    /// <summary>Where the code is entered, with the code filled in, for the QR code on the stand.</summary>
    public string? QrUrl { get; init; }

    /// <summary>Nobody at this drum yet: not the starter's, never hit (its choice is only what a hit would pick).</summary>
    public bool Waiting { get; init; }
}

/// <summary>
/// Home mode's "who's playing?" screen (like a console's player select), before the entry: each drum
/// picks, in its own column, Not playing / Guest / a stored account / Friend (a visitor pairs with the
/// 6-digit code and plays under a 12-hour token kept in memory) / Add account (an in-game login with a
/// code entered on the website). Rims choose, a centre hit locks the choice in (a rim hit unlocks it);
/// once a drum locks in, the entry starts with it and any other drum showing a Don already joined.
/// </summary>
internal sealed class PlayerSetupFlow : IDisposable
{
    private static readonly TimeSpan PairingPoll = TimeSpan.FromSeconds(2);
    private readonly AccountBook _book;
    private readonly Uri? _server;
    private readonly Func<string, ScoreClient?> _clientFor;
    private readonly string _avatarDirectory;
    private readonly ConcurrentQueue<Action> _onGameThread = new();
    private readonly Dictionary<string, RgbaTextSurface?> _avatars = [];
    private readonly HttpClient? _anonymous;
    private readonly Side[] _sides = [new(), new()];
    private CancellationTokenSource? _work;
    private int _workSide = -1;

    /// <summary>Whether the drums may pick yet (the shell enables it once the entry's intro has played).</summary>
    public bool InputEnabled { get; set; }

    private sealed class Side
    {
        // The chosen item by identity, not position: the list changes when the other drum takes an account.
        public SetupChoiceKind Kind;
        public long Baid;
        public bool Ready;
        public bool Touched; // this drum picked something (an untouched idle drum never plays)
        public int Idle; // ticks since its last hit
        public ScoreProfile? Visitor; // a friend's profile (Friend) once paired
        public string? Code;
        public string? QrUrl; // the page the code is entered on, code filled in (scanned from the stand)
        public DateTime CodeDeadline;
        public string? Message;
    }

    public PlayerSetupFlow(AccountBook book, Uri? server, bool insecure, Func<string, ScoreClient?> clientFor, string avatarDirectory)
    {
        _book = book;
        _server = server;
        _clientFor = clientFor;
        _avatarDirectory = avatarDirectory;
        _anonymous = server is null ? null : ScoreClient.CreateHttp(server, insecure);
    }

    public bool IsOpen { get; private set; }

    /// <summary>The drum whose code (Join with code, Sign in) is under way; -1 for none.</summary>
    public int WorkSide => _workSide;

    /// <summary>A Sign in waiting for the website's approval (the sign-in overlay shows it); null otherwise.</summary>
    public PendingSignIn? SignIn { get; private set; }

    /// <summary>The sign-in overlay's Cancel: stops waiting for the approval.</summary>
    public void CancelSignIn() => cancelWork();

    /// <summary>The players chosen (null: the setup is still open or was left).</summary>
    public event Action<ScoreProfile?[], bool[]>? Confirmed;

    /// <summary>A drum tried to lock in the account the other stand shows (the card error sound).</summary>
    public event Action? Refused;

    /// <summary>A rim or centre accepted by the setup, including a pointer press.</summary>
    public event Action<int, bool>? Hit;

    /// <summary>Escape: back to the title.</summary>
    public event Action? Cancelled;

    /// <summary>
    /// Opens with the drum that started on the default account (or Guest); the other drum waits on Join
    /// with code (Guest offline) and plays only if it locks something in before the start.
    /// </summary>
    public void Open(int starter) => Open(starter, touched: true);

    /// <summary>
    /// As <see cref="Open(int)"/>; <paramref name="touched"/> false: the starter's column only shows the default account,
    /// it plays only once its drum chooses (Waddamburo opens the setup before any drum is hit).
    /// </summary>
    public void Open(int starter, bool touched)
    {
        IsOpen = true;
        InputEnabled = false;
        foreach (var side in _sides)
            reset(side, idleChoice);
        if (_book.Default is { } first)
            select(_sides[starter], SetupChoiceKind.Account, first.Baid);
        else
            select(_sides[starter], SetupChoiceKind.Guest);
        _sides[starter].Touched = touched;
        _starter = starter;
        loadAvatars();
    }

    /// <summary>
    /// Reopens from the entry with its players preselected (a guest on Guest, a visitor on Friend);
    /// <paramref name="ready"/>: the drum locked in already, for the other one to choose.
    /// </summary>
    public void Reopen(IReadOnlyList<ScoreProfile?> profiles, IReadOnlyCollection<int> joined, int ready = -1)
    {
        IsOpen = true;
        _starter = -1;
        InputEnabled = false;
        foreach (var side in _sides)
            reset(side, idleChoice);
        foreach (var index in joined)
        {
            var profile = profiles[index];
            _sides[index].Touched = true;
            _sides[index].Ready = index == ready;
            if (profile is null)
                select(_sides[index], SetupChoiceKind.Guest);
            else if (_book.Accounts.All(account => account.Baid != profile.Baid))
            {
                _sides[index].Visitor = profile;
                select(_sides[index], SetupChoiceKind.Friend);
            }
            else
                select(_sides[index], SetupChoiceKind.Account, profile.Baid);
        }
        loadAvatars();
    }

    private void loadAvatars()
    {
        foreach (var account in _book.Accounts)
            if (account.Avatar is { } url && !_avatars.ContainsKey(url))
                loadAvatar(url);
    }

    public void Close()
    {
        cancelWork();
        IsOpen = false;
    }

    /// <summary>The arrows and the mouse wheel drive the right column (first_controller = 2p).</summary>
    public bool ArrowsRight { get; set; }

    /// <summary>What each column shows now.</summary>
    public SetupColumn[] Columns() => [column(0), column(1)];

    /// <summary>What the drums choose from, in order.</summary>
    public IReadOnlyList<SetupChoice> Choices => choices();

    /// <summary>Which of <see cref="Choices"/> a column shows.</summary>
    public int Position(int index) => position(index, choices());

    /// <summary>
    /// A free drum's first hit only sits down (it picks nothing yet), and the start waits for everybody seated to lock
    /// in, unless they have not hit for <see cref="IdleTicks"/>.
    /// </summary>
    public bool SeatFirst { get; set; }

    /// <summary>15 seconds: a drum hit by accident does not hold the other player forever.</summary>
    public const int IdleTicks = 900;

    private int _starter = -1; // the drum Open started on (its column shows its default account before any hit)

    /// <summary>Per tick while open, with that tick's key presses.</summary>
    public void Tick(SdlKeyboardSnapshot keys)
    {
        while (_onGameThread.TryDequeue(out var action))
            action();
        if (!IsOpen)
            return;
        if (keys.IsDown(SdlKeyboardKey.Escape))
        {
            Close();
            Cancelled?.Invoke();
            return;
        }
        // Nothing is picked before the screen has finished appearing (the entry's intro), so the hit that
        // opened it, or a few more, cannot lock a drum in or start.
        if (!InputEnabled)
            return;
        // Left drum: D/K rims, F/J centres; right drum: Z/V rims, X/C centres. The arrows (a controller's D-pad) and
        // the mouse wheel go to the left column, or the right one (ArrowsRight).
        bool up = keys.IsDown(SdlKeyboardKey.Left) || keys.IsDown(SdlKeyboardKey.WheelUp),
            down = keys.IsDown(SdlKeyboardKey.Right) || keys.IsDown(SdlKeyboardKey.WheelDown);
        foreach (var side in _sides)
            side.Idle++;
        input(0, keys.IsDown(SdlKeyboardKey.D) || !ArrowsRight && up, keys.IsDown(SdlKeyboardKey.K) || !ArrowsRight && down,
            keys.IsDown(SdlKeyboardKey.F) || keys.IsDown(SdlKeyboardKey.J));
        input(1, keys.IsDown(SdlKeyboardKey.Z) || ArrowsRight && up, keys.IsDown(SdlKeyboardKey.V) || ArrowsRight && down,
            keys.IsDown(SdlKeyboardKey.X) || keys.IsDown(SdlKeyboardKey.C));
        // S: the left column's account joins by itself from now on (toggle); Delete forgets it.
        if (current(0) is { Kind: SetupChoiceKind.Account } highlighted && !_sides[0].Ready)
        {
            if (keys.IsDown(SdlKeyboardKey.S))
                _book.SetDefault(_book.DefaultBaid == highlighted.Baid ? null : highlighted.Baid);
            else if (keys.IsDown(SdlKeyboardKey.Delete))
                _book.Remove(highlighted.Baid);
        }
        tryStart();
    }

    /// <summary>The pointer on a side's seat: a rim ("left", "right") or the centre ("don"), as the drum's hit.</summary>
    public void Press(int side, string part)
    {
        if (!IsOpen || !InputEnabled)
            return;
        input(side, part == "left", part == "right", part == "don");
        tryStart();
    }

    public void Dispose()
    {
        cancelWork();
        _anonymous?.Dispose();
    }

    private void input(int index, bool left, bool right, bool centre)
    {
        var side = _sides[index];
        if (left || right || centre)
            side.Idle = 0;
        if (SeatFirst && (left || right || centre) && !side.Touched && index != _starter)
        {
            side.Touched = true;
            Hit?.Invoke(index, centre);
            return;
        }
        if (left || right)
        {
            Hit?.Invoke(index, false);
            side.Touched = true;
            if (side.Ready)
            {
                side.Ready = false; // a rim hit unlocks
            }
            else
            {
                if (_workSide == index)
                    cancelWork();
                var choices = this.choices();
                var next = (position(index, choices) + (right ? 1 : choices.Count - 1)) % choices.Count;
                select(side, choices[next].Kind, choices[next].Baid);
                side.Message = null;
                side.Visitor = null;
            }
            return;
        }
        if (!centre || side.Ready || _workSide == index)
            return;
        // Both drums may browse the same account, but only one may play it.
        if (sameAccount())
        {
            Refused?.Invoke();
            return;
        }
        Hit?.Invoke(index, true);
        switch (current(index).Kind)
        {
            case SetupChoiceKind.Guest:
                side.Ready = true;
                break;
            case SetupChoiceKind.Account:
            case SetupChoiceKind.Friend when side.Visitor is not null:
                side.Ready = true;
                break;
            case SetupChoiceKind.Friend:
                startFriend(index);
                break;
            case SetupChoiceKind.AddAccount:
                startDeviceLogin(index);
                break;
        }
    }

    private void tryStart()
    {
        // Once a drum locks in, every drum with a Don on its stand plays too (the other player need not
        // confirm); options (Join with code, Sign in) stay out, and one mid-code holds the start.
        var playing = Enumerable.Range(0, 2).Select(playsIfStarted).ToArray();
        if (!_sides.Any(static side => side.Ready) || _sides.Any(static side => !side.Ready && side.Code is not null)
            || playing.All(static value => value) && sameAccount()
            || SeatFirst && _sides.Any(static side => side.Touched && !side.Ready && side.Idle < IdleTicks))
            return;
        var profiles = new ScoreProfile?[2];
        for (var index = 0; index < 2; index++)
            profiles[index] = !playing[index] ? null : current(index) switch
            {
                { Kind: SetupChoiceKind.Account } choice => _book.Accounts.FirstOrDefault(account => account.Baid == choice.Baid)?.Profile,
                { Kind: SetupChoiceKind.Friend } => _sides[index].Visitor,
                _ => null,
            };
        Close();
        Confirmed?.Invoke(profiles, playing);
    }

    private bool playsIfStarted(int index) => _sides[index].Ready || _sides[index].Touched && current(index).HasDon;

    // Both stands show the same account (or a visitor who is also a stored account).
    private bool sameAccount() => current(0) is { HasDon: true, Baid: not 0 } left && left.Baid == current(1).Baid;

    // Guest, the stored accounts, Join with code (a friend), Sign in (add an account).
    private List<SetupChoice> choices()
    {
        var online = _server is not null;
        return
        [
            new(SetupChoiceKind.Guest, Strings.T("setup.guest")),
            .. _book.Accounts.Select(account => new SetupChoice(SetupChoiceKind.Account,
                account.Profile.DisplayName, account.Baid, account.Avatar is { } url ? _avatars.GetValueOrDefault(url) : null,
                account.Baid == _book.DefaultBaid) { Look = account.Look, Profile = account.Profile }),
            .. online ? [new SetupChoice(SetupChoiceKind.Friend, Strings.T("setup.join_with_code")), new(SetupChoiceKind.AddAccount, Strings.T("setup.sign_in"))]
                : Array.Empty<SetupChoice>(),
        ];
    }

    private static void select(Side side, SetupChoiceKind kind, long baid = 0)
    {
        side.Kind = kind;
        side.Baid = kind == SetupChoiceKind.Account ? baid : 0;
    }

    // Where the side's choice is in its list; an account the other drum took falls back to Guest.
    private int position(int index, List<SetupChoice> choices)
    {
        var side = _sides[index];
        var found = choices.FindIndex(choice => choice.Kind == side.Kind && choice.Baid == side.Baid);
        if (found >= 0)
            return found;
        select(side, SetupChoiceKind.Guest);
        return choices.FindIndex(static choice => choice.Kind == SetupChoiceKind.Guest);
    }

    private SetupChoice current(int index)
    {
        var choices = this.choices();
        var side = _sides[index];
        var choice = choices[position(index, choices)];
        return choice.Kind == SetupChoiceKind.Friend && side.Visitor is { } visitor
            ? choice with { Label = visitor.DisplayName, Baid = visitor.Baid, Look = visitor.Look, Profile = visitor,
                Avatar = visitor.Avatar is { } url ? _avatars.GetValueOrDefault(url) : null }
            : choice;
    }

    private SetupColumn column(int index)
    {
        var side = _sides[index];
        int? seconds = side.Code is null ? null
            : Math.Max(0, (int)Math.Ceiling((side.CodeDeadline - DateTime.UtcNow).TotalSeconds));
        var message = !side.Ready && sameAccount() ? Strings.T("setup.already_chosen") : side.Message;
        return new SetupColumn(current(index), side.Ready, side.Code, seconds, message)
        {
            QrUrl = side.Code is null ? null : side.QrUrl,
            Waiting = index != _starter && !side.Touched && !side.Ready,
        };
    }

    /// <summary>A drum nobody picked for yet starts on Guest, not Join with code (Waddamburo's: a DON there just plays).</summary>
    public bool IdleOnGuest { get; set; }

    // A drum nobody picked for yet: Join with code (Guest when there is no server, or IdleOnGuest).
    private SetupChoiceKind idleChoice => _server is null || IdleOnGuest ? SetupChoiceKind.Guest : SetupChoiceKind.Friend;

    private static void reset(Side side, SetupChoiceKind choice)
    {
        select(side, choice);
        side.Ready = false;
        side.Touched = false;
        side.Idle = 0;
        side.Visitor = null;
        side.Code = null;
        side.Message = null;
    }

    private void cancelWork()
    {
        SignIn = null;
        _work?.Cancel();
        _work = null;
        if (_workSide >= 0)
            _sides[_workSide].Code = null;
        _workSide = -1;
    }

    private CancellationTokenSource? beginWork(int index)
    {
        if (_workSide >= 0 && _workSide != index)
        {
            _sides[index].Message = Strings.T("setup.wait_for_code");
            return null;
        }
        cancelWork();
        _workSide = index;
        _sides[index].Message = Strings.T("setup.connecting");
        return _work = new CancellationTokenSource();
    }

    private void finishWork(CancellationTokenSource work, int index, string? message)
    {
        if (work.IsCancellationRequested)
            return;
        _work = null;
        _workSide = -1;
        SignIn = null;
        _sides[index].Code = null;
        _sides[index].Message = message;
    }

    // Add account: a code for the website; the approved account is stored and locks this column in.
    private void startDeviceLogin(int index)
    {
        if (_anonymous is null || beginWork(index) is not { } work)
            return;
        var client = new ScoreClient(_anonymous);
        _ = Task.Run(async () =>
        {
            try
            {
                var login = await client.StartDeviceLoginAsync($"Waddamburo on {Environment.MachineName}", work.Token);
                post(() =>
                {
                    if (work.IsCancellationRequested)
                        return;
                    // The approval page opens in the browser (the website's login first if needed); the sign-in
                    // overlay shows the code and where to enter it for another device, and reopens the browser.
                    var url = new Uri($"{login.VerificationUrl}?code={login.UserCode}");
                    _sides[index].Message = null;
                    SignIn = new PendingSignIn(login.UserCode, url, DateTime.UtcNow.AddSeconds(login.ExpiresIn), SdlApplication.OpenUrl(url));
                });
                while (!work.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, login.Interval)), work.Token);
                    if (await client.PollDeviceLoginAsync(login.DeviceCode, work.Token) is { } account)
                    {
                        post(() =>
                        {
                            if (work.IsCancellationRequested)
                                return;
                            finishWork(work, index, null);
                            _book.Add(account);
                            if (account.Avatar is { } url)
                                loadAvatar(url);
                            select(_sides[index], SetupChoiceKind.Account, account.Baid);
                            // Selected, not locked in: the player confirms with the drum like any choice.
                        });
                        return;
                    }
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException)
            {
                post(() => finishWork(work, index, Strings.T("setup.login_failed", exception.Message)));
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    // Friend: the visitor pairs with the 6-digit code; a stored account's token asks the server for it.
    private void startFriend(int index)
    {
        var owner = _book.Default ?? (_book.Accounts is [var first, ..] ? first : null);
        if (owner is null || _clientFor(owner.Token) is not { } ownerClient)
        {
            _sides[index].Message = Strings.T("setup.friends_need_account");
            return;
        }
        if (beginWork(index) is not { } work)
            return;
        var pairing = new FriendPairingClient(ownerClient.Http);
        _ = Task.Run(async () =>
        {
            try
            {
                while (!work.IsCancellationRequested)
                {
                    var state = await pairing.PollAsync(accepting: true, work.Token);
                    post(() =>
                    {
                        if (work.IsCancellationRequested)
                            return;
                        switch (state)
                        {
                            case PairingState.Active active:
                                _sides[index].Code = active.Code;
                                // The friend scans it and confirms on their own account's Play page.
                                _sides[index].QrUrl = $"{_server}waddamburo/play?code={active.Code}"; // ponytail: the site's default scope
                                _sides[index].CodeDeadline = DateTime.UtcNow + active.ExpiresIn;
                                _sides[index].Message = Strings.T("setup.friend_scan");
                                break;
                            case PairingState.Visitor visitor:
                                finishWork(work, index, null);
                                _sides[index].Visitor = visitor.Profile; // selected; the drum confirms it
                                if (visitor.Profile.Avatar is { } url)
                                    loadAvatar(url);
                                break;
                            case PairingState.Rejected:
                                finishWork(work, index, Strings.T("setup.no_account"));
                                break;
                        }
                    });
                    if (state is PairingState.Visitor or PairingState.Rejected)
                    {
                        await pairing.PollAsync(accepting: false, CancellationToken.None); // acknowledge
                        return;
                    }
                    await Task.Delay(PairingPoll, work.Token);
                }
            }
            catch (HttpRequestException exception)
            {
                post(() => finishWork(work, index, Strings.T("setup.pairing_failed", exception.Message)));
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    // Avatars (the website's custom Don-chan PNGs), cached on disk by URL.
    private void loadAvatar(string url)
    {
        if (_anonymous is null || _avatars.ContainsKey(url))
            return;
        _avatars[url] = null;
        var file = Path.Combine(_avatarDirectory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16] + ".png");
        _ = Task.Run(async () =>
        {
            try
            {
                if (!File.Exists(file))
                {
                    var bytes = await _anonymous.GetByteArrayAsync(url);
                    Directory.CreateDirectory(_avatarDirectory);
                    await File.WriteAllBytesAsync(file, bytes);
                }
                var image = SdlPng.Decode(await File.ReadAllBytesAsync(file));
                post(() => _avatars[url] = image);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException)
            {
                Console.Error.WriteLine($"Warning ACCOUNT: avatar not loaded ({exception.Message}).");
            }
        });
    }

    private void post(Action action) => _onGameThread.Enqueue(action);
}
