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
internal sealed partial class OnlineMatch(GameShell shell)
{
    // Chart: the picked course's chart id, by which a guest finds their own copy of a custom song kept elsewhere. Proposed: the
    // chooser's song only (Green asks "Select this song?"), both players choosing their courses on it now.
    private sealed record Pick(SongKey Song, TaikoCourse Course, int Options, int Seed, string? Chart = null, bool Proposed = false);

    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// One song with the other player, from its proposal or first pick to its end or cancel: all reset() forgets, in one
    /// place. Its number (<see cref="_roundId"/>) goes with each message about it, so a late one from a round already
    /// over (a ready, a cancel, a result) never lands on the next.
    /// </summary>
    private sealed class Round
    {
        public Pick? Mine { get; set; }
        public Pick? Theirs { get; set; }
        public SongKey? Proposed { get; set; } // the song this chooser asked the other player onto (their course select is up with ours)
        public bool TheirReady { get; set; }
        public bool PartnerMissing { get; set; }
        public bool Go { get; set; }
        public long ReadySince { get; set; }
        public long GoAt { get; set; }
        public SongKey? ChooserSong { get; set; } // this player plays their own copy of the chooser's song, under this key on the chooser's side
        public Pick? Awaiting { get; set; } // receiving the chooser's song for this pick
        public Task<byte[]?>? Packing { get; set; } // packing this player's song for the other
        public Task<SongPackage?>? Unpacking { get; set; } // reading the song that arrived, off the game's thread
        public bool Sending { get; set; }
        public bool InSong { get; set; }
        public bool Fresh => Mine is null && Theirs is null && Proposed is null;
    }

    private Round _round = new();
    private int _roundId; // the last round either game started in this room
    private (SongKey Song, string Title)? _title; // the last song named on the banner (looked up once, not every frame)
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
    public bool WaitingForTheirPick => connected() is not null && !MyTurn && !InSong && _round.Theirs is null;

    private bool guestChooses => Choice == SongChoice.Guest || Choice == SongChoice.Turns && _guestsTurn;

