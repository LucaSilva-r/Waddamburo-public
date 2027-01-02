using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Game.SongSelect;

public enum SongBoardTextureKind
{
    Compact,
    Expanded,
}

public readonly record struct SongBoardTextureStyle
{
    public SongBoardTextureStyle(uint compactOutlineRgb)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(compactOutlineRgb, 0x00ff_ffffU);
        CompactOutlineRgb = compactOutlineRgb;
    }

    public uint CompactOutlineRgb { get; }
}

public interface ISongBoardTextureService
{
    LumenNativeSurfaceKey GetSongTitle(
        SongSelectSong song,
        SongBoardTextureStyle style,
        SongBoardTextureKind kind);

    /// <summary>
    /// A song's title drawn horizontally at 720x103 (scene_change's song name), which is also the reward animation's song plates'
    /// shape (Songname_hlong's fill is 360x52). The shop's song detail is vertical, like Song Select's boards.
    /// </summary>
    LumenNativeSurfaceKey GetTransitionTitle(SongSelectSong song, string? subtitle = null) => default;

    /// <summary>A folder name: Compact = vertical spine text, Expanded = horizontal banner.</summary>
    LumenNativeSurfaceKey GetFolderName(string name, SongBoardTextureKind kind, uint outlineRgb = 0);

    /// <summary>A picture file (a folder's spine/header/box image).</summary>
    LumenNativeSurfaceKey GetImage(string path);

    /// <summary>A built-in folder's drawn art part.</summary>
    LumenNativeSurfaceKey GetFolderArt(FolderArt art, FolderArtPart part);

    /// <summary>An open folder's description: the lines ('\n') as vertical columns, right to left.</summary>
    LumenNativeSurfaceKey GetFolderDescription(string lines, uint outlineRgb);
    /// <summary>The open folder's picture (344x424) for a feature folder the game has no art for: its songs' titles.</summary>
    LumenNativeSurfaceKey GetFolderSongList(IReadOnlyList<SongSelectSong> songs);
}

public sealed record SongPreviewRequest(
    SongKey Song,
    CatalogAssetKey Audio,
    TimeSpan Start);

public interface ISongPreviewController
{
    /// <summary>A song preview, or null for Song Select's background music.</summary>
    void SetPreview(SongPreviewRequest? request);

    /// <summary>Silence: no preview and no background music (Song Select closed, or the chosen song's title is up).</summary>
    void Silence();

    /// <summary>
    /// A song was chosen: what plays goes on (under the rainbow, until its title appears and the host silences it)
    /// and nothing else starts.
    /// </summary>
    void Hold();
}

public sealed record SongSelection(
    long CatalogRevision,
    SongKey Song,
    ChartKey? PlayerOneChart,
    ChartKey? PlayerTwoChart);

/// <summary>Owns browser requests while remaining independent of Lumen and content sources.</summary>
public sealed class SongSelectSession
{
    private readonly ISongBoardTextureService _textures;
    private readonly ISongPreviewController _previews;
    private readonly IPlayRequestSink _playRequests;

