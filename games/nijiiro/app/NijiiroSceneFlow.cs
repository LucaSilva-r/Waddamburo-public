using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Skins.Nijiiro.Lua;
using Waddamburo.Skins.Nijiiro.Screens;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's frontend. The attract, the dan select, AI battle's story and the results each run Nijiiro's own Lua scene
/// (<see cref="NijiiroLuaScreen"/>) over the empty scene the shell shows; the entry and Song Select are the engine's on
/// our own scripts (NijiiroSceneFlow.Entry.cs, NijiiroSceneFlow.SongSelect.cs).
/// </summary>
internal sealed partial class NijiiroSceneFlow : FlowScene
{
    private readonly EntryFlow entry;
    private readonly SongSelectFlow songSelect;
    private NijiiroInstallation? _installation;
    private NijiiroLuaScreen? _screen;
    private bool _leaving;
    private PlayRequest? _prepared; // the pick the results are told of
    private int _attract; // the attract screen shown (AttractScreens)
    private bool _gameOver;
    private int _enteredAt;
    private bool _revealing, _opening;
    private Action? _covered; // done once the cover stands closed
    private bool _joining;
    private readonly NijiiroPlayers _players;
    private readonly NijiiroResults _results;

    public NijiiroSceneFlow(GameShell shell, EntryFlow entry, SongSelectFlow songSelect) : base(shell)
    {
        (this.entry, this.songSelect) = (entry, songSelect);
        // Beside the settings file; memory only without one.
        var rewards = new NijiiroRewards(shell.Options.ArcadePath is { } arcade
            ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcade))!, NijiiroRewards.FileName) : null);
        _players = new(shell, rewards);
        _results = new(shell, _players, rewards);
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
            (_screen, _covered, _leaving, _opening) = (null, null, false, false);
            (_players.OnResults, _players.RightSolo) = (false, false);
            entry.Requests = entryRequests;
            entry.Enter(scene);
            return;
        }
        _leaving = false;
        _players.OnResults = scene == FlowScenes.Result;
        if (scene == FlowScenes.Boot)
        {
            _results.LastStage = false;
            _players.Reader.Finish();
            // The notices and the logo open the first attract only.
            _attract = _installation is null ? 0 : AttractTitle;
        }
        _gameOver = false;
        if (scene == FlowScenes.Entry && !_joining && !(ownEntry && backToSongs))
        {
            _players.ForgetOutfits();
            _randomUsed = false;
        }
        _players.Dress();
        // AI battle's own results, and every play of the credit for its summary.
        openInstallation(); // the rewards are its
        _installation = _installation?.Refreshed();
        var played = scene == FlowScenes.Result ? _results.Of(_installation) : null;
        if (scene is var entering && (entering == FlowScenes.Entry || entering == FlowScenes.Boot))
            _results.AiPlays.Clear();
        if (played?.Ai is not null)
            _results.AiPlays.Add(played);
        // A solo player's Song Select, dan select and Results show them as 1P. Gameplay uses the joined physical drum.
        _players.RightSolo = (scene == FlowScenes.SongSelect || scene == FlowScenes.Result || scene == FlowScenes.DaniSelect)
            && Shell.Credit.PlayerSide == 1 && !Shell.Credit.TwoPlayers;
        _players.ForgetSongs(); // the libraries may have changed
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
                dan is null ? played : null, players: _players,
                courses: id == NijiiroScreenId.DaniSelect ? _courses : null,
                medals: id == NijiiroScreenId.DaniSelect ? Shell.Dan.Bests() : null, danResult: dan,
                aiPlays: played?.Ai is not null ? _results.AiPlays : null);
        }
        catch (Exception exception) when (exception is Skins.Nijiiro.Interpreter.LuaException or IOException or InvalidDataException)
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
        _results.RewardsShown(_screen);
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
        if (_screen is { } shown && _installation is { } files)
            _results.HandRewards(shown, files);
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
            _players.ReadCard();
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
        _players.ReadCard();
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
                _screen?.HandleInput(pressed, _players.MapSide(side));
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
                : _players.Reader.Ended || _attract >= AttractTitle && (Shell.Coins is { } coins ? coins.Credits > 0 : confirmedSide is not null))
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
            if (_results.LastStage && !_gameOver)
            {
                _gameOver = true;
                // An AI battle credit's summary shows the end screen itself.
                if (_results.AiPlays.Count > 0)
                    _screen = open(NijiiroScreenId.Result, "ai_play_all/AiPlayAll", _results.AiPlays);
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
                if (_results.LastStage)
                {
                    Shell.Players.Reset();
                    Shell.Credit.SongsPlayed = 0;
                }
                leave(_results.LastStage ? FlowScenes.Boot : Shell.Lobby.Session is not null ? FlowScenes.Online : FlowScenes.SongSelect, Shell.Screens.Fade);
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
        return open(NijiiroScreenId.Title, AttractScreens[_attract]);
    });

    private void openInstallation()
    {
        _installation ??= NijiiroInstallation.Open(Shell);
        _players.Catalog = _installation?.Catalog;
    }

    private NijiiroLuaScreen? open(NijiiroScreenId id, string script, IReadOnlyList<NijiiroEnsoResult>? aiPlays = null)
    {
        var nijiiro = _installation!;
        try
        {
            return new NijiiroLuaScreen(id, script, nijiiro.Source, nijiiro.Builder, nijiiro.Audio, nijiiro.Catalog, players: _players, aiPlays: aiPlays);
        }
        catch (Exception exception) when (exception is Skins.Nijiiro.Interpreter.LuaException or IOException or InvalidDataException)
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

    private NijiiroEvent? runningEvent => Shell.Events.Current is { } running
        ? new(running.Key, running.Name, Strings.T("nijiiro.event_intro", running.EndsAt.ToLocalTime().AddSeconds(-1).ToString(_players.English ? "MMM d" : "M/d",
            System.Globalization.CultureInfo.InvariantCulture)), running.MusicIds) : null;

    private bool danAvailable => Shell.Dan.Ready && NijiiroScreens.Instance.DojoParts is { Count: > 0 }
        && Shell.Dan.AllSeries.Any(static series => series.Id == "green" || series.Id.StartsWith("nijiiro-20", StringComparison.Ordinal));

    // One player whose wins are kept: an account, or at home this PC's guest.
    private bool aiBattleAvailable => NijiiroScreens.Instance.AiParts is { Count: > 0 }
        && (!Shell.Arcade.Home || Shell.AiBattle.Player(Shell.Credit.PlayerSide) is not null);

    // The attract (from its logo on) and the entry open the reader; the entry closes it once the mode is decided.
    public override bool AcceptsCards => !Shell.Arcade.Home && !_leaving && _players.Reader.Status == NijiiroConnectStatus.Wait
        && (Shell.Active.Id == FlowScenes.Boot || Shell.Active.Id == FlowScenes.Entry);

    private (int Wins, int ToNextReward) aiBattleWins => Shell.AiBattle.Standing().Wins is var wins
        ? (wins, _players.HasAccount(0) ? Math.Max(NijiiroAiResult.Next(wins) - wins, 0) : 0) : default;
}
