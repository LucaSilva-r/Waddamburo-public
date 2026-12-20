using System.Text.Json;
using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Online;

/// <summary>
/// A song played with the room's other player. Whoever's turn it is picks a song and course and waits (<see cref="MyTurn"/>:
/// the host's room setting, <see cref="Choice"/>, says whose); the other's Song Select comes to that song and they pick
/// their course; then both games load it with the other player's chart, options and the host's seed
/// on the second lane, wait for each other under the rainbow, and start together. Each player keeps their own lane's play, as any.
/// </summary>
internal sealed class OnlineMatch(GameShell shell)
{
    // Chart: the picked course's chart id, by which a guest finds their own copy of a custom song kept elsewhere. Proposed: the
    // chooser's song only (Green asks "Select this song?"), both players choosing their courses on it now.
    private sealed record Pick(SongKey Song, TaikoCourse Course, int Options, int Seed, string? Chart = null, bool Proposed = false);

    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(20);

    private Pick? _mine;
    private Pick? _theirs;
    private SongKey? _proposed; // the song this chooser asked the other player onto (their course select is up with ours)
    private bool _theirReady;
    private bool _partnerMissing;
    private bool _go;
    private long _readySince;
    private SongKey? _chooserSong; // this player plays their own copy of the chooser's song, under this key on the chooser's side
    private Pick? _awaiting; // receiving the chooser's song for this pick
    private Task<byte[]?>? _packing; // packing this player's song for the other
    private Task<SongPackage?>? _unpacking; // reading the song that arrived, off the game's thread
    private (SongKey Song, string Title)? _title; // the last song named on the banner (looked up once, not every frame)
    private bool _sending;
    private OnlineSession? _session; // the room the turns below are for
    private ScoreProfile? _partner; // the guest they're for
    private bool _guestsTurn; // taking turns: the guest picks next
    private bool _guestChooses; // as the host last said (a guest's copy)
    private bool? _sentTurn; // what the host last told the guest

    /// <summary>Who picks the songs in this room (the host's setting; Quick Play takes turns).</summary>
    public SongChoice Choice { get; set; }

    /// <summary>Connected, and this player picks the next song.</summary>
    public bool MyTurn => connected() is { } session && (session.IsHost ? !guestChooses : _guestChooses);

    /// <summary>
    /// Connected, and the other player is choosing: Song Select isn't this player's to browse (the lobby stays over it)
    /// until their song comes.
    /// </summary>
    public bool WaitingForTheirPick => connected() is not null && !MyTurn && !InSong && _theirs is null;

    private bool guestChooses => Choice == SongChoice.Guest || Choice == SongChoice.Turns && _guestsTurn;

    /// <summary>A song with the other player is loading or being played.</summary>
    public bool InSong { get; private set; }

    /// <summary>The other player's own result of the last song together, as their game counted it (null until it arrives;
    /// it may come during the results, so it stays until the next play starts).</summary>
    public TaikoPlayResult? PartnerResult { get; private set; }

    /// <summary>A play not with the other player starts: the last song together's result is not its.</summary>
    public void PlayedAlone() => PartnerResult = null;

