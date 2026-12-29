using Waddamburo.Game.Scenes;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Flow;

/// <summary>
/// The entry (player join): plays its jingle; the movie itself requests Song Select, which the shell
/// applies once the last voice has finished.
/// </summary>
internal sealed class EntryFlow(GameShell shell) : FlowScene(shell)
{
    private readonly string? _jingle = shell.Options.JinglePath ?? shell.FindJingle("JINGLE_ENTRY.nub");
    private AudioPlaybackHandle? _bgm;

    /// <summary>A frontend whose entry has its own music and requests: no jingle or menu songs of ours; it adds the requests.</summary>
    public Action<WdRequests>? Requests { get; set; }

    /// <summary>Our movie is set up: the players and the setup are told to it.</summary>
    public bool Ready => _ready && ReferenceEquals(_oursScene, Shell.Active);

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Entry;

    public override bool AcceptsCards => !Shell.Hosts.EntryCardPending;

    public override void Enter(SceneId scene)
    {
        Shell.MuteAttract(false);
        _asking = []; // (the movies may have asked another screen since)
        // Nothing picked before the entry plays after it (with the players it was picked for).
        Shell.SongSelectFlow.DiscardPick();
        // Home has no credit to end: each time here is a new visit to the reward shop, with the medals earned since.
        if (Shell.Arcade.Home)
        {
            Shell.Shop.Close();
            foreach (var side in Shell.Players.JoinedSides)
                if (TaikoGuest.Profiles[side] is { } player)
                    Shell.FetchShop(side, player);
        }
        // Song Select comes next: its ~1,400 textures decode and upload in the background meanwhile
        // (loading it at the switch froze the game ~0.7 s). Its movies are the same for either side.
        Shell.Scenes.Prefetch(Shell.Screens.SongSelect([0]));
        if (Requests is not null || _jingle is null || Shell.Audio is not { } audio)
            return;
        // --play-jingle plays it once (a sync check); the scene itself loops it.
        _bgm = Shell.Options.JinglePath is null ? audio.PlayLoop(_jingle, AudioBus.Bgm) : audio.PlayOneShot(_jingle, AudioBus.Bgm);
    }

    public override void Exit(SceneId scene)
    {
        Shell.OwnDrumSounds = null;
        if (Shell.Jukebox is { Active: true } jukebox)
            jukebox.Stop(keepPlaying: false);
        if (_bgm is { } bgm)
            Shell.Audio?.Mixer.Stop(bgm, TimeSpan.FromMilliseconds(20));
        _bgm = null;
    }

    private LumenPlayer[] _asking = [];

    // The entry's requests (WdNames scope entry), for our entry movie; the game's decides through SetNextScene.
    private string? startMode(LumenHostValue[] arguments) => arguments is [{ Kind: LumenHostValueKind.Text } mode]
        ? mode.AsString() switch
        {
            "ai" => startScene(10),
            "shop" => startScene(3),
            "dan" => Shell.StartDanDojo(),
            "online" => Shell.StartOnline(),
            "normal" => startScene(1) ?? playOn(),
            var other => $"there is no mode '{other}' (normal, dan, online, ai, shop)",
        }
        : "session.start takes the mode's name";

    private string? startScene(int scene) => Shell.Coordinator.Flow.TryRequestTransition(new LumenSceneRequest(scene, 0, 0))
        ? null : "the entry cannot start that mode";

    // Play: the menu's song comes along to Song Select, playing, the cursor on it.
    private string? playOn()
    {
        if (Shell.Jukebox is { Active: true } jukebox)
        {
            if (jukebox.Song is { } song)
                Shell.Select.FocusSong(song.Descriptor.Key);
            jukebox.Stop(keepPlaying: !jukebox.Paused);
        }
        return null;
    }

    // Our entry movie (it reads the provider): set up once the screen is ready, as the game's asks with InitInfo.
    private LumenPlayer? _ours;
    private LumenGameSceneInstance? _oursScene;
    private bool _ready;
    private bool _backHandled;
    private const int EntrySeconds = 50; // the game's entry asks StartTimer(50)

    /// <summary>The back button on Entry: our movie hears entry.back and steps back out of its mode dial.</summary>
    public override bool Back()
    {
        if (_ours is not { } movie || !ReferenceEquals(_oursScene, Shell.Active))
            return false;
        _backHandled = false;
        movie.Emit("entry.back");
        if (!_backHandled)
            Shell.PlayerSetup?.Back();
        return true;
    }

