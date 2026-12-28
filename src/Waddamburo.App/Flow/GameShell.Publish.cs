using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Flow;

// The app's and the session's state, told every tick to each movie of ours on stage (free-movies.md, Scopes): the
// screen, the credits, the network, who plays and their names. Publish tells a movie only what changed.
// ponytail: rebuilt every tick; events from the coin bank and the link if it ever shows.
internal sealed partial class GameShell
{
    /// <summary>A side's player's account picture as a surface (Waddamburo's accounts); null for a guest.</summary>
    internal Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey? AvatarOf(int side) => AvatarOf(TaikoGuest.Profiles[side]);

    /// <summary>A profile's account picture as a surface, once downloaded; null for none (a guest, a picture not yet here).</summary>
    internal Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey? AvatarOf(Waddamburo.Game.Scores.ScoreProfile? profile) =>
        _avatars?.AvatarFile(profile) is { } avatar ? Titles.GetImage(avatar) : null;

    private string? _screenName, _screenFrom; // screen.name now and the one before it (screen.from)

    private readonly List<Waddamburo.Lumen.Runtime.LumenPlayer> _providerMovies = [];
    private readonly AppState _state = new();
    private readonly LumenHostValue[] _playerNames = new LumenHostValue[2];
    private readonly string?[] _boardAvatarPath = new string?[2];
    private readonly Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey[] _boardAvatarKey = new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey[2];

    private void publishAppState(FlowScene scene)
    {
        _providerMovies.Clear();
        foreach (var layer in Active.Player.Layers)
            if (layer.Player.UsesProvider)
                _providerMovies.Add(layer.Player);
        if (Overlay.Player is { UsesProvider: true } shown)
            _providerMovies.Add(shown);
        publishAppState(scene, _providerMovies);
    }

    // The indicators are told last, right before they advance: a screen or a player that came this tick shows at once.
    private void publishIndicators(LumenGameSceneInstance indicators, FlowScene scene)
    {
        _providerMovies.Clear();
        foreach (var layer in indicators.Player.Layers)
            if (layer.Player.UsesProvider)
                _providerMovies.Add(layer.Player);
        // The new screen's own flow: a switch made inside another flow's tick (the entry's dan dojo) is not its.
        publishAppState(_scenes.GetValueOrDefault(Active.Id, scene), _providerMovies);
        foreach (var movie in _providerMovies)
            movie.Emit("screen.told");
    }

    private void publishAppState(FlowScene scene, List<LumenPlayer> movies)
    {
        if (movies.Count == 0)
            return;
        var screenName = screenNameOf(scene, Active.Id);
        if (screenName != _screenName)
            (_screenFrom, _screenName) = (_screenName, screenName);
        publishAppState(movies, Active.Id, screenName, _screenFrom, boards: true);
    }

    private bool isIndicator(LumenPlayer movie)
    {
        if (_indicators is { } indicators)
            foreach (var layer in indicators.Scene.Player.Layers)
                if (layer.Player == movie)
                    return true;
        return false;
    }

    private static string screenNameOf(FlowScene flow, SceneId scene) => flow.ScreenFor(scene) switch
    {
        ScreenKind.Boot => "boot",
        ScreenKind.Attract => "attract",
        ScreenKind.Title => "title",
        ScreenKind.Demo => "demo",
        ScreenKind.Entry => "entry",
        ScreenKind.Select => "select",
        ScreenKind.Tutorial => "tutorial",
        ScreenKind.DanSelect => "danSelect",
        ScreenKind.Play => "play",
        ScreenKind.Result => "result",
        ScreenKind.Retry => "retry",
        ScreenKind.GameOver => "gameover",
        var kind => kind.ToString().ToLowerInvariant(),
    };

    private static string linkStateName(Online.LinkState state) => state switch
    {
        Online.LinkState.Checking => "checking",
        Online.LinkState.Online => "online",
        Online.LinkState.NoInternet => "noInternet",
        Online.LinkState.Unreachable => "unreachable",
        Online.LinkState.Timeout => "timeout",
        Online.LinkState.ServerError => "serverError",
        Online.LinkState.NoToken => "noToken",
        Online.LinkState.Unauthorized => "unauthorized",
        _ => "none",
    };

    // A screen's movie being loaded, before its first frame: the app's state as the screen will have it, then what its
    // flow tells its movies (FlowScene.Prepare), so a script reads them from its first line.
    private void prepareMovie(SceneId scene, Waddamburo.Lumen.Runtime.LumenPlayer movie)
    {
        if (!movie.UsesProvider || !_scenes.ContainsKey(scene))
            return;
        var flow = flowOf(scene);
        var name = screenNameOf(flow, scene);
        _providerMovies.Clear();
        _providerMovies.Add(movie);
        publishAppState(_providerMovies, scene, name, name != _screenName ? _screenName : _screenFrom, boards: false);
        flow.Prepare(scene, movie);
    }

