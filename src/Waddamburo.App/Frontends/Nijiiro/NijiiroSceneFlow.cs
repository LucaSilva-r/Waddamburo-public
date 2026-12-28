using Waddamburo.Catalog;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.App.Tools;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Providers.Stock;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;
using Waddamburo.Skins.Nijiiro.Screens;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's frontend. The attract, the dan select, AI battle's story and the results each run Nijiiro's own Lua scene
/// (<see cref="NijiiroLuaScreen"/>) over the empty scene the shell shows; the entry and Song Select are the engine's on
/// our own scripts (NijiiroSceneFlow.Entry.cs, NijiiroSceneFlow.SongSelect.cs).
/// </summary>
internal sealed partial class NijiiroSceneFlow(GameShell shell, EntryFlow entry, SongSelectFlow songSelect) : FlowScene(shell), INijiiroPlayerData
{
    private Dictionary<string, SongDescriptor>? _songs;
    private Installation? _installation;
    private NijiiroLuaScreen? _screen;
    private bool _leaving;
    private PlayRequest? _prepared; // the pick the results are told of
    private int _attract; // the attract screen shown (AttractScreens)
    private bool _gameOver;
    private int _enteredAt;
    private bool _revealing, _opening;
    private Action? _covered; // done once the cover stands closed
    private string? _lastSong, _lastTitle; // the title: another library's song's
    private readonly long[] _previousBest = new long[2];
    private bool _lastStage, _onResults;
    private readonly List<NijiiroEnsoResult> _aiPlays = [];
    private bool _rightSolo;
    private bool _joining;
    private readonly int[] _costumes = new int[2];
    private readonly int[][]?[] _guestOutfits = new int[][]?[2]; // this credit's, for players without an account
    // Beside the settings file; memory only without one.
    private readonly NijiiroRewards _rewards = new(shell.Options.ArcadePath is { } arcade
        ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcade))!, NijiiroRewards.FileName) : null);

    private sealed record Installation(NijiiroMovieSource Source, NijiiroTexturePool Textures, NijiiroMovieBuilder Builder,
        NijiiroAudioPlayer Audio, NijiiroCatalogData Catalog)
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<LumenMovieContent> _decoded = new();

        // The screens of a credit in the order they come: the attract runs meanwhile, so none loads when it opens.
        // ponytail: every movie stays up for good, as those already shown did (~230 MiB of textures); evict by screen if a
        // small GPU runs out.
        public void LoadAhead() => _ = Task.Run(() =>
        {
            foreach (var movie in Source.MoviesOf("common", "result", "ai_result").Prepend("000_default/attract/title").Where(Source.Exists))
                try
                {
                    _decoded.Enqueue(Source.Load(movie));
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException)
                {
                    // Its own screen reports it.
                }
        });

        /// <summary>One texture a tick.</summary>
        public void UploadAhead()
        {
            if (_decoded.TryPeek(out var movie) && Textures.UploadAhead(movie))
                _decoded.TryDequeue(out _);
        }
    }

    public override ScreenKind ScreenFor(SceneId scene) =>
        scene == FlowScenes.Boot ? _attract < AttractLogo ? ScreenKind.Attract : ScreenKind.Title
        : scene == FlowScenes.Entry ? ScreenKind.Entry
        : scene == FlowScenes.Result ? ScreenKind.Result
        : scene == FlowScenes.DaniSelect ? ScreenKind.DanSelect
        : ScreenKind.Select;

    private Game.Dan.DanCourseStatus[] _courses = [];

    public override void Enter(SceneId scene)
    {
        // Back from online play: the entry is as it was.
        if (Shell.Scenes.Continuing)
        {
            (_screen, _covered, _leaving, _onResults, _opening, _rightSolo) = (null, null, false, false, false, false);
            entry.Requests = entryRequests;
            entry.Enter(scene);
            return;
        }
        _leaving = false;
        _onResults = scene == FlowScenes.Result;
        if (scene == FlowScenes.Boot)
        {
            _lastStage = false;
            _card.Finish();
            // The notices and the logo open the first attract only.
            _attract = _installation is null ? 0 : AttractTitle;
        }
        _gameOver = false;
        if (scene == FlowScenes.Entry && !_joining && !(ownEntry && backToSongs))
        {
            Array.Clear(_costumes);
            Array.Clear(_guestOutfits);
            _randomUsed = false;
        }
        dress();
        // AI battle's own results, and every play of the credit for its summary.
        _installation ??= open(); // the rewards are its
        refreshMovies();
        var played = scene == FlowScenes.Result ? result() : null;
        if (scene is var entering && (entering == FlowScenes.Entry || entering == FlowScenes.Boot))
            _aiPlays.Clear();
        if (played?.Ai is not null)
            _aiPlays.Add(played);
        // A solo player's Song Select, dan select and Results show them as 1P. Gameplay uses the joined physical drum.
        _rightSolo = (scene == FlowScenes.SongSelect || scene == FlowScenes.Result || scene == FlowScenes.DaniSelect)
            && Shell.Credit.PlayerSide == 1 && !Shell.Credit.TwoPlayers;
        _songs = null; // the libraries may have changed
        _enteredAt = Shell.Tick;
        _revealing = false;
        _opening = Shell.Overlay.IsShown;
        _covered = null;
        var nijiiro = _installation;
        if (nijiiro is null)
            return;
        if (own || ownEntry)
        {
            _screen = null;
            if (own)
                enterOwn();
            else
                enterEntry();
            ownFlow!.Enter(scene);
            return;
        }
        var dan = scene == FlowScenes.Result ? Shell.Dan.Result : null;
        var (id, script) = scene == FlowScenes.AiStory ? (NijiiroScreenId.AiIntro, "ai_story/ai_story")
            : scene == FlowScenes.AiTutorial ? (NijiiroScreenId.AiIntro, "ai_tutorial/ai_tutorial")
            : scene == FlowScenes.Boot ? (NijiiroScreenId.Title, AttractScreens[_attract])
            : scene == FlowScenes.DaniSelect ? (NijiiroScreenId.DaniSelect, "dani_select/dani_select")
            : (NijiiroScreenId.Result, dan is not null ? "dani_result/DaniResult" : played?.Ai is not null ? "ai_result/AiResult" : "result/Result");
        try
        {
            if (id == NijiiroScreenId.DaniSelect)
            {
                Shell.Dan.Series = Shell.Dan.NijiiroSeries();
                _courses = NijiiroLuaScreen.DanBoards(Shell.Dan.Courses(Shell.Dan.Series));
                if (_courses.Length == 0) return;
            }
            _screen = new NijiiroLuaScreen(id, script, nijiiro.Source, nijiiro.Builder, nijiiro.Audio, nijiiro.Catalog,
                dan is null ? played : null, players: this,
                courses: id == NijiiroScreenId.DaniSelect ? _courses : null,
                medals: id == NijiiroScreenId.DaniSelect ? Shell.Dan.Bests() : null, danResult: dan,
                aiPlays: played?.Ai is not null ? _aiPlays : null);
        }
        catch (Exception exception) when (exception is Lumen.Lua.LuaException or IOException or InvalidDataException)
        {
            Console.Error.WriteLine($"Nijiiro: {script}: {exception.Message}");
            _screen = null;
        }
    }

    public override void Exit(SceneId scene)
    {
        if (ownEntry)
            exitEntry();
        ownFlow?.Exit(scene);
        if (!Shell.Scenes.Continuing)
            _installation?.Audio.StopAll();
        songRewardsShown();
        if (scene == FlowScenes.Result && Shell.Dan.Result is not null)
        {
            if (!Shell.Arcade.Home)
            {
                Shell.Players.Reset();
                Shell.Credit.SongsPlayed = 0;
            }
            Shell.Dan.Result = null;
        }
        _screen = null;
        _joining = scene == FlowScenes.SongSelect && Shell.Credit.EntryRejoined is not null;
    }

    public override void Advance(LumenInputSnapshot input)
    {
        if (ownFlow is { } flow)
        {
            _installation?.Audio.Pump();
            flow.Advance(input);
            return;
        }
        base.Advance(input);
        _installation?.Audio.Pump();
        handSongRewards();
        _screen?.Advance(input, fadeFinished: !_opening);
    }

    public override void HoldRim(int direction) => _entryMovie?.Publish("entry.held", LumenHostValue.FromNumber(direction));

    public override void Tick(FlowInput input)
    {
        _installation?.UploadAhead();
        if (ownEntry)
        {
            if (Shell.Scenes.FinishFade())
                return;
            openOwn(entry.Ready);
            readCard();
            tellEntry();
            entry.Tick(input);
            return;
        }
        if (own)
        {
            openOwn(songSelect.HasSongProvider);
            tellOwn();
            songSelect.Tick(input);
            // (Online a pick can be taken back, and becomes another request once both have one.)
            var pending = Shell.PlayRequests.Pending;
            _leaving = pending is not null;
            if (pending is not null && pending != _prepared)
                prepareResults(pending);
            _prepared = pending;
            return;
        }
        if (Shell.Scenes.FinishFade())
            return;
        // Leaving under a cover: the switch (its loading) once it stands closed.
        if (_covered is { } change)
        {
            if (Shell.Overlay.Player is not { } closing || Shell.Skin.Transitions.Covered(closing))
            {
                _covered = null;
                change();
            }
            return;
        }
        // A cover the screen was entered under (gameplay's shutter, the results' fade) opens once it is up.
        // (Only that one: a fade the shell clears as the screen comes in is gone by the next tick; later covers, the rainbow
        // over a dan course, are someone else's.)
        if (!Shell.Overlay.IsShown)
            _opening = false;
        if (_opening && Shell.Overlay.Player is { } shutter && !Shell.Scenes.FadePending
            && Shell.Tick - _enteredAt >= 2)
        {
            if (!_revealing)
            {
                Shell.Overlay.Reveal();
                _revealing = true;
            }
            else if (!shutter.IsPlaying)
            {
                Shell.Overlay.Clear();
                _opening = false;
            }
        }
        // A dan course picked: the engine's cover closes over its select and opens on gameplay.
        if (Shell.PlayRequests.Pending is not null)
        {
            songSelect.CoverPending();
            // The script runs on under the cover, and may start its music again. (A tick may still come after the screen has
            // gone: it must not silence the next one.)
            if (songSelect.MusicStopped && _screen is not null)
                _installation?.Audio.EndMusic();
            return;
        }
        if (_leaving)
            return;
        readCard();
        // Every bound drum or controller input reads as its pad's key (SdlInputBindings.Pads: 1P D F J K, 2P Z X C V); the
        // shell adds the pads to the arrows and Enter.
        // The keys down this tick are the ones pressed since the last (live presses reach the tick as pulses, not Presses).
        int? confirmedSide = null;
        var defaultSide = Shell.Players.JoinedSides.Count == 0 && Shell.Arcade.FirstControllerP2 ? 1 : Shell.Credit.PlayerSide;
        foreach (var key in input.Keys.PressedKeys)
        {
            NijiiroInputAction? action = key switch
            {
                SdlKeyboardKey.Left or SdlKeyboardKey.D or SdlKeyboardKey.Z => NijiiroInputAction.Left,
                SdlKeyboardKey.Right or SdlKeyboardKey.K or SdlKeyboardKey.V => NijiiroInputAction.Right,
                SdlKeyboardKey.Enter or SdlKeyboardKey.Space or SdlKeyboardKey.F or SdlKeyboardKey.J or SdlKeyboardKey.X
                    or SdlKeyboardKey.C => NijiiroInputAction.Confirm,
                SdlKeyboardKey.Backspace => NijiiroInputAction.Cancel,
                _ => null,
            };
            if (action is { } pressed)
            {
                var side = key switch
                {
                    SdlKeyboardKey.Z or SdlKeyboardKey.X or SdlKeyboardKey.C or SdlKeyboardKey.V => 1,
                    SdlKeyboardKey.D or SdlKeyboardKey.F or SdlKeyboardKey.J or SdlKeyboardKey.K => 0,
                    _ => defaultSide,
                };
                if (Shell.Active.Id == FlowScenes.DaniSelect && _screen is { BrowsingDan: true } picker)
                {
                    if (pressed == NijiiroInputAction.Cancel)
                    {
                        leave(FlowScenes.SongSelect, Shell.Screens.DanExitCover);
                        return;
                    }
                    if (pressed == NijiiroInputAction.Confirm && _courses.ElementAtOrDefault(picker.SelectedDan - 1) is not { Playable: true })
                    {
                        Shell.Sync.Notices.AddLocal("Course unavailable. Check the required charts.");
                        continue;
                    }
                }
                _screen?.HandleInput(pressed, mapSide(side));
                if (pressed == NijiiroInputAction.Confirm)
                    confirmedSide ??= side;
            }
        }

        var at = Shell.Active.Id;
        if (at == FlowScenes.Boot)
        {
            if (_opening)
                return;
            // A cabinet shows its notices and logo to the end; at home a drum passes them. In coin mode any credit
            // starts the entry, and the drum does nothing. A card starts it too (the entry shows it, or its error).
            if (Shell.Arcade.Home ? confirmedSide is not null || input.Skip
                : _card.Ended || _attract >= AttractTitle && (Shell.Coins is { } coins ? coins.Credits > 0 : confirmedSide is not null))
                leave(Shell.Arcade.Home ? Shell.NewEntry(confirmedSide ?? defaultSide) : FlowScenes.Entry);
            else if (_screen?.PendingTransition is not null)
                nextAttract();
            return;
        }
        // The results' script says when they are over, then the last song's shows the end screen. At home a decide leaves
        // as soon as the effects are done. In an online room they don't keep the other player waiting for long.
        if (at == FlowScenes.Result && Shell.Dan.Result is null && _screen is { } results
            && (results.ResultsOver || _gameOver
                || Shell.Lobby.Session is not null && Shell.Tick - _enteredAt >= WaddamburoResultFlow.RoomResultTicks
                || Shell.Arcade.Home && results.AwaitingNextScene && confirmedSide is not null))
        {
            if (_lastStage && !_gameOver)
            {
                _gameOver = true;
                // An AI battle credit's summary shows the end screen itself.
                if (_aiPlays.Count > 0)
                    _screen = open(NijiiroScreenId.Result, "ai_play_all/AiPlayAll", _aiPlays);
                else
                    results.ShowGameOver();
                return;
            }
            if (!_gameOver || results.GameOverShown)
            {
                // Left before the script takes a decide: the don it would have played.
                if (confirmedSide is not null && !results.ResultsOver)
                {
                    results.ForgetInput();
                    _installation?.Audio.PlaySound("se_common_v12a", "don_c", -1);
                }
                if (_lastStage)
                {
                    Shell.Players.Reset();
                    Shell.Credit.SongsPlayed = 0;
                }
                leave(_lastStage ? FlowScenes.Boot : Shell.Lobby.Session is not null ? FlowScenes.Online : FlowScenes.SongSelect, Shell.Screens.Fade);
            }
            return;
        }
        if (_screen?.PendingTransition is not { } next)
            return;
        if (_screen.Id == NijiiroScreenId.AiIntro)
        {
            leave(at == FlowScenes.AiStory ? FlowScenes.AiTutorial : FlowScenes.SongSelect);
            return;
        }
        if (at == FlowScenes.Result && Shell.Dan.Result is not null)
        {
            leave(Shell.Arcade.Home ? FlowScenes.DaniSelect : FlowScenes.Boot, Shell.Screens.Fade);
            return;
        }
        if (at == FlowScenes.DaniSelect && next == NijiiroScreenId.Enso)
        {
            if (_courses.ElementAtOrDefault(_screen.SelectedDan - 1) is { Playable: true } course)
            {
                songSelect.PlayCourse(course);
                _leaving = Shell.PlayRequests.Pending is not null;
            }
            else leave(FlowScenes.DaniSelect);
            return;
        }
        leave(next switch
        {
            NijiiroScreenId.Title => FlowScenes.Boot,
            NijiiroScreenId.Entry => FlowScenes.Entry,
            _ => FlowScenes.SongSelect,
        });
    }

    public override RenderTextureId[] Textures(RenderTextureId[] scene) => _screen is null ? scene : _installation!.Textures.All;

    public override LumenRenderSnapshot CreateSnapshot(float interpolation) =>
        _screen?.Scene.CreateRenderSnapshot(interpolation, buffer: Shell.SceneQuads) ?? base.CreateSnapshot(interpolation);

    /// <summary>
    /// The attract: the notices and logo once, then the title and the safety caution in turns.
    /// ponytail: the song intro and movies between them need event data (none in the installs seen), or a cabinet
    /// outside Japan for the demo movie (movie/attractdemo_*.wmv).
    /// </summary>
    internal static readonly string[] AttractScreens = ["attract/notice", "attract/copyright", "attract/bnlogo", "attract/title", "attract/caution"];
    internal const int AttractLogo = 2, AttractTitle = 3;

    internal static int NextAttract(int shown) => shown + 1 < AttractScreens.Length ? shown + 1 : AttractTitle;

    private void nextAttract() => fadeTo(() =>
    {
        if (_attract >= AttractTitle)
            _installation!.Audio.StopAll();
        _attract = NextAttract(_attract);
        Shell.ResetIndicatorScene(); // the icons and the message bar come with the logo
        return open(NijiiroScreenId.Title, AttractScreens[_attract]);
    });

    private NijiiroLuaScreen? open(NijiiroScreenId id, string script, IReadOnlyList<NijiiroEnsoResult>? aiPlays = null)
    {
        var nijiiro = _installation!;
        try
        {
            return new NijiiroLuaScreen(id, script, nijiiro.Source, nijiiro.Builder, nijiiro.Audio, nijiiro.Catalog, players: this, aiPlays: aiPlays);
        }
        catch (Exception exception) when (exception is Lumen.Lua.LuaException or IOException or InvalidDataException)
        {
            Console.Error.WriteLine($"Nijiiro: {script}: {exception.Message}");
            return null;
        }
    }

    private void leave(SceneId next, SceneDefinition? cover = null)
    {
        _leaving = true;
        fade(() => Shell.Scenes.Show(next), cover);
    }

    // The next of a scene's own screens, under a fade as between scenes.
    private void fadeTo(Func<NijiiroLuaScreen?> next) => fade(() =>
    {
        _screen = next();
        _enteredAt = Shell.Tick;
        _revealing = false;
        _opening = true;
    });

    private void fade(Action change, SceneDefinition? cover = null)
    {
        Shell.Overlay.Show(cover ?? Shell.Screens.Fade);
        Shell.Overlay.Cover();
        _covered = change;
    }

    // The menus' words in the player's language, song names as the title setting says (English: the game's own
    // englishUsText; Japanese where it has none).
    private Dictionary<string, string> wordlist(NijiiroCatalogProvider provider)
    {
        var words = provider.ReadWordlist(preferEnglish: Shell.Arcade.Language != "ja");
        // The mode board the game has not got.
        words["mode_select_online"] = Strings.T("nijiiro.online");
        words["mode_select_comment_online"] = Strings.T("nijiiro.online_comment");
        foreach (var (board, title, comment) in new[]
        {
            ("quick", "nijiiro.board_quick", "nijiiro.board_quick_comment"),
            ("host", "nijiiro.board_host", "nijiiro.board_host_comment"),
            ("find", "nijiiro.board_find", "nijiiro.board_find_comment"),
            ("code", "nijiiro.board_code", "nijiiro.board_code_comment"),
            ("taikonline", "nijiiro.board_taikonline", "nijiiro.board_taikonline_comment"),
            ("refresh", "nijiiro.board_refresh", "nijiiro.board_refresh_comment"),
            ("back", "nijiiro.board_back", "nijiiro.board_back_comment"),
        })
        {
            words["mode_select_" + board] = Strings.T(title);
            words["mode_select_comment_" + board] = Strings.T(comment);
        }
        words["room_host"] = Strings.T("nijiiro.room_host");
        words["room_locked"] = Strings.T("nijiiro.room_locked");
        if (Shell.Arcade.EnglishTitles != Shell.Arcade.Language is not "ja")
            foreach (var (key, text) in provider.ReadWordlist(preferEnglish: Shell.Arcade.EnglishTitles))
                if (key.StartsWith("song_", StringComparison.Ordinal))
                    words[key] = text;
        return words;
    }

    // (With an online partner beside them everyone stays on their own drum's side.)
    private int mapSide(int side) => _rightSolo && Shell.Credit.PartnerSide is null && (uint)side < 2 ? 1 - side : side;

    public NijiiroOptions Options(int side)
    {
        side = mapSide(side);
        var options = TaikoGuest.Options[side];
        return new NijiiroOptions(options.SpeedIndex, options.Doron, options.Abekobe, (int)options.Random, TaikoGuest.Tones[side],
            options.NotePosition, options.SongSkip ? 1 : 0, options.VoiceOff ? 1 : 0);
    }

    public void SetOptions(int side, NijiiroOptions options)
    {
        var tone = options.Tone is >= 0 and < 20 && ToneAllowed(side, options.Tone) ? options.Tone : 0;
        side = mapSide(side);
        TaikoGuest.Tones[side] = tone;
        TaikoGuest.Options[side] = TaikoGuest.Options[side] with
        {
            SpeedIndex = Math.Clamp(options.Speed, 0, TaikoPlayOptions.Speeds.Length - 1),
            NotePosition = Math.Clamp(options.NoteDrawAdjust, -5, 5),
            Doron = options.Doron,
            Abekobe = options.Reverse,
            Random = (TaikoRandom)Math.Clamp(options.Random, 0, 2),
            SongSkip = options.EnsoSkip != 0,
            VoiceOff = options.VoiceSkip != 0,
        };
    }

    public Waddamburo.Game.Scores.DonLook? Look(int side)
    {
        if ((uint)side >= 2) return null;
        var player = mapSide(side);
        return NijiiroLuaScreen.Preset(TaikoGuest.Profiles[player] is { } profile ? profile.Look : guestLook(side, player), _costumes[player]);
    }

    // Don-chan as 1P, Katsu-chan as 2P, with the outfits a guest may choose from.
    private Waddamburo.Game.Scores.DonLook guestLook(int shown, int player)
    {
        var don = NijiiroLuaScreen.DefaultLook;
        return (shown == 0 ? don : don with { Face = don.Body, Body = don.Face }) with
        {
            Presets = _guestOutfits[player] ??= _installation?.Catalog.GuestPresets(Random.Shared) ?? [],
        };
    }

    // What the players wear from their rewards, over the profiles they were seated with (or a newer one the server sent).
    private void dress()
    {
        receive();
        for (var side = 0; side < 2; side++)
            if (TaikoGuest.Profiles[side] is { } profile && _rewards.Apply(profile) is var dressed && dressed != profile)
                setProfile(side, dressed);
        for (var side = 0; side < 2; side++)
            if (TaikoGuest.Profiles[side] is { } profile)
                send(profile);
    }

    private readonly List<(Task<List<string>?> Answer, NijiiroRewards.Player What, long Baid)> _sent = [];

    // Puts them on the TaikOnline profile, between scenes: asked again at the next one while the server refuses (the win
    // is not verified yet) or does not answer.
    private void send(ScoreProfile profile)
    {
        if (_sent.Any(sent => sent.Baid == profile.Baid) || _rewards.Unsent(profile) is not { } unsent || Shell.Sync.ServerFor(profile) is not var (client, baid))
            return;
        var answer = Task.Run<List<string>?>(async () =>
        {
            try
            {
                return await client.NijiiroRewardsAsync(unsent.Seen, unsent.Title?.Id, unsent.Costume?.Costume, unsent.Costume?.Preset, baid).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine($"Warning REWARDS: the server did not take Nijiiro's rewards ({exception.Message}).");
                return null;
            }
        });
        _sent.Add((answer, unsent, profile.Baid));
    }

    // The answers that came since the last scene.
    private void receive()
    {
        var answered = _sent.Where(static sent => sent.Answer.IsCompleted).ToArray();
        _sent.RemoveAll(answered.Contains);
        foreach (var (answer, what, baid) in answered)
        {
            if (answer.Result is not { } refused)
                continue;
            _rewards.Sent(baid, what, refused, DateTimeOffset.UtcNow);
            for (var side = 0; side < 2; side++)
                if (TaikoGuest.Profiles[side] is { } profile && profile.Baid == baid)
                    TaikoGuest.Profiles[side] = profile with { NijiiroRewardsSeen = Math.Max(profile.NijiiroRewardsSeen ?? 0, what.Seen) };
        }
    }

    private void setProfile(int side, ScoreProfile profile)
    {
        TaikoGuest.Profiles[side] = profile;
        Shell.Don?.SetLook(side, profile.Look);
    }

    public void Wear(int side, int titleId, string title, int plate)
    {
        side = mapSide(side);
        if (TaikoGuest.Profiles[side] is { } profile)
            setProfile(side, _rewards.Wear(profile, titleId, title, plate));
    }

    public void Wear(int side, int[] costume)
    {
        side = mapSide(side);
        if (TaikoGuest.Profiles[side] is not { } profile)
            return;
        var preset = _costumes[side] - 1; // the entry's costume set: it takes the reward, and is the one worn from now on
        _costumes[side] = 0;
        setProfile(side, _rewards.Wear(profile, costume, preset >= 0 ? preset : null));
    }

    public int TitlePlate(int side) => TaikoGuest.TitlePlate(mapSide(side));

    public bool ToneAllowed(int side, int tone) =>
        TaikoGuest.Profiles.ElementAtOrDefault(mapSide(side))?.Locked?.Tones?.Contains(tone) != true;

    private NijiiroEvent? runningEvent => Shell.Events.Current is { } running
        ? new(running.Key, running.Name, Strings.T("nijiiro.event_intro", running.EndsAt.ToLocalTime().AddSeconds(-1).ToString(English ? "MMM d" : "M/d",
            System.Globalization.CultureInfo.InvariantCulture)), running.MusicIds) : null;

    private int crownCourse(int side) => TaikoGuest.LastCourse[mapSide(side)] ?? (int)TaikoCourse.Oni;

    public int Stages => Shell.Arcade.Home ? 1 : Shell.Arcade.SongsPerSession;

    // The song being picked or played; on the results, which come after it is counted, the one just played.
    public int Stage => Shell.Arcade.Home ? 1 : Math.Clamp(Shell.Credit.SongsPlayed + (_onResults ? 0 : 1), 1, Stages);


    private bool danAvailable => Shell.Dan.Ready && NijiiroScreens.Instance.DojoParts is { Count: > 0 }
        && Shell.Dan.AllSeries.Any(static series => series.Id == "green" || series.Id.StartsWith("nijiiro-20", StringComparison.Ordinal));

    // One player whose wins are kept: an account, or at home this PC's guest.
    private bool aiBattleAvailable => NijiiroScreens.Instance.AiParts is { Count: > 0 }
        && (!Shell.Arcade.Home || Shell.AiBattle.Player(Shell.Credit.PlayerSide) is not null);


    private readonly NijiiroCardTouch _card = new();

    public NijiiroCardTouch? Card => Shell.Arcade.Home ? null : _card;

    private bool cardPlaying => _card.Card is { } card && TaikoGuest.Profiles.Any(profile => profile?.Baid == card.Baid);

    private void claimCard(int side)
    {
        if (_card.Card is not { } read)
            return;
        var card = _rewards.Apply(read);
        Shell.CardClaimed(side, card);
        Shell.Don?.SetLook(side, card.Look);
    }

    // The attract (from its logo on) and the entry open the reader; the entry closes it once the mode is decided.
    public override bool AcceptsCards => !Shell.Arcade.Home && !_leaving && _card.Status == NijiiroConnectStatus.Wait
        && (Shell.Active.Id == FlowScenes.Boot || Shell.Active.Id == FlowScenes.Entry);

    private void readCard()
    {
        if (Shell.Arcade.Home || !_card.Waiting)
            return;
        if (Shell.Sync.Pairing?.Looking == true)
            _card.Read();
        else if (Shell.TakeCardFailure())
            _card.Reject();
        else if (Shell.TakeCard() is { } card)
            _card.Accept(card);
    }

    private (int Wins, int ToNextReward) aiBattleWins => Shell.AiBattle.Standing().Wins is var wins
        ? (wins, HasAccount(0) ? Math.Max(NijiiroAiResult.Next(wins) - wins, 0) : 0) : default;

    public bool TwoPlayers => Shell.Credit.TwoPlayers;

    public bool TimerFrozen => Shell.Arcade.Home || Shell.Arcade.TimerFreeze || !Shell.Options.Countdown;

    public bool English => Shell.Arcade.Language != "ja";



    public bool HasAccount(int side) => TaikoGuest.Profiles.ElementAtOrDefault(mapSide(side)) is not null;

    // A guest's is the game's own for the place they are shown in (a lone right-drum player's is 1P's).
    public string? Name(int side) => (uint)side >= 2 ? null
        : TaikoGuest.Profiles[mapSide(side)] is null && _installation?.Catalog.Wordlist.GetValueOrDefault($"name_entry_default_name_0{side + 1}")
            is { Length: > 0 } name ? name : TaikoGuest.Name(mapSide(side));

    public string? Title(int side) => (uint)side < 2 ? TaikoGuest.Title(mapSide(side)) : null;

    private IEnumerable<(long Score, int Crown)> bests(int side, int course) =>
        [.. songs().Keys.Select(song => best(side, song, course)).OfType<(long Score, int Crown)>()];

    private Dictionary<string, SongDescriptor> songs() => _songs ??= Shell.SongCatalog.Categories
        .SelectMany(static category => category.Songs)
        .Select(static entry => entry.Descriptor)
        .Where(static descriptor => descriptor.Key.Source == SongSourceKind.Nijiiro)
        .DistinctBy(static descriptor => descriptor.Key.StableId)
        .ToDictionary(static descriptor => descriptor.Key.StableId);

    private (long Score, int Crown)? best(int side, string songId, int course)
    {
        if (!songs().TryGetValue(songId, out var song) || song.Charts.FirstOrDefault(chart => chart.Course == (TaikoCourse)course) is not { } chart)
            return null;
        return Shell.Best(mapSide(side), chart.Key.ToString()) is { } kept ? (kept.Score, (int)kept.Crown) : null;
    }

    // Asked for every song shown; a finished battle clears them.
    private readonly Dictionary<(long Baid, string Chart), IReadOnlyList<int>> _sectionCrowns = [];

    private IReadOnlyList<int> sectionCrowns(long baid, SongChartDescriptor chart)
    {
        var key = chart.Key.ToString();
        if (_sectionCrowns.TryGetValue((baid, key), out var known))
            return known;
        return _sectionCrowns[(baid, key)] = Shell.Sync.Scores is { } scores && scores.ChartHashOf(key) is { } sha
            && scores.AiSectionBest(baid, sha) is { } best ? [.. best.Select(static section => section.Crown)] : [];
    }

    private NijiiroEnsoResult? result()
    {
        _sectionCrowns.Clear();
        var plays = Shell.PlayResults();
        NijiiroEnsoResult lane(int index)
        {
            var play = plays[index];
            return new NijiiroEnsoResult(_lastSong ?? "", (int)play.Course, (int)play.Score, play.Great, play.Good, play.Miss,
                play.MaxCombo, play.Rolls + play.BalloonHits, play.GaugeSegments,
                play.Cleared && !Shell.GameplayFlow.Skipped, _previousBest.ElementAtOrDefault(index), _lastStage)
                { RankedScore = (int)(Shell.Gameplay.Results.ElementAtOrDefault(index)?.Score ?? play.Score), Title = _lastTitle };
        }
        if (plays.Count == 0) return null;
        // The other lane of a battle is AI-Don's.
        if (Shell.Credit.AiBattle && Shell.AiBattle.Outcome is { } battle)
        {
            var ai = NijiiroAiResult.Of(battle, (int)plays[0].Score, Shell.GameplayFlow.Skipped, Shell.AiBattle.SectionBest,
                Shell.AiBattle.Numbers is { } numbers ? numbers.WinsBefore + (battle.Won ? 1 : 0) : null);
            if (TaikoGuest.Profiles[Shell.Credit.PlayerSide] is not { } player)
                ai = ai with { NextRewardWins = 0 }; // a guest's wins are counted, but rewards are an account's
            else if (_installation is { } installed)
            {
                ai = ai.WithRewards(installed.Catalog.AiRewards, _rewards.Seen(player));
                if (ai.Rewards is [.., var last])
                    _rewards.SetSeen(player.Baid, last.Wins);
            }
            return lane(0) with { Ai = ai };
        }
        // The song was just saved: what it gives is asked for while the scores count up.
        // ponytail: not after an AI battle (its win rewards have their own lists): those show with the next song's.
        for (var index = 0; index < plays.Count && Shell.Dan.Result is null; index++)
        {
            var side = plays.Count > 1 ? index : Shell.Credit.PlayerSide;
            if (side != Shell.Credit.PartnerSide && TaikoGuest.Profiles[side] is { } profile && Shell.Sync.ServerFor(profile) is not null)
                _songRewards.Add(new(index, profile, Shell.Sync.SongRewards(profile, creditEnd: _lastStage)));
        }
        NijiiroEnsoResult asked(int index) => lane(index) with { RewardsExpected = _songRewards.Any(asked => asked.Lane == index) };
        return asked(0) with { Second = plays.Count > 1 ? asked(1) : null };
    }

    // The rewards of the song whose results show, by lane; Handed: those on their way to the screen.
    private sealed record SongRewards(int Lane, ScoreProfile Profile, Task<List<PendingReward>> Answer)
    {
        public List<(PendingReward Reward, string NameKey)>? Handed { get; set; }
    }

    private readonly List<SongRewards> _songRewards = [];

    // TaikOnline's item types to the scripts': titles, whole costumes, bodies, heads, faces, puchi chara.
    private static int rewardType(int type) => type switch { 0 => 0, 3 => 5, 4 => 2, 5 => 1, 6 => 3, 7 => 4, _ => -1 };

    // The answers that came go to the results; a few rewards a song, as the rest wait for the next.
    private void handSongRewards()
    {
        if (_screen is not { } screen || _installation is not { } installed)
            return;
        foreach (var asked in _songRewards.Where(static asked => asked.Handed is null && asked.Answer.IsCompletedSuccessfully))
        {
            var rewards = asked.Answer.Result.Select(reward => (Reward: reward, Type: rewardType(reward.Type)))
                .Select(static entry => (entry.Reward, entry.Type, NameKey: NijiiroCatalogProvider.RewardNameKey(entry.Type, entry.Reward.Id)))
                .Where(entry => installed.Catalog.Wordlist.ContainsKey(entry.NameKey)) // a part this release does not have
                .Take(NijiiroAiResult.MostRewards).ToArray();
            asked.Handed = [.. rewards.Select(static entry => (entry.Reward, entry.NameKey))];
            screen.SetRewards(asked.Lane, [.. rewards.Select(entry => new NijiiroReward(0, entry.Type, entry.Reward.Id, entry.NameKey,
                entry.Type == 0 ? installed.Catalog.TitlePlates.GetValueOrDefault(entry.Reward.Id) : 0))]);
        }
    }

    // The results are over: what they showed is told to the server; the rest comes again.
    private void songRewardsShown()
    {
        foreach (var asked in _songRewards)
            if (asked.Handed?.Where(entry => _screen?.HasWritten(entry.NameKey) == true).Select(static entry => entry.Reward).ToList() is { Count: > 0 } shown)
                Shell.Rewards.Seen(asked.Profile, shown);
        _songRewards.Clear();
    }

    /// <summary>
    /// The Data/x64 (the folder holding lumen/) the screens come from; null: none. The first nijiiro_folder with their
    /// scripts: an older release, there for its songs, has none.
    /// </summary>
    internal static string? DataFolder(ArcadeSettings arcade)
    {
        var roots = ArcadeSettings.Folders(arcade.NijiiroFolder).Select(static folder => new NijiiroCatalogProvider(folder).Root)
            .Where(static root => Directory.Exists(Path.Combine(root, "lumen"))).ToArray();
        return roots.FirstOrDefault(static root => File.Exists(Path.Combine(root, "script", "attract", "title.tlb"))) ?? roots.FirstOrDefault();
    }

    /// <summary>Gameplay plays Nijiiro's enso movies: its loose movies load, its layout table places them.</summary>
    public static void UseEnsoMovies(DirectoryLumenMovieContentSource movies, ArcadeSettings arcade)
    {
        if (DataFolder(arcade) is not { } data)
            return;
        movies.NulmRoot = Path.Combine(data, "lumen");
        Presentation.GameGlyphs.Use(Path.Combine(data, "font"), english: arcade.Language != "ja");
        NijiiroScreens.Instance.MovieFolder = Path.Combine(data, "movie");
        try
        {
            var provider = new NijiiroCatalogProvider(data, keys: NijiiroKeys.Parse(arcade.NijiiroDatatableKey, arcade.NijiiroFumenKey));
            NijiiroScreens.Instance.Parts = provider.ReadEnsoPositions(target: 0)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.DuetParts = provider.ReadEnsoPositions(target: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.SecondParts = provider.ReadEnsoPositions(target: 1, playerNo: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.DojoParts = provider.ReadEnsoPositions(target: 2)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.AiParts = provider.ReadEnsoPositions(target: 3)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.AiSecondParts = provider.ReadEnsoPositions(target: 3, playerNo: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.RandomParts = provider.ReadRandomEnsoParts();
            NijiiroScreens.Instance.SongParts = provider.ReadSongEnsoParts(NijiiroGameplayScene.SongParts.Values.Select(static part => part.Field).Append("donBg2p"));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            Console.Error.WriteLine($"Nijiiro: no enso layout ({exception.Message}); gameplay is Waddamburo's.");
        }
    }

    private static NijiiroSongEntry[] songEntries(NijiiroCatalogProvider provider) =>
        [.. provider.ReadMusicEntries().Select(static e => new NijiiroSongEntry(e.UniqueId, e.Id, e.GenreNo, e.Stars) { AiSections = e.AiSections })];

    // The screens' movies, their textures upscaled as the settings say (gameplay's go through the shell's movie source).
    private (NijiiroMovieSource, NijiiroTexturePool) movies(string data)
    {
        _moviesUpscale = upscale;
        return (new NijiiroMovieSource(data)
        {
            Decoded = (archive, content) =>
            {
                Shell.MovieContent.Decoded?.Invoke(archive, content);
                Shell.MovieContent.Loaded?.Invoke(archive, content.Name);
            },
        }, new NijiiroTexturePool(Shell.Application) { Uploaded = Presentation.SceneTextures.QueueBc7 });
    }

    private (double Scale, bool Background) _moviesUpscale;
    private NijiiroTexturePool? _retired;

    private (double Scale, bool Background) upscale =>
        Shell.Arcade.UpscaleTextures && Shell.Upscale is { } tool ? (tool.Scale, Shell.Arcade.UpscaleThreads > 0) : default;

    // Upscaling (or its background threads, which take textures as they go up) turned on or off since the movies were
    // read: read again. The old textures go a screen later, as a held
    // frame may still show them.
    private void refreshMovies()
    {
        _retired?.Release();
        _retired = null;
        if (_installation is not { } old || _moviesUpscale == upscale)
            return;
        _retired = old.Textures;
        var (source, textures) = movies(old.Source.DataRoot);
        _installation = new Installation(source, textures, new NijiiroMovieBuilder(source, textures), old.Audio, old.Catalog);
        _installation.LoadAhead();
    }

    /// <summary><see cref="DataFolder"/>'s movies, scripts, sounds and (with the keys) its word list and songs.</summary>
    private Installation? open()
    {
        var data = DataFolder(Shell.Arcade);
        if (data is null)
        {
            Console.Error.WriteLine("Nijiiro's frontend needs nijiiro_folder (a Nijiiro installation's Data/x64) in config.cfg.");
            return null;
        }
        var catalog = NijiiroCatalogData.Empty;
        var provider = new NijiiroCatalogProvider(data, keys: NijiiroKeys.Parse(Shell.Arcade.NijiiroDatatableKey, Shell.Arcade.NijiiroFumenKey));
        try
        {
            catalog = new NijiiroCatalogData(wordlist(provider),
                songEntries(provider))
            {
                AiRewards = [.. provider.ReadAiRewards().Select(static r => new NijiiroReward(r.Wins, r.Type, r.UniqueId, r.NameKey, r.Plate))],
                TitlePlates = provider.ReadTitlePlates(),
                Folders = [.. provider.ReadFolders().Select(static f => new NijiiroFolder(f.Id, f.UniqueId, f.Songs) { Swapped = f.Swapped })],
                GuestCostumes = provider.ReadGuestCostumes(),
            };
            Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.DonMotions = provider.ReadDonMotions();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            Console.Error.WriteLine($"Nijiiro: no word list or songs ({exception.Message}); check nijiiro_datatable_key.");
        }
        // The songs the other installations have and this one doesn't (each release drops some).
        var others = ArcadeSettings.Folders(Shell.Arcade.NijiiroFolder)
            .Select(folder => new NijiiroCatalogProvider(folder, keys: provider.Keys))
            .Where(other => other.Exists && other.Root != data).ToArray();
        foreach (var other in others)
        {
            try
            {
                catalog = catalog.WithMissingSongsOf(new(wordlist(other), songEntries(other)));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
            {
                Console.Error.WriteLine($"Nijiiro: the songs of {other.Root} are left out ({exception.Message}).");
            }
        }
        NijiiroIndicators.Words = catalog.Wordlist;
        LumenPlayer.GameWord = catalog.Wordlist.GetValueOrDefault;
        if (Shell.Skin.Gameplay is Waddamburo.Skins.Nijiiro.NijiiroGameplaySkin skin)
            (skin.Wordlist, skin.English) = (catalog.Wordlist, English);
        Console.WriteLine($"Nijiiro: {catalog.Songs.Count} songs by genre: " + string.Join(", ",
            catalog.Songs.GroupBy(static song => song.GenreNo).OrderBy(static g => g.Key).Select(static g => $"{g.Key}={g.Count()}")));
        var (source, textures) = movies(data);
        var installation = new Installation(source, textures, new NijiiroMovieBuilder(source, textures), new NijiiroAudioPlayer(data, Shell.Audio)
        {
            OtherSoundRoots = [.. others.Select(static other => Path.Combine(other.Root, "sound"))],
        }, catalog);
        installation.LoadAhead();
        installation.Audio.Warm("se_common_v12a", "voice_common_v12a", "voice_entry_v12a", "voice_senkuoku_v12a", "se_daniodai_v12e", "se_result_v12a");
        return installation;
    }
}
