using Waddamburo.Skins.Green;
using Waddamburo.Skins.Green.Art;
using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Library;
using Waddamburo.Game.Sound;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Provider;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Flow.SongSelect;

/// <summary>
/// Song Select (normal or Waiwai): the mode-switch folder, and a chosen song's handoff: the rainbow
/// intermission covers the screen (song title in it), the charts load under it, gameplay starts.
/// Also the how-to-play folder's tutorial movie, which returns here.
/// </summary>
internal sealed class SongSelectFlow(GameShell shell, GameplayFlow gameplay, CalibrationFlow calibration) : FlowScene(shell)
{
    public override ScreenKind ScreenFor(SceneId scene) =>
        (scene == FlowScenes.Tutorial || scene == FlowScenes.WaiwaiTutorial || scene == FlowScenes.AiTutorial || scene == FlowScenes.AiStory) ? ScreenKind.Tutorial
            : scene == FlowScenes.DaniSelect ? ScreenKind.DanSelect : ScreenKind.Select;

    public override void Enter(SceneId scene)
    {
        Shell.Players.StopWatching();
        if (scene == FlowScenes.SongSelect)
        {
            // The main menu's song plays on (Play took it along, the cursor on it); else Song Select's music.
            if (Shell.Previews?.NowPlaying() is null || Shell.Credit.Waiwai || Shell.Credit.AiBattle)
                Shell.Previews?.StartBackground(Shell.Credit.Waiwai, Shell.Credit.AiBattle);
            if (Shell.Arcade.Home)
                foreach (var side in Shell.Players.JoinedSides)
                    Shell.RefreshPlayer(side); // rewards earned meanwhile (an AI battle win) show in the menu
            if (Shell.Arcade.Home && !Shell.Arcade.CustomUploadNoticeSeen
                && Shell.Select.Memory.Library is SongSourceKind.Tja or SongSourceKind.OsuLazer or SongSourceKind.OsuStable)
                Shell.CustomUploadPrompt.Open(static () => { });
            syncProvider();
        }
        else if (scene == FlowScenes.DaniSelect) // traced session30: bgm/nub/JINGLE_DANI opened as it loads
        {
            Shell.Sounds?.PlayMusic("music.dan", loop: true);
            syncProvider();
        }
        else if (scene == FlowScenes.WaiwaiTutorial)
            Shell.Sounds?.PrepareMusic("music.tutorial.waiwai", loop: true)?.Invoke();
        else if (scene == FlowScenes.AiTutorial)
            Shell.Sounds?.PrepareMusic("music.tutorial.ai", loop: true)?.Invoke();
        else if (scene == FlowScenes.AiStory) { } // its own SetBGM (JINGLE_AIBTL_PROLOGUE)
        else // the tutorial's music (traced: bgm/nub/JINGLE_DOJO opened as it loads)
            Shell.Sounds?.PlayMusic("music.tutorial", loop: true);
    }

    public override void Exit(SceneId scene)
    {
        Shell.OwnDrumSounds = null;
        if (scene == FlowScenes.Tutorial || scene == FlowScenes.WaiwaiTutorial || scene == FlowScenes.AiTutorial || scene == FlowScenes.AiStory
            || scene == FlowScenes.DaniSelect)
            Shell.Audio?.Mixer.StopBus(AudioBus.Bgm, TimeSpan.FromMilliseconds(300));
    }

    // The gameplay layout picked (skin included) when a song is chosen, its movies decoding and going
    // up to the GPU while the rainbow plays; the rainbow holds covered until they are all ready, as the
    // game does (traced: the song's scene loads under the closed rainbow, out_extra ~60 ms after).
    private sealed record Prefetched(SongKey Song, int Side, bool TwoPlayers, bool Waiwai,
        GameplaySceneComposition.ThemedSkin? Theme, SceneDefinition Scene);
    // One pick's rainbow cover: made fresh as each cover begins (and when one is abandoned), so nothing carries
    // over to the next pick (#17: a left-over preview flag cut the next song's preview).
    private sealed class Cover
    {
        public Prefetched? Prefetch;
        public Task<Prefetched>? Composing;
        public int? CoveredAt;
        public Task<AiBattleSession?>? AiSetup;
        public bool TitleReported;
        // The preview plays on under the closing rainbow until its title shows.
        public bool MusicUnderCover;
    }
    private Cover _cover = new();
    // Covered this long without the prefetch ready: load the rest the slow way.
    private const int CoverHoldLimitTicks = 600;