    private void publishAppState(List<Waddamburo.Lumen.Runtime.LumenPlayer> movies, SceneId shown, string screenName, string? screenFrom, bool boards)
    {
        var screen = LumenHostValue.FromString(screenName);
        var network = LumenHostValue.FromString(Sync.Health is { } health ? linkStateName(health.State) : "none");
        static LumenHostValue number(int? value) => value is { } some ? LumenHostValue.FromNumber(some) : LumenHostValue.Undefined;
        static LumenHostValue text(string? value) => value is { } some ? LumenHostValue.FromString(some) : LumenHostValue.Undefined;
        var joined = Players.JoinedSides;
        // The screen's countdown, as its host runs it (the game's screens and ours alike).
        var timer = number(shown == FlowScenes.Entry ? Hosts.Entry?.Session?.TimeLeft
            : shown == FlowScenes.SongSelect ? Hosts.SongSelect?.Session.TimeLeft : null);
        // Song select's tab: which song of the credit comes next (the game has art for 1 to 4; home shows none).
        var stage = shown == FlowScenes.SongSelect && !Arcade.Home ? Credit.SongsPlayed + 1 : (int?)null;
        var card = Sync.Pairing?.Shown();
        // The beat of the song previewing now, for movies that move with it.
        var nowPlaying = Previews?.NowPlaying();
        var beat = nowPlaying is { } playing ? Previews!.Beats?.At(playing.Song, playing.Position) : null;
        // Audio spectrum (FFT) for visualizers: updated once per tick from the mixer's current music output.
        if (_spectrum is not null && Audio is not null && _spectrumTick != Tick)
        {
            _spectrumTick = Tick;
            // Skin shader audio only while one draws; the tick it stops sends silence once (HighResolution clears it).
            var feed = _spectrum.HighResolution || Application.SkinShadersDrawn;
            _spectrum.HighResolution = Application.SkinShadersDrawn;
            _spectrum.Update(Audio.Mixer);
            if (feed)
            {
                _spectrum.CopyAudioTextureR8(_audioTextureBytes);
                Application.UpdateAudio(_audioTextureBytes, _spectrum.HighResolution ? _spectrum.Levels : default);
            }
        }
        // Blurred song background for Entry and Song Select: keeps the previous backdrop during hover debounce so
        // switching songs crossfades smoothly, and clears when hovering a folder or leaving the menus.
        if (shown == FlowScenes.Entry)
        {
            var entrySong = Jukebox?.Song?.Descriptor ?? (nowPlaying is { } np ? FindSong(np.Song)?.Descriptor : null);
            _songBackgrounds.Select(entrySong?.BackgroundAsset);
        }
        else if (shown == FlowScenes.SongSelect)
        {
            if (nowPlaying is { } np)
                _songBackgrounds.Select(FindSong(np.Song)?.Descriptor.BackgroundAsset);
            else if (Previews?.RequestedSong is null)
            {
                var cursor = Hosts.SongSelect?.SongUnderCursor?.Descriptor;
                _songBackgrounds.Select(cursor is { AudioAsset: null } ? cursor.BackgroundAsset : null);
            }
        }
        else
        {
            _songBackgrounds.Select(null);
        }
        // The menu's music player's song (its title as the song list shows it).
        var song = Jukebox is { Active: true, Song.Descriptor: { } playingSong }
            ? (Title: jukeboxTitle(), playingSong.Artist, Jukebox.Category) : default((string? Title, string? Artist, string? Category)?);
        var hasBackground = LumenHostValue.FromBoolean(_songBackgrounds.HasBackground);
        var backgroundSlot = _songBackgrounds.ActiveSlot is { } bgSlot
            ? LumenHostValue.FromNumber(bgSlot) : LumenHostValue.Undefined;
        var fftCount = LumenHostValue.FromNumber(AudioSpectrum.BandCount);
        var noticeCount = LumenHostValue.FromNumber(Sync.Notices.Current.Count);
        var energy = LumenHostValue.FromNumber(_spectrum is not null ? Math.Round(_spectrum.Energy, 3) : 0);
        var bass = LumenHostValue.FromNumber(_spectrum is not null ? Math.Round(_spectrum.Bass, 3) : 0);
        for (var side = 0; side < 2; side++)
            _playerNames[side] = joined.Contains(side) ? LumenHostValue.FromString(TaikoGuest.Profiles[side]?.DisplayName ?? Strings.T("setup.guest"))
                : LumenHostValue.Undefined;
        // (always: names that other code tells some movies as well.)
        _state.Begin();
        _state.Set("screen.name", screen);
        _state.Set("app.platform", s_platform);
        _state.Set("app.arcade", LumenHostValue.FromBoolean(!Arcade.Home));
        _state.Set("app.language", text(Arcade.Language));
        _state.Set("allow.scores", LumenHostValue.FromBoolean(ScoresAllowed));
        _state.Set("screen.from", text(screenFrom));
        var seats = _state.Count; // seat.open, by movie
        _state.Set("stage.width", LumenHostValue.FromNumber(Waddamburo.Lumen.Rendering.LumenStage.Width), always: true);
        _state.Set("ui.scale", LumenHostValue.FromNumber(Math.Round(Waddamburo.Lumen.Rendering.LumenStage.UiScale, 3)), always: true);
        _state.Set("notices.count", noticeCount);
        var music = _state.Count;
        _state.Set("music.beat", beat is { } now ? LumenHostValue.FromNumber(now.Beat) : LumenHostValue.Undefined);
        _state.Set("music.bpm", beat is { } tempo ? LumenHostValue.FromNumber(tempo.Bpm) : LumenHostValue.Undefined);
        _state.Set("music.title", text(song?.Title));
        _state.Set("music.artist", text(song?.Artist));
        _state.Set("music.category", text(song?.Category));
        _state.Set("music.paused", LumenHostValue.FromBoolean(Jukebox?.Paused == true));
        _state.Set("music.fft.count", fftCount);
        _state.Set("music.energy", energy);
        _state.Set("music.bass", bass);
        var bands = _spectrum is not null ? _spectrum.Bands : default;
        for (var b = 0; b < AudioSpectrum.BandCount; b++)
            _state.SetItem("music.fft", b, LumenHostValue.FromNumber(b < bands.Length ? Math.Round(bands[b], 3) : 0));
        _state.Set("music.background", hasBackground);
        _state.Set("music.background.slot", backgroundSlot);
        var session = _state.Count;
        _state.Set("credits.freePlay", LumenHostValue.FromBoolean(Coins is null));
        _state.Set("credits.count", number(Coins?.Credits));
        _state.Set("credits.service", Coins is { } bank ? LumenHostValue.FromBoolean(bank.Service) : LumenHostValue.Undefined);
        _state.Set("credits.toJoin", number(Coins?.Missing(joined.Count)));
        _state.Set("credits.toPair", number(Coins?.MissingForPair(joined.Count)));
        _state.Set("credits.joinable", LumenHostValue.FromBoolean(joined.Count < 2 && !Credit.AiBattle && Credit.PartnerSide is null));
        _state.Set("credits.shown", LumenHostValue.FromBoolean(!HideArcadeHud));
        _state.Set("network.state", network);
        _state.Set("song.stages", Arcade.Home ? LumenHostValue.Undefined : LumenHostValue.FromNumber(Arcade.SongsPerSession), always: true);
        _state.Set("app.message", text((Sync.Notices.Banner ?? Arcade.AttractMessage)?.ReplaceLineEndings(" ")));
        _state.Set("timer.left", timer, always: true);
        _state.Set("timer.shown", LumenHostValue.FromBoolean(!HideArcadeHud), always: true);
        _state.Set("card.busy", LumenHostValue.FromBoolean(shown == FlowScenes.Entry && Hosts.EntryCardPending));
        _state.Set("card.ready", Arcade.Home ? LumenHostValue.Undefined : LumenHostValue.FromBoolean(Sync.CardsTaken));
        _state.Set("card.accepting", card is { } pairing ? LumenHostValue.FromBoolean(pairing.Accepting) : LumenHostValue.Undefined);
        _state.Set("card.code", text(card?.Code));
        _state.Set("card.codeSeconds", card?.Code is null ? LumenHostValue.Undefined : number(card.Value.Seconds));
        _state.Set("card.linking", text(card?.Linking));
        _state.Set("card.linkSeconds", card?.Linking is null ? LumenHostValue.Undefined : number(card.Value.Seconds));
        _state.Set("card.player", text(card?.Player ?? (shown == FlowScenes.Entry ? Hosts.Entry?.Session?.Card?.DisplayName : null)));
        for (var side = 0; side < 2; side++)
        {
            _state.Set("player.joined", LumenHostValue.FromBoolean(joined.Contains(side)), side + 1, always: true);
            _state.Set("player.name", _playerNames[side], side + 1, always: true);
            _state.Set("player.guest", LumenHostValue.FromBoolean(TaikoGuest.Profiles[side]?.Token is null), side + 1, always: true);
        }
        var end = _state.Count;
        for (var m = 0; m < movies.Count; m++)
        {
            var movie = movies[m];
            _state.Tell(movie, 0, seats);
            movie.Publish("seat.open", LumenHostValue.FromBoolean(Setup?.IsOpen == true || _playerSetup?.IsOpen == true && (movie == Hosts.Entry?.Movie || isIndicator(movie))));
            if (movie == Hosts.Entry?.Movie && providerEntry())
                publishEntryTools(movie);
            _state.Tell(movie, seats, music);
            if (!movie.Translated) // no translator of a game's movie follows the menu music, whose bands change every tick
                _state.Tell(movie, music, session);
            if (shown == FlowScenes.Entry || shown == FlowScenes.SongSelect)
            {
                movie.SetNativeFill("songBg", SongBackgroundService.CurrentSurface);
                movie.SetNativeFill("songBg0", SongBackgroundService.Slot0Surface);
                movie.SetNativeFill("songBg1", SongBackgroundService.Slot1Surface);
            }
            _state.Tell(movie, session, end);
            _state.Told(movie);
        }
        // ponytail: the boards are told on the screen's first tick, not before its first frame.
        if (!boards || shown != FlowScenes.Entry && shown != FlowScenes.SongSelect)
            return;
        // The front-end screens' parts: the timer's song tab, and each name board told its own drum's player (the
        // engine laid the boards out; the entry's centre board shows a paired card's player).
        var layers = Active.Layers;
        for (var index = 0; index < layers.Length; index++)
        {
            var movie = Active.Player.Layers[index].Player;
            if (!movie.UsesProvider || movie.Translated) // (the game's own are told by their host)
                continue;
            var definition = layers[index].Definition;
            var name = Path.GetFileNameWithoutExtension(definition.MovieId.AsSpan());
            if (name.SequenceEqual("time_counter"))
            {
                movie.Publish("song.stage", number(stage is > 4 ? 4 : stage));
                movie.Publish("song.finalStage", LumenHostValue.FromBoolean(stage >= Arcade.SongsPerSession));
            }
            else if (name.SequenceEqual("player_name"))
            {
                var side = FlowScenes.BoardSide(definition);
                var cardBoard = side is null && shown == FlowScenes.Entry && definition.Transform.Y == 185;
                movie.Publish("player.joined", LumenHostValue.FromBoolean(side is { } drum ? joined.Contains(drum)
                    : cardBoard && (card?.Player ?? Hosts.Entry?.Session?.Card?.DisplayName) is not null));
                var waiting = card?.Player ?? Hosts.Entry?.Session?.Card?.DisplayName;
                movie.Publish("player.name", side is { } own ? _playerNames[own] : cardBoard ? text(waiting) : LumenHostValue.Undefined);
                movie.Publish("player.side", side is { } boardSide ? LumenHostValue.FromNumber(boardSide) : LumenHostValue.Undefined);
                // The player's play options (they carry over from song to song): our board shows them as symbols.
                if (side is { } optionSide)
                {
                    // Online, the other player's board: their options (live as they choose them), not this game's for that drum.
                    if (optionSide == Credit.PartnerSide && Match.PartnerOptions is { } theirs)
                        SongSelect.SongSelectFlow.publishOptions(movie, theirs, 0);
                    else
                        SongSelect.SongSelectFlow.publishOptions(movie, optionSide, 0);
                }
                // Our boards show the player's avatar in their "avatar" slot (Waddamburo's accounts; a guest has none).
                if (side is { } player && joined.Contains(player) && _avatars?.AvatarFile(TaikoGuest.Profiles[player]) is { } avatar)
                {
                    if (_boardAvatarPath[player] != avatar)
                    {
                        _boardAvatarPath[player] = avatar;
                        _boardAvatarKey[player] = Titles.GetImage(avatar);
                    }
                    movie.SetNativeFill("avatar", _boardAvatarKey[player]);
                }
            }
        }
    }

    // A menu screen of ours hears every drum's hits (drum.hit, per drum: a cursor per player), and the engine plays
    // their feedback (ui.don, ui.ka), as it plays the drums in a song. The game's menus play their own.
    // OwnDrumSounds: a movie that plays them itself (drum.sounds); a drum nobody joined on is silent, as on the game.
    public LumenPlayer? OwnDrumSounds { get; set; }
}
