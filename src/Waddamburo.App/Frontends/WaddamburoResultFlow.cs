using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Waddamburo's results: the song's plays (or the course's totals) told to our results movie, its music, and on
/// result.continue (or Escape) the next song: Song Select, or the course list after a course. Home only: no revival,
/// game over, medals or credit end.
/// </summary>
internal sealed class WaddamburoResultFlow(GameShell shell, GameplayFlow gameplay) : FlowScene(shell)
{
    // Our results music starts once the results are up.
    private const int MusicDelayTicks = 60;

    // Online the results go on by themselves after this long: neither player waits on the other.
    private const int RoomResultTicks = 20 * 60;
    private long _startTick;
    private bool _continued;

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Result;

    // Online as a mode: a song together ends back in the lobby.
    private bool inRoom => Shell.Lobby.Session is not null;

    public override void Enter(SceneId scene)
    {
        _startTick = Shell.Tick;
        _continued = false;
        var movies = Shell.Active.Player.Layers.Select(static layer => layer.Player).ToArray();
        new WdRequests("result").Handle("result.continue", _ =>
        {
            if (_continued) return "the results are already ending";
            _continued = true;
            return null;
        }).Install(movies);
        if (Shell.Dan.Result is not null)
        {
            if (Shell.Arcade.Home) Shell.Scenes.Prefetch(Shell.Screens.DaniSelect(Shell.Credit.PlayerSide));
        }
        else if (inRoom)
            Shell.Scenes.Prefetch(Frontends.WaddamburoScreens.Instance.Online);
        else
            Shell.Scenes.Prefetch(Shell.Screens.SongSelect(Shell.Players.SongSelectSides));
    }

    // The results (and the song as the play had it) are on each movie before its first frame.
    public override void Prepare(SceneId scene, Waddamburo.Lumen.Runtime.LumenPlayer movie)
    {
        if (Shell.Dan.Result is { } dan)
        {
            string?[] titles = [.. gameplay.CourseSongs.Select(static song => song.Descriptor.Title.English ?? song.Descriptor.Title.Primary)];
            ResultNames.PublishDan(movie, dan, Shell.Credit.PlayerSide + 1, titles);
            return;
        }
        var plays = Shell.PlayResults();
        ResultNames.Publish(movie, plays, Shell.Credit);
        foreach (var name in (string[])["song.title", "song.subtitle", "song.artist", "song.genre", "song.source"])
            movie.Publish(name, Shell.Gameplay.Provided(name));
        for (var lane = 0; lane < plays.Count; lane++)
            movie.Publish("play.level", Shell.Gameplay.Provided("play.level", lane), plays.Count == 2 ? lane + 1 : Shell.Credit.PlayerSide + 1);
    }

    public override void Tick(FlowInput input)
    {
        // The song's shutter stays over the results until their first frames are drawn.
        if (Shell.Overlay.IsShown && !Shell.Scenes.FadePending && Shell.Tick - _startTick >= 2)
            Shell.Overlay.Clear();
        Shell.Hosts.Poll(FlowScenes.Result);
        if (Shell.Tick - _startTick >= MusicDelayTicks) // StartScreenMusic keeps a playing loop
            Shell.Sounds?.StartScreenMusic("music.result");
        if (Shell.Scenes.FinishFade())
            return;
        var left = inRoom ? Math.Max(0, RoomResultTicks - (Shell.Tick - _startTick)) : (long?)null;
        foreach (var layer in Shell.Active.Player.Layers)
            if (layer.Player.UsesProvider)
                layer.Player.Publish("result.timeLeft", left is { } ticks ? LumenHostValue.FromNumber(Math.Ceiling(ticks / 60.0)) : LumenHostValue.Undefined);
        if (left == 0)
            _continued = true;
        if (input.Escape || _continued)
        {
            if (Shell.Dan.Result is not null && !Shell.Arcade.Home)
                Shell.Scenes.FadeTo(FlowScenes.Boot);
            else
                Shell.Scenes.FadeTo(Shell.Dan.Result is not null ? FlowScenes.DaniSelect : inRoom ? FlowScenes.Online : FlowScenes.SongSelect);
        }
    }

    public override void Exit(SceneId scene)
    {
        Shell.Hosts.Left(scene);
        Shell.Sounds?.StopScreenMusic();
        if (Shell.Dan.Result is not null && !Shell.Arcade.Home)
        {
            Shell.Players.Reset();
            Shell.Credit.SongsPlayed = 0;
        }
        Shell.Dan.Result = null;
    }
}
