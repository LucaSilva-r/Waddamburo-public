using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Flow;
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
internal sealed partial class SongSelectFlow(GameShell shell, GameplayFlow gameplay, CalibrationFlow calibration) : FlowScene(shell)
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

    public override void Advance(LumenInputSnapshot input)
    {
        base.Advance(input);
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
            Shell.Reload.Start(() => Shell.Players.Join(guest), FlowScenes.SongSelect);
            return;
        }
        if (!MovieJoins && (!Shell.Arcade.Home || Shell.Frontend.GameMovies && Shell.Room.Session is null && !input.Keys.IsDown(SdlKeyboardKey.Enter))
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
        if (GameActions.Down(input.Keys, GameAction.Favourite) && Shell.Hosts.SongSelect is not null && toggleFavourite() is not null)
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

    /// <summary>
    /// The back button on Song Select / Dan Select: our movie hears select.back and steps back itself (true); the
    /// game's movie has no such step (false).
    /// </summary>
    public override bool Back()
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
        // The tree's skins aren't told to open the folder (rows.rebuilt's second argument): they still reload.
        if (!Shell.Frontend.LibraryTree && HasSongProvider)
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

    private DanCourseStatus? _course; // a dan course picked (Dan select), until it starts or the cover is abandoned
}
