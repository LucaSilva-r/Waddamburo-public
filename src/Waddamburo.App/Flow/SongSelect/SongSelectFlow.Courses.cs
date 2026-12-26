using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Library;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow.SongSelect;

// The course select: each drum's course, chart and AI battle support level, and the song started.
internal sealed partial class SongSelectFlow
{
    // Plays the chart's course for every joined drum.
    // The course the movie shows (select.course): song.start on a song plays its chart of it.
    private int _shownCourse = (int)TaikoCourse.Oni;
    // Each drum's course (two players may play different ones); select.course without a drum sets both.
    private readonly int[] _drumCourses = [(int)TaikoCourse.Oni, (int)TaikoCourse.Oni];

    /// <summary>On a cabinet too the movie asks for the other drum's player itself (select.join), its own exit played.</summary>
    public bool MovieJoins { get; set; }

    // select.join(drum): the other drum's player joins: "who's playing?" on the entry with the players in and that drum
    // choosing, then the songs again. Our movie asks once its exit (the drum back to the entry's) has played.
    private string? joinFromSongs(LumenHostValue[] arguments)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
            return "select.join takes the drum's number, 1 or 2";
        var side = (int)drum.AsNumber() - 1;
        if (Shell.Arcade.Home ? Shell.Setup is null : !MovieJoins)
            return "who's playing? is home only";
        if (Shell.Players.JoinedSides.Contains(side) || Shell.Players.JoinedSides.Count != 1)
            return "that drum is already in";
        if (Shell.PlayRequests.Pending is not null)
            return "a song is starting";
        if (Shell.Coins is { } coins && coins.Missing(1) > 0)
            return "the credits are missing";
        Shell.Hosts.SongSelect?.RememberCurrentSong();
        if (Shell.Setup is not { } setup)
        {
            // The cabinet's entry joins (and charges) the new drum; the first one is in.
            Shell.Credit.EntryTrigger = side;
            Shell.Credit.EntryRejoined = Shell.Players.JoinedSides.Min;
            Shell.Scenes.FadeTo(FlowScenes.Entry);
            return null;
        }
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
}
