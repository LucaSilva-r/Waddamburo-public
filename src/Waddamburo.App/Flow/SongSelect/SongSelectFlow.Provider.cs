using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Library;
using Waddamburo.Game.Sound;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Provider;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow.SongSelect;

// Our song select's provider: what the movie reads (rankings, stars, scores, crowns) and the requests it makes.
internal sealed partial class SongSelectFlow
{
    // Our song select (it reads the provider): the catalog as library rows (its folders, their songs, a chart per
    // course), each request doing what the game's call for that step does (as the old SongSelectHostBinding did).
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

    internal bool BrowsingSongList => _songMovie is not null && Shell.Hosts.SongSelect?.Session.Report("mode") is "list";

    internal bool SongFocused => _songMovie is not null && Shell.Hosts.SongSelect?.Session.Report("songFocused") is true;

    internal void PublishNavigation(int direction, bool enabled, int toolbarRight)
    {
        _songMovie?.Publish("select.toolbar", LumenHostValue.FromNumber(toolbarRight));
        _songMovie?.Publish("select.pointer", LumenHostValue.FromBoolean(enabled));
        _songMovie?.Publish("select.held", LumenHostValue.FromNumber(direction));
    }

    private LumenPlayer? _songMovie;
    private LibraryRows? _songRows;
    // The movie stopped the preview (song.stop): the next select.row plays its song even when the row is the same.
    private bool _previewStopped;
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
            Shell.Players.KeepChoices(side);
            _songMovie?.Publish("player.tone", LumenHostValue.FromNumber(tone), side + 1);
        }
        if (!(preview && Shell.Hosts.PreviewTone(tone, Shell.Credit.TwoPlayers ? side : null)) && play)
            Shell.Sounds?.Play(new SoundRequest("drum.don", side, tone));
        return null;
    }

    private LumenGameSceneInstance? _songScene;

    /// <summary>A frontend whose script moves its Don-chan (don.motion): the drum's side, the motion, the loop after it.</summary>
    public Action<int, string?, string?>? DonMotion { get; set; }

    /// <summary>AI battle: the player's best on each section of a chart (chart.sections).</summary>
    public Func<SongDescriptor, SongChartDescriptor, string?>? ChartSections { get; set; }

    // Our song select's options menu (Green's sets them on its course boards): one step of a drum's option.
    private string? stepOption(LumenPlayer movie, int side, string option, int step) =>
        setOption(movie, side, option, TaikoGuest.Options[side].Step(option, step));

    private string? setOption(LumenPlayer movie, int side, string option, TaikoPlayOptions? next)
    {
        if (next is not { } options)
            return $"no option '{option}'";
        TaikoGuest.Options[side] = options;
        Shell.Players.KeepChoices(side);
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
        movie.Publish("player.notePosition", LumenHostValue.FromNumber(options.NotePosition), to);
        movie.Publish("player.songSkip", LumenHostValue.FromBoolean(options.SongSkip), to);
        movie.Publish("player.voiceOff", LumenHostValue.FromBoolean(options.VoiceOff), to);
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
            if (Shell.Frontend.SharedMenus && Shell.Arcade.Home)
                foreach (var action in new[] { "scores.show", "search.open", "favourite.toggle", "notices.open", "app.back", "courses.turn" })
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
                .Handle("stars.choose", arguments => at(arguments, 0) is { } stars and >= 0 and < 50
                    ? rows(loaded => chooseStars(loaded, host.Session.Catalog, stars, at(arguments, 1), at(arguments, 2)))
                    : "stars.choose takes an index of stars.songs (0 to 49)")
                .Handle("song.preview", _ => rows(loaded => previewSong(loaded, host.Session)))
                .Handle("song.stop", arguments =>
                {
                    _previewStopped = true;
                    if (arguments is [{ Kind: LumenHostValueKind.Boolean } music, ..] && music.AsBoolean())
                        host.Session.StopPreview();
                    else
                        host.Session.StopMusic();
                    return null;
                })
                .Handle("song.start", _ => rows(loaded => startSong(loaded, host.Session)))
                .Handle("select.propose", _ => rows(loaded => proposeSong(loaded, host.Session, movie)))
                .Handle("select.state", arguments =>
                {
                    if (arguments is not [{ Kind: LumenHostValueKind.Text } key, var value, ..] || at(arguments, 2) is not { } drum || drum is < 0 or > 2)
                        return "select.state takes a key, its value and a drum (0 the screen)";
                    host.Session.Reported[(key.AsString(), drum)] = value.Kind switch
                    {
                        LumenHostValueKind.Text => value.AsString(),
                        LumenHostValueKind.Boolean => value.AsBoolean(),
                        LumenHostValueKind.Number => value.AsNumber(),
                        _ => null,
                    };
                    return null;
                })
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
                .Handle("don.motion", arguments =>
                {
                    if (DonMotion is null)
                        return "this frontend's Don-chan moves by himself";
                    if (arguments.Length < 3 || at(arguments, 2) is not (1 or 2))
                        return "don.motion takes a motion, the loop after it (either may be undefined) and a drum (1 or 2)";
                    var names = arguments.Take(2).Select(static name => name.Kind == LumenHostValueKind.Text ? name.AsString() : null).ToArray();
                    DonMotion(at(arguments, 2)!.Value - 1, names[0], names[1]);
                    return null;
                })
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
                .Handle("options.set", arguments => arguments.Length > 0 && arguments[0].Kind == LumenHostValueKind.Text
                    && at(arguments, 1) is { } value && at(arguments, 2) is { } drum and (1 or 2)
                    ? setOption(movie, drum - 1, arguments[0].AsString(), TaikoGuest.Options[drum - 1].Set(arguments[0].AsString(), value))
                    : "options.set takes an option, a value and a drum (1 or 2)")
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
            movie.Publish("songs.folder", LumenHostValue.FromString(Shell.Arcade.TjaFolders(Shell.Options.TjaRoot)[0]));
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
            // Green's original song select returns on the closed category folder and opens onto the remembered song;
            // the by-difficulty folder stays open (its own opening asks for the course and ★ again).
            var startKey = host.Catalog.Categories.ElementAtOrDefault(host.Session.StartCategory)?.Key;
            var start = host.Session.StartSong >= 0 || _openLibrary is null || startKey == SongSelectCatalogView.SearchKey
                ? (host.Session.StartCategory, host.Session.StartSong) : (-1, -1);
            var folderReturn = Shell.Frontend.FolderFirst && start.Item1 >= 0 && start.Item2 >= 0
                && Shell.SelectMemory.OnlineSong is null && start.Item1 != host.Session.Catalog.CourseStarCategory;
            if (folderReturn && placeCursor(loaded, host.Session, start.Item1, -1))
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
        if ((Shell.Frontend.FolderFirst && !SongFocused) || Cursor() is not { } cursor)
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
        var shown = catalog.CourseStarShown;
        movie.Publish("stars.shown", shown is { } filled ? LumenHostValue.FromNumber(filled.Course * 10 + filled.Stars - 1) : LumenHostValue.Undefined);
        movie.Publish("stars.shownOrder", shown is { } sorted ? LumenHostValue.FromNumber(sorted.Order) : LumenHostValue.Undefined);
        movie.Publish("stars.shownDrum", shown is { Drum: > 0 } by ? LumenHostValue.FromNumber(by.Drum) : LumenHostValue.Undefined);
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
            var choice = listed && Shell.Players.ChoiceAccount(side) is { } account ? Shell.Select.DifficultyChoices.Of(account) : null;
            movie.Publish("stars.choice", choice is { } chosen ? LumenHostValue.FromNumber(chosen.Stars) : LumenHostValue.Undefined, side + 1);
            movie.Publish("stars.choiceOrder", choice is { } ordered ? LumenHostValue.FromNumber(ordered.Order) : LumenHostValue.Undefined, side + 1);
            movie.Publish("stars.recommended", recommended is { } r ? LumenHostValue.FromNumber(r) : LumenHostValue.Undefined, side + 1);
        }
    }

    private string? chooseStars(LibraryRows rows, SongSelectCatalogView catalog, int stars, int? order, int? drum)
    {
        if (order is < 0 or > 3)
            return "stars.choose takes an order from 0 to 3";
        var folder = catalog.CourseStarCategory;
        if (folder < 0 || rows.Rows.FirstOrDefault(row => row.Node.Tag is FolderTag tag && tag.Folder == folder).Node is not { } node)
            return "the by-difficulty folder is not listed";
        if (drum is 1 or 2 && Shell.Players.ChoiceAccount(drum.Value - 1) is { } account)
            Shell.Select.DifficultyChoices.Keep(account, stars, order);
        catalog.SelectCourseStar(stars / 10, stars % 10 + 1, order ?? 0, drum ?? 0);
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
        movie.Publish("song.helpingHand", LumenHostValue.FromBoolean(session.HelpingHands && song?.Descriptor.HelpingHand == true));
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
            if (_bestChartKey[side] != chartKey || _bestPlayer[side] != TaikoGuest.Profiles[side]?.Baid || _bestRules != Shell.Rules)
            {
                _bestChartKey[side] = chartKey;
                _bestPlayer[side] = TaikoGuest.Profiles[side]?.Baid;
                _best[side] = chartKey is { } k ? Shell.Best(side, k.ToString()) : null;
            }
            if (side == 1)
                _bestRules = Shell.Rules;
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
    private ScoreRules _bestRules;
    private readonly (long Score, Waddamburo.Game.Scores.TaikoCrown Crown)?[] _best = new (long, Waddamburo.Game.Scores.TaikoCrown)?[2];
}