    // The skin lookup reads its whole archive: off the main thread, like the movies' decoding.
    private void composeGameplay(PlayRequest request)
    {
        var (category, song) = find(request.Song);
        var side = request.Players[0].Player == LocalPlayerSlot.PlayerTwo ? 1 : 0;
        // AI-don plays a lane of its own, on the battle's fixed layout (startSong picks the same scene).
        var aiBattle = Shell.Credit.AiBattle && Shell.Gameplay.Dan is null;
        var twoPlayers = request.Players.Length == 2 || aiBattle;
        // Waiwai's fixed layout (its charts only reshape the notes).
        var waiwai = Shell.Credit.Waiwai && twoPlayers && song.Descriptor.WaiwaiComposition is not null;
        var dojo = Shell.Gameplay.Dan is not null;
        _cover.Composing = Task.Run(() =>
        {
            var theme = waiwai || aiBattle ? null : Shell.Skins.Resolve(song.Descriptor, category, Shell.Arcade.GameplaySkin);
            var scene = aiBattle ? GameplaySceneComposition.CreateAiBattle(FlowScenes.Gameplay, Shell.EnsoLayout)
                : waiwai ? GameplaySceneComposition.CreateWaiwai(FlowScenes.Gameplay, Shell.EnsoLayout)
                : Shell.Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, Shell.EnsoLayout, theme, side, twoPlayers, dojo);
            return new Prefetched(request.Song, side, twoPlayers, waiwai, theme, scene);
        });
    }

    // The list's fast scrolling (when set) sees the tick's input before the movie and what it did after.
    public override void Advance(LumenInputSnapshot input)
    {
        var scroll = Shell.Arcade.FastSongScroll && Shell.Active.Id == FlowScenes.SongSelect ? Shell.Hosts.SongSelect?.Scroll : null;
        base.Advance(scroll?.Before(input, listActive: Shell.Hosts.SongSelect?.Session.CourseSelectSong is null,
            keepWheel: Shell.Hosts.SongSelect?.Session.LeavingCourseSelect == true) ?? input);
        scroll?.After();
        Shell.Hosts.Poll(Shell.Active.Id);
        // Keep provider state and request handlers synced even while an intermission or overlay owns input
        // (so a newly revealed Song Select / Dan Select finishes scanning behind the opening rainbow).
        syncProvider();
    }

    private void syncProvider()
    {
        if (Shell.Active.Id == FlowScenes.DaniSelect)
        {
            if (Shell.Active.Player.Layers.Select(static layer => layer.Player).FirstOrDefault(static movie => movie.UsesProvider) is { } ours)
                tellDanSelect(ours);
        }
        else if (Shell.Active.Id == FlowScenes.SongSelect && Shell.Hosts.SongSelect is { } host
            && Shell.Active.Player.Layers.Select(static layer => layer.Player).FirstOrDefault(static movie => movie.UsesProvider) is { } own)
        {
            tellSongSelect(own, host);
        }
    }

    private SongKey? _titled;

    public override void Tick(FlowInput input)
    {
        // Song Select's "New rewards" fades out to the reward animation (GameShell.ShowRewards).
        if (Shell.Scenes.FinishFade())
            return;
        // Leaving the tutorial: return to Song Select under the plain rainbow (without the tutorial folder).
        // The story cuts to the tutorial (traced: tutorial loads as story's out ends).
        if (Shell.Active.Id == FlowScenes.AiStory)
        {
            if (input.Escape || Shell.ScreenEnded)
                Shell.Scenes.Show(FlowScenes.AiTutorial);
            return;
        }
        if (Shell.Active.Id == FlowScenes.WaiwaiTutorial || Shell.Active.Id == FlowScenes.AiTutorial || Shell.Active.Id == FlowScenes.Tutorial)
        {
            if (input.Escape || Shell.ScreenEnded)
                Shell.Reload.Start(static () => { }, quick: false, keepMusic: false);
            return;
        }
        if (Shell.Active.Id == FlowScenes.DaniSelect)
        {
            if (input.Escape || Shell.Hosts.DanSelectChoice is { Back: true })
            {
                Shell.Reload.Start(static () => { }, FlowScenes.SongSelect, Shell.Screens.DanExitCover); // traced session31
                return;
            }
            if (Shell.Hosts.DanSelectChoice is { Board: { } board } && Shell.PlayRequests.Pending is null)
                PlayCourse(Shell.Hosts.DanBoards[board]!);
            if (Shell.PlayRequests.Pending is { } course)
                coverForGameplay(course);
            return;
        }
        // A second player joins from Song Select (one player in, the other drum's join paid for or
        // free play): back to the entry, which joins them (traced session28: SE_SELECT 0 as Song Select
        // stops, then the entry with the first player in, SetPrevious(SCENE_SONGSELECT, that drum)), under
        // the plain rainbow a folder change uses (seen on the cabinet). At home the entry opens on its player setup,
        // where both choose a profile; Enter is the player's own (menuKeys), and an online room stays one player's.
        // At home in Waddamburo's frontend a hit of the other drum joins its player (a guest) right here: Song Select
        // comes back for two on the same song. With "who's playing?" our movie asks (select.join) once its exit played.
        if (Shell.Arcade.Home && !Shell.Frontend.GameMovies && Shell.Setup is null && Shell.Players.JoinedSides.Count == 1 && input.DrumSide is { } guest
            && !Shell.Players.JoinedSides.Contains(guest) && Shell.PlayRequests.Pending is null)
        {
            Shell.Hosts.SongSelect?.RememberCurrentSong();
            Shell.Sounds?.Play("select.join");
            // The entry's "who's playing?" with the players in and that drum choosing (an account, a code, Sign in);
            // the songs come back once it is chosen.
            if (Shell.Setup is { } setup)
            {
                Shell.Credit.EntryTrigger = 3;
                setup.Rejoin(guest, toSongs: true);
                Shell.Scenes.FadeTo(FlowScenes.Entry);
            }
            else
                Shell.Reload.Start(() => Shell.Players.Join(guest), FlowScenes.SongSelect);
            return;
        }
        if ((!Shell.Arcade.Home || Shell.Frontend.GameMovies && Shell.Room.Session is null && !input.Keys.IsDown(SdlKeyboardKey.Enter))
            && Shell.Players.JoinedSides.Count == 1 && input.DrumSide is { } joining
            && !Shell.Players.JoinedSides.Contains(joining) && Shell.PlayRequests.Pending is null
            && (Shell.Coins is null || Shell.Coins.Missing(1) == 0))
        {
            // As on the cabinet, also from the difficulty selector; Song Select comes back on that song.
            Shell.Hosts.SongSelect?.RememberCurrentSong();
            Shell.Sounds?.StopAll();
            Shell.Sounds?.Play("select.join");
            var first = Shell.Players.JoinedSides.Min;
            Shell.Reload.Start(() =>
            {
                if (Shell.RejoinPlayerSetup(joining))
                    return;
                Shell.Credit.EntryTrigger = joining; // SCENE_TRIGGER_DON_1P / _2P
                Shell.Credit.EntryRejoined = first;
                if (Shell.Indicators is Waddamburo.Skins.Green.Screens.SystemIndicators indicators)
                    indicators.Rejoin = true;
            }, FlowScenes.Entry);
            return;
        }
        if (Shell.Hosts.SongSelect?.Session.TutorialRequested == true)
        {
            var next = Shell.Credit.Waiwai ? FlowScenes.WaiwaiTutorial
                : Shell.Credit.AiBattle ? FlowScenes.AiTutorial
                : FlowScenes.Tutorial;
            Shell.Reload.Start(() =>
            {
                if (Shell.Credit.Waiwai)
                    Shell.Credit.WaiwaiTutorialSeen = true;
                else if (Shell.Credit.AiBattle)
                    Shell.Credit.AiTutorialSeen = true;
                else
                {
                    Shell.Credit.TutorialSeen = true;
                    // Home: once is enough (Green offers it every credit until watched; a PC has one endless credit).
                    if (Shell.Arcade.Home && !Shell.Arcade.TutorialSeen)
                        Shell.SaveArcade(Shell.Arcade with { TutorialSeen = true });
                }
            }, next, quick: false);
            return;
        }
        if (Shell.Hosts.SongSelect?.Session.DanRequested == true)
        {
            Shell.Sounds?.Play("select.dan");
            // The series spine picked at home; a cabinet has only the one its operator set, and no spines.
            Shell.Dan.Series = Shell.Hosts.SongSelect!.Session.DanSeriesPicked ?? Shell.Arcade.DanSeries;
            Shell.Catalog.Replace(Shell.Screens.DaniSelect(Shell.Credit.PlayerSide));
            Shell.Reload.Start(static () => { }, FlowScenes.DaniSelect, Shell.Screens.DanCover);
            return;
        }
        // The rainbow's song title rasterizes in the background (large at 4K): started as the
        // difficulty selector opens, so it is there when the rainbow closes.
        if (Shell.Hosts.SongSelect?.Session.CourseSelectSong is { } picked && _titled != picked.Descriptor.Key)
        {
            _titled = picked.Descriptor.Key;
            _ = Shell.Titles.Resolve(Shell.Titles.GetTransitionTitle(picked));
        }
        finishComposing();
        // The mode-switch folder: reload as the other song select (normal <-> Waiwai) under the rainbow.
        if (Shell.Hosts.SongSelect?.Session.ModeSwitchRequested == true)
        {
            var waiwai = !Shell.Credit.Waiwai;
            Shell.Reload.Start(() => Shell.Credit.Waiwai = waiwai,
                quick: false,
                keepMusic: false,
                scene: Shell.Screens.SongSelect(Shell.Players.SongSelectSides, waiwai, Shell.Credit.AiBattle));
            return;
        }
        if (switchLibrary() || calibrate())
            return;
        // A choice in a Group or Sort folder (osu! and Wii libraries): applied, saved, Song Select reloading on that folder.
        if (Shell.Hosts.SongSelect?.Session.BrowsePicked is (var control, var value))
        {
            Shell.Reload.Start(() => pickBrowse(control, value));
            return;
        }
        // P marks the song under the cursor (or in course select) favourite, or unmarks it; the heart button shows
        // which (no notice). The keys are one-tick pulses.
        if (GameActions.Down(input.Keys, GameAction.Favourite) && Shell.Hosts.SongSelect is { } select
            && (Shell.Frontend.GameMovies && !HasSongProvider ? select.ToggleFavourite() is null : toggleFavourite() is not null))
            Console.WriteLine("Favourite: the cursor is on no song.");
        // H copies the song's charts as custom dan dojo entries ({ "hash": ... } per course) for the Dani folder's files.
        // ponytail: a plain keyboard key, not a bindable button; hashing an unhashed chart blocks for its parse.
        if (input.Keys.IsDown(Waddamburo.Platform.Sdl.SdlKeyboardKey.H) && Shell.Hosts.SongSelect?.SongUnderCursor is { } hashed)
        {
            var lines = hashed.Descriptor.Charts.Where(static chart => chart.Course is not null)
                .Select(chart => (chart, hash: Shell.ChartHashes.HashAsync(chart).AsTask().GetAwaiter().GetResult()))
                .Where(static entry => entry.hash is not null)
                .Select(entry => $"{{ \"hash\": \"{entry.hash}\", \"title\": \"{System.Text.Json.JsonEncodedText.Encode($"{hashed.Descriptor.Title.Primary} ({entry.chart.Course})")}\" }},");
            if (Waddamburo.Platform.Sdl.SdlApplication.SetClipboard(string.Join('\n', lines)))
                Shell.Sync.Notices.AddLocal(Strings.T("song_select.hashes_copied", hashed.Descriptor.Title.Primary), lifetime: TimeSpan.FromSeconds(6));
        }
        // Online, a guest only plays the host's song; a chooser's pick may wait for the other's course in the lobby.
        if (Shell.PlayRequests.Pending is { } request && Shell.Match.Accept(request) && !Shell.OnlineMode.WaitsInLobby())
            coverForGameplay(request);
    }

    // The gameplay layout, composed in the background, starts decoding.
    private void finishComposing()
    {
        if (_cover.Composing is not { IsCompleted: true } composed)
            return;
        // Slow storage: the files are read once the rainbow stands still, where loading cannot be seen (its cover stuttered).
        if (_cover.CoveredAt is null)
            return;
        _cover.Composing = null;
        if (composed.IsCompletedSuccessfully)
        {
            _cover.Prefetch = composed.Result;
            Shell.Scenes.Prefetch(_cover.Prefetch.Scene);
            Console.WriteLine($"Prefetching gameplay for '{_cover.Prefetch.Song}' at tick {Shell.Tick}.");
        }
    }

    /// <summary>The rainbow over a pick goes, and Song Select comes back without it (an online host giving up waiting).</summary>
    public void CancelCover()
    {
        AbandonCover();
        // The online lobby (a guest's course pick) stays as it is under the rainbow. Song Select starts over: its movie
        // stood still on the decided course.
        if (Shell.Active.Id == FlowScenes.SongSelect && !Shell.Reload.Busy)
            Shell.Reload.Start(static () => { }, FlowScenes.SongSelect, Shell.Screens.Fade);
        else if (Shell.Active.Id != FlowScenes.Online)
            Shell.Scenes.Show(FlowScenes.SongSelect);
    }

    /// <summary>
    /// Another screen's pending play (the online lobby's course pick): the same rainbow, the wait for the other player and
    /// the song as a pick on Song Select. Each tick while that screen is up.
    /// </summary>
    public void CoverPending()
    {
        // The chooser's own pick stays in the lobby until the other player's course comes.
        if (Shell.PlayRequests.Pending is { } request && Shell.Match.Accept(request) && !Shell.Match.WaitingForTheirCourse)
            coverForGameplay(request);
    }

    /// <summary>
    /// The rainbow over a pick goes with its pending play (back to the title mid-cover too): the next pick starts a fresh
    /// transition. A rainbow left mid-cover made every later pick wait on it, with no song ever starting.
    /// </summary>
    public void AbandonCover()
    {
        Shell.PlayRequests.CancelPending();
        Shell.Overlay.Clear();
        gameplay.ResetRainbow();
        _cover = new Cover();
    }

    private void stopMusic()
    {
        Shell.Previews?.Silence();
        Shell.Audio?.Mixer.StopBus(AudioBus.Preview, TimeSpan.FromMilliseconds(20));
        Shell.Audio?.Mixer.StopBus(AudioBus.Bgm, TimeSpan.FromMilliseconds(20));
    }


    // The pending play's rainbow, and gameplay under it once it covers the screen.
    private void coverForGameplay(PlayRequest request)
    {
        finishComposing();
        var rainbow = gameplay.Rainbow;
        if (rainbow.State is RainbowTransitionState.Idle or RainbowTransitionState.Complete)
        {
            Shell.ReportDiagnostics();
            gameplay.RainbowTitle = Shell.Titles.GetTransitionTitle(find(request.Song).Song, GameplayFlow.ModeText(request));
            _ = Shell.Titles.Resolve(gameplay.RainbowTitle.Value);
            rainbow.Begin(Shell.Tick, Shell.Credit.Waiwai ? RainbowTransitionSequence.WaiwaiLeadInTicks : null);
            _cover = new Cover();
            composeGameplay(request);
            Console.WriteLine($"Queued rainbow cover for '{request.Song}' at tick {Shell.Tick}.");
        }
        if (rainbow.ShouldStartCover(Shell.Tick))
        {
            var player = Shell.Overlay.Show(Shell.Screens.Rainbow);
            var song = find(request.Song).Song.Descriptor;
            player.Publish("song.title", LumenHostValue.FromString(song.Title.English ?? song.Title.Primary));
            player.Publish("song.subtitle", song.Subtitle is { Length: > 0 } subtitle ? LumenHostValue.FromString(subtitle) : LumenHostValue.Undefined);
            Shell.Skin.Transitions.ShowTitle(player,
                gameplay.RainbowTitle ?? throw new InvalidOperationException("Rainbow transition has no song title."));
            // Traced session30: a course's first song opens under the plain rainbow, no title.
            Shell.Overlay.Cover(title: Shell.Gameplay.Dan is null);
            rainbow.StartCover();
            // The song's preview plays on under the closing rainbow and stops as its title appears (#17); a course's
            // plain rainbow has no title: it stops now.
            _cover.MusicUnderCover = Shell.Gameplay.Dan is null;
            if (!_cover.MusicUnderCover)
                stopMusic();
            Console.WriteLine($"Rainbow cover started at tick {Shell.Tick}.");
        }
        if (_cover.MusicUnderCover && (Shell.Overlay.Player is not { } closing || Shell.Skin.Transitions.TitleShown(closing) || _cover.CoveredAt is not null
            || rainbow.State is RainbowTransitionState.Idle or RainbowTransitionState.Complete))
        {
            _cover.MusicUnderCover = false;
            stopMusic();
            Console.WriteLine($"Song Select music stopped as the rainbow's title appeared, at tick {Shell.Tick}.");
        }
        var titleReady = gameplay.RainbowTitle is { } title && Shell.Titles.Resolve(title) is not null;
        if (titleReady && !_cover.TitleReported && rainbow.State is not RainbowTransitionState.Idle)
        {
            _cover.TitleReported = true;
            Console.WriteLine($"Rainbow title ready at tick {Shell.Tick}.");
        }
        if (Shell.Overlay.Player is { } cover && rainbow.FinishCoverWhenStopped(cover.IsPlaying, Shell.Tick))
            _cover.CoveredAt = Shell.Tick;
        // Online: held on the song title until the other player has picked, then it plays with them.
        if (_cover.CoveredAt is not null)
        {
            if (Shell.Match.Together(request) is not { } together)
                return;
            request = together;
            if (Shell.Credit.AiBattle)
            {
                _cover.AiSetup ??= prepareBattle(request, Shell.Hosts.SongSelect?.SupportLevel ?? 0,
                    Shell.Hosts.SongSelect?.ShownSupportCounts.ElementAtOrDefault((int)request.Players[0].Course) ?? 0);
                if (!_cover.AiSetup.IsCompleted) return;
            }
        }
        // Held on the song title (shown) until the song's scene is decoded and uploaded (then its switch is quick).
        // The play's later screens (results, the way out) too: nothing loads during the song.
        if (_cover.CoveredAt is { } coveredAt && ((titleReady && _cover.Prefetch is not null && _cover.Composing is null && Shell.Scenes.PrefetchReady
                    && Shell.Scenes.WarmReady)
                || Shell.Tick - coveredAt >= CoverHoldLimitTicks))
        {
            if (Shell.Tick - coveredAt >= CoverHoldLimitTicks)
                Console.Error.WriteLine("The song's scene was not ready in time; loading the rest now.");
            Console.WriteLine($"Rainbow held covered {Shell.Tick - coveredAt} tick(s) for the song's scene.");
            _cover.CoveredAt = null;
            startSong(request);
        }
    }

    private async Task<AiBattleSession?> prepareBattle(PlayRequest request, int pick, int offered)
    {
        if (Shell.Autoplay || Shell.DevAutoplay || request.Review is not null) return null;
        var player = request.Players[0];
        try
        {
            var source = await Shell.Assets.LoadChartAsync(player.Chart, player.ChartAsset).ConfigureAwait(false);
            var level = SupportInfo.SupportPick(ChartSimplifier.LevelOf(player.Course), offered, pick);
            var support = pick > 0 && ChartSimplifier.SourceCourse(level) == player.Course ? level : 0;
            var chart = support == 0 ? source : ChartSimplifier.Simplify(source, support);
            var session = await Shell.Sync.BeginAiBattleAsync(TaikoGuest.Profiles[(int)player.Player],
                ChartHash.Compute(chart, player.Course), ChartHash.Compute(source, player.Course), player.Course,
                player.Options.Bits, support).ConfigureAwait(false);
            // No answer (offline): the battle uploads later and the server verifies it then.
            if (session is { Ranked: false })
                Shell.Sync.Notices.Add(new Waddamburo.Services.Online.Notice("ai-unranked", Waddamburo.Services.Online.NoticeSource.Local,
                    Waddamburo.Services.Online.NoticeSeverity.Info,
                    Strings.T("notice.ai_unranked"), DateTimeOffset.UtcNow));
            return session;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException
            or OverflowException or ArgumentException)
        {
            Console.Error.WriteLine($"AI battle setup unavailable: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// The back button on Song Select / Dan Select: our movie hears select.back and steps back itself (true); the
    /// game's movie has no such step (false).
    /// </summary>
    public bool Back()
    {
        if (Shell.Active.Id == FlowScenes.DaniSelect)
        {
            if (_danMovie is not { } danMovie || !ReferenceEquals(_danScene, Shell.Active) || _danRows is null)
                return false;
            danMovie.Emit("select.back");
            return true;
        }
        if (_songMovie is not { } movie || !ReferenceEquals(_songScene, Shell.Active) || _songRows is null)
            return false;
        movie.Emit("select.back");
        return true;
    }

    // Back from the top of the list: the player entry (its pause menu goes on to the title).
    private string? backToTitle()
    {
        if (Shell.Room.Session is not null)
            return Shell.OnlineMode.LeaveSongSelect();
        // A cabinet's credit only goes forward (the original has no way back from its list): back stops at the top.
        if (!Shell.Arcade.Home)
            return "an arcade's Song Select has no way back";
        return Shell.BackToEntry();
    }

    // A Group or Sort choice: kept for the next Song Select and saved in config.cfg.
    private void pickBrowse(SongBrowseControl control, string value)
    {
        var browse = Shell.SelectMemory.PickBrowse(control, value);
        Shell.Arcade = Shell.Arcade with { OsuBrowse = browse };
        if (Shell.Options.ArcadePath is { } path)
        {
            try
            {
                ArcadeSettings.SaveMenuSettings(path, Shell.Arcade);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error SETTINGS_SAVE: {exception.Message}");
            }
        }
        Console.WriteLine($"Song Select: group by {SongBrowse.Name(browse.Group)}, sort by {SongBrowse.Name(browse.Sort)}.");
    }

    // A library folder (home mode): Song Select reloads listing that library.
    private bool switchLibrary()
    {
        if (Shell.Hosts.SongSelect?.Session.LibraryRequested is not { } library)
            return false;
        enterLibrary(library, () => Shell.Reload.Start(() => Shell.SelectMemory.Library = library));
        return true;
    }

    private void enterLibrary(SongSourceKind library, Action enter)
    {
        if (!Shell.Arcade.CustomUploadNoticeSeen && library is SongSourceKind.Tja or SongSourceKind.OsuLazer or SongSourceKind.OsuStable)
            Shell.CustomUploadPrompt.Open(enter);
        else
            enter();
    }

    internal void ShowSearch(SongSearchResults results)
    {
        // Nothing found: no folder (and the last search's goes too).
        if (results.Songs.Count == 0)
        {
            if (Shell.SelectMemory.Search is null)
                return;
            results = null!;
        }
        if (Shell.Frontend.GameMovies && HasSongProvider)
            rebuild(() => Shell.SelectMemory.Search = results, openSearch: results is not null);
        else
            Shell.Reload.Start(() => Shell.SelectMemory.Search = results);
    }

    // The audio calibration (asked for in the settings): the plain rainbow covers the screen and the
    // music stops (only its clicks should sound), the calibration lane loads under it, and it opens there.
    private bool _coveringForCalibration;

    private bool calibrate()
    {
        if (!_coveringForCalibration)
        {
            if (!calibration.Requested)
                return false;
            _coveringForCalibration = true;
            Shell.Audio?.Mixer.StopBus(AudioBus.Preview, TimeSpan.FromMilliseconds(20));
            Shell.Audio?.Mixer.StopBus(AudioBus.Bgm, TimeSpan.FromMilliseconds(300));
            Shell.Overlay.Show(Shell.Screens.Rainbow);
            Shell.Overlay.Cover();
            return true;
        }
        if (Shell.Overlay.Player is { IsPlaying: true })
            return true;
        _coveringForCalibration = false;
        Shell.Catalog.Replace(calibration.Scene());
        Shell.Scenes.Show(FlowScenes.Calibration);
        Shell.Overlay.Reveal();
        return true;
    }

    private DanCourseStatus? _course;

    // Our song select (it reads the provider): the catalog as library rows (its folders, their songs, a chart per
    // course), each request doing what the game's call for that step does (SongSelectHostBinding.Own…).
    private sealed record FolderTag(int Folder, bool Choice);
    private sealed record SongTag(int Folder, int Song);
    // A chart: its index in its song's Charts, and its course (an osu! set's many charts are all Oni).
    private sealed record ChartTag(int Folder, int Song, int Chart, int Course);
    // A library's folder (our tree lists every library, its genres inside).
    private sealed record LibraryTag(SongSourceKind Library);
    private const int BackEvery = 10;
    // The library open last: the next Song Select opens it (when it starts on no song).
    private SongSourceKind? _openLibrary;
    internal bool HasSongProvider => _songMovie is not null && _songRows is not null && ReferenceEquals(_songScene, Shell.Active);

    internal bool BrowsingGreenList => _songMovie?.ReadScriptValue("_global.SS.mode") is "list";

    internal bool GreenSongFocused => _songMovie?.ReadScriptValue("_global.SS.songFocused") is true;

    internal void PublishNavigation(int direction, bool enabled, int toolbarRight)
    {
        _songMovie?.Publish("select.toolbar", LumenHostValue.FromNumber(toolbarRight));
        _songMovie?.Publish("select.pointer", LumenHostValue.FromBoolean(enabled));
        _songMovie?.Publish("select.held", LumenHostValue.FromNumber(direction));
    }

    private LumenPlayer? _songMovie;
    private LibraryRows? _songRows;
    private const int SongSelectSeconds = 100; // the game's song select asks StartTimer(100)

    private static bool toneAvailable(int side, int tone) =>
        tone == 0 || TaikoGuest.Profiles[side]?.Locked?.Tones?.Contains(tone) != true;

    private string? chooseTone(int side, int tone, bool preview, bool play)
    {
        if (tone < 0 || tone >= (Shell.Sounds?.Set.Tones.Count ?? 0) || !toneAvailable(side, tone))
            return $"drum {side + 1} cannot use drum sound {tone}";
        if (!preview)
        {
            TaikoGuest.Tones[side] = tone;
            _songMovie?.Publish("player.tone", LumenHostValue.FromNumber(tone), side + 1);
        }
        if (preview && Shell.GreenSounds is { } green)
            green.Frontend.PreviewTone(tone, Shell.Credit.TwoPlayers ? side : null);
        else if (play)
            Shell.Sounds?.Play(new SoundRequest("drum.don", side, tone));
        return null;
    }

    private LumenGameSceneInstance? _songScene;

    // Our song select's options menu (Green's sets them on its course boards): one step of a drum's option.
    private static string? stepOption(LumenPlayer movie, int side, string option, int step)
    {
        if (TaikoGuest.Options[side].Step(option, step) is not { } next)
            return $"no option '{option}' (speed, doron, abekobe, random, shinuchi)";
        TaikoGuest.Options[side] = next;
        publishOptions(movie, side);
        return null;
    }

    // player.speed and the others, as gameplay tells them (drum: the player's number; 0 a drum's own movie, a name board).
    internal static void publishOptions(LumenPlayer movie, int side, int? drum = null) =>
        publishOptions(movie, TaikoGuest.Options[side], drum ?? side + 1);

    internal static void publishOptions(LumenPlayer movie, TaikoPlayOptions options, int to)
    {
        movie.Publish("player.speedIndex", LumenHostValue.FromNumber(options.SpeedIndex), to);
        movie.Publish("player.speed", LumenHostValue.FromNumber(options.ScrollSpeed), to);
        movie.Publish("player.doron", LumenHostValue.FromBoolean(options.Doron), to);
        movie.Publish("player.abekobe", LumenHostValue.FromBoolean(options.Abekobe), to);
        movie.Publish("player.random", LumenHostValue.FromNumber((int)options.Random), to);
        movie.Publish("player.shinuchi", LumenHostValue.FromBoolean(options.Shinuchi), to);
    }

    private void tellSongSelect(LumenPlayer movie, ISongSelectScreen host)
    {
        if (movie != _songMovie)
        {
            // Another showing of the screen starts its list again; the same one with its movie swapped (a skin's
            // package saved while it is up) keeps it: the new movie has the rows already (LumenGameSceneInstance.Swap).
            if (!ReferenceEquals(_songScene, Shell.Active))
                (_songRows, _rebuilding) = (null, null);
            (_songMovie, _songScene) = (movie, Shell.Active);
            if (_songRows is not null && Shell.Frontend.GameMovies)
                GreenLibraryArt.Bind(movie, host.Session, Shell.Credit.AiBattle);
            if (Shell.Frontend.GameMovies && Shell.Arcade.Home)
                foreach (var action in new[] { "scores.show", "search.open", "favourite.toggle", "notices.open", "app.back" })
                {
                    var name = "songTool_" + action;
                    movie.SetInstanceOverlay(name, new(name), new(-33, -33, 70, 70));
                }
            string? rows(Func<LibraryRows, string?> act) => _songRows is { } loaded ? act(loaded) : "the list is not set up yet";
            static int? at(LumenHostValue[] arguments, int index) =>
                arguments.Length > index && arguments[index].Kind == LumenHostValueKind.Number ? (int)arguments[index].AsNumber() : null;
            new WdRequests("select")
                .Handle("rows.window", arguments => at(arguments, 0) is { } first && at(arguments, 1) is { } count
                    ? rows(loaded => loaded.Window(first, count)) : "rows.window takes the first row and how many")
                .Handle("select.row", arguments => at(arguments, 0) is { } row ? rows(loaded => selectSongRow(loaded, host.Session, row)) : "select.row takes a row")
                .Handle("row.open", arguments => at(arguments, 0) is { } row ? rows(loaded => opened(loaded, openSongRow(loaded, host.Session, row))) : "row.open takes a row")
                .Handle("row.close", arguments => at(arguments, 0) is { } row ? rows(loaded => closeSongRow(loaded, host.Session, row)) : "row.close takes a row")
                .Handle("row.art", arguments => at(arguments, 0) is { } row && arguments.Length > 2
                    && arguments[1].Kind == LumenHostValueKind.Text && arguments[2].Kind == LumenHostValueKind.Text
                    ? rows(loaded => drawRowArt(loaded, host.Session, movie, row, arguments[1].AsString(), arguments[2].AsString()))
                    : "row.art takes a row, a fill slot and an art form")
                .Handle("stars.choose", arguments => at(arguments, 0) is { } stars and >= 0 and < 40
                    ? rows(loaded => chooseStars(loaded, host.Session.Catalog, stars)) : "stars.choose takes an index of stars.songs (0 to 39)")
                .Handle("song.preview", _ => rows(loaded => previewSong(loaded, host.Session)))
                .Handle("song.start", _ => rows(loaded => startSong(loaded, host.Session)))
                .Handle("select.propose", _ => rows(loaded => proposeSong(loaded, host.Session, movie)))
                .Handle("select.unpick", _ => Shell.Match.Unpick() ? null : "no pick of this player's waits for the other's course")
                .Handle("select.hover", arguments =>
                {
                    if (at(arguments, 0) is not { } board)
                        Shell.Match.NotHovering();
                    else
                        Shell.Match.Hovering(board, at(arguments, 1) ?? 0, arguments.Length > 2 && arguments[2].Kind == LumenHostValueKind.Boolean
                            && arguments[2].AsBoolean(), at(arguments, 3) is 2 ? 1 : 0);
                    return null;
                })
                .Handle("select.ready", _ =>
                {
                    if (host is ProviderSongSelect { WaitForTitle: true } provider)
                    {
                        provider.WaitForTitle = false;
                        provider.Session.StartCountdown(SongSelectSeconds);
                    }
                    return null;
                })
                .Handle("select.extend", arguments => arguments is [{ Kind: LumenHostValueKind.Text } phase]
                    && host.Session.ExtendCountdown(phase.AsString()) ? null : "no extension due for this phase")
                .Handle("drum.sounds", arguments =>
                {
                    Shell.OwnDrumSounds = arguments is [{ Kind: LumenHostValueKind.Boolean } on] && !on.AsBoolean() ? movie : null;
                    return null;
                })
                .Handle("select.course", chooseCourse)
                .Handle("select.support", arguments => at(arguments, 0) is { } level and >= 0 and <= 3
                    ? chooseSupport(host, level) : "select.support takes a support level (0 to 3)")
                .Handle("select.chart", chooseChart)
                .Handle("chart.art", arguments => at(arguments, 0) is { } chart && arguments.Length > 1 && arguments[1].Kind == LumenHostValueKind.Text
                    ? drawChartArt(movie, chart, arguments[1].AsString(), arguments.Length > 2 && arguments[2].Kind == LumenHostValueKind.Text
                        && arguments[2].AsString() == "detail") : "chart.art takes a chart, a fill and optionally \"detail\"")
                .Handle("select.join", joinFromSongs)
                .Handle("select.menu", _ =>
                {
                    Shell.OpenMenu();
                    return null;
                })
                .Handle("select.title", _ => backToTitle())
                .Handle("scores.show", _ => Shell.OpenScores() ? null : "no leaderboard here (off a song, or two players)")
                .Handle("search.open", _ => Shell.OpenSearch() ? null : "the search can't open now (a song starting, or it is open)")
                .Handle("favourite.toggle", _ => toggleFavourite())
                .Handle("tone.preview", arguments => at(arguments, 0) is { } tone && at(arguments, 1) is { } drum and (1 or 2)
                    ? chooseTone(drum - 1, tone, preview: true, play: true) : "tone.preview takes a tone and a drum (1 or 2)")
                .Handle("tone.choose", arguments => at(arguments, 0) is { } tone && at(arguments, 1) is { } drum and (1 or 2)
                    && (arguments.Length == 2 || arguments.Length == 3 && arguments[2].Kind == LumenHostValueKind.Boolean)
                    ? chooseTone(drum - 1, tone, preview: false, play: arguments.Length == 2 || arguments[2].AsBoolean())
                    : "tone.choose takes a tone, a drum (1 or 2) and optionally whether to play it")
                .Handle("options.step", arguments => arguments.Length > 0 && arguments[0].Kind == LumenHostValueKind.Text
                    && at(arguments, 1) is { } step && at(arguments, 2) is { } drum and (1 or 2)
                    ? stepOption(movie, drum - 1, arguments[0].AsString(), step) : "options.step takes an option, a step and a drum (1 or 2)")
                .Install(Shell.Active.Player.Layers.Select(static layer => layer.Player));
            for (var index = 0; index < TaikoPlayOptions.Speeds.Length; index++)
                movie.PublishItem("options.speeds", index, LumenHostValue.FromNumber(TaikoPlayOptions.Speeds[index]));
            // A stable tone id across players, even when each has unlocked a different set.
            var tones = Shell.Sounds?.Set.Tones ?? [];
            movie.Publish("tone.count", LumenHostValue.FromNumber(tones.Count));
            for (var index = 0; index < tones.Count; index++)
                movie.PublishItem("tone.name", index, LumenHostValue.FromString(tones[index]));
            for (var side = 0; side < 2; side++)
            {
                for (var index = 0; index < tones.Count; index++)
                    movie.PublishItem("tone.available", index, LumenHostValue.FromBoolean(toneAvailable(side, index)), side + 1);
                if (tones.Count > 0 && (TaikoGuest.Tones[side] >= tones.Count || !toneAvailable(side, TaikoGuest.Tones[side])))
                    TaikoGuest.Tones[side] = 0;
                movie.Publish("player.tone", LumenHostValue.FromNumber(TaikoGuest.Tones[side]), side + 1);
                movie.Publish("player.showOni", LumenHostValue.FromBoolean(Shell.Arcade.ShowOni || TaikoGuest.Mania[side]), side + 1);
                movie.Publish("player.lastCourse", TaikoGuest.LastCourse[side] is { } course
                    ? LumenHostValue.FromNumber(course) : LumenHostValue.Undefined, side + 1);
            }
            for (var side = 0; side < 2; side++)
                publishOptions(movie, side);
            // No songs yet: the screen says where they go.
            movie.Publish("songs.total", LumenHostValue.FromNumber(Shell.SongCount));
            movie.Publish("songs.folder", LumenHostValue.FromString(Shell.Arcade.TjaFolder ?? Shell.Options.TjaRoot));
        }
        if (_songRows is null)
        {
            if (!host.OwnReady())
                return;
            var loaded = songRows(host.Session);
            publishStars(movie, host.Session.Catalog);
            if (host is not ProviderSongSelect { WaitForTitle: true })
                host.Session.StartCountdown(SongSelectSeconds);
            // Where the cursor starts: a folder, or a song inside it (back from a song); else the library open last.
            // Green's original song select returns on the closed category folder and opens onto the remembered song.
            var startKey = host.Catalog.Categories.ElementAtOrDefault(host.Session.StartCategory)?.Key;
            var start = host.Session.StartSong >= 0 || _openLibrary is null || startKey == SongSelectCatalogView.SearchKey
                ? (host.Session.StartCategory, host.Session.StartSong) : (-1, -1);
            var greenFolderReturn = Shell.Frontend.GameMovies && start.Item1 >= 0 && start.Item2 >= 0
                && Shell.SelectMemory.OnlineSong is null;
            if (greenFolderReturn && placeCursor(loaded, host.Session, start.Item1, -1))
            {
                movie.Publish("select.startFolder", LumenHostValue.FromNumber(loaded.Cursor));
                movie.Publish("select.startSong", LumenHostValue.FromNumber(start.Item2));
            }
            else
            {
                movie.Publish("select.startFolder", LumenHostValue.Undefined);
                movie.Publish("select.startSong", LumenHostValue.Undefined);
                if (!placeCursor(loaded, host.Session, start.Item1, start.Item2)
                    && loaded.Top.FirstOrDefault(node => node.Tag is LibraryTag tag && tag.Library == _openLibrary) is { } library)
                {
                    openSongRow(loaded, host.Session, loaded.IndexOf(library));
                    selectSongRow(loaded, host.Session, loaded.IndexOf(library));
                }
                else if (start.Item1 < 0)
                    selectSongRow(loaded, host.Session, 0);
            }
        }
        finishRebuild(movie, host.Session);
        var shown = _songRows!; // a regroup swaps the rows
        shown.Publish(movie);
        Shell.Match.Browsing(shown);
        publishLastCharts(movie, host.Session, shown);
        publishScores(movie, host.Session, shown);
        publishRankings(movie, host.Session, shown);
        movie.Publish("select.partner", Shell.Credit.PartnerSide is { } partner ? LumenHostValue.FromNumber(partner + 1) : LumenHostValue.Undefined);
        movie.Publish("select.forced", LumenHostValue.FromBoolean(host.Session.ForcePick));
        // Online, the other player's song: their decided course and options, shown as their drum's.
        movie.Publish("select.partnerCourse", Shell.Match.TheirCourse is { } theirCourse && Shell.Credit.PartnerSide is not null
            ? LumenHostValue.FromNumber((int)theirCourse) : LumenHostValue.Undefined);
        movie.Publish("select.partnerChart", partnerChart(host.Session, shown) is { } theirChart
            ? LumenHostValue.FromNumber(theirChart) : LumenHostValue.Undefined);
        // Their course select cursor, live, once a song is agreed on by one of the two (the chooser waiting, or their song here).
        var hover = Shell.Credit.PartnerSide is not null && Shell.Match.Agreed ? Shell.Match.TheirHover : null;
        // Green, online, this player's song to choose: deciding one asks "Select this song?" first (select.propose).
        movie.Publish("select.asks", LumenHostValue.FromBoolean(Shell.OnlineMode.ProposesSong && Shell.Match.MayPropose));
        // The question went without an answer (the modal's own back): the movie's list goes on.
        if (_asking && !Shell.Modal.IsOpen)
        {
            _asking = false;
            movie.Emit("select.answer", LumenHostValue.FromBoolean(false));
        }
        movie.Publish("select.partnerBoard", hover is { } live ? LumenHostValue.FromNumber(live.Board) : LumenHostValue.Undefined);
        movie.Publish("select.partnerPage", hover is { } on ? LumenHostValue.FromNumber(on.Page) : LumenHostValue.Undefined);
        movie.Publish("select.partnerDecided", LumenHostValue.FromBoolean(hover?.Decided == true));
        if (Shell.Match.PartnerOptions is { } theirOptions && Shell.Credit.PartnerSide is { } partnerSide)
            publishOptions(movie, theirOptions, partnerSide + 1);
        movie.Publish("select.timeLeft", host.Session.TimeLeft is { } left ? LumenHostValue.FromNumber(left) : LumenHostValue.Undefined);
    }

    private bool _asking;

    // Online, the chooser decided a song in the list: asked first; yes takes the other player to its course select with
    // this one (select.answer tells the movie either way).
    private string? proposeSong(LibraryRows rows, SongSelectSession session, LumenPlayer movie)
    {
        if (!Shell.OnlineMode.ProposesSong || !Shell.Match.MayPropose || _asking)
            return "not choosing a song for an online room";
        if (rows.Selected?.Tag is not SongTag tag || !session.Catalog.TryGetSong(tag.Folder, tag.Song, out var song))
            return "the cursor is not on a song";
        var descriptor = song.Descriptor;
        _asking = true;
        Shell.Modal.Open(Strings.T("online.propose_title"), Strings.T("online.propose_confirm", descriptor.Title.Primary),
            (Strings.T("online.propose_yes"), () =>
            {
                _asking = false;
                Shell.Match.Propose(descriptor.Key, descriptor.Charts.FirstOrDefault(static chart => chart.Course is not null)?.Key.StableId);
                movie.Emit("select.answer", LumenHostValue.FromBoolean(true));
            }),
            (Strings.T("menu.cancel"), () =>
            {
                _asking = false;
                movie.Emit("select.answer", LumenHostValue.FromBoolean(false));
            }));
        return null;
    }

    // Our screens' heart (favourite.toggle) and P: marks or unmarks the song under the cursor (song.favourite shows it).
    // ponytail: the favourites folder itself changes when Song Select next loads.
    private string? toggleFavourite()
    {
        if (Shell.Select.Favourites is not { } favourites)
            return "no favourites here (a cabinet)";
        if ((Shell.Frontend.GameMovies && !GreenSongFocused) || Cursor() is not { } cursor)
            return "the cursor is on no song";
        favourites.Toggle(cursor.Song.Descriptor.Key);
        return null;
    }

    // A rotating leaderboard must not change either player's selected chart. Use the same
    // ranking cache as scores.*, including replies that arrive while the song is on screen.
    private void publishRankings(LumenPlayer movie, SongSelectSession session, LibraryRows rows)
    {
        var song = rows.Selected?.Tag is SongTag tag && session.Catalog.TryGetSong(tag.Folder, tag.Song, out var found)
            ? found : null;
        var boards = song is null ? null : Shell.Rankings?.For(song);
        for (var course = 0; course < CourseNames.Length; course++)
        {
            var board = boards?[course];
            var count = Math.Min(3, board?.Count ?? 0);
            movie.PublishItem("ranking.count", course, board is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(count));
            for (var place = 0; place < 3; place++)
            {
                var entry = place < count ? board![place] : null;
                var index = course * 3 + place;
                movie.PublishItem("ranking.name", index, entry is null ? LumenHostValue.Undefined : LumenHostValue.FromString(entry.Name));
                movie.PublishItem("ranking.score", index, entry is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(entry.Score));
            }
        }
    }

    // The by-difficulty scene's numbers (stars.*): songs per course and ★, each player's crowns among them, and the
    // course and ★ for its 前回 (the last play) and おすすめ boards.
    private void publishStars(LumenPlayer movie, SongSelectCatalogView catalog)
    {
        var listed = catalog.CourseStarCategory >= 0;
        var songs = catalog.CourseStarCounts();
        void publish(string name, int[]? counts, int drum = 0)
        {
            for (var index = 0; index < songs.Length; index++)
                movie.PublishItem(name, index, counts is null || !listed ? LumenHostValue.Undefined : LumenHostValue.FromNumber(counts[index]), drum);
        }
        publish("stars.songs", songs);
        for (var side = 0; side < 2; side++)
        {
            var crowns = listed && Shell.Players.JoinedSides.Contains(side) ? Shell.Crowns(side) : null;
            bool won(SongSelectSong song, int course, TaikoCrown least) =>
                song.Descriptor.Charts.FirstOrDefault(chart => chart.Course == (TaikoCourse)course) is { } chart
                && crowns!.TryGetValue(chart.Key.ToString(), out var crown) && crown >= least;
            var clears = crowns is null ? null : catalog.CourseStarCounts((song, course) => won(song, course, TaikoCrown.Clear));
            publish("stars.clears", clears, side + 1);
            publish("stars.fullCombos", crowns is null ? null
                : catalog.CourseStarCounts((song, course) => won(song, course, TaikoCrown.FullCombo)), side + 1);
            // This run's last play, else the play history's newest (the only player's).
            var last = TaikoGuest.LastCourseStar[side]
                ?? (Shell.Players.JoinedSides is { Count: 1 } only && only.Contains(side) ? catalog.LastCourseStar : null);
            int? lastIndex = last is { } played && listed ? played.Course * 10 + played.Star - 1 : null;
            // おすすめ: on that course, the lowest ★ from the last one up that still has a song without a clear.
            // ponytail: the game's own rule is untraced (it recommended easy ★3 to a carded player).
            var recommended = lastIndex;
            for (var index = lastIndex ?? 40; index < 40 && (index % 10 != 0 || index == lastIndex); index++)
                if (songs[index] > (clears?[index] ?? 0))
                {
                    recommended = index;
                    break;
                }
            movie.Publish("stars.last", lastIndex is { } l ? LumenHostValue.FromNumber(l) : LumenHostValue.Undefined, side + 1);
            movie.Publish("stars.recommended", recommended is { } r ? LumenHostValue.FromNumber(r) : LumenHostValue.Undefined, side + 1);
        }
    }

    private string? chooseStars(LibraryRows rows, SongSelectCatalogView catalog, int stars)
    {
        var folder = catalog.CourseStarCategory;
        if (folder < 0 || rows.Rows.FirstOrDefault(row => row.Node.Tag is FolderTag tag && tag.Folder == folder).Node is not { } node)
            return "the by-difficulty folder is not listed";
        catalog.SelectCourseStar(stars / 10, stars % 10 + 1);
        var category = catalog.Categories[folder];
        // Its songs' crowns are kept by place in the folder.
        foreach (var stale in _crowns.Keys.Where(key => key.Song.Folder == folder).ToArray())
            _crowns.Remove(stale);
        return rows.Refill(node, category.Songs.Length, children => populateFolder(category, folder, children));
    }

    // Where each drum's last chart sits in the list of the song under the cursor (player.lastChart).
    // The other player's chart of the song under the cursor, by its index there (an osu! set's page and board).
    private int? partnerChart(SongSelectSession session, LibraryRows rows)
    {
        if (Shell.Match.TheirChart is not { } id || Shell.Credit.PartnerSide is null
            || rows.Selected?.Tag is not SongTag tag || !session.Catalog.TryGetSong(tag.Folder, tag.Song, out var song))
            return null;
        for (var child = 0; child < rows.Selected.Children.Count; child++)
            if (rows.Selected.Children[child].Tag is ChartTag chart && song.Descriptor.Charts[chart.Chart].Key.StableId == id)
                return child;
        return null;
    }

    private static void publishLastCharts(LumenPlayer movie, SongSelectSession session, LibraryRows rows)
    {
        var song = rows.Selected?.Tag is SongTag tag && session.Catalog.TryGetSong(tag.Folder, tag.Song, out var found) ? found : null;
        for (var side = 0; side < 2; side++)
        {
            var index = -1;
            if (song is not null && TaikoGuest.LastChart[side] is { } last)
                for (var child = 0; index < 0 && child < rows.Selected!.Children.Count; child++)
                    if (rows.Selected.Children[child].Tag is ChartTag chart && song.Descriptor.Charts[chart.Chart].Key == last)
                        index = child;
            movie.Publish("player.lastChart", index < 0 ? LumenHostValue.Undefined : LumenHostValue.FromNumber(index), side + 1);
        }
    }

    // The chart under the cursor's online ranks (Rankings), as scores.*: none off a chart or before they arrive.
    private void publishScores(LumenPlayer movie, SongSelectSession session, LibraryRows rows)
    {
        // A chart's own course; on a song, the course the movie shows (select.course).
        var picked = pickChart(rows, 0, _shownCourse);
        var song = picked is not null && session.Catalog.TryGetSong(picked.Folder, picked.Song, out var found) ? found : null;
        // The heart: whether the song under the cursor is a favourite (false off a song, so it doesn't flicker while
        // scrolling; no value without favourites: a cabinet).
        movie.Publish("song.favourite", Shell.Select.Favourites is { } favourites
            ? LumenHostValue.FromBoolean(song is not null && favourites.Contains(song.Descriptor.Key)) : LumenHostValue.Undefined);
        var descriptor = song is not null && (uint)picked!.Chart < (uint)song.Descriptor.Charts.Length ? song.Descriptor.Charts[picked.Chart] : null;
        IReadOnlyList<Waddamburo.Game.Scores.RankingEntry>? ranks = descriptor is not null && Shell.Rankings is { } rankings
            && rankings.TryGet(descriptor.Key, out var board) ? board ?? [] : null;
        movie.Publish("scores.count", ranks is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(ranks.Count));
        for (var index = 0; index < (ranks?.Count ?? 0); index++)
        {
            movie.PublishItem("scores.name", index, LumenHostValue.FromString(ranks![index].Name));
            movie.PublishItem("scores.score", index, LumenHostValue.FromNumber(ranks[index].Score));
        }
        // Each drum's player's own best on that chart (read from the score store once per chart, not every frame).
        var chartKey = descriptor?.Key;
        for (var side = 0; side < 2; side++)
        {
            if (_bestChartKey[side] != chartKey || _bestPlayer[side] != TaikoGuest.Profiles[side]?.Baid)
            {
                _bestChartKey[side] = chartKey;
                _bestPlayer[side] = TaikoGuest.Profiles[side]?.Baid;
                _best[side] = chartKey is { } k ? Shell.Best(side, k.ToString()) : null;
            }
            movie.Publish("best.score", _best[side] is { } best ? LumenHostValue.FromNumber(best.Score) : LumenHostValue.Undefined, side + 1);
            movie.Publish("best.crown", _best[side] is { } crowned ? LumenHostValue.FromString(crowned.Crown switch
            {
                Waddamburo.Game.Scores.TaikoCrown.Clear => "clear",
                Waddamburo.Game.Scores.TaikoCrown.FullCombo => "fullCombo",
                Waddamburo.Game.Scores.TaikoCrown.Dondaful => "dondaful",
                _ => "none",
            }) : LumenHostValue.Undefined, side + 1);
        }
    }

    // A song's crown in the list (row.crown): the player's best on the hardest course with a crown, else the hardest
    // played. Read from the score store once per song while the list is up.
    private readonly Dictionary<(SongTag Song, long? Player), (string, string)?> _crowns = [];
    private static readonly string[] CourseNames = ["easy", "normal", "hard", "oni", "ura"];

    private (string Crown, string Course)? crownOf(SongSelectCatalogView catalog, SongTag tag)
    {
        var side = Shell.Players.JoinedSides.Contains(0) || Shell.Players.JoinedSides.Count == 0 ? 0 : 1;
        var key = (tag, TaikoGuest.Profiles[side]?.Baid);
        if (_crowns.TryGetValue(key, out var known))
            return known;
        (string, string)? found = null;
        if (catalog.TryGetSong(tag.Folder, tag.Song, out var song))
        {
            (Waddamburo.Game.Scores.TaikoCrown Crown, int Course)? best = null;
            foreach (var chart in song.Descriptor.Charts)
            {
                if (chart.Course is not { } course || (int)course >= CourseNames.Length || Shell.Best(side, chart.Key.ToString()) is not { } record)
                    continue;
                // A crown beats none; between two alike, the harder course.
                var crowned = record.Crown != Waddamburo.Game.Scores.TaikoCrown.None;
                var better = best is not { } held ? true
                    : crowned != (held.Crown != Waddamburo.Game.Scores.TaikoCrown.None) ? crowned
                    : (int)course > held.Course;
                if (better)
                    best = (record.Crown, (int)course);
            }
            if (best is { } chosen)
                found = (chosen.Crown switch
                {
                    Waddamburo.Game.Scores.TaikoCrown.Clear => "clear",
                    Waddamburo.Game.Scores.TaikoCrown.FullCombo => "fullCombo",
                    Waddamburo.Game.Scores.TaikoCrown.Dondaful => "dondaful",
                    _ => "none",
                }, CourseNames[chosen.Course]);
        }
        _crowns[key] = found;
        return found;
    }

    // The bests published last, per drum: for which chart and player.
    private readonly ChartKey?[] _bestChartKey = new ChartKey?[2];
    private readonly long?[] _bestPlayer = new long?[2];
    private readonly (long Score, Waddamburo.Game.Scores.TaikoCrown Crown)?[] _best = new (long, Waddamburo.Game.Scores.TaikoCrown)?[2];

    // The list of what the session's catalog holds, rows built and crowns hooked up.
    private LibraryRows songRows(SongSelectSession session, List<LibraryNode>? tree = null)
    {
        var loaded = _songRows = new LibraryRows(tree ?? songTree(session.Catalog, Shell.Frontend.GameMovies), oneOpen: true);
        Array.Fill(_bestChartKey, null); // read the bests again: a song may have been played since
        Array.Fill(_bestPlayer, long.MinValue);
        _crowns.Clear();
        var catalog = session.Catalog;
        // Snapshot each player's earned crowns once, including local guest plays in home mode.
        var earned = new[] { Shell.Crowns(0), Shell.Crowns(1) };
        loaded.CourseCrowns = (node, side) =>
        {
            if (node.Tag is not SongTag tag || earned[side] is not { Count: > 0 } crowns
                || !catalog.TryGetSong(tag.Folder, tag.Song, out var song)) return null;
            TaikoCrown[]? levels = null;
            foreach (var chart in song.Descriptor.Charts)
            {
                if (chart.Course is not { } course || (uint)course >= CourseNames.Length
                    || !crowns.TryGetValue(chart.Key.ToString(), out var crown)) continue;
                levels ??= new TaikoCrown[CourseNames.Length];
                if (crown > levels[(int)course]) levels[(int)course] = crown;
            }
            return levels is null ? null : string.Join(",", levels.Select(static crown => crown switch
            {
                TaikoCrown.Clear => "clear",
                TaikoCrown.FullCombo => "fullCombo",
                TaikoCrown.Dondaful => "dondaful",
                _ => "",
            }));
        };
        loaded.ChartCrown = (node, side) => node.Tag is ChartTag tag && earned[side] is { Count: > 0 } crowns
            && catalog.TryGetSong(tag.Folder, tag.Song, out var song) && (uint)tag.Chart < (uint)song.Descriptor.Charts.Length
            && crowns.TryGetValue(song.Descriptor.Charts[tag.Chart].Key.ToString(), out var crown)
                ? crown switch { TaikoCrown.Clear => "clear", TaikoCrown.FullCombo => "fullCombo", TaikoCrown.Dondaful => "dondaful", _ => null }
                : null;
        loaded.Crown = node => node.Tag is SongTag tag ? crownOf(catalog, tag) : null;
        loaded.Support = Shell.Credit.AiBattle
            ? node => node.Tag is SongTag tag && catalog.TryGetSong(tag.Folder, tag.Song, out var song)
                ? string.Join(",", supportCountsFor(song.Descriptor).Take(4)) : null
            : null;
        var libraryStyles = Shell.Frontend.GameMovies && _songMovie is { } movie
            ? GreenLibraryArt.Bind(movie, session, Shell.Credit.AiBattle) : null;
        loaded.Style = node => node.Tag switch
        {
            FolderTag folder => libraryStyles?.GetValueOrDefault(folder.Folder) ?? catalog.Categories.ElementAtOrDefault(folder.Folder)?.AuthoredLabel,
            SongTag song => songStyle(catalog, libraryStyles, song),
            _ => null,
        };
        return loaded;
    }

    private static string? songStyle(SongSelectCatalogView catalog, Dictionary<int, string>? customStyles, SongTag song)
    {
        var category = catalog.Categories.ElementAtOrDefault(song.Folder);
        if (category?.Key == SongSelectCatalogView.SearchKey && catalog.TryGetSong(song.Folder, song.Song, out var entry))
            return SongSelectCatalogView.SourceLabel(entry.Descriptor.Key.Source);
        return customStyles?.GetValueOrDefault(song.Folder) ?? category?.AuthoredLabel;
    }

    // row.art: a row's title drawn as Green's boards draw it (spine: vertical, banner: the detail's) into a fill slot.
    private static string? drawRowArt(LibraryRows rows, SongSelectSession session, LumenPlayer movie, int row, string fill, string form)
    {
        if ((uint)row >= (uint)rows.Rows.Count)
            return $"no row {row}";
        var node = rows.Rows[row].Node;
        var category = node.Tag is FolderTag folder ? session.Catalog.Categories.ElementAtOrDefault(folder.Folder) : null;
        if (form is "rollingSpine" or "rollingBanner")
        {
            // ponytail: the first 64 of the shuffled songs; their titles stay cached, and nobody can read more at this speed.
            var pool = session.Catalog.RollPool;
            if (pool.IsEmpty)
                return "there are no songs to roll";
            movie.SetNativeFill(fill, session.GetRollingTitle(pool[Random.Shared.Next(Math.Min(pool.Length, 64))],
                form == "rollingSpine" ? SongBoardTextureKind.Compact : SongBoardTextureKind.Expanded));
            return null;
        }
        var part = form switch { "spine" => "v", "banner" => "h", "icon" or "image" => form, _ => null };
        if (part is null)
            return "row.art draws a spine, banner, icon, image, rollingSpine or rollingBanner";
        if (category?.FeatureArt is { } art)
            movie.SetNativeFill(fill, SongSelectEvent.FeatureBoard(part, art));
        else if (form is "icon" or "image")
            // Recycled event slots must not retain the last folder's picture.
            movie.RemoveNativeFill(fill);
        else
        {
            var kind = form == "spine" ? SongBoardTextureKind.Compact : SongBoardTextureKind.Expanded;
            movie.SetNativeFill(fill, node.Tag is SongTag song && session.Catalog.TryGetSong(song.Folder, song.Song, out _)
                ? session.GetBoardTexture(song.Folder, song.Song, kind) : session.GetFolderName(node.Title, kind));
        }
        return null;
    }

    // The cursor on a folder of the catalog (its library opened), or on a song in it (the folder opened too); false
    // when the folder is not listed.
    private bool placeCursor(LibraryRows rows, SongSelectSession session, int category, int song)
    {
        if (category < 0)
            return false;
        LibraryNode? library = null, folder = null;
        foreach (var node in rows.Top)
        {
            if (node.Rolls && node.Tag is SongTag rolling && rolling.Folder == category)
            {
                selectSongRow(rows, session, rows.IndexOf(node));
                return true;
            }
            if (node.Tag is FolderTag top && top.Folder == category)
                folder = node;
            else if (node.Group && node.Children.FirstOrDefault(child => child.Tag is FolderTag inner && inner.Folder == category) is { } found)
                (library, folder) = (node, found);
        }
        if (folder is null)
            return false;
        if (library is not null)
            openSongRow(rows, session, rows.IndexOf(library));
        var at = rows.IndexOf(folder);
        if (song >= 0 && openSongRow(rows, session, at) is null
            && folder.Children.FirstOrDefault(child => child.Tag is SongTag tag && tag.Song == song) is { } songNode)
            selectSongRow(rows, session, rows.IndexOf(songNode));
        else
            selectSongRow(rows, session, at);
        return true;
    }

    // Our tree: the folders across libraries (search, favourites, history, the dojo) at the top, each library a folder
    // of its genres (or osu! groups) when there are more than one. Inside a folder, a back row every BackEvery songs
    // (drums close the folder without the trill), never first or last: opening another folder closes this one
    // (LibraryRows.OneOpen), and the back key closes it.
    // rollBoard: the random folder is one rolling song board at the top, as Green's movie has it, not a folder.
    private static List<LibraryNode> songTree(SongSelectCatalogView catalog, bool rollBoard)
    {
        var top = new List<LibraryNode>();
        var libraries = new Dictionary<SongSourceKind, LibraryNode>();
        var grouped = catalog.Categories.Select(static category => category.Library).OfType<SongSourceKind>().Distinct().Skip(1).Any();
        foreach (var folder in songFolders(catalog))
        {
            var category = catalog.Categories[((FolderTag)folder.Tag!).Folder];
            if (rollBoard && (category.Presentation & SongCategoryPresentation.Roll) != 0)
            {
                top.AddRange(folder.Children);
                continue;
            }
            if (grouped && category.Library is { } source)
            {
                if (!libraries.TryGetValue(source, out var library))
                {
                    top.Add(libraries[source] = library = new LibraryNode(LibraryNodeKind.Folder, SongSelectCatalogView.LibraryName(source))
                    {
                        Tag = new LibraryTag(source),
                        Group = true,
                    });
                }
                // Its Group and Sort folders first, before its genres or groups.
                if (category.Control is not null)
                    library.Children.Insert(library.Children.Count(child => child.Tag is FolderTag { } tag
                        && catalog.Categories[tag.Folder].Control is not null), folder);
                else
                    library.Children.Add(folder);
            }
            else
                top.Add(folder);
        }
        return top;
    }

    private static readonly TaikoCourse[] AllCourses = Enum.GetValues<TaikoCourse>();

    private static List<LibraryNode> songFolders(SongSelectCatalogView catalog)
    {
        var folders = new List<LibraryNode>(catalog.Categories.Length);
        for (var index = 0; index < catalog.Categories.Length; index++)
        {
            var categoryIndex = index;
            var category = catalog.Categories[index];
            var choice = (category.Presentation & SongCategoryPresentation.FolderEnd) != 0;
            var folder = new LibraryNode(LibraryNodeKind.Folder, category.Name)
            {
                Tag = new FolderTag(categoryIndex, choice),
                ReplacesList = category.Link is not null,
                ExitsList = choice && category.Link is null,
                InitialCount = choice ? 0 : category.Songs.Length,
                Populate = choice ? null : children => populateFolder(category, categoryIndex, children),
            };
            folders.Add(folder);
        }
        return folders;
    }

    private static void populateFolder(SongSelectCategory category, int categoryIndex, List<LibraryNode> children)
    {
        for (var position = 0; position < category.Songs.Length; position++)
        {
            var songIndex = position;
            var entry = category.Songs[position];
            var title = entry.Descriptor.Title;
            // A Group/Sort choice or Dan Dojo series spine decides like a folder (row.open applies it), not like a song.
            var option = SongSelectCatalogView.BrowseOptionOf(entry.Descriptor.Key) is not null;
            var danSeries = SongSelectCatalogView.DanSeriesOf(entry.Descriptor.Key) is not null;
            var spine = option || danSeries;
            var levels = new int?[AllCourses.Length];
            for (var c = 0; c < AllCourses.Length; c++)
                levels[c] = entry.HasCourse(AllCourses[c]) ? entry.Level(AllCourses[c]) ?? 1 : null;
            var chartCount = 0;
            var branches = 0;
            foreach (var chart in entry.Descriptor.Charts)
            {
                if (chart.Course is not { } course) continue;
                chartCount++;
                if (chart.HasBranches) branches |= 1 << (int)course;
            }
            var song = new LibraryNode(spine ? LibraryNodeKind.Folder : LibraryNodeKind.Song, title.English ?? title.Primary)
            {
                ReplacesList = option,
                ExitsList = danSeries,
                Subtitle = entry.Descriptor.Subtitle,
                Artist = entry.Descriptor.Artist,
                Tag = new SongTag(categoryIndex, songIndex),
                Levels = levels,
                BranchCourses = branches,
                Rolls = (category.Presentation & SongCategoryPresentation.Roll) != 0,
                SongRank = spine ? null : GreenSongSelectRewrite.GalleryRank(position) ?? entry.SongRank,
                SongIcons = spine ? null : GreenSongSelectRewrite.GalleryIcon(position)
                    ?? (entry.Icons.IsDefaultOrEmpty ? null : string.Join(",", entry.Icons)),
                Bpm = entry.Descriptor.Bpm,
                InitialCount = chartCount,
                Populate = chartCount == 0 ? null : list => populateCharts(entry, categoryIndex, songIndex, list),
            };
            children.Add(song);
            if ((position + 1) % BackEvery == 0 && position + 1 < category.Songs.Length)
                children.Add(new LibraryNode(LibraryNodeKind.Back, "Back"));
        }
    }

    private static void populateCharts(SongSelectSong entry, int categoryIndex, int songIndex, List<LibraryNode> children)
    {
        var osu = entry.Descriptor.Key.Source.IsOsu();
        // Its charts in course order (an osu! set's, all Oni, in star order), named by course or difficulty.
        var charts = entry.Descriptor.Charts.Select(static (chart, at) => (chart, at)).Where(static pair => pair.chart.Course is not null)
            .OrderBy(static pair => pair.chart.Course).ThenBy(static pair => pair.chart.Level).ThenBy(static pair => pair.at);
        foreach (var (chart, at) in charts)
            children.Add(new LibraryNode(LibraryNodeKind.Chart, osu ? chart.DifficultyName : chart.Course!.Value.ToString())
            {
                Stars = chart.Level ?? 1,
                Course = CourseNames[(int)chart.Course!.Value],
                Tag = new ChartTag(categoryIndex, songIndex, at, (int)chart.Course!.Value),
                Bpm = entry.Descriptor.Bpm,
            });
    }

    private string? selectSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        var before = rows.Selected;
        if (rows.Select(row) is { } refused)
            return refused;
        if (rows.Selected == before)
            return null;
        switch (rows.Selected?.Tag)
        {
            case FolderTag folder:
                if (Shell.Hosts.SongSelect is ProviderSongSelect providerOnFolder)
                    providerOnFolder.ListSong = null;
                session.MoveFolderCursor(folder.Folder); // the folder's voice
                break;
            case SongTag song:
                if (Shell.Hosts.SongSelect is ProviderSongSelect providerOnSong)
                    providerOnSong.ListSong = (song.Folder, song.Song);
                // The song's score windows are fetched now, its preview starts.
                if (session.Catalog.TryGetSong(song.Folder, song.Song, out var selected))
                    Shell.Rankings?.Want(selected);
                if (rows.Selected.Rolls)
                    session.StopPreview(); // it would tell the song: the movie asks for it once decided (song.preview)
                else
                    session.Preview(song.Folder, song.Song);
                break;
        }
        return null;
    }

    private static string? previewSong(LibraryRows rows, SongSelectSession session)
    {
        if (rows.Selected?.Tag is not SongTag song)
            return "the cursor is not on a song";
        session.Preview(song.Folder, song.Song);
        return null;
    }

    // A row opened by the movie: when that closed other folders (one open at a time) the rows above it moved too, so the
    // movie lays them out anew (rows.rebuilt).
    private string? opened(LibraryRows rows, string? refused)
    {
        // The rows it shows are told first: it dresses its spokes as soon as it hears rows.rebuilt.
        if (rows.TakeClosedOthers() && _songMovie is { } movie)
        {
            rows.Publish(movie);
            movie.Emit("rows.rebuilt");
        }
        return refused;
    }

    private string? openSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        if ((uint)row >= (uint)rows.Rows.Count)
            return $"there is no row {row} ({rows.Rows.Count} rows)";
        var node = rows.Rows[row].Node;
        // A back row closes the folder it is in.
        if (node.Kind == LibraryNodeKind.Back)
            return rows.Parent(row) is var parent and >= 0 ? closeSongRow(rows, session, parent) : "the back row is in no folder";
        switch (node.Tag)
        {
            case LibraryTag library when rows.Open(row) is null:
                _openLibrary = library.Library;
                return null;
            // A Group or Sort choice: applied in place, the list regrouped (no reload), the cursor on that folder.
            case SongTag song when session.Catalog.TryGetSong(song.Folder, song.Song, out var option)
                && SongSelectCatalogView.BrowseOptionOf(option.Descriptor.Key) is (var control, var value):
                rebuild(() => pickBrowse(control, value), control);
                return null;
            case FolderTag link when session.Catalog.Categories[link.Folder].Link is { } source:
                enterLibrary(source, () => rebuild(() => Shell.SelectMemory.Library = source));
                return null;
            // A Dan Dojo series spine inside the dojo folder: enters Dan Select for that series.
            case SongTag song when session.Catalog.TryGetSong(song.Folder, song.Song, out var dan)
                && SongSelectCatalogView.DanSeriesOf(dan.Descriptor.Key) is not null:
                session.BeginCourses(song.Folder, song.Song);
                return null;
            // The dojo, the tutorial: the flow takes over (a reload, another screen).
            case FolderTag { Choice: true } choice:
                session.Choose(choice.Folder);
                return null;
            case FolderTag folder when rows.Open(row) is null:
                session.Open(folder.Folder);
                return null;
            case SongTag song when rows.Open(row) is null:
                if (Shell.Hosts.SongSelect is ProviderSongSelect provider)
                {
                    provider.SupportLevel = 0;
                    provider.ShownSupportCounts = Shell.Credit.AiBattle && session.Catalog.TryGetSong(song.Folder, song.Song, out var openedSong)
                        ? supportCountsFor(openedSong.Descriptor) : [0, 0, 0, 0];
                }
                session.BeginCourses(song.Folder, song.Song);
                return null;
        }
        return rows.Open(row);
    }

    // Keep the current boards on screen while the next catalog and its rows are built.
    private Task<(SongSelectCatalogView View, List<LibraryNode> Tree)>? _rebuilding;
    private (SongBrowseControl? Control, SongSourceKind? Library, bool OpenSearch) _rebuildAt;

    private void rebuild(Action change, SongBrowseControl? control = null, bool openSearch = false)
    {
        if (_rebuilding is not null)
            return;
        change();
        _rebuildAt = (control, _openLibrary, openSearch);
        _rebuilding = Task.Run(() =>
        {
            var view = Shell.Select.CreateView();
            return (view, songTree(view, Shell.Frontend.GameMovies));
        });
    }

    // Publish the replacement before the movie reads its cursor and requests its first window.
    private void finishRebuild(LumenPlayer movie, SongSelectSession session)
    {
        if (_rebuilding is not { IsCompleted: true } done)
            return;
        _rebuilding = null;
        if (!done.IsCompletedSuccessfully)
        {
            Console.Error.WriteLine($"Song Select rebuild failed: {done.Exception?.GetBaseException().Message}");
            movie.Emit("rows.rebuilt", LumenHostValue.FromBoolean(true));
            return;
        }
        var (view, tree) = done.Result;
        var shown = _songRows?.Shown ?? (0, 0);
        _songRows?.Forget(movie);
        session.LeaveCourses();
        session.Close();
        session.Catalog = view;
        var rows = songRows(session, tree);
        publishStars(movie, view);
        var (control, library, openSearch) = _rebuildAt;
        var folder = Shell.SelectMemory.Start(view, null).Category;
        if (control is not null && library is not null)
            folder = view.Categories.ToList().FindIndex(category => category.Control == control && category.Library == library);
        if (!placeCursor(rows, session, folder, -1))
            selectSongRow(rows, session, 0);
        rows.TakeClosedOthers();
        rows.Window(shown.First, shown.Count);
        rows.Publish(movie);
        movie.Emit("rows.rebuilt", LumenHostValue.FromBoolean(!openSearch), LumenHostValue.FromBoolean(openSearch));
    }

    private static string? closeSongRow(LibraryRows rows, SongSelectSession session, int row)
    {
        var node = (uint)row < (uint)rows.Rows.Count ? rows.Rows[row].Node : null;
        if (rows.Close(row) is { } refused)
            return refused;
        if (node?.Tag is FolderTag)
        {
            session.Close();
            session.StopPreview();
        }
        if (node?.Tag is SongTag) session.LeaveCourses();
        return null;
    }

    // Plays the chart's course for every joined drum.
    // The course the movie shows (select.course): song.start on a song plays its chart of it.
    private int _shownCourse = (int)TaikoCourse.Oni;
    // Each drum's course (two players may play different ones); select.course without a drum sets both.
    private readonly int[] _drumCourses = [(int)TaikoCourse.Oni, (int)TaikoCourse.Oni];

    // select.join(drum): the other drum's player joins: "who's playing?" on the entry with the players in and that drum
    // choosing, then the songs again. Our movie asks once its exit (the drum back to the entry's) has played.
    private string? joinFromSongs(LumenHostValue[] arguments)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
            return "select.join takes the drum's number, 1 or 2";
        var side = (int)drum.AsNumber() - 1;
        if (Shell.Setup is not { } setup || !Shell.Arcade.Home)
            return "who's playing? is home only";
        if (Shell.Players.JoinedSides.Contains(side) || Shell.Players.JoinedSides.Count != 1)
            return "that drum is already in";
        if (Shell.PlayRequests.Pending is not null)
            return "a song is starting";
        Shell.Hosts.SongSelect?.RememberCurrentSong();
        Shell.Sounds?.Play("select.join");
        Shell.Credit.EntryTrigger = 3;
        setup.Rejoin(side, toSongs: true);
        Shell.Scenes.FadeTo(FlowScenes.Entry);
        return null;
    }

    private string? chooseCourse(LumenHostValue[] arguments)
    {
        if (arguments.Length is not (1 or 2) || arguments[0].Kind != LumenHostValueKind.Text
            || arguments.Length == 2 && arguments[1].Kind != LumenHostValueKind.Number
            || !Enum.TryParse<TaikoCourse>(arguments[0].AsString(), ignoreCase: true, out var course) || !Enum.IsDefined(course))
            return "select.course takes easy, normal, hard, oni or ura (and a drum, 1 or 2)";
        var drum = arguments.Length > 1 ? (int)arguments[1].AsNumber() : 0;
        if (drum is not (0 or 1 or 2))
            return "select.course's drum is 1 or 2";
        _shownCourse = (int)course;
        if (drum != 2) _drumCourses[0] = (int)course;
        if (drum != 1) _drumCourses[1] = (int)course;
        return null;
    }

    private static string? chooseSupport(ISongSelectScreen host, int level)
    {
        if (host is ProviderSongSelect provider)
            provider.SupportLevel = level;
        return null;
    }

    private int[] supportCountsFor(Waddamburo.Catalog.SongDescriptor song) =>
        (Shell.Hosts.SongSelect as ProviderSongSelect)?.SupportCounts?.Invoke(song) ?? [0, 0, 0, 0];

    private string? drawChartArt(LumenPlayer movie, int index, string fill, bool detail)
    {
        if (_songRows?.Selected is not { Kind: LibraryNodeKind.Song } song)
            return "the cursor is not on a song";
        if ((uint)index >= (uint)song.Children.Count)
            return $"the song has no chart {index} ({song.Children.Count} charts)";
        movie.SetNativeFill(fill, Presentation.CourseLabelTextures.Key(song.Children[index].Title, detail), Presentation.CourseLabelTextures.Placement);
        return null;
    }

    // Each drum's chart picked from the song's list (select.chart): the song it was picked on and its index there.
    private readonly LibraryNode?[] _chartSong = new LibraryNode?[2];
    private readonly int[] _chartIndex = [-1, -1];

    // select.chart(index, drum): the chart of the song under the cursor this drum (no drum: both) plays.
    private string? chooseChart(LumenHostValue[] arguments)
    {
        if (arguments.Length is not (1 or 2) || arguments[0].Kind != LumenHostValueKind.Number
            || arguments.Length == 2 && (arguments[1].Kind != LumenHostValueKind.Number || arguments[1].AsNumber() is not (1 or 2)))
            return "select.chart takes the chart's index (and a drum, 1 or 2)";
        if (_songRows?.Selected is not { Kind: LibraryNodeKind.Song } song)
            return "the cursor is not on a song";
        var index = (int)arguments[0].AsNumber();
        if ((uint)index >= (uint)song.Children.Count)
            return $"the song has no chart {index} ({song.Children.Count} charts)";
        var drum = arguments.Length > 1 ? (int)arguments[1].AsNumber() : 0;
        for (var side = 0; side < 2; side++)
            if (drum == 0 || drum == side + 1)
                (_chartSong[side], _chartIndex[side]) = (song, index);
        if (song.Children[index].Tag is ChartTag chart && drum != 2)
            _shownCourse = chart.Course;
        return null;
    }

    // A drum's chart of the song under the cursor: the one picked from its list (select.chart), else its chart of the
    // course (select.course); a chart row's own.
    /// <summary>
    /// The song under the cursor as this screen shows it (the row selected, not the session's start song), and the
    /// chart shown for it (its index in the song's charts; -1 when the song has no chart of the shown course).
    /// </summary>
    public (SongSelectSong Song, int Chart)? Cursor()
    {
        if (_songRows is not { } rows || Shell.Hosts.SongSelect?.Session is not { } session)
            return null;
        if (pickChart(rows, 0, _shownCourse) is { } picked && session.Catalog.TryGetSong(picked.Folder, picked.Song, out var song))
            return (song, picked.Chart);
        return rows.Selected?.Tag is SongTag tag && session.Catalog.TryGetSong(tag.Folder, tag.Song, out var only) ? (only, -1) : null;
    }

    private ChartTag? pickChart(LibraryRows rows, int side, int course)
    {
        var selected = rows.Selected;
        if (selected?.Tag is ChartTag own)
            return own;
        if (selected is null || selected.Tag is not SongTag)
            return null;
        if (_chartSong[side] == selected && selected.Children[_chartIndex[side]].Tag is ChartTag picked)
            return picked;
        return selected.Children.Select(static child => child.Tag).OfType<ChartTag>().FirstOrDefault(chart => chart.Course == course);
    }

    private string? startSong(LibraryRows rows, SongSelectSession session)
    {
        if (rows.Selected?.Tag is not (SongTag or ChartTag))
            return "the cursor is not on a chart or a song";
        if (Shell.PlayRequests.Pending is not null)
            return "a song is already starting";
        // Each playing drum's chart: two players each their own (select.chart / select.course with its drum).
        var two = Shell.Credit.TwoPlayers;
        var charts = new ChartTag?[2];
        for (var side = 0; side < 2; side++)
        {
            if (!(two || Shell.Credit.PlayerSide == side))
                continue;
            charts[side] = pickChart(rows, side, two ? _drumCourses[side] : _shownCourse);
            if (charts[side] is null)
                return $"the song has no {(TaikoCourse)(two ? _drumCourses[side] : _shownCourse)} chart{(two ? $" for {side + 1}P" : "")}";
        }
        var chart = charts[0] ?? charts[1]!;
        if (!session.Catalog.TryGetSong(chart.Folder, chart.Song, out var song))
            return "the song is no longer listed";
        int course(int side) => charts[side]?.Course ?? -1;
        SongChartDescriptor? descriptor(int side) => charts[side] is { } picked ? song.Descriptor.Charts[picked.Chart] : null;
        session.SelectCharts(chart.Folder, chart.Song, descriptor(0), descriptor(1), TaikoGuest.Options);
        session.RecordLastCourses(chart.Folder, chart.Song, course(0), course(1));
        for (var side = 0; side < 2; side++)
            if (descriptor(side) is { } played)
                TaikoGuest.LastChart[side] = played.Key;
        session.StopCountdown();
        session.Choose(chart.Folder);
        return null;
    }

    // Our dan select (it reads the provider): the dojo as library rows (series, courses, their songs), the select
    // scope's requests, the selected course's requirements as the dan.exam lists.
    private LumenPlayer? _danMovie;
    private LumenGameSceneInstance? _danScene;
    private LibraryRows? _danRows;
    private IReadOnlyList<LibraryNode> _danTree = [];
    private int _danExams;

    private void tellDanSelect(LumenPlayer movie)
    {
        if (movie != _danMovie)
        {
            // The rows outlive the screen: back from a course, the dojo opens where it was (its medals read again).
            (_danMovie, _danScene, _danExams) = (movie, Shell.Active, 0);
            if (_danRows is { } kept && Shell.Dan is { Ready: true } again)
            {
                kept.Medal = medalOf(again.Bests());
                tellRequirements(movie, kept.Selected?.Tag as DanCourseStatus);
            }
            string? rows(Func<LibraryRows, string?> act) => _danRows is { } loaded ? act(loaded) : "the courses are not loaded yet";
            static int? at(LumenHostValue[] arguments, int index) =>
                arguments.Length > index && arguments[index].Kind == LumenHostValueKind.Number ? (int)arguments[index].AsNumber() : null;
            new WdRequests("select")
                .Handle("rows.window", arguments => at(arguments, 0) is { } first && at(arguments, 1) is { } count
                    ? rows(loaded => loaded.Window(first, count)) : "rows.window takes the first row and how many")
                .Handle("select.row", arguments => at(arguments, 0) is { } row ? rows(loaded => loaded.Select(row)) : "select.row takes a row")
                .Handle("row.open", arguments => at(arguments, 0) is { } row ? rows(loaded => loaded.Open(row)) : "row.open takes a row")
                .Handle("row.close", arguments => at(arguments, 0) is { } row ? rows(loaded => loaded.Close(row)) : "row.close takes a row")
                .Handle("course.start", _ => rows(startCourse))
                .Handle("select.menu", _ =>
                {
                    Shell.OpenMenu();
                    return null;
                })
                .Handle("select.title", _ => backToTitle())
                .Install(Shell.Active.Player.Layers.Select(static layer => layer.Player));
        }
        if (_danRows is null && Shell.Dan is { Ready: true } dan)
        {
            _danTree = dan.Tree();
            _danRows = new LibraryRows(_danTree) { Medal = medalOf(dan.Bests()) };
        }
        if (_danRows is not { } loaded)
            return;
        if (loaded.SelectionChanged)
            tellRequirements(movie, loaded.Selected?.Tag as DanCourseStatus);
        loaded.Publish(movie);
    }

    // row.medal: the player's best pass of a course (by its hash), red or gold.
    private static Func<LibraryNode, string?> medalOf(IReadOnlyDictionary<string, int> bests) => node =>
        node.Tag is DanCourseStatus status && bests.TryGetValue(status.Course.Hash, out var level)
            ? level >= 2 ? "gold" : level == 1 ? "red" : null : null;

    private string? startCourse(LibraryRows rows)
    {
        if (rows.Selected is not { Kind: LibraryNodeKind.Course, Tag: DanCourseStatus status } course)
            return "the cursor is not on a course";
        if (!status.Playable)
            return $"{course.Title} has songs that are not in the library";
        if (Shell.PlayRequests.Pending is not null)
            return "a course is already starting";
        Shell.Dan.Series = _danTree.First(folder => folder.Children.Contains(course)).Tag as string ?? Shell.Dan.Series;
        PlayCourse(status);
        return null;
    }

    // The course's requirements, as the dan panel's lists (each song's target, where songs have their own: the first).
    private void tellRequirements(LumenPlayer movie, DanCourseStatus? status)
    {
        var requirements = status?.Course.Requirements ?? [];
        movie.Publish("dan.exam.count", status is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(requirements.Count));
        for (var index = 0; index < Math.Max(requirements.Count, _danExams); index++)
        {
            var requirement = index < requirements.Count ? requirements[index] : null;
            movie.PublishItem("dan.exam.type", index, requirement is null ? LumenHostValue.Undefined : LumenHostValue.FromString(requirement.Type));
            movie.PublishItem("dan.exam.target", index, requirement is { Red.Length: > 0 } ? LumenHostValue.FromNumber(requirement.Red[0]) : LumenHostValue.Undefined);
            movie.PublishItem("dan.exam.gold", index, requirement is null ? LumenHostValue.Undefined
                : LumenHostValue.FromNumber(requirement.Gold.Length > 0 ? requirement.Gold[0] : 0));
        }
        _danExams = requirements.Count;
    }

    internal void PlayCourse(DanCourseStatus course)
    {
        _course = course;
        var first = course.Songs[0];
        var key = first.Chart!;
        var song = find(key.Song).Song.Descriptor;
        var chart = song.Charts.First(candidate => candidate.Key == key);
        Shell.Gameplay.Dan = course.Course;
        var challenge = Shell.Dan.Challenge = Shell.Dan.ChallengeNumber(Shell.Dan.Series, course.Course);
        // The game's challenge plate on Green's lane; ours read dan.* from the provider.
        Shell.Gameplay.DanChallengeArt = challenge == 0 || !Shell.Frontend.GameMovies ? null : DanChallengeArt.Key(Shell.Dan.Series, challenge, "mini");
        var side = Shell.Credit.PlayerSide == 1 ? LocalPlayerSlot.PlayerTwo : LocalPlayerSlot.PlayerOne;
        Shell.PlayRequests.TryRequestPlay(new PlayRequest(Shell.SongCatalog.Revision, song.Key, song.AudioAsset,
            [new PlayerChartRequest(side, key, chart.ChartAsset, (TaikoCourse)first.Song.Course)]));
    }

    private (string Category, SongSelectSong Song) find(SongKey song) => Shell.SongCatalog.Categories
        .SelectMany(category => category.Songs.Select(entry => (category.Name, entry)))
        .FirstOrDefault(entry => entry.entry.Descriptor.Key == song) is ({ } name, { } found) ? (name, found)
        : ("Online", Shell.FindSong(song) ?? throw new InvalidOperationException($"Song '{song}' is in no library."));

    // Under the closed rainbow: load every player's chart and the song's scene, then show gameplay.
    private void startSong(PlayRequest request)
    {
        PlayableChart[] charts;
        try
        {
            charts = [.. request.Players.Select(player => Shell.Assets.LoadChartAsync(player.Chart, player.ChartAsset)
                .AsTask().GetAwaiter().GetResult())];
        }
        catch (Exception exception) when (exception is InvalidDataException
            or NotSupportedException or IOException or OverflowException or ArgumentException)
        {
            Console.Error.WriteLine($"Cannot play selected chart: {exception.Message}");
            Shell.PlayRequests.CancelPending();
            Shell.Overlay.Clear();
            gameplay.ResetRainbow();
            Shell.Scenes.Show(FlowScenes.SongSelect);
            return;
        }
        // A course: all its songs as one chart.
        DanCourseTimeline? timeline = null;
        var courseSongs = new List<SongSelectSong>();
        if (_course is { } picked)
        {
            _course = null;
            var loaded = new List<(PlayableChart, TaikoCourse)>();
            foreach (var entry in picked.Songs)
            {
                var (_, courseSong) = find(entry.Chart!.Song);
                courseSongs.Add(courseSong);
                var descriptor = courseSong.Descriptor.Charts.First(candidate => candidate.Key == entry.Chart);
                loaded.Add((Shell.Assets.LoadChartAsync(entry.Chart, descriptor.ChartAsset).AsTask().GetAwaiter().GetResult(),
                    (TaikoCourse)entry.Song.Course));
            }
            timeline = DanCourseTimeline.Merge(loaded);
            charts = [timeline.Chart];
        }
        var (category, song) = find(request.Song);
        var side = request.Players[0].Player == LocalPlayerSlot.PlayerTwo ? 1 : 0;
        if (request.Ghost is { } challenge)
        {
            Shell.Players.PlayOnlineAsTwoPlayers(true);
            if (challenge.Recording.Player is { } opponent)
                Shell.Players.WatchAs(challenge.ReplayLane, opponent with { Token = null });
        }
        // Testing online play alone: this player's own hits come back as the second lane's (OnlineEcho).
        if (OnlineEcho.Delay is not null && charts.Length == 1 && timeline is null && !Shell.Credit.Waiwai)
            charts = [charts[0], charts[0]];
        // AI battle: AI-don plays the same chart on a second lane.
        if (Shell.Credit.AiBattle && charts.Length == 1 && timeline is null)
            charts = [charts[0], charts[0]];
        var twoPlayers = charts.Length == 2;
        // Waiwai: both players on the song's Waiwai layout (its duet charts reshaped by section).
        WaiwaiComposition? waiwai = null;
        if (Shell.Credit.Waiwai && charts.Length == 2 && song.Descriptor.WaiwaiComposition is { } compositionAsset)
        {
            using var compositionStream = Shell.Assets.OpenReadAsync(compositionAsset).AsTask().GetAwaiter().GetResult();
            waiwai = WaiwaiComposition.Parse(compositionStream);
            // A song gets its rare (heart) note by chance (traced 1 of 4 runs, and 2 of 2 earlier).
            // ponytail: waiwaicollabo/00_taiko.xml prob_rare_0 = 16 read as a percent per song.
            var (left, right) = waiwai.Apply(charts[0], charts[1],
                rareNote: Shell.Random.Next(100) < 16
                    || DiagnosticSwitches.WaiwaiRare); // diagnostic: force it
            charts = [left, right];
        }
        var prefetched = _cover.Prefetch is { } ready && ready.Song == request.Song && ready.Side == side
            && ready.TwoPlayers == twoPlayers && ready.Waiwai == waiwai is not null ? ready : null;
        _cover.Prefetch = null;
        // Every song gets its themed skin or a fresh random original mix.
        var theme = prefetched is not null ? prefetched.Theme : waiwai is not null ? null
            : Shell.Skins.Resolve(song.Descriptor, category, Shell.Arcade.GameplaySkin);
        if (Shell.Sounds?.Gameplay is { } sounds)
        {
            sounds.Waiwai = waiwai is not null;
            sounds.Tones = [.. request.Players.Select(static player => TaikoGuest.Tones[(int)player.Player])];
            sounds.PrepareDrums(twoPlayers, Shell.Credit.AiBattle && twoPlayers ? 1 : request.Ghost?.ReplayLane);
        }
        // The credit's song number (reset when a credit ends); a home session's endless credit stays on 1
        // (the counters only have art for songs 1-4).
        var stage = Shell.Arcade.Home ? 1 : ++Shell.Credit.SongsPlayed;
        Shell.Credit.SongInfo = new TaikoSongInfo(GameplaySceneComposition.GenreIndex(category), stage,
            Final: !Shell.Arcade.Home && stage >= Shell.Arcade.SongsPerSession);
        Console.WriteLine($"Gameplay skin: {theme?.Archive ?? "random enso_original"}.");
        Shell.Catalog.Replace(Shell.Credit.AiBattle && twoPlayers ? GameplaySceneComposition.CreateAiBattle(FlowScenes.Gameplay, Shell.EnsoLayout)
            : prefetched?.Scene ?? (waiwai is not null
            ? GameplaySceneComposition.CreateWaiwai(FlowScenes.Gameplay, Shell.EnsoLayout)
            : Shell.Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, Shell.EnsoLayout, theme, side,
                twoPlayers: twoPlayers, dojo: Shell.Gameplay.Dan is not null)));
        gameplay.Prepare(charts, song, side, waiwai);
        gameplay.AiSession = _cover.AiSetup is { IsCompletedSuccessfully: true } setup ? setup.Result : null;
        _cover.AiSetup = null;
        if (timeline is not null)
            gameplay.PrepareCourse(timeline, courseSongs);
        Shell.Scenes.Show(FlowScenes.Gameplay);
    }
}
