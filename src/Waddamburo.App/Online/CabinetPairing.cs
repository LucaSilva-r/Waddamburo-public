using System.Security.Cryptography;
using System.Text;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Scores;

namespace Waddamburo.App.Online;

/// <summary>
/// Cabinet login without a card reader: while the attract loop runs, polls TaikOnline's pairing
/// every 2 s and shows the code on the pill; a card sent from the website waits (with the player's
/// name on the pill) for the next credit, which then saves under that profile.
/// </summary>
internal sealed class CabinetPairing : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    // ponytail: a paired card waits this long for its credit; a real reader would hold it until removed.
    private static readonly TimeSpan CardLifetime = TimeSpan.FromSeconds(90);
    private readonly PairingClient _client;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sync = new();
    private volatile bool _accepting;
    private bool _open;
    private string? _code;
    private string? _linking;
    private DateTime _linkingSince;
    // A card just linked: the success screen's name, until its deadline.
    private string? _linked;
    private DateTime _linkedDeadline;
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromSeconds(60), LinkedShown = TimeSpan.FromSeconds(3);
    private DateTime _codeDeadline;
    private ScoreProfile? _card;
    private DateTime _cardDeadline;
    private string? _lastError;

    public CabinetPairing(HttpClient http)
    {
        _client = new PairingClient(http, CabinetId);
        _ = Task.Run(loop);
    }

    /// <summary>8 hex digits, stable per machine (the server keys sessions and rate limits by it).</summary>
    public static string CabinetId { get; } =
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName)))[..8];

    /// <summary>Set by the game every tick: the attract loop is running, a card may arrive.</summary>
    public bool Accepting
    {
        set => _accepting = value;
    }

    /// <summary>Set by the game every tick: the entry runs (cards log in, no card link starts or shows).</summary>
    public bool InEntry
    {
        set => _inEntry = value;
    }

    /// <summary>The operator's switches (service menu): a pairing code shows; players may link cards through it.</summary>
    public (bool Code, bool Links) Allowed
    {
        set => _allowed = value;
    }

    private volatile bool _inEntry;
    private (bool Code, bool Links) _allowed = (true, true);

    /// <summary>A card was read but not accepted (unknown card, or the lookup failed): shown once as the red band.</summary>
    public bool TakeCardFailure()
    {
        lock (_sync)
        {
            var failed = _cardFailed;
            _cardFailed = false;
            return failed;
        }
    }

    private bool _cardFailed;

    /// <summary>The paired card for a credit that is starting (null: a guest).</summary>
    public ScoreProfile? TakeCard()
    {
        lock (_sync)
        {
            var card = DateTime.UtcNow < _cardDeadline ? _card : null;
            _card = null;
            return card;
        }
    }

    /// <summary>What a cabinet shows now: the paired player waiting for the credit, else the player linking a card
    /// (tap it now; Seconds: the link's left), else the code to pair with and its seconds left. Linked: the name of a
    /// card linked a moment ago (its success screen, over whatever else shows).</summary>
    public (bool Accepting, string? Player, string? Code, int Seconds, string? Linking, string? Linked) Shown()
    {
        lock (_sync)
        {
            var now = DateTime.UtcNow;
            var linked = now < _linkedDeadline ? _linked : null;
            if (_card is { } card && now < _cardDeadline)
                return (_accepting, card.DisplayName.Length > 0 ? card.DisplayName : $"#{card.Baid}", null, 0, null, linked);
            if (_accepting && !_inEntry && _allowed.Links && _linking is { } linking)
                return (true, null, null, Math.Max(0, (int)Math.Ceiling((_linkingSince + LinkLifetime - now).TotalSeconds)), linking, linked);
            if (_accepting && _allowed.Code && _code is { } code && now < _codeDeadline)
                return (true, null, $"{code[..3]}-{code[3..]}", (int)Math.Ceiling((_codeDeadline - now).TotalSeconds), null, linked);
            return (_accepting, null, null, 0, null, linked);
        }
    }

    public void UpdatePill(PairingPill pill)
    {
        var (_, player, code, seconds, linking, _) = Shown();
        if (player is not null)
            pill.Show(player, null);
        else if (linking is not null)
            pill.Show($"Tap a card: {linking}", null);
        else if (code is not null)
            pill.Show(code, seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        else
            pill.Hide();
    }

    public void Dispose() => _stop.Cancel();

    /// <summary>For the card reader's thread (blocking, 5 s at most): the MIFARE key of old Banapassports, or null.</summary>
    public byte[]? MifareKey() => wait(_client.MifareKeyAsync);

    /// <summary>For the card reader's thread (blocking, 5 s at most): an old Banapassport's block 1 to its access code,
    /// or null (not one, or the server is unreachable).</summary>
    public string? MifareCode(byte[] block) => wait(token => _client.MifareCodeAsync(block, token));

    private T? wait<T>(Func<CancellationToken, Task<T?>> call) where T : class
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return call(timeout.Token).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"Warning CARD READER: the server did not answer ({exception.Message}).");
            return null;
        }
    }

    private volatile bool _looking;

    /// <summary>An inserted card is being looked up on TaikOnline.</summary>
    public bool Looking => _looking;

    /// <summary>A card would be taken now (the attract or the entry runs, none is waiting).</summary>
    public bool TakesCards
    {
        get
        {
            lock (_sync)
                return _accepting && (_card is null || DateTime.UtcNow >= _cardDeadline);
        }
    }

    /// <summary>
    /// A card shortcut's button (card_1p / card_2p): the card is read as if paired from the website, while cards are
    /// taken (the attract, the entry) and none is waiting. False when it isn't taken now.
    /// </summary>
    public bool Insert(string accessCode)
    {
        if (!TakesCards)
            return false;
        _looking = true;
        _ = Task.Run(() => read(accessCode));
        return true;
    }

    // A card's access code looked up on TaikOnline: its player waits for the next credit, or the red band shows.
    private async Task read(string accessCode)
    {
        try
        {
            await lookUp(accessCode).ConfigureAwait(false);
        }
        finally
        {
            _looking = false;
        }
    }

    private async Task lookUp(string accessCode)
    {
        ScoreProfile? profile = null;
        var linked = false;
        try
        {
            // Diagnostic: WADDAMBURO_REJECT_CARDS=1 treats every card as unregistered (the red band).
            if (!DiagnosticSwitches.RejectCards && System.Text.RegularExpressions.Regex.IsMatch(accessCode, @"\A[0-9]{20}\z")
                && await _client.ResolveCardAsync(accessCode, _stop.Token).ConfigureAwait(false) is { } resolved)
                (profile, linked) = resolved;
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine($"Warning PAIRING: the card could not be looked up ({exception.Message}).");
        }
        catch (TaskCanceledException)
        {
            return;
        }
        Console.WriteLine(profile is null ? "Pairing: the card was rejected (no TaikOnline player)."
            : $"Pairing: {profile.Name} (baid {profile.Baid}) is ready for the next credit.");
        lock (_sync)
        {
            _code = _linking = null;
            if (linked && profile is not null)
                (_linked, _linkedDeadline) = (profile.DisplayName.Length > 0 ? profile.DisplayName : $"#{profile.Baid}", DateTime.UtcNow + LinkedShown);
            _card = profile;
            _cardFailed = profile is null;
            _cardDeadline = DateTime.UtcNow + CardLifetime;
        }
    }

    private async Task loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                bool accepting;
                lock (_sync)
                    accepting = _accepting && _allowed.Code && (_card is null || DateTime.UtcNow >= _cardDeadline);
                if (accepting || _open)
                    await poll(accepting).ConfigureAwait(false);
                _lastError = null;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                if (_lastError != exception.Message)
                    Console.Error.WriteLine($"Warning PAIRING: {_lastError = exception.Message}");
                lock (_sync)
                    _code = _linking = null;
            }
            try
            {
                await Task.Delay(PollInterval, _stop.Token).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    private async Task poll(bool accepting)
    {
        var state = await _client.PollAsync(accepting, _inEntry, _allowed.Links, _stop.Token).ConfigureAwait(false);
        _open = accepting && state is not PairingState.Closed;
        switch (state)
        {
            case PairingState.Active active:
                lock (_sync)
                {
                    _linking = null;
                    _code = active.Code;
                    _codeDeadline = DateTime.UtcNow + active.ExpiresIn;
                }
                break;
            case PairingState.Claimed claimed:
                await read(claimed.AccessCode).ConfigureAwait(false);
                break;
            case PairingState.Linking linking:
                lock (_sync)
                {
                    _code = null;
                    if (_linking is null)
                        _linkingSince = DateTime.UtcNow;
                    _linking = linking.Name;
                }
                break;
            default:
                lock (_sync)
                    _code = _linking = null;
                break;
        }
    }
}