    /// <summary>
    /// This player's notes are over: their result goes to the other player, whose results screen shows it as it is,
    /// rather than as their copy of this lane counted it.
    /// </summary>
    public void SendResult(TaikoPlayResult result)
    {
        if (connected() is not { } session)
            return;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "result");
            writer.WriteNumber("score", result.Score);
            writer.WriteNumber("great", result.Great);
            writer.WriteNumber("good", result.Good);
            writer.WriteNumber("miss", result.Miss);
            writer.WriteNumber("combo", result.MaxCombo);
            writer.WriteNumber("rolls", result.Rolls);
            writer.WriteNumber("gauge", result.GaugeSegments);
            writer.WriteBoolean("cleared", result.Cleared);
        });
    }

    /// <summary>The song's results, the other player's lane as their own game counted it when that has arrived.</summary>
    public IReadOnlyList<TaikoPlayResult> WithPartnerResult(IReadOnlyList<TaikoPlayResult> results)
    {
        var lane = shell.Gameplay.RemoteLaneIndex;
        if (PartnerResult is not { } partner || results.Count != 2 || (uint)lane >= 2)
            return results;
        var merged = results.ToArray();
        merged[lane] = merged[lane] with
        {
            Score = partner.Score, Great = partner.Great, Good = partner.Good, Miss = partner.Miss, MaxCombo = partner.MaxCombo,
            Rolls = partner.Rolls, GaugeSegments = partner.GaugeSegments, Cleared = partner.Cleared,
        };
        return merged;
    }

    /// <summary>What the banner says about the song being agreed on; null when there's nothing to say.</summary>
    public string? Status => connected() is not { } session ? null
        : _awaiting is not null ? T("online.receiving", name(session), percent(session.Transfer.ReceiveProgress))
        : _packing is not null || _sending ? T("online.sending", name(session), percent(session.Transfer.SendProgress))
        // Both picked, the song not loading yet: already waiting, so the banner doesn't drop back to the round trip for a moment.
        : InSong && !_go || !InSong && _mine is not null && _theirs is { Proposed: false } ? T("online.waiting_ready")
        : _mine is not null ? T("online.waiting_pick", name(session)) + (shell.OnlineMode.EscapeCancelsWait ? " " + T("online.esc_cancel") : "")
        : _mine is null && _theirs is { } theirs && !MyTurn ? T("online.partner_picked", name(session), title(theirs.Song))
        : _mine is null && MyTurn ? T("online.you_pick")
        : _mine is null && _theirs is null ? T("online.host_choosing", name(session))
        : null;

    /// <summary>What the picker's Song Select cursor is on, as the other player's lobby shows it (live).</summary>
    internal sealed record Browse(string Kind, string Title, string? Subtitle, string? Levels, string? Path);

    // The cursor goes to the other player once it has rested this long (not while it scrolls).
    private static readonly TimeSpan PreviewSettle = TimeSpan.FromMilliseconds(250);
    private Browse? _previewSent, _previewDue;
    private long _previewDueSince;
    private (object? Rows, int Cursor) _browsed = (null, -1);

    /// <summary>The other player's Song Select cursor while they pick; null when they aren't browsing.</summary>
    public Browse? TheirBrowse { get; private set; }

    /// <summary>
    /// This player's Song Select cursor, each tick while it shows (null off Song Select): goes to the other player once it
    /// has settled for <see cref="PreviewSettle"/>.
    /// </summary>
    public void Browsing(Waddamburo.Game.Library.LibraryRows? rows)
    {
        // The same cursor as last tick: nothing to work out again.
        if (rows is not null && _browsed == (rows, rows.Cursor) && _previewDue is not null && MyTurn && _mine is null)
            return;
        _browsed = (rows, rows?.Cursor ?? -1);
        Browse? now = null;
        if (rows?.Selected is { } node && connected() is not null && MyTurn && _mine is null)
            now = new Browse(node.Kind switch
            {
                Waddamburo.Game.Library.LibraryNodeKind.Song => "song",
                Waddamburo.Game.Library.LibraryNodeKind.Course => "course",
                _ => "folder",
            }, clip(node.Title)!, clip(node.Subtitle ?? node.Artist), node.Levels is { } levels ? Waddamburo.Game.Library.LibraryRows.Levels(levels) : null,
                clip(rows.Path(rows.Cursor)));
        due(now);
    }

    private void due(Browse? now)
    {
        if (now == _previewDue)
            return;
        _previewDue = now;
        _previewDueSince = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private static string? clip(string? text) => text is { Length: > 200 } ? text[..200] : text;

    private void sendPreview(OnlineSession session)
    {
        if (_previewDue == _previewSent || System.Diagnostics.Stopwatch.GetElapsedTime(_previewDueSince) < PreviewSettle)
            return;
        var browse = _previewSent = _previewDue;
        // A room message is at most 1 kB and Japanese text escapes to 6 bytes a character: the optional fields go
        // first, then the title is cut, so a long name never throws into the tick.
        Browse?[] tries = browse is null ? [null]
            : [browse, browse with { Path = null }, browse with { Path = null, Subtitle = null },
                browse with { Path = null, Subtitle = null, Title = browse.Title.Length > 40 ? browse.Title[..40] : browse.Title }];
        foreach (var attempt in tries)
        {
            try
            {
                session.Messages.Send(writer => writePreview(writer, attempt));
                return;
            }
            catch (ArgumentException)
            {
            }
        }
    }

    private static void writePreview(Utf8JsonWriter writer, Browse? browse)
    {
        writer.WriteString("kind", "preview");
        if (browse is null)
            return;
        writer.WriteString("node", browse.Kind);
        writer.WriteString("title", browse.Title);
        if (browse.Subtitle is { } subtitle) writer.WriteString("subtitle", subtitle);
        if (browse.Levels is { } levels) writer.WriteString("levels", levels);
        if (browse.Path is { } path) writer.WriteString("path", path);
    }

    // Their cursor: text only, each field capped (they could send anything).
    private static Browse? browse(JsonElement message)
    {
        string? field(string name) => message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? clip(value.GetString()) : null;
        var kind = field("node") is "song" or "course" ? field("node")! : "folder";
        return field("title") is { } title ? new Browse(kind, title, field("subtitle"), field("levels"), field("path")) : null;
    }

    /// <summary>A player's course select cursor (its board, an osu! set's page, decided) and options, live.</summary>
    internal readonly record struct Hover(int Board, int Page, bool Decided, int Options);

    private (int Board, int Page, bool Decided, int Side)? _hovering;
    private Hover? _hoverSent;

    /// <summary>The other player's course select cursor and options while they choose (null off it).</summary>
    public Hover? TheirHover { get; private set; }

    /// <summary>This player's course select cursor (Song Select's select.hover), or null off the course select.</summary>
    public void Hovering(int board, int page, bool decided, int side) => _hovering = (board, page, decided, side);

    public void NotHovering()
    {
        _hovering = null;
        withdraw();
    }

    // Their options change under a cursor that stays: what goes is worked out each tick.
    private void sendHover(OnlineSession session)
    {
        Hover? now = _hovering is { } at ? new Hover(at.Board, at.Page, at.Decided, TaikoGuest.Options[at.Side].Bits) : null;
        if (now == _hoverSent)
            return;
        _hoverSent = now;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "hover");
            if (now is not { } hover)
                return;
            writer.WriteNumber("board", hover.Board);
            writer.WriteNumber("page", hover.Page);
            writer.WriteBoolean("decided", hover.Decided);
            writer.WriteNumber("options", hover.Options);
        });
    }

    // Their cursor: small numbers only (they could send anything); no board means off the course select.
    private static Hover? hover(JsonElement message)
    {
        int? number(string name, int max) => message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var n) && n >= 0 && n <= max ? n : null;
        if (number("board", 16) is not { } board)
            return null;
        var options = message.TryGetProperty("options", out var bits) && bits.ValueKind == JsonValueKind.Number && bits.TryGetInt32(out var o) ? o : 0;
        return new Hover(board, number("page", 9999) ?? 0,
            message.TryGetProperty("decided", out var decided) && decided.ValueKind == JsonValueKind.True, options);
    }

    /// <summary>Each tick: sends what's due, and takes the other player's messages.</summary>
    public void Tick()
    {
        if (shell.Room.Session is not { } session)
        {
            reset();
            return;
        }
        turns(session);
        // Off Song Select (back in the lobby, under the rainbow) this player isn't browsing: their preview goes.
        if (shell.Active.Id != Waddamburo.Game.Scenes.FlowScenes.SongSelect)
        {
            due(null);
            _browsed = (null, -1);
            _hovering = null;
        }
        sendPreview(session);
        sendHover(session);
        session.Pump();
        while (session.Messages.TryTake(out var message))
            handle(session, message);
        if (_awaiting is { } awaited && _unpacking is null && session.Transfer.TakeComplete() is { } blob)
            _unpacking = Task.Run(() => SongPackage.Decode(blob, awaited.Song));
        if (_awaiting is { } song && _unpacking is { IsCompleted: true } unpacking)
        {
            _unpacking = null;
            received(session, song, unpacking.IsCompletedSuccessfully ? unpacking.Result : null);
        }
        if (_packing is { IsCompleted: true } packing)
        {
            _packing = null;
            if (packing.IsCompletedSuccessfully && packing.Result is { } package)
            {
                session.Transfer.Send(package);
                _sending = true;
            }
            else
            {
                Console.Error.WriteLine($"Warning ONLINE: the song wasn't sent ({packing.Exception?.GetBaseException().Message ?? "too big"}).");
                shell.Sync.Notices.AddLocal(T("online.not_sent"), NoticeSeverity.Warning);
                unshared(session);
            }
        }
        if (_sending && session.Transfer.SendProgress is null)
            _sending = false;
        if (InSong && !_go && session.IsHost && _readySince != 0 && (_theirReady || readyTimedOut()))
        {
            session.Messages.Send(static writer => writer.WriteString("kind", "go"));
            _goAt = System.Diagnostics.Stopwatch.GetTimestamp()
                + (long)((session.Link.RoundTrip ?? TimeSpan.Zero).TotalSeconds / 2 * System.Diagnostics.Stopwatch.Frequency);
            _go = true;
        }
        else if (InSong && !_go && readyTimedOut())
            _go = true;
    }

    /// <summary>
    /// Song Select has a pick pending: false to refuse it (a guest picking another song than the host's), otherwise it plays
    /// and the other player is told. A pick made outside a connected room plays as it is.
    /// </summary>
    public bool Accept(PlayRequest request)
    {
        if (connected() is not { } session || request.Players.Length != 1 || request.Review is not null || _mine is not null)
            return true;
        var player = request.Players[0];
        // Not their turn: they play the other's song, and picking another goes back to it.
        if (!MyTurn && (_theirs is not { } chosen || chosen.Song != request.Song))
        {
            shell.Sync.Notices.AddLocal(T("online.pick_host_song", name(session)), NoticeSeverity.Warning);
            shell.PlayRequests.CancelPending();
            shell.Reload.Start(() =>
            {
                if (_theirs is { } host)
                    shell.SelectMemory.ShowOnlineSong(host.Song);
            });
            return false;
        }
        _mine = new Pick(request.Song, player.Course, player.Options.Bits, session.IsHost ? Random.Shared.Next() : 0);
        var mine = _mine;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "pick");
            // Playing their own copy names the chooser's song as the chooser knows it.
            var song = _chooserSong ?? mine.Song;
            writer.WriteString("source", song.Source.ToString());
            writer.WriteString("song", song.StableId);
            writer.WriteNumber("course", (int)mine.Course);
            writer.WriteString("chart", player.Chart.StableId);
            writer.WriteNumber("options", mine.Options);
            writer.WriteNumber("seed", mine.Seed);
        });
        return true;
    }

    /// <summary>
    /// Under the rainbow, before the song loads: the play with the other player on the second lane, or null while their pick
    /// is still to come. Without them (they left, or don't have the song) it plays alone.
    /// </summary>
    public PlayRequest? Together(PlayRequest request)
    {
        if (request.Players.Length != 1 || _mine is null || connected() is not { } session || _partnerMissing)
            return request;
        if (_theirs is not { Proposed: false } theirs || theirs.Song != request.Song)
            return null;
        _proposed = null;
        if (together(request, theirs, session.IsHost ? _mine.Seed : theirs.Seed) is not { } play)
        {
            shell.Sync.Notices.AddLocal(T("online.no_course"), NoticeSeverity.Warning);
            return request;
        }
        shell.PlayRequests.CancelPending();
        shell.PlayRequests.TryRequestPlay(play);
        InSong = true;
        PartnerResult = null;
        shell.Players.PlayOnlineAsTwoPlayers(true);
        return play;
    }

    /// <summary>The other player's song, picked and here, waiting for this player's course (null otherwise).</summary>
    public SongSelectSong? TheirSong => !MyTurn && _mine is null && !InSong && _theirs is { } theirs && connected() is not null
        ? shell.FindSong(theirs.Song) : null;

    /// <summary>The course the other player picked for their song.</summary>
    public TaikoCourse? TheirCourse => theirPick?.Course;

    // Their course pick on the song here: theirs waiting for this player's course, or (the chooser) on the song agreed on;
    // a lobby partner (Drumhead) sends no live cursor, so this is all the chooser sees of them.
    private Pick? theirPick => _theirs is { Proposed: false } theirs && (TheirSong is not null || MyTurn && Agreed) ? theirs : null;

    /// <summary>The chart the other player picked for their song (its id: an osu! set has many Oni charts).</summary>
    public string? TheirChart => theirPick?.Chart;

    /// <summary>The play options the other player picked their song with.</summary>
    public TaikoPlayOptions? TheirOptions => theirPick is { } theirs ? TaikoPlayOptions.FromBits(theirs.Options) : null;

    /// <summary>A song is agreed on, or picked by one of the two: their course select cursor shows on this player's.</summary>
    public bool Agreed => connected() is not null && !InSong && (_proposed is not null || _mine is not null || _theirs is not null);

    /// <summary>This player chooses the next song and hasn't asked the other onto one yet (Green's "Select this song?").</summary>
    public bool MayPropose => connected() is not null && MyTurn && !InSong && _mine is null && _proposed is null;

    /// <summary>
    /// The chooser's song, before any course: the other player's game comes to its course select now, and both choose there
    /// (<see cref="TheirHover"/>); the song starts once both have decided. <paramref name="chart"/>: any of its charts' ids,
    /// by which the other finds their own copy of a custom song.
    /// </summary>
    public void Propose(SongKey song, string? chart)
    {
        if (!MayPropose || connected() is not { } session)
            return;
        _proposed = song;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "song");
            writer.WriteString("source", song.Source.ToString());
            writer.WriteString("song", song.StableId);
            if (chart is not null) writer.WriteString("chart", chart);
        });
    }

    // The chooser left the course select of the song they asked about (back to the list): the other player's goes too.
    private void withdraw()
    {
        if (_proposed is null || _mine is not null || InSong || connected() is not { } session)
            return;
        session.Messages.Send(static writer => writer.WriteString("kind", "cancel"));
        reset();
    }

    /// <summary>
    /// The other player's options as their course select shows them now (live), else as they picked their song; null with no
    /// song agreed on by either.
    /// </summary>
    public TaikoPlayOptions? PartnerOptions => Agreed && TheirHover is { } live
        ? TaikoPlayOptions.FromBits(live.Options) : TheirOptions;

    /// <summary>
    /// This player's chart (by its index in <see cref="TheirSong"/>'s charts) of the other player's song: it plays as a pick
    /// on Song Select would (the rainbow, then both lanes). Null when it does, else why not.
    /// </summary>
    public string? PlayTheirs(int chart)
    {
        if (TheirSong?.Descriptor is not { } song)
            return "no song of the other player's is waiting";
        if ((uint)chart >= (uint)song.Charts.Length || song.Charts[chart].Course is not { } course)
            return "no such chart";
        if (shell.PlayRequests.Pending is not null)
            return "a song is already starting";
        var side = shell.Players.JoinedSides.Count > 0 ? shell.Players.JoinedSides.Min : 0;
        var picked = song.Charts[chart];
        var request = new PlayRequest(shell.SongCatalog.Revision, song.Key, song.AudioAsset,
            [new PlayerChartRequest(side == 1 ? LocalPlayerSlot.PlayerTwo : LocalPlayerSlot.PlayerOne, picked.Key, picked.ChartAsset, course)
                { Options = TaikoGuest.Options[side] }]);
        return shell.PlayRequests.TryRequestPlay(request) ? null : "a song is already starting";
    }

    /// <summary>The chooser is under the rainbow waiting for the other's pick (Escape gives up: <see cref="Cancel"/>).</summary>
    public bool WaitingForPartner => _mine is not null && !InSong && MyTurn;

    /// <summary>This player picked a song or course and the song has not started.</summary>
    public bool Picked => _mine is not null && !InSong;

    /// <summary>The chooser picked and the other player's course hasn't come yet (the lobby shows the wait).</summary>
    public bool WaitingForTheirCourse => _mine is not null && !InSong && !_partnerMissing && _theirs is not { Proposed: false };

    /// <summary>This player's own pick while it waits for the other's (the song and course), else null.</summary>
    public (SongSelectSong? Song, TaikoCourse Course)? MyPick => _mine is { } mine && !InSong ? (shell.FindSong(mine.Song), mine.Course) : null;

    /// <summary>
    /// The chooser takes back their decided pick, staying on its course select (Green: the back button while they wait); the
    /// other player is told and leaves its course select. False with no pick waiting for the other's course.
    /// </summary>
    public bool Unpick()
    {
        if (!WaitingForTheirCourse || connected() is not { } session)
            return false;
        shell.SongSelectFlow.AbandonCover();
        // On a song agreed on, only this player's course goes: both stay on its course select.
        if (_proposed is not null || _theirs is { Proposed: true })
        {
            session.Messages.Send(static writer => writer.WriteString("kind", "undecide"));
            _mine = null;
            return true;
        }
        session.Messages.Send(static writer => writer.WriteString("kind", "cancel"));
        reset();
        return true;
    }

    /// <summary>The chooser stops waiting: back to Song Select, still in the room, and the other's song goes too.</summary>
    public void Cancel()
    {
        // On a song the chooser proposed (Green), only this player's course goes: the song stays agreed on.
        if (_theirs is { Proposed: true } && !InSong)
        {
            shell.Room.Session?.Messages.Send(static writer => writer.WriteString("kind", "undecide"));
            _mine = null;
            shell.SongSelectFlow.CancelCover();
            return;
        }
        shell.Room.Session?.Messages.Send(static writer => writer.WriteString("kind", "cancel"));
        reset();
        shell.SongSelectFlow.CancelCover();
    }

    /// <summary>The song with the other player is under the rainbow: their hits feed lane <paramref name="remoteLane"/>.</summary>
    public void Start(TaikoGameplayPresentation gameplay, int remoteLane)
    {
        if (!InSong || connected() is not { } session)
            return;
        // Their lane runs in time with this player's song (LiveLaneSource): their hits are judged as they arrive.
        var feed = new RemoteLaneFeed { Delay = TimeSpan.Zero };
        var relay = new HitRelay();
        session.Song = (relay, feed);
        gameplay.RemoteLane = feed;
        gameplay.Relay = relay;
        gameplay.RemoteLaneIndex = remoteLane;
        Console.WriteLine($"Online song: the other player's lane runs live ({(session.Link.State == PeerLinkState.Relayed ? "relayed" : "direct")}, round trip {session.Link.RoundTrip?.TotalMilliseconds ?? 0:F0} ms).");
    }

    /// <summary>
    /// The rainbow could open on the song now: false holds it until both games can. The host's own "go" waits half a round
    /// trip, as long as it takes to reach the guest, so both open together.
    /// </summary>
    public bool MayReveal()
    {
        if (!InSong)
            return true;
        if (_readySince == 0)
        {
            _readySince = System.Diagnostics.Stopwatch.GetTimestamp();
            shell.Room.Session?.Messages.Send(static writer => writer.WriteString("kind", "ready"));
        }
        return _go && System.Diagnostics.Stopwatch.GetTimestamp() >= _goAt;
    }

    private long _goAt;

    /// <summary>The song waits under the rainbow until both games can open it.</summary>
    public bool HoldsReveal => InSong && (!_go || System.Diagnostics.Stopwatch.GetTimestamp() < _goAt);

    /// <summary>The song with the other player is over: back to choosing, the other player's turn when taking turns.</summary>
    public void SongEnded()
    {
        if (shell.Room.Session is { } session)
        {
            session.Song = null;
            if (InSong && session.IsHost)
                _guestsTurn = !_guestsTurn;
        }
        reset();
    }

    // The host says who picks: again whenever that changes, and to each new guest. A new room starts over.
    private void turns(OnlineSession session)
    {
        if (!ReferenceEquals(session, _session))
        {
            (_session, _partner, _guestsTurn, _guestChooses, _sentTurn) = (session, null, false, false, null);
            Choice = session.Room is { IsQuick: true } ? SongChoice.Turns : SongChoice.Host;
        }
        if (connected() is null)
            return;
        if (!ReferenceEquals(session.Partner, _partner))
            (_partner, _guestsTurn, _guestChooses, _sentTurn) = (session.Partner, false, false, null);
        if (!session.IsHost || _sentTurn == guestChooses)
            return;
        var guest = guestChooses;
        _sentTurn = guest;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "turn");
            writer.WriteBoolean("guest", guest);
        });
    }

    private void reset()
    {
        (_mine, _theirs, _theirReady, _go, InSong, _partnerMissing, _readySince, _goAt) = (null, null, false, false, false, false, 0, 0);
        (_chooserSong, _awaiting, _packing, _unpacking, _sending) = (null, null, null, null, false);
        (TheirBrowse, _previewSent, _previewDue, _browsed) = (null, null, null, (null, -1));
        TheirHover = null;
        _proposed = null;
        shell.Room.Session?.Transfer.Cancel();
        shell.SelectMemory.ShowOnlineSong(null);
    }

    private bool readyTimedOut() => _readySince != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_readySince) > ReadyTimeout;

    private void handle(OnlineSession session, JsonElement message)
    {
        switch (RoomMessages.KindOf(message))
        {
            case "pick" when pick(message) is { } theirs:
                TheirBrowse = null;
                // Their course on a song agreed on (or this player's own pick waiting): the song is the one here.
                if (MyTurn || _mine is not null || _theirs is { Proposed: true })
                    _theirs = _chooserSong is { } chooserKey && theirs.Song == chooserKey && _theirs is { } agreed
                        ? theirs with { Song = agreed.Song } : theirs;
                else if (local(session, theirs) is { } playable)
                {
                    _theirs = playable;
                    comeToSong(playable.Song);
                }
                break;
            // The other player lacks this player's custom song: it goes to them, once this player confirms they may share it.
            // Also for a song only proposed (Green: the chooser is still on its course select).
            case "need" when MyTurn && (_mine?.Song ?? _proposed) is { } wanted && _packing is null && !_sending:
                shell.Room.AskShare(share =>
                {
                    if (!share)
                        unshared(session);
                    else if ((_mine?.Song ?? _proposed) == wanted)
                        _packing = Task.Run(() => pack(wanted));
                });
                break;
            case "unshared" when _awaiting is not null:
                shell.Sync.Notices.AddLocal(T("online.not_shared", name(session)), NoticeSeverity.Warning);
                _awaiting = null;
                break;
            // They don't have the song: back to Song Select to choose another.
            case "missing" when _mine is not null && !InSong:
                shell.Sync.Notices.AddLocal(T("online.partner_missing", name(session)), NoticeSeverity.Warning);
                reset();
                shell.SongSelectFlow.CancelCover();
                break;
            case "turn" when !session.IsHost && message.TryGetProperty("guest", out var guest) && guest.ValueKind is JsonValueKind.True or JsonValueKind.False:
                _guestChooses = guest.GetBoolean();
                break;
            // The host stopped waiting: back to the usual list (unless the song is already on its way).
            case "cancel" when !InSong:
                shell.Sync.Notices.AddLocal(T("online.host_cancelled", name(session)), NoticeSeverity.Info);
                // One screen change: the frontend's (Green goes to the lobby), else Song Select starts over. Both
                // asked for one in turn and the second was dropped as the reload was busy.
                // The pick's rainbow goes first (it clears the overlay a reload covers with).
                var picked = _mine is not null;
                reset();
                if (picked)
                    shell.SongSelectFlow.AbandonCover();
                if (!shell.OnlineMode.TheirPickTakenBack() && picked)
                    shell.SongSelectFlow.CancelCover();
                break;
            case "ready":
                _theirReady = true;
                break;
            case "result" when partnerResult(message) is { } result:
                PartnerResult = result;
                break;
            // They left the room: gone now rather than once the server or the link notices.
            case "bye":
                session.PartnerLeft();
                break;
            case "preview":
                TheirBrowse = MyTurn ? null : browse(message);
                break;
            case "hover":
                TheirHover = hover(message);
                break;
            // The chooser's song, no course yet: this player's game goes to its course select (as their pick, on its own).
            case "song" when !MyTurn && !InSong && _mine is null && proposal(message) is { } proposed:
                TheirBrowse = null;
                if (local(session, proposed) is { } here)
                {
                    _theirs = here;
                    comeToSong(here.Song);
                }
                break;
            // They took their course back: on the song agreed on, they choose again.
            case "undecide" when !InSong:
                _theirs = _theirs is { } decided && !MyTurn ? decided with { Proposed = true } : null;
                break;
            case "go":
                _go = true;
                break;
        }
    }

    /// <summary>
    /// The chooser's pick as this player can play it: the same song, or their own copy of a custom one kept elsewhere (found by
    /// its chart). Without one, a custom song is asked for (null until it arrives) and the game's own songs can't be had.
    /// </summary>
    private Pick? local(OnlineSession session, Pick host)
    {
        _chooserSong = null;
        if (shell.FindSong(host.Song) is not null)
            return host;
        var custom = host.Song.Source is SongSourceKind.Tja or SongSourceKind.OsuLazer or SongSourceKind.OsuStable;
        if (custom && host.Chart is { } chart && shell.SongCatalog.Categories.SelectMany(static category => category.Songs)
                .FirstOrDefault(entry => entry.Descriptor.Key.Source == host.Song.Source
                    && entry.Descriptor.Charts.Any(own => own.Key.StableId == chart)) is { } copy)
        {
            _chooserSong = host.Song;
            return host with { Song = copy.Descriptor.Key };
        }
        if (custom)
        {
            _awaiting = host;
            session.Messages.Send(static writer => writer.WriteString("kind", "need"));
            return null;
        }
        shell.Sync.Notices.AddLocal(T("online.song_missing", name(session)), NoticeSeverity.Warning);
        session.Messages.Send(static writer => writer.WriteString("kind", "missing"));
        return null;
    }

    // The host's song arrived: kept in memory for this session, and Song Select opens on it.
    private void received(OnlineSession session, Pick host, SongPackage? package)
    {
        _awaiting = null;
        if (package is null)
        {
            shell.Sync.Notices.AddLocal(T("online.song_broken"), NoticeSeverity.Warning);
            session.Messages.Send(static writer => writer.WriteString("kind", "missing"));
            return;
        }
        shell.ReceivedSongs.Add(package);
        Console.WriteLine($"Online: received {package.Title.Primary} ({package.Audio.Length / 1024} kB of audio).");
        _theirs = host;
        comeToSong(host.Song);
    }

    // The host's custom song, as it goes to the guest; null when it can't (too big, or unreadable).
    private async Task<byte[]?> pack(SongKey song)
    {
        if (shell.FindSong(song)?.Descriptor is not { } descriptor
            || await SongPackage.FromAsync(descriptor, shell.Assets, shell.Assets).ConfigureAwait(false) is not { } package)
            return null;
        var bytes = package.Encode();
        return bytes.Length <= SongTransfer.MaxBytes ? bytes : null;
    }

    // The song isn't going to the guest: they're told, and the host plays alone.
    private void unshared(OnlineSession session)
    {
        _partnerMissing = true;
        session.Messages.Send(static writer => writer.WriteString("kind", "unshared"));
    }

    private static int percent(double? progress) => (int)Math.Floor((progress ?? 0) * 100);

    // The chooser's song is here: the frontend shows it for this player's course (TheirSong).
    private void comeToSong(SongKey song) => shell.OnlineMode.TheirSongArrived(song);

    // The chosen song for both: the lanes in drum order, this player's on their own drum's side.
    private PlayRequest? together(PlayRequest request, Pick theirs, int seed)
    {
        var mine = request.Players[0];
        var song = shell.FindSong(request.Song);
        // Their chart by its id (an osu! set has many Oni charts), else by course.
        if ((song?.Descriptor.Charts.FirstOrDefault(chart => chart.Key.StableId == theirs.Chart)
            ?? song?.Descriptor.Charts.FirstOrDefault(chart => chart.Course == theirs.Course)) is not { } chart)
            return null;
        var localSlot = shell.Players.JoinedSides.Count > 0 && shell.Players.JoinedSides.Min == 1 ? LocalPlayerSlot.PlayerTwo : LocalPlayerSlot.PlayerOne;
        var partnerSlot = localSlot == LocalPlayerSlot.PlayerOne ? LocalPlayerSlot.PlayerTwo : LocalPlayerSlot.PlayerOne;
        var local = new PlayerChartRequest(localSlot, mine.Chart, mine.ChartAsset, mine.Course) { Options = mine.Options };
        var partner = new PlayerChartRequest(partnerSlot, chart.Key, chart.ChartAsset, theirs.Course)
        {
            Options = TaikoPlayOptions.FromBits(theirs.Options),
        };
        return new PlayRequest(request.CatalogRevision, request.Song, request.AudioAsset,
            localSlot == LocalPlayerSlot.PlayerOne ? [local, partner] : [partner, local]) { Seed = seed };
    }

    // The other player's result: only its numbers are taken (the course and options are this game's own copy's).
    private static TaikoPlayResult? partnerResult(JsonElement message)
    {
        int number(string name) => message.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) && parsed is >= 0 and <= 100_000
            ? parsed : -1;
        if (!message.TryGetProperty("score", out var scoreValue) || !scoreValue.TryGetInt64(out var score) || score is < 0 or > 100_000_000
            || !message.TryGetProperty("cleared", out var clearedValue) || clearedValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return null;
        int[] counts = [number("great"), number("good"), number("miss"), number("combo"), number("rolls"), number("gauge")];
        return counts.Any(static count => count < 0) ? null
            : new TaikoPlayResult(TaikoCourse.Oni, score, counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], clearedValue.GetBoolean());
    }

    // The chooser's song from the other player (Green's "Select this song?"): anything in it may be nonsense.
    private static Pick? proposal(JsonElement message)
    {
        if (!message.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String
            || !Enum.TryParse<SongSourceKind>(source.GetString(), out var kind) || !Enum.IsDefined(kind)
            || !message.TryGetProperty("song", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 and <= 256 } stableId)
            return null;
        var chart = message.TryGetProperty("chart", out var chartId) && chartId.ValueKind == JsonValueKind.String
            && chartId.GetString() is { Length: > 0 and <= 256 } found ? found : null;
        return new Pick(new SongKey(kind, stableId), TaikoCourse.Oni, 0, 0, chart, Proposed: true);
    }

    // A pick from the other player: anything in it may be nonsense.
    private static Pick? pick(JsonElement message)
    {
        if (!message.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String
            || !Enum.TryParse<SongSourceKind>(source.GetString(), out var kind) || !Enum.IsDefined(kind)
            || !message.TryGetProperty("song", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } stableId
            || !message.TryGetProperty("course", out var course) || !course.TryGetInt32(out var courseIndex) || (uint)courseIndex > 4
            || !message.TryGetProperty("options", out var options) || !options.TryGetInt32(out var bits)
            || !message.TryGetProperty("seed", out var seed) || !seed.TryGetInt32(out var seedValue))
            return null;
        var chart = message.TryGetProperty("chart", out var chartId) && chartId.ValueKind == JsonValueKind.String
            && chartId.GetString() is { Length: > 0 and <= 256 } found ? found : null;
        return new Pick(new SongKey(kind, stableId), (TaikoCourse)courseIndex, bits & 0xFFFF, seedValue, chart);
    }

    private OnlineSession? connected() => shell.Room.Session is { Partner: not null, Link.State: PeerLinkState.Direct or PeerLinkState.Relayed } session
        ? session : null;

    private static string name(OnlineSession session) => session.Partner?.DisplayName ?? "";

    private string title(SongKey song)
    {
        if (_title is not { } named || named.Song != song)
            _title = named = (song, shell.FindSong(song)?.Descriptor.Title.Primary ?? song.StableId);
        return named.Title;
    }
}

/// <summary>Who picks the songs in a room.</summary>
internal enum SongChoice { Host, Guest, Turns }