    /// <summary>A song with the other player is loading or being played.</summary>
    public bool InSong => _round.InSong;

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
        var round = _roundId;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "result");
            writer.WriteNumber("round", round);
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
        : _round.Awaiting is not null ? T("online.receiving", name(session), percent(session.Transfer.ReceiveProgress))
        : _round.Packing is not null || _round.Sending ? T("online.sending", name(session), percent(session.Transfer.SendProgress))
        // Both picked, the song not loading yet: already waiting, so the banner doesn't drop back to the round trip for a moment.
        : InSong && !_round.Go || !InSong && _round.Mine is not null && _round.Theirs is { Proposed: false } ? T("online.waiting_ready")
        : _round.Mine is not null ? T("online.waiting_pick", name(session)) + (shell.OnlineMode.EscapeCancelsWait ? " " + T("online.esc_cancel") : "")
        : _round.Mine is null && _round.Theirs is { } theirs && !MyTurn ? T("online.partner_picked", name(session), title(theirs.Song))
        : _round.Mine is null && MyTurn ? T("online.you_pick")
        : _round.Mine is null && _round.Theirs is null ? T("online.host_choosing", name(session))
        : null;

    /// <summary>Each tick: sends what's due, and takes the other player's messages.</summary>
    public void Tick()
    {
        if (shell.Room.Session is not { } session)
        {
            // Once when the room goes (then every offline tick would allocate a fresh round for nothing).
            if (_inRoom)
                reset();
            _inRoom = false;
            return;
        }
        _inRoom = true;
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
        if (_round.Awaiting is { } awaited && _round.Unpacking is null && session.Transfer.TakeComplete() is { } blob)
            _round.Unpacking = Task.Run(() => SongPackage.Decode(blob, awaited.Song));
        if (_round.Awaiting is { } song && _round.Unpacking is { IsCompleted: true } unpacking)
        {
            _round.Unpacking = null;
            received(session, song, unpacking.IsCompletedSuccessfully ? unpacking.Result : null);
        }
        if (_round.Packing is { IsCompleted: true } packing)
        {
            _round.Packing = null;
            if (packing.IsCompletedSuccessfully && packing.Result is { } package)
            {
                session.Transfer.Send(package);
                _round.Sending = true;
            }
            else
            {
                Console.Error.WriteLine($"Warning ONLINE: the song wasn't sent ({packing.Exception?.GetBaseException().Message ?? "too big"}).");
                shell.Sync.Notices.AddLocal(T("online.not_sent"), NoticeSeverity.Warning);
                unshared(session);
            }
        }
        if (_round.Sending && session.Transfer.SendProgress is null)
            _round.Sending = false;
        if (InSong && !_round.Go && session.IsHost && _round.ReadySince != 0 && (_round.TheirReady || readyTimedOut()))
        {
            sendRound(session, "go");
            _round.GoAt = System.Diagnostics.Stopwatch.GetTimestamp()
                + (long)((session.Link.RoundTrip ?? TimeSpan.Zero).TotalSeconds / 2 * System.Diagnostics.Stopwatch.Frequency);
            _round.Go = true;
        }
        else if (InSong && !_round.Go && readyTimedOut())
            _round.Go = true;
    }

    /// <summary>
    /// Song Select has a pick pending: false to refuse it (a guest picking another song than the host's), otherwise it plays
    /// and the other player is told. A pick made outside a connected room plays as it is.
    /// </summary>
    public bool Accept(PlayRequest request)
    {
        if (connected() is not { } session || request.Players.Length != 1 || request.Review is not null || _round.Mine is not null)
            return true;
        var player = request.Players[0];
        // Not their turn: they play the other's song, and picking another goes back to it.
        if (!MyTurn && (_round.Theirs is not { } chosen || chosen.Song != request.Song))
        {
            shell.Sync.Notices.AddLocal(T("online.pick_host_song", name(session)), NoticeSeverity.Warning);
            shell.PlayRequests.CancelPending();
            shell.Reload.Start(() =>
            {
                if (_round.Theirs is { } host)
                    shell.SelectMemory.ShowOnlineSong(host.Song);
            });
            return false;
        }
        // The chooser's pick with nothing agreed on yet (a skin with no proposal) starts a round; any other is part of one.
        if (MyTurn && _round.Fresh)
            _roundId++;
        var round = _roundId;
        _round.Mine = new Pick(request.Song, player.Course, player.Options.Bits, session.IsHost ? Random.Shared.Next() : 0);
        var mine = _round.Mine;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "pick");
            writer.WriteNumber("round", round);
            // Playing their own copy names the chooser's song as the chooser knows it.
            var song = _round.ChooserSong ?? mine.Song;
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
        if (request.Players.Length != 1 || _round.Mine is null || connected() is not { } session || _round.PartnerMissing)
            return request;
        if (_round.Theirs is not { Proposed: false } theirs || theirs.Song != request.Song)
            return null;
        _round.Proposed = null;
        if (together(request, theirs, session.IsHost ? _round.Mine.Seed : theirs.Seed) is not { } play)
        {
            shell.Sync.Notices.AddLocal(T("online.no_course"), NoticeSeverity.Warning);
            return request;
        }
        shell.PlayRequests.CancelPending();
        shell.PlayRequests.TryRequestPlay(play);
        _round.InSong = true;
        PartnerResult = null;
        shell.Players.PlayOnlineAsTwoPlayers(true);
        return play;
    }

    /// <summary>The other player's song, picked and here, waiting for this player's course (null otherwise).</summary>
    public SongSelectSong? TheirSong => !MyTurn && _round.Mine is null && !InSong && _round.Theirs is { } theirs && connected() is not null
        ? shell.FindSong(theirs.Song) : null;

    /// <summary>The course the other player picked for their song.</summary>
    public TaikoCourse? TheirCourse => theirPick?.Course;

    // Their course pick on the song here: theirs waiting for this player's course, or (the chooser) on the song agreed on;
    // a lobby partner (Drumhead) sends no live cursor, so this is all the chooser sees of them.
    private Pick? theirPick => _round.Theirs is { Proposed: false } theirs && (TheirSong is not null || MyTurn && Agreed) ? theirs : null;

    /// <summary>The chart the other player picked for their song (its id: an osu! set has many Oni charts).</summary>
    public string? TheirChart => theirPick?.Chart;

    /// <summary>The play options the other player picked their song with.</summary>
    public TaikoPlayOptions? TheirOptions => theirPick is { } theirs ? TaikoPlayOptions.FromBits(theirs.Options) : null;

    /// <summary>A song is agreed on, or picked by one of the two: their course select cursor shows on this player's.</summary>
    public bool Agreed => connected() is not null && !InSong && (_round.Proposed is not null || _round.Mine is not null || _round.Theirs is not null);

    /// <summary>This player chooses the next song and hasn't asked the other onto one yet (Green's "Select this song?").</summary>
    public bool MayPropose => connected() is not null && MyTurn && !InSong && _round.Mine is null && _round.Proposed is null;

    /// <summary>
    /// The chooser's song, before any course: the other player's game comes to its course select now, and both choose there
    /// (<see cref="TheirHover"/>); the song starts once both have decided. <paramref name="chart"/>: any of its charts' ids,
    /// by which the other finds their own copy of a custom song.
    /// </summary>
    public void Propose(SongKey song, string? chart)
    {
        if (!MayPropose || connected() is not { } session)
            return;
        _round.Proposed = song;
        var round = ++_roundId;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "song");
            writer.WriteNumber("round", round);
            writer.WriteString("source", song.Source.ToString());
            writer.WriteString("song", song.StableId);
            if (chart is not null) writer.WriteString("chart", chart);
        });
    }

    // The chooser left the course select of the song they asked about (back to the list): the other player's goes too.
    private void withdraw()
    {
        if (_round.Proposed is null || _round.Mine is not null || InSong || connected() is not { } session)
            return;
        sendRound(session, "cancel");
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
    public bool WaitingForPartner => _round.Mine is not null && !InSong && MyTurn;

    /// <summary>This player picked a song or course and the song has not started.</summary>
    public bool Picked => _round.Mine is not null && !InSong;

    /// <summary>The chooser picked and the other player's course hasn't come yet (the lobby shows the wait).</summary>
    public bool WaitingForTheirCourse => _round.Mine is not null && !InSong && !_round.PartnerMissing && _round.Theirs is not { Proposed: false };

    /// <summary>This player's own pick while it waits for the other's (the song and course), else null.</summary>
    public (SongSelectSong? Song, TaikoCourse Course)? MyPick => _round.Mine is { } mine && !InSong ? (shell.FindSong(mine.Song), mine.Course) : null;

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
        if (_round.Proposed is not null || _round.Theirs is { Proposed: true })
        {
            sendRound(session, "undecide");
            _round.Mine = null;
            return true;
        }
        sendRound(session, "cancel");
        reset();
        return true;
    }

    /// <summary>The chooser stops waiting: back to Song Select, still in the room, and the other's song goes too.</summary>
    public void Cancel()
    {
        // On a song the chooser proposed (Green), only this player's course goes: the song stays agreed on.
        if (_round.Theirs is { Proposed: true } && !InSong)
        {
            sendRound(shell.Room.Session, "undecide");
            _round.Mine = null;
            shell.SongSelectFlow.CancelCover();
            return;
        }
        sendRound(shell.Room.Session, "cancel");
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
        if (_round.ReadySince == 0)
        {
            _round.ReadySince = System.Diagnostics.Stopwatch.GetTimestamp();
            sendRound(shell.Room.Session, "ready");
        }
        return _round.Go && System.Diagnostics.Stopwatch.GetTimestamp() >= _round.GoAt;
    }

    /// <summary>The song waits under the rainbow until both games can open it.</summary>
    public bool HoldsReveal => InSong && (!_round.Go || System.Diagnostics.Stopwatch.GetTimestamp() < _round.GoAt);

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

    private bool _inRoom = true; // starts true: the first offline tick resets once, as before

    private void reset()
    {
        _round = new Round();
        (TheirBrowse, _previewSent, _previewDue, _browsed) = (null, null, null, (null, -1));
        TheirHover = null;
        shell.Room.Session?.Transfer.Cancel();
        shell.SelectMemory.ShowOnlineSong(null);
    }

    // A message about the round under way: its number goes with it.
    private void sendRound(OnlineSession? session, string kind)
    {
        var round = _roundId;
        session?.Messages.Send(writer =>
        {
            writer.WriteString("kind", kind);
            writer.WriteNumber("round", round);
        });
    }

    private bool readyTimedOut() => _round.ReadySince != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_round.ReadySince) > ReadyTimeout;

    private void handle(OnlineSession session, JsonElement message)
    {
        var kind = RoomMessages.KindOf(message);
        // The chooser's song or first pick starts a round: this game takes its number. Any other message of a round is
        // for the one under way; a late one from a round over is dropped (a partner's game without numbers: all taken).
        if (message.TryGetProperty("round", out var numbered) && numbered.TryGetInt32(out var round))
        {
            var starts = kind == "song" || kind == "pick" && !(MyTurn || _round.Mine is not null || _round.Theirs is { Proposed: true });
            if (starts)
                _roundId = round;
            else if (round != _roundId)
            {
                Console.WriteLine($"Online: a {kind} of round {round} came during round {_roundId}; dropped.");
                return;
            }
        }
        switch (kind)
        {
            case "pick" when pick(message) is { } theirs:
                TheirBrowse = null;
                // Their course on a song agreed on (or this player's own pick waiting): the song is the one here.
                if (MyTurn || _round.Mine is not null || _round.Theirs is { Proposed: true })
                    _round.Theirs = _round.ChooserSong is { } chooserKey && theirs.Song == chooserKey && _round.Theirs is { } agreed
                        ? theirs with { Song = agreed.Song } : theirs;
                else if (local(session, theirs) is { } playable)
                {
                    _round.Theirs = playable;
                    comeToSong(playable.Song);
                }
                break;
            // The other player lacks this player's custom song: it goes to them, once this player confirms they may share it.
            // Also for a song only proposed (Green: the chooser is still on its course select).
            case "need" when MyTurn && (_round.Mine?.Song ?? _round.Proposed) is { } wanted && _round.Packing is null && !_round.Sending:
                shell.Room.AskShare(share =>
                {
                    if (!share)
                        unshared(session);
                    else if ((_round.Mine?.Song ?? _round.Proposed) == wanted)
                        _round.Packing = Task.Run(() => pack(wanted));
                });
                break;
            case "unshared" when _round.Awaiting is not null:
                shell.Sync.Notices.AddLocal(T("online.not_shared", name(session)), NoticeSeverity.Warning);
                _round.Awaiting = null;
                break;
            // They don't have the song: back to Song Select to choose another.
            case "missing" when _round.Mine is not null && !InSong:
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
                var picked = _round.Mine is not null;
                reset();
                if (picked)
                    shell.SongSelectFlow.AbandonCover();
                if (!shell.OnlineMode.TheirPickTakenBack() && picked)
                    shell.SongSelectFlow.CancelCover();
                break;
            case "ready":
                _round.TheirReady = true;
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
            case "song" when !MyTurn && !InSong && _round.Mine is null && proposal(message) is { } proposed:
                TheirBrowse = null;
                if (local(session, proposed) is { } here)
                {
                    _round.Theirs = here;
                    comeToSong(here.Song);
                }
                break;
            // They took their course back: on the song agreed on, they choose again.
            case "undecide" when !InSong:
                _round.Theirs = _round.Theirs is { } decided && !MyTurn ? decided with { Proposed = true } : null;
                break;
            case "go":
                _round.Go = true;
                break;
        }
    }

    /// <summary>
    /// The chooser's pick as this player can play it: the same song, or their own copy of a custom one kept elsewhere (found by
    /// its chart). Without one, a custom song is asked for (null until it arrives) and the game's own songs can't be had.
    /// </summary>
    private Pick? local(OnlineSession session, Pick host)
    {
        _round.ChooserSong = null;
        if (shell.FindSong(host.Song) is not null)
            return host;
        var custom = host.Song.Source is SongSourceKind.Tja or SongSourceKind.OsuLazer or SongSourceKind.OsuStable;
        if (custom && host.Chart is { } chart && shell.SongCatalog.Categories.SelectMany(static category => category.Songs)
                .FirstOrDefault(entry => entry.Descriptor.Key.Source == host.Song.Source
                    && entry.Descriptor.Charts.Any(own => own.Key.StableId == chart)) is { } copy)
        {
            _round.ChooserSong = host.Song;
            return host with { Song = copy.Descriptor.Key };
        }
        if (custom)
        {
            _round.Awaiting = host;
            sendRound(session, "need");
            return null;
        }
        shell.Sync.Notices.AddLocal(T("online.song_missing", name(session)), NoticeSeverity.Warning);
        sendRound(session, "missing");
        return null;
    }

    // The host's song arrived: kept in memory for this session, and Song Select opens on it.
    private void received(OnlineSession session, Pick host, SongPackage? package)
    {
        _round.Awaiting = null;
        if (package is null)
        {
            shell.Sync.Notices.AddLocal(T("online.song_broken"), NoticeSeverity.Warning);
            sendRound(session, "missing");
            return;
        }
        shell.ReceivedSongs.Add(package);
        Console.WriteLine($"Online: received {package.Title.Primary} ({package.Audio.Length / 1024} kB of audio).");
        _round.Theirs = host;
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
        _round.PartnerMissing = true;
        sendRound(session, "unshared");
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
