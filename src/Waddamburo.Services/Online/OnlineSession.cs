using System.Text.Json;

namespace Waddamburo.Services.Online;

/// <summary>What one player tells the other through the room channel to set up the link.</summary>
public sealed record PeerOffer(byte[] Token, IReadOnlyList<PeerCandidate> Candidates)
{
    private const int TokenLength = 8;

    /// <summary>Reads an offer from the other player; null when it doesn't add up. Unknown or broken candidates are skipped.</summary>
    public static PeerOffer? Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String
            || !data.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array)
            return null;
        var bytes = new byte[TokenLength + 1];
        if (!Convert.TryFromBase64String(token.GetString()!, bytes, out var length) || length != TokenLength)
            return null;
        List<PeerCandidate> parsed = [];
        foreach (var candidate in candidates.EnumerateArray().Take(32))
            if (candidate.ValueKind == JsonValueKind.String && PeerCandidate.Parse(candidate.GetString()!) is { } valid)
                parsed.Add(valid);
        return new PeerOffer(bytes[..TokenLength], parsed);
    }

    public void Write(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteString("token", Convert.ToBase64String(Token));
        writer.WriteStartArray("candidates");
        foreach (var candidate in Candidates)
            writer.WriteStringValue(candidate.ToString());
        writer.WriteEndArray();
    }
}

/// <summary>
/// Being in a room, and connecting to the other player: gathers this side's addresses, joins the room's channel, and swaps
/// offers there. Whoever finds the other already in the room speaks first, and the other answers, so it doesn't matter who
/// arrives when. After that the link needs neither the channel nor the server, though the room is kept alive until left.
/// </summary>
/// <remarks>ponytail: one link per session, so once the other player leaves the room is over; a new guest would need a new link.</remarks>
public sealed class OnlineSession(HttpClient http, bool insecure = false) : IAsyncDisposable
{
    private const string OfferEvent = "client-peer-offer";
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

    private readonly RoomClient _rooms = new(http);
    private readonly NoticeClient _notices = new(http);
    private readonly CancellationTokenSource _stop = new();
    private RealtimeConnection? _realtime;
    private Task? _keepingAlive;
    private IReadOnlyList<PeerCandidate> _candidates = [];
    private bool _strangers;
    private int _offered;
    private int _connected;
    private string? _selfId;
    private string? _partnerId;

    public OnlineRoom? Room { get; private set; }

    public PeerLink Link { get; } = new();

    /// <summary>The players' messages to each other (a song picked, ready, go).</summary>
    public RoomMessages Messages { get; } = new();

    /// <summary>A song one player sends the other, who lacks it.</summary>
    public SongTransfer Transfer { get; } = new();

    /// <summary>
    /// A song being played together: this player's hits go out through the relay, the other player's come in to the
    /// feed. Set for a song, cleared after it (null meanwhile: their hits aren't expected).
    /// </summary>
    public (HitRelay Relay, RemoteLaneFeed Feed)? Song { get; set; }

    /// <summary>Through the relay, hits go this often rather than every tick: each packet still carries every unconfirmed hit
    /// with its own time, so fewer packets lose nothing, they just queue less on the relay's TCP stream.</summary>
    public static readonly TimeSpan RelayedHitInterval = TimeSpan.FromMilliseconds(50);

    private long _hitsSent;

    /// <summary>Sends what's due over the link: the messages not yet confirmed, and the song's hits. Each game tick.</summary>
    public void Pump()
    {
        foreach (var packet in Messages.Due())
            Link.Send(packet);
        foreach (var packet in Transfer.Due())
            Link.Send(packet);
        if (Song is { } song && (Link.State != PeerLinkState.Relayed
            || System.Diagnostics.Stopwatch.GetElapsedTime(_hitsSent) >= RelayedHitInterval))
        {
            _hitsSent = System.Diagnostics.Stopwatch.GetTimestamp();
            Link.Send(song.Relay.Build());
        }
    }

    // What the other player sends: a message, or (in a song) their hits.
    private void received(byte[] packet)
    {
        if (Messages.Read(packet, out var reply) || Transfer.Read(packet, out reply))
        {
            if (reply is not null)
                Link.Send(reply);
            return;
        }
        if (Song is { } song)
            song.Relay.Read(packet, song.Feed);
    }

    /// <summary>This player opened the room (or is waiting in quick play) rather than joining it.</summary>
    public bool IsHost { get; private set; }