    public SongSelectSession(
        SongSelectCatalogView catalog,
        ISongBoardTextureService textures,
        ISongPreviewController previews,
        IPlayRequestSink playRequests)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _textures = textures ?? throw new ArgumentNullException(nameof(textures));
        _previews = previews ?? throw new ArgumentNullException(nameof(previews));
        _playRequests = playRequests ?? throw new ArgumentNullException(nameof(playRequests));
    }

    /// <summary>What is listed; replaced in place when our skin's tree is regrouped (an osu! Group or Sort choice).</summary>
    public SongSelectCatalogView Catalog { get; set; }

    // --- The screen's state, whatever movie shows it ---

    /// <summary>
    /// What the movie said of its screen (Wd.request("select.state", key, value, drum)): text, bool or number by key
    /// and drum (0 the screen, 1 or 2 a drum). A key never sent reads null.
    /// </summary>
    public Dictionary<(string Key, int Drum), object?> Reported { get; } = [];

    public object? Report(string key, int drum = 0) => Reported.GetValueOrDefault((key, drum));

    /// <summary>The folder the cursor starts on.</summary>
    public int StartCategory { get; init; }

    /// <summary>The song the cursor starts on inside <see cref="StartCategory"/> (-1: on the folder).</summary>
    public int StartSong { get; init; } = -1;

    /// <summary>Song Select picks the song for the player, as when the time runs out (the online guest, on the host's song).</summary>
    public bool ForcePick { get; init; }

    /// <summary>The countdown (the movie starts it; home or the countdown off: it holds its full time).</summary>
    public SongSelectTimer Timer { get; } = new();

    /// <summary>False: the countdown is off (home, the cabinet setting): it holds its full time.</summary>
    public bool Counting { get; init; } = true;

    /// <summary>False: no song gets a helping hand (an AI battle: the other drum's lane is AI-Don's).</summary>
    public bool HelpingHands { get; init; } = true;

    /// <summary>The countdown was started (seconds).</summary>
    public event Action<double>? CountdownStarted;

    public event Action? CountdownStopped;

    // The clock ran out in the list: it stands at its 30 seconds until the courses (Nijiiro).
    private bool _held;

    public void StartCountdown(double seconds)
    {
        _held = false;
        Timer.Start(seconds);
        if (!Counting)
            Timer.Stop();
        CountdownStarted?.Invoke(seconds);
    }

    /// <summary>Keep the remaining credit time unless the course transition needs a minimum.</summary>
    public bool ExtendCountdown(string phase)
    {
        if (TimeLeft is not { } left)
            return false;
        var seconds = phase switch
        {
            "course" when _held || left < 30 => 30,
            "list" when left == 0 => 30,
            "options" when left == 0 => 10,
            // AI battle (ghost_song_select's TIME table): the support drawer opens with at least 15 seconds, and
            // its option panels get 30 when the clock runs out.
            "support" when left < 15 => 15,
            "aiOptions" when left == 0 => 30,
            _ => 0,
        };
        if (seconds == 0)
            return false;
        StartCountdown(seconds);
        if (phase == "list")
        {
            Timer.Stop();
            _held = true;
        }
        return true;
    }

    public void StopCountdown()
    {
        Timer.Stop();
        _held = false;
        RecordPick();
        CountdownStopped?.Invoke();
    }

    // A song was picked: the timer's value now counts for the titles that ask where it stopped.
    private bool _picked;

    /// <summary>
    /// Where the pick stops the timer (Green's 668899 titles), as the timer shows it; it still ticks once after the pick
    /// (players aimed a second above), so the timer's stop (StopCountdown, or leaving) records it again.
    /// </summary>
    public void RecordPick(bool picked = false)
    {
        _picked |= picked;
        if (_picked)
            TaikoGuest.SelectSeconds = Counting ? (int)Math.Ceiling(Timer.Remaining.TotalSeconds) : null;
    }

    /// <summary>Seconds left on the countdown; null while none runs (home, or the countdown off).</summary>
    public int? TimeLeft => Counting && (Timer.IsRunning || _held) ? (int)Math.Ceiling(Timer.Remaining.TotalSeconds) : null;

    /// <summary>The list's cursor settled on a folder (its voice plays).</summary>
    public event Action<int>? FolderCursorMoved;

    public void MoveFolderCursor(int category) => FolderCursorMoved?.Invoke(category);

    /// <summary>
    /// The by-difficulty panel's 前回 board: each playing drum's course (Ura counts as Oni) and its ★. Courses are
    /// catalog courses (<see cref="TaikoCourse"/>), -1 for a drum that does not play.
    /// </summary>
    public void RecordLastCourses(int category, int song, int playerOneCourse, int playerTwoCourse)
    {
        Catalog.TryGetSong(category, song, out var played);
        for (var side = 0; side < 2; side++)
        {
            var course = side == 0 ? playerOneCourse : playerTwoCourse;
            if (course < 0)
                continue;
            TaikoGuest.LastCourse[side] = Math.Min(course, (int)TaikoCourse.Oni);
            // Oni picked where it showed at once (a song missing a course: no right-ka presses, no isMania) stays
            // shown, or the next song's cursor starts on its hidden slot.
            if (course == (int)TaikoCourse.Oni)
                TaikoGuest.Mania[side] = true;
            if (played is not null && course <= (int)TaikoCourse.Oni && SongSelectCatalogView.CourseStar(played, course) is { } stars)
                TaikoGuest.LastCourseStar[side] = (course, stars);
        }
    }

    /// <summary>The folder open in the list (-1: none).</summary>
    public int OpenFolder { get; private set; } = -1;

    /// <summary>The song whose courses are being chosen (folder and song index); null in the list.</summary>
    public (int Category, int Song)? CourseSelect { get; private set; }

    /// <summary>The song whose courses are being chosen; null in the list.</summary>
    public SongSelectSong? CourseSelectSong { get; private set; }

    /// <summary>Backing out of the courses: they are closing, the list does not take steps yet.</summary>
    public bool LeavingCourseSelect { get; set; }

    /// <summary>The players decided the mode-switch folder (to the other song select).</summary>
    public bool ModeSwitchRequested { get; private set; }

    /// <summary>The players decided the how-to-play folder (the tutorial).</summary>
    public bool TutorialRequested { get; private set; }

    /// <summary>The players decided the dan dojo (its folder, or a series in it).</summary>
    public bool DanRequested { get; private set; }

    /// <summary>The series decided in the dan dojo folder; null: the folder itself (a cabinet's).</summary>
    public string? DanSeriesPicked { get; private set; }

    /// <summary>The players decided a library folder: Song Select reloads with that library.</summary>
    public SongSourceKind? LibraryRequested { get; private set; }

    /// <summary>The players decided a Group or Sort spine: Song Select reloads with the next grouping or order.</summary>
    public SongBrowseControl? BrowseRequested { get; private set; }

    /// <summary>A Group or Sort folder's choice was decided (its value: the mode's name, or Genre/Game for the Wii libraries).</summary>
    public (SongBrowseControl Control, string Value)? BrowsePicked { get; private set; }

    /// <summary>The folder and song of the last course decided (to come back to it).</summary>
    public (CategoryKey Category, SongKey Song)? Picked { get; private set; }

    /// <summary>The by-difficulty folder's choice when <see cref="Picked"/> was picked in it; null: picked elsewhere.</summary>
    public CourseStarChoice? PickedStars { get; private set; }

    /// <summary>Forgets the last course decided (a new credit starts on the default song).</summary>
    public void ForgetPicked() => (Picked, PickedStars) = (null, null);

    /// <summary>Remembers a song as picked, so Song Select comes back to it.</summary>
    public void Remember(int category, int song)
    {
        if (Catalog.TryGetSong(category, song, out var picked))
            (Picked, PickedStars) = ((Catalog.HomeOf(category, picked.Descriptor.Key), picked.Descriptor.Key), Catalog.CourseStarOf(category));
    }

    public void Open(int folder) => OpenFolder = folder;

    /// <summary>Closes the open folder; the folder that was open.</summary>
    public int Close()
    {
        var closed = OpenFolder;
        OpenFolder = -1;
        return closed;
    }

    /// <summary>The courses of a song open (a dan series spine: the dojo is requested, back comes here).</summary>
    public void BeginCourses(int category, int song)
    {
        CourseSelect = (category, song);
        if (Catalog.TryGetSong(category, song, out var picked) && SongSelectCatalogView.DanSeriesOf(picked.Descriptor.Key) is { } series)
        {
            DanSeriesPicked = series;
            DanRequested = true;
            (Picked, PickedStars) = ((Catalog.Categories[category].Key, picked.Descriptor.Key), null);
        }
        else if (picked is not null && SongSelectCatalogView.BrowseOptionOf(picked.Descriptor.Key) is { } option)
            BrowsePicked = option;
        CourseSelectSong = Catalog.TryGetSong(category, song, out var open) ? open : null;
        LeavingCourseSelect = false;
    }

    public void LeaveCourses()
    {
        CourseSelectSong = null;
        LeavingCourseSelect = false;
    }

    /// <summary>A folder that is a choice by itself was decided: the mode switch, the tutorial, the dojo, a library, a browse spine.</summary>
    public void Choose(int category)
    {
        if (category == Catalog.ModeSwitchCategory)
            ModeSwitchRequested = true;
        else if (category == Catalog.TutorialCategory)
            TutorialRequested = true;
        else if (category == Catalog.DanCategory)
            DanRequested = true;
        else if ((uint)category < (uint)Catalog.Categories.Length)
        {
            LibraryRequested = Catalog.Categories[category].Link;
            BrowseRequested = Catalog.Categories[category].Control;
        }
    }

    public SongSelection? Selection { get; private set; }

    public SongPreviewRequest? Preview(int category, int song)
    {
        SongPreviewRequest? request = null;
        if (Catalog.TryGetSong(category, song, out var selected)
            && selected.Descriptor.AudioAsset is { } audio)
        {
            request = new SongPreviewRequest(
                selected.Descriptor.Key,
                audio,
                selected.Descriptor.PreviewStart ?? TimeSpan.Zero);
        }
        _previews.SetPreview(request);
        return request;
    }

    public void StopPreview() => _previews.SetPreview(null);

    public void StopMusic() => _previews.Silence();

    public LumenNativeSurfaceKey GetBoardTexture(
        int category,
        int song,
        SongBoardTextureKind kind)
    {
        if (!Catalog.TryGetSong(category, song, out var selected))
            throw new ArgumentOutOfRangeException(
                nameof(song),
                $"Song Select referenced category {category}, song {song} outside the pinned catalog.");
        return _textures.GetSongTitle(selected, Catalog.BoardStyle(category, selected), kind);
    }

    /// <summary>The random board's title of a song it rolls past.</summary>
    public LumenNativeSurfaceKey GetRollingTitle(SongSelectSong song, SongBoardTextureKind kind) =>
        _textures.GetSongTitle(song, Catalog.BoardStyle(Catalog.RollCategory, song), kind);

    public LumenNativeSurfaceKey GetFolderName(string name, SongBoardTextureKind kind, uint outlineRgb = 0) =>
        _textures.GetFolderName(name, kind, outlineRgb);

    public LumenNativeSurfaceKey GetImage(string path) => _textures.GetImage(path);

    public LumenNativeSurfaceKey GetFolderArt(FolderArt art, FolderArtPart part) => _textures.GetFolderArt(art, part);

    public LumenNativeSurfaceKey GetFolderDescription(string lines, uint outlineRgb) => _textures.GetFolderDescription(lines, outlineRgb);

    public LumenNativeSurfaceKey GetFolderSongList(IReadOnlyList<SongSelectSong> songs) => _textures.GetFolderSongList(songs);

    /// <remarks><paramref name="options"/>: each drum's play options (left, right).</remarks>
    public SongSelection Select(int category, int song, int playerOneCourse, int playerTwoCourse,
        IReadOnlyList<Gameplay.TaikoPlayOptions>? options = null)
    {
        if (!Catalog.TryGetSong(category, song, out var selected))
            throw new ArgumentOutOfRangeException(nameof(song));
        // Either side may play alone; -1 = that drum has no player.
        if (playerOneCourse < 0 && playerTwoCourse < 0)
            throw new ArgumentOutOfRangeException(nameof(playerOneCourse), "Song Select selected no player's course.");
        return SelectCharts(category, song, chart(selected, playerOneCourse, required: false),
            chart(selected, playerTwoCourse, required: false), options);
    }

    /// <summary>
    /// Plays these charts of the song (each drum's; null: that drum has no player): a song select that picks charts, not
    /// courses (an osu! set's many Oni charts).
    /// </summary>
    public SongSelection SelectCharts(int category, int song, SongChartDescriptor? playerOne, SongChartDescriptor? playerTwo,
        IReadOnlyList<Gameplay.TaikoPlayOptions>? options = null)
    {
        if (!Catalog.TryGetSong(category, song, out var selected))
            throw new ArgumentOutOfRangeException(nameof(song));
        if (playerOne is null && playerTwo is null)
            throw new ArgumentException("Song Select selected no player's chart.", nameof(playerOne));
        if (new[] { playerOne, playerTwo }.OfType<SongChartDescriptor>().Any(chart => !selected.Descriptor.Charts.Contains(chart)))
            throw new ArgumentException($"A chart is not one of song '{selected.Descriptor.Key}'.", nameof(playerOne));
        var selection = new SongSelection(
            Catalog.Revision,
            selected.Descriptor.Key,
            playerOne?.Key,
            playerTwo?.Key);
        // Two players play the courses' duet charts when the song has them (left drum's, right drum's).
        var duet = playerOne is not null && playerTwo is not null;
        var players = new[]
        {
            playerOne is null ? null : request(LocalPlayerSlot.PlayerOne, playerOne, duet) with { Options = options?.ElementAtOrDefault(0) ?? default },
            playerTwo is null ? null : request(LocalPlayerSlot.PlayerTwo, playerTwo, duet) with { Options = options?.ElementAtOrDefault(1) ?? default },
        }.OfType<PlayerChartRequest>()
            .Select(player => player with { HelpingHand = !duet && HelpingHands && selected.Descriptor.HelpingHandOn(player.Course, player.Options.SongSkip) });
        var playRequest = new PlayRequest(
            Catalog.Revision,
            selected.Descriptor.Key,
            selected.Descriptor.AudioAsset,
            players) { AiChallenge = Catalog.Categories[category].Key == SongSelectCatalogView.AiChallengeKey };
        if (!_playRequests.TryRequestPlay(playRequest))
            throw new InvalidOperationException("Another play request is already pending.");

        // The preview plays on, unchanged, under the rainbow; the host silences it as the song's title appears (#17).
        _previews.Hold();
        (Picked, PickedStars) = ((Catalog.HomeOf(category, selection.Song), selection.Song), Catalog.CourseStarOf(category));
        return Selection = selection;
    }

    private static SongChartDescriptor? chart(SongSelectSong song, int courseIndex, bool required)
    {
        if (!required && courseIndex < 0)
            return null;
        if ((uint)courseIndex >= 5)
            throw new ArgumentOutOfRangeException(nameof(courseIndex));
        var course = (TaikoCourse)courseIndex;
        // A song without the movie's always-shown courses (an Edit-only TJA still lists easy..hard): its nearest
        // course, the harder one on a tie, rather than a handoff that fails and leaves Song Select waiting.
        return song.Descriptor.Charts.FirstOrDefault(chart => chart.Course == course)
            ?? song.Descriptor.Charts.Where(static chart => chart.Course is not null)
                .OrderBy(chart => Math.Abs((int)chart.Course!.Value - courseIndex)).ThenByDescending(static chart => chart.Course)
                .FirstOrDefault()
            ?? throw new InvalidOperationException($"Song '{song.Descriptor.Key}' does not provide {course}.");
    }

    private static PlayerChartRequest request(LocalPlayerSlot player, SongChartDescriptor chart, bool duet) => new(
        player,
        chart.Key,
        duet && !chart.DuetChartAssets.IsEmpty
            ? chart.DuetChartAssets[player == LocalPlayerSlot.PlayerOne ? 0 : 1]
            : chart.ChartAsset,
        ChartHash.PlayedCourse(chart.Key, chart.Course ?? throw new InvalidOperationException($"Chart '{chart.Key}' has no Taiko course.")));
}
