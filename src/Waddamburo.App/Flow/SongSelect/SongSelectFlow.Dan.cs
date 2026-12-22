using Waddamburo.Skins.Green.Art;
using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Library;
using Waddamburo.Lumen.Provider;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow.SongSelect;

// Dan select: the dojo as library rows, the course's requirements, its play.
internal sealed partial class SongSelectFlow
{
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
                .Handle("select.title", _ =>
                {
                    if (!Shell.Frontend.ScriptedScreens) return backToTitle();
                    Shell.Reload.Start(static () => { }, FlowScenes.SongSelect, Shell.Screens.DanExitCover);
                    return null;
                })
                .Install(Shell.Active.Player.Layers.Select(static layer => layer.Player));
        }
        if (_danRows is null && Shell.Dan is { Ready: true } dan)
        {
            _danTree = dan.Tree();
            if (Shell.Frontend.ScriptedScreens)
                _danTree = [.. _danTree.Where(static folder => folder.Tag is "green")];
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
}