    /// <summary>Joining was refused for the password.</summary>
    public bool WrongPassword { get; private set; }

    /// <summary>The room no longer exists: the host left, or it ran out.</summary>
    public bool RoomGone { get; private set; }

    /// <summary>Offer this player's own network's addresses even to strangers (testing two games on one machine).</summary>
    public bool ShareLanWithStrangers { get; init; }

    /// <summary>
    /// Connect through the relay alone, never directly: this game gathers and sends none of its addresses and tries none of
    /// the other player's, so neither learns the other's IP address (privacy; also testing the relay on one machine).
    /// </summary>
    public bool RelayOnly { get; init; }

    /// <summary>The other player in the room, as their name board and Don-chan show them (null: nobody yet, or they left).</summary>
    public Waddamburo.Game.Scores.ScoreProfile? Partner { get; private set; }

    /// <summary>Where this side can be reached, once started.</summary>
    public IReadOnlyList<PeerCandidate> Candidates => _candidates;

    /// <summary>Opens a room hosted by this player.</summary>
    public async Task<bool> HostAsync(string? name = null, bool isPublic = true, string? password = null, CancellationToken cancellationToken = default)
    {
        Room = await _rooms.CreateAsync(name, isPublic, password, cancellationToken).ConfigureAwait(false);
        IsHost = true;
        await connectAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Joins a room; false when that can't be done. <paramref name="listed"/>: found in the public list, so its host is a stranger.</summary>
    public async Task<bool> JoinAsync(string code, string? password = null, bool listed = false, CancellationToken cancellationToken = default)
    {
        var result = await retryAsync(() => _rooms.JoinAsync(code, password, cancellationToken), cancellationToken).ConfigureAwait(false);
        WrongPassword = result.WrongPassword;
        Room = result.Room;
        _strangers = listed;
        if (Room is null)
            return false;
        await connectAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Takes the waiting player's room, or waits for the next one in a new room.</summary>
    public async Task<bool> QuickPlayAsync(CancellationToken cancellationToken = default)
    {
        Room = await _rooms.QuickPlayAsync(cancellationToken).ConfigureAwait(false);
        // Whoever was waiting hosts: the server says which.
        IsHost = Room.IsHost;
        _strangers = true;
        await connectAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>The loopback port a local room's host listens on (<see cref="LocalAsync"/>).</summary>
    public const int LocalSignalPort = 47613;

    private bool _local;

    /// <summary>
    /// A room on this machine alone, for development: no server, no account. The first game listens on loopback
    /// <see cref="LocalSignalPort"/> and hosts; the next one joins it. The two swap their link offer and profile over
    /// that TCP connection (a JSON line each), then the link is the usual one, over loopback. One guest per room.
    /// </summary>
    public async Task<bool> LocalAsync(Waddamburo.Game.Scores.ScoreProfile self, bool host, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(self);
        _local = true;
        IsHost = host;
        Link.Received += received;
        _ = await Link.GatherAsync([], cancellationToken).ConfigureAwait(false);
        // Loopback addresses don't survive PeerCandidate.Parse: the port goes on its own (swapAsync).
        var offer = new PeerOffer(Link.LocalToken.ToArray(), []);
        if (host)
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, LocalSignalPort);
            try
            {
                listener.Start(1);
            }
            catch (System.Net.Sockets.SocketException)
            {
                listener.Dispose();
                log($"a local room is already open on port {LocalSignalPort}.");
                return false;
            }
            Room = new OnlineRoom("LOCAL", "") { Name = "Local room", IsHost = true };
            log($"local room open on 127.0.0.1:{LocalSignalPort}, waiting for a guest.");
            _keepingAlive = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                    await swapAsync(client, self, offer, _stop.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException or IOException or System.Net.Sockets.SocketException)
                {
                    // Left before anyone came, or the guest went mid-handshake.
                }
                finally
                {
                    listener.Dispose();
                }
            }, CancellationToken.None);
            return true;
        }
        using var guest = new System.Net.Sockets.TcpClient();
        try
        {
            await guest.ConnectAsync(System.Net.IPAddress.Loopback, LocalSignalPort, cancellationToken).ConfigureAwait(false);
        }
        catch (System.Net.Sockets.SocketException)
        {
            log($"no local room on port {LocalSignalPort}.");
            return false;
        }
        Room = new OnlineRoom("LOCAL", "") { Name = "Local room" };
        await swapAsync(guest, self, offer, cancellationToken).ConfigureAwait(false);
        return Partner is not null;
    }

    // One JSON line each way: this side's offer and profile, then the other's; then the link connects.
    private async Task swapAsync(System.Net.Sockets.TcpClient client, Waddamburo.Game.Scores.ScoreProfile self, PeerOffer offer,
        CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("offer");
            writer.WriteStartObject();
            offer.Write(writer);
            writer.WriteEndObject();
            writer.WriteNumber("port", Link.LocalPort);
            writer.WritePropertyName("profile");
            JsonSerializer.Serialize(writer, self with { Token = null }, ScoreJson.Default.ScoreProfile);
            writer.WriteEndObject();
        }
        buffer.WriteByte((byte)'\n');
        await stream.WriteAsync(buffer.ToArray(), cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, leaveOpen: true);
        if (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is not { Length: <= 16384 } line)
            return;
        using var document = JsonDocument.Parse(line);
        if (!document.RootElement.TryGetProperty("offer", out var offerData) || PeerOffer.Parse(offerData) is not { } theirs
            || !document.RootElement.TryGetProperty("profile", out var profileData)
            || profileData.Deserialize(ScoreJson.Default.ScoreProfile) is not { } partner
            || !document.RootElement.TryGetProperty("port", out var portData) || !portData.TryGetInt32(out var port) || port is <= 0 or > 65535)
            return;
        Partner = partner with { Token = null };
        log($"{Partner.DisplayName} is in the local room; connecting.");
        // Loopback only: the link goes to this machine, whatever else they say.
        Link.Connect(theirs.Token, [new PeerCandidate(PeerCandidateKind.Host, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port))]);
    }

    /// <summary>The host changes the room: what's null stays as it is; an empty password removes it.</summary>
    public async Task UpdateAsync(string? name = null, bool? isPublic = null, string? password = null, CancellationToken cancellationToken = default)
    {
        if (_local)
            return;
        if (Room is { } room)
            Room = await _rooms.UpdateAsync(room.Code, name, isPublic, password, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The other player said they're leaving: they're gone at once, and a guest's room with them.</summary>
    public void PartnerLeft()
    {
        (Partner, _partnerId) = (null, null);
        // A local room takes one guest: it ends with them.
        if (!IsHost || _local)
            RoomGone = true;
        log("the other player left the room.");
    }

    /// <summary>Leaves the room: a host's closes. The other player is told straight away over the link.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Link.State is PeerLinkState.Direct or PeerLinkState.Relayed)
        {
            // Sent a few times rather than confirmed: nothing waits for an answer now. The room going, the link going
            // quiet and the channel's presence still tell them if this is lost.
            Messages.Send(static writer => writer.WriteString("kind", "bye"));
            for (var attempt = 0; attempt < 3; attempt++)
                foreach (var packet in Messages.Due(force: true))
                    Link.Send(packet);
            // The relay sends from its own queue: a moment for it to go out.
            await Task.Delay(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_keepingAlive is { } keepingAlive)
            await keepingAlive.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
        if (_realtime is { } realtime)
            await realtime.DisposeAsync().ConfigureAwait(false);
        if (Room is { } room && !_local)
        {
            log($"leaving room {room.Code}.");
            try
            {
                await _rooms.LeaveAsync(room.Code).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                Console.Error.WriteLine($"Warning ONLINE: room not left ({exception.Message}); it runs out by itself.");
            }
        }
        await Link.DisposeAsync().ConfigureAwait(false);
    }

    private static void log(string message) => Console.WriteLine($"Online: {message}");

    // A request that can be made again (reading, joining): a timeout or a dropped connection is tried twice more, a
    // second and two apart, before it counts; a flaky connection otherwise lost the room on one slow answer.
    private static async Task<T> retryAsync<T>(Func<Task<T>> request, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await request().ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < 3 && exception is HttpRequestException or TaskCanceledException
                && !cancellationToken.IsCancellationRequested)
            {
                Console.Error.WriteLine($"Warning ONLINE: {exception.Message}; trying again.");
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task connectAsync(CancellationToken cancellationToken)
    {
        var room = Room!;
        log($"in room {room.Code}{(room.IsQuick ? " (quick play)" : "")} as {(IsHost ? "host" : "guest")}.");
        Link.Received += received;
        _keepingAlive = Task.Run(() => keepAliveAsync(room.Code, _stop.Token), CancellationToken.None);
        var (servers, relay) = await retryAsync(() => _rooms.IceServersAsync(room.Code, cancellationToken), cancellationToken).ConfigureAwait(false);
        Link.Relay = relay?.Address;
        if (RelayOnly && relay is null)
            throw new InvalidOperationException("The server has no relay, and this game connects through the relay only.");
        _candidates = RelayOnly ? [] : await Link.GatherAsync(servers, cancellationToken).ConfigureAwait(false);
        if (await retryAsync(() => _notices.RealtimeAsync(cancellationToken), cancellationToken).ConfigureAwait(false) is not { } url)
            throw new InvalidOperationException("The server has no realtime connection.");
        var realtime = new RealtimeConnection(url, insecure)
        {
            Authorize = async (socketId, channel, token) =>
            {
                // Who this player is on the channel, so the member who isn't is the partner.
                var authorization = await _notices.AuthorizeChannelAsync(socketId, channel, token).ConfigureAwait(false);
                if (authorization?.ChannelData is { } data)
                    _selfId = PresenceMember.UserIdOf(data);
                return authorization;
            },
        };
        realtime.PresenceSynced += (_, members) =>
        {
            foreach (var member in members)
                meet(member);
            if (members.Count > 1)
                sendOffer();
        };
        realtime.MemberAdded += (_, member) =>
        {
            meet(member);
            sendOffer();
        };
        realtime.MemberRemoved += (_, id) =>
        {
            if (id != _partnerId)
                return;
            (Partner, _partnerId) = (null, null);
            log("the other player left the channel.");
        };
        realtime.Whispered += (_, name, _, data) =>
        {
            if (name != OfferEvent || PeerOffer.Parse(data) is not { } offer)
                return;
            // The answer to a player who arrived first, and whose offer we hadn't answered.
            sendOffer();
            if (Interlocked.Exchange(ref _connected, 1) == 0)
            {
                log($"connecting to the other player ({offer.Candidates.Count} addresses).");
                Link.Connect(offer.Token, RelayOnly ? [] : offer.Candidates);
            }
        };
        realtime.Subscribe(room.Channel);
        realtime.Start();
        _realtime = realtime;
    }

    // The member who isn't this player; what they show comes signed by the server, but a token never travels this way.
    private void meet(PresenceMember member)
    {
        if (member.Id == _selfId || member.Info.ValueKind != System.Text.Json.JsonValueKind.Object)
            return;
        try
        {
            if (System.Text.Json.JsonSerializer.Deserialize(member.Info, ScoreJson.Default.ScoreProfile) is { } profile)
            {
                (Partner, _partnerId) = (profile with { Token = null }, member.Id);
                log($"{profile.DisplayName} is in the room.");
            }
        }
        catch (System.Text.Json.JsonException exception)
        {
            Console.Error.WriteLine($"Warning ONLINE: the other player's profile wasn't read ({exception.Message}).");
        }
    }

    private async Task keepAliveAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(KeepAliveInterval, cancellationToken).ConfigureAwait(false);
                try
                {
                    if (!await _rooms.KeepAliveAsync(code, cancellationToken).ConfigureAwait(false))
                    {
                        RoomGone = true;
                        return;
                    }
                }
                // The server being away (or a request timing out: TaskCanceledException, which the outer catch took for
                // leaving, so one timeout stopped the keep-alives and the room ran out) doesn't end a game already connected.
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                    && !cancellationToken.IsCancellationRequested)
                {
                    Console.Error.WriteLine($"Warning ONLINE: room keep-alive failed ({exception.Message}); trying again.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Left.
        }
    }

    // Someone met through the list or quick play is a stranger: they get no addresses from this player's own network.
    // Two players on one LAN then connect through their router. Decided now: a host may have changed the room.
    private void sendOffer()
    {
        if (Interlocked.Exchange(ref _offered, 1) != 0 || _realtime is not { } realtime || Room is not { } room)
            return;
        var strangers = (_strangers || IsHost && room.IsPublic) && !ShareLanWithStrangers;
        var offer = new PeerOffer(Link.LocalToken.ToArray(), strangers ? [.. _candidates.Where(static candidate => candidate.Kind != PeerCandidateKind.Host)] : _candidates);
        _ = realtime.WhisperAsync(room.Channel, OfferEvent, offer.Write);
    }
}
