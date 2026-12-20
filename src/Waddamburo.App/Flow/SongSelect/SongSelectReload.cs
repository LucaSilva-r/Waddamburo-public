using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Flow.SongSelect;

/// <summary>
/// Reloads Song Select behind a quick plain rainbow (Don-chan): it covers the screen, the change runs
/// (another library, grouping or order, search results), Song Select reloads with its music playing on,
/// and the rainbow opens. The game takes no input meanwhile. It can also leave Song Select under it (a
/// second player joining goes back to the entry).
/// </summary>
internal sealed class SongSelectReload(GameShell shell)
{
    // ponytail: three intermission ticks per game tick; tune if it feels rushed or slow.
    private const int Speed = 3;

    private enum Stage { None, Covering, Revealing }
    private Stage _stage;
    private Action? _change;
    private Waddamburo.Game.Flow.SceneId? _next;
    private bool _keepMusic;

    public bool Busy => _stage != Stage.None;

    /// <summary>Drops a reload under way (the service menu's reset): its change and scene never run.</summary>
    public void Cancel() => (_stage, _change, _next, _scene) = (Stage.None, null, null, null);

    /// <summary>
    /// Covers the screen, then runs <paramref name="change"/> and reloads Song Select (or shows
    /// <paramref name="next"/> instead). <paramref name="cover"/> replaces the rainbow with another
    /// intermission that has its "in" and "out" labels.
    /// </summary>
    public void Start(
        Action change,
        Waddamburo.Game.Flow.SceneId? next = null,
        Waddamburo.Game.Scenes.SceneDefinition? cover = null,
        bool quick = true,
        bool keepMusic = true,
        Waddamburo.Game.Scenes.SceneDefinition? scene = null)
    {
        // A scene switch still under way would make the reload's restart throw (flow not Active).
        if (Busy || shell.Coordinator.Flow.State != Waddamburo.Game.Flow.GameFlowState.Active)
            return;
        _change = change;
        _next = next;
        _keepMusic = keepMusic;
        // The movies decode and upload on worker threads while the rainbow covers (the reload's cost).
        _scene = next is null ? scene ?? shell.Screens.SongSelect(shell.Players.SongSelectSides, shell.Credit.Waiwai, shell.Credit.AiBattle) : null;
        if (_scene is not null)
            shell.Scenes.Prefetch(_scene);
        shell.Overlay.Show(cover ?? shell.Screens.Rainbow);
        shell.Overlay.Cover();
        // Quick reloads hurry the plain rainbow; authored scene switches and other covers play at the skin's speed.
        if (cover is null && quick)
            shell.Overlay.Speed = Speed;
        _stage = Stage.Covering;
        _startTick = shell.Tick;
    }

    private int _startTick;
    private Waddamburo.Game.Scenes.SceneDefinition? _scene;

    // Covered this long (from the cover's start) without the prefetch: finish it the slow way (most of
    // it is decoded by then; a slow reload measured 160 ms).
    private const int PrefetchLimitTicks = 60;

    /// <summary>Drives the reload; true while it runs (the tick's input is taken).</summary>
    public bool Tick()
    {
        if (_stage == Stage.None)
            return false;
        if (shell.Overlay.Player is { IsPlaying: true })
            return true;
        if (_stage == Stage.Covering && _next is null && !shell.Scenes.PrefetchReady && shell.Tick - _startTick < PrefetchLimitTicks)
            return true;
        if (_stage == Stage.Covering && _next is { } next)
        {
            _change?.Invoke();
            _change = null;
            shell.Scenes.Show(next);
            shell.Overlay.Reveal();
            _stage = Stage.Revealing;
            return true;
        }
        if (_stage == Stage.Covering)
        {
            if (_keepMusic && shell.Hosts.SongSelect is { } leaving)
                leaving.Reloading = true;
            _change?.Invoke();
            _change = null;
            shell.Catalog.Replace(_scene!);
            shell.Scenes.Show(FlowScenes.SongSelect);
            shell.Overlay.Reveal();
            _stage = Stage.Revealing;
            return true;
        }
        shell.Overlay.Clear();
        _stage = Stage.None;
        return true;
    }
}