    // player.join(drum): what the game's entry does inside EntryCoin, and on its first join.
    private string? join(LumenHostValue[] arguments)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
            return "player.join takes the drum's number, 1 or 2";
        if (Shell.Hosts.Entry?.Session is not { } session || !_ready)
            return "the entry is not ready yet";
        // Waddamburo at home: a second drum chooses who plays too (an account, a code, Sign in) before it joins.
        var side = (int)drum.AsNumber() - 1;
        if (Shell.Setup is { IsOpen: false } setup && session.JoinedCount > 0 && !session.IsJoined(side))
        {
            setup.Rejoin(side, toSongs: false);
            return null;
        }
        if (Shell.PlayerSetup is { IsOpen: false } home && session.JoinedCount > 0 && !session.IsJoined(side))
        {
            home.Reopen(side);
            return null;
        }
        return join(session, side);
    }

    internal static string? join(EntrySession session, int side)
    {
        if (session.IsJoined(side))
            return "that drum is already in";
        var first = session.JoinedCount == 0;
        if (!session.TryJoin(side))
            return "that drum cannot join now (credits, or the setup has the drums)";
        // A card paired from the website waits for a drum: the one that joins takes it.
        session.ClaimCard(side);
        if (first)
        {
            session.StartCountdown(EntrySeconds);
            session.ResumeCountdown();
        }
        return null;
    }

    public override void Advance(LumenInputSnapshot input)
    {
        // Each showing of the entry has its own movies: they ask this screen.
        var movies = Shell.Active.Player.Layers.Select(static layer => layer.Player).ToArray();
        if (!movies.SequenceEqual(_asking))
        {
            var requests = new WdRequests("entry");
            Requests?.Invoke(requests);
            Shell.Hosts.Entry?.Take(requests);
            requests.Handle("session.start", startMode).Handle("player.join", join)
                .Handle("entry.consumeBack", _ => { _backHandled = true; return null; })
                .Handle("drum.sounds", arguments =>
                {
                    Shell.OwnDrumSounds = arguments is [{ Kind: LumenHostValueKind.Boolean } on] && !on.AsBoolean() ? Shell.Hosts.Entry?.Movie : null;
                    return null;
                })
                .Handle("seat.press", arguments => Shell.Setup is { } setup ? setup.Press(arguments)
                    : Shell.PlayerSetup is { } home ? home.Press(arguments) : "this frontend has no player setup")
                .Handle("seat.choose", _ =>
                {
                    if (Shell.Setup is not { IsOpen: false } setup)
                        return "who's playing? is up already, or not here";
                    setup.Reopen();
                    return null;
                })
                .Install(movies);
            _asking = movies;
        }
        tellOurs();
        Shell.Active.Player.Advance(input);
        Shell.Hosts.Poll(FlowScenes.Entry);
        Shell.DonRenderer?.Advance();
    }

    private void tellOurs()
    {
        if (Shell.Hosts.Entry is not { Movie: { UsesProvider: true } movie } host)
            return;
        if (movie != _ours)
            (_ours, _oursScene, _ready) = (movie, Shell.Active, false);
        if (!_ready && host.PollReady())
        {
            _ready = true;
            host.InitInfo();
            // Our menu plays the libraries' songs (the music player) instead of the entry's jingle; a game keeps its jingle.
            if (Requests is null && !Shell.Frontend.GameSounds && Shell.Jukebox is { Active: false } jukebox && Shell.Options.JinglePath is null)
            {
                if (_bgm is { } bgm)
                    Shell.Audio?.Mixer.Stop(bgm, TimeSpan.FromMilliseconds(20));
                _bgm = null;
                jukebox.Start();
            }
            // The drum that brought the players here joins at once (the attract's trigger: 0 the left drum, 1 the
            // right, 2 both; 3 a coin and 4 none join nobody).
            var trigger = Shell.PlayerSetup is not null && host.SetupMode ? -1 : Shell.Credit.EntryTrigger;
            if (trigger is 0 or 2) join(host.Session, 0);
            if (trigger is 1 or 2) join(host.Session, 1);
        }
        for (var side = 0; side < 2; side++)
            movie.Publish("player.joined", LumenHostValue.FromBoolean(host.Session.IsJoined(side)), side + 1);
        movie.Publish("entry.timeLeft", host.Session.TimeLeft is { } left ? LumenHostValue.FromNumber(left) : LumenHostValue.Undefined);
        movie.Publish("lobby.available", LumenHostValue.FromBoolean(Shell.Lobby.Available));
        movie.Publish("entry.setup", LumenHostValue.FromBoolean(host.Session.SetupMode || Shell.Setup?.IsOpen == true));
        Shell.Setup?.Feed(movie);
        Shell.PlayerSetup?.Feed(movie);
    }
}
