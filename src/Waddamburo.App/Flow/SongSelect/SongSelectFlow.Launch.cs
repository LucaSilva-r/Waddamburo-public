using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Flow.SongSelect;

// A pick's way into the song: the rainbow cover, the gameplay scene composed and loaded under it, the online wait,
// then the charts and gameplay.
internal sealed partial class SongSelectFlow
{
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
        public Task<PlayableChart[]>? Charts;
        public Task<AiBattleSession?>? AiSetup;
        public bool TitleReported;
        // The preview plays on under the closing rainbow until its title shows.
        public bool MusicUnderCover;
        public bool MusicStopped;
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
            var scene = aiBattle ? Shell.Screens.AiBattle(FlowScenes.Gameplay, Shell.EnsoLayout)
                : waiwai ? GameplaySceneComposition.CreateWaiwai(FlowScenes.Gameplay, Shell.EnsoLayout)
                : Shell.Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, Shell.EnsoLayout, theme, side, twoPlayers, dojo, request.Song);
            return new Prefetched(request.Song, side, twoPlayers, waiwai, theme, scene);
        });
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
        Shell.Overlay.Clear();
        DiscardPick();
    }

    /// <summary>A pick that has not started goes, whatever covers the screen: no later Song Select plays it.</summary>
    public void DiscardPick()
    {
        Shell.PlayRequests.CancelPending();
        gameplay.ResetRainbow();
        _cover = new Cover();
        // A dan course picked goes with it (it would make the next ordinary pick a course).
        _course = null;
        Shell.Gameplay.Dan = null;
    }

    /// <summary>The pick's cover has stopped Song Select's music: nothing may start it again before the song.</summary>
    public bool MusicStopped => _cover.MusicStopped;

    private void stopMusic()
    {
        _cover.MusicStopped = true;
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
            var course = Shell.Gameplay.Dan;
            var player = Shell.Overlay.Show(Shell.Screens.SongCover(dan: course is not null, Shell.Credit.AiBattle));
            if (course is not null && Shell.Screens.CoverShowsDanRank)
                player.Publish("dan.rank", LumenHostValue.FromNumber(course.Rank));
            var song = find(request.Song).Song.Descriptor;
            player.Publish("song.title", LumenHostValue.FromString(Shell.TitleOf(song.Title)));
            player.Publish("song.subtitle", Shell.SubtitleOf(song) is { Length: > 0 } subtitle ? LumenHostValue.FromString(subtitle) : LumenHostValue.Undefined);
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
            // Read while the rainbow stands still, as the scene is: 280 ms on a hard disk.
            _cover.Charts ??= loadCharts(request);
        }
        // Held on the song title (shown) until the song's scene is decoded and uploaded (then its switch is quick).
        // The play's later screens (results, the way out) too: nothing loads during the song.
        if (_cover.CoveredAt is { } coveredAt && ((titleReady && _cover.Prefetch is not null && _cover.Composing is null && _cover.Charts is not { IsCompleted: false }
                    && Shell.Scenes.PrefetchReady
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

    private (string Category, SongSelectSong Song) find(SongKey song) => Shell.SongCatalog.Categories
        .SelectMany(category => category.Songs.Select(entry => (category.Name, entry)))
        .FirstOrDefault(entry => entry.entry.Descriptor.Key == song) is ({ } name, { } found) ? (name, found)
        : ("Online", Shell.FindSong(song) ?? throw new InvalidOperationException($"Song '{song}' is in no library."));

    private Task<PlayableChart[]> loadCharts(PlayRequest request) => Task.Run(async () =>
    {
        var charts = new PlayableChart[request.Players.Length];
        for (var index = 0; index < charts.Length; index++)
            charts[index] = await Shell.Assets.LoadChartAsync(request.Players[index].Chart, request.Players[index].ChartAsset).ConfigureAwait(false);
        return charts;
    });

    // Under the closed rainbow: take every player's chart and the song's scene, then show gameplay.
    private void startSong(PlayRequest request)
    {
        PlayableChart[] charts;
        try
        {
            charts = (_cover.Charts ?? loadCharts(request)).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is InvalidDataException
            or NotSupportedException or IOException or OverflowException or ArgumentException)
        {
            Console.Error.WriteLine($"Cannot play selected chart: {exception.Message}");
            Shell.Sync.Notices.AddLocal(Strings.T("song_select.chart_failed", exception.Message), Waddamburo.Services.Online.NoticeSeverity.Critical);
            AbandonCover();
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
        Shell.Catalog.Replace(Shell.Credit.AiBattle && twoPlayers ? Shell.Screens.AiBattle(FlowScenes.Gameplay, Shell.EnsoLayout)
            : prefetched?.Scene ?? (waiwai is not null
            ? GameplaySceneComposition.CreateWaiwai(FlowScenes.Gameplay, Shell.EnsoLayout)
            : Shell.Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, Shell.EnsoLayout, theme, side,
                twoPlayers: twoPlayers, dojo: Shell.Gameplay.Dan is not null, request.Song)));
        gameplay.Prepare(charts, song, side, waiwai);
        gameplay.AiSession = _cover.AiSetup is { IsCompletedSuccessfully: true } setup ? setup.Result : null;
        _cover.AiSetup = null;
        if (timeline is not null)
            gameplay.PrepareCourse(timeline, courseSongs);
        Shell.Scenes.Show(FlowScenes.Gameplay);
    }
}
