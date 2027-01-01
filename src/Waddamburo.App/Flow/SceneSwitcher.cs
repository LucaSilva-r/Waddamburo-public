using System.Diagnostics;
using Waddamburo.App.Presentation;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow;

/// <summary>
/// Which scene is on screen and how the game moves to another: <see cref="Show"/> (or the movies' own requests,
/// <see cref="ApplyPending"/>) leaves the active scene, loads the next from the catalog under the held last frame,
/// enters it and tidies memory; <see cref="FadeTo"/> does it under the black fade; <see cref="Prefetch"/> loads a scene
/// in the background ahead of its switch.
/// </summary>
internal sealed class SceneSwitcher(
    GameShell shell,
    ScenePresenter presenter,
    Func<SceneId, FlowScene> flowOf,
    Func<RenderFrame> loadingFrame)
{
    private SceneId? _fadeTarget;
    private int _fadeStartTick;

    /// <summary>The scene on screen.</summary>
    public LumenGameSceneInstance Active { get; private set; } = null!;

    /// <summary>A gameplay lane is on screen (a song, the audio calibration, the benchmark): drums drive it, not the movies' controls.</summary>
    // Also read off the main thread (device presence), before the first scene: none yet, not on a lane.
    public bool OnLane => Active is { } active
        && (active.Id == FlowScenes.Gameplay || active.Id == FlowScenes.Calibration || active.Id == FlowScenes.Benchmark);

    /// <summary>Starts decoding a scene's movies in the background; their textures go up between frames.</summary>
    public void Prefetch(SceneDefinition scene) => presenter.Prefetch(scene);

    /// <summary>The scene being prefetched, until one takes it.</summary>
    public SceneId? Prefetched => presenter.Prefetched;

    /// <summary>Every screen one switch away is loaded (see <see cref="ScreenGraph"/>).</summary>
    public bool WarmReady => presenter.WarmReady;

    /// <summary>The prefetched scene is decoded and uploaded (its switch will not stall).</summary>
    public bool PrefetchReady => presenter.PrefetchReady;

    /// <summary>The active scene's textures, by the scene's texture index.</summary>
    public RenderTextureId[] Textures => presenter.Textures;

    /// <summary>Leaves the active scene and shows <paramref name="scene"/> (loaded fresh from the catalog).</summary>
    public void Show(SceneId scene)
    {
        switchScene(() => shell.Coordinator.TransitionToAsync(scene).AsTask().GetAwaiter().GetResult());
        Console.WriteLine($"Showing {scene} at tick {shell.Tick}.");
    }

    /// <summary>Takes the transition a movie asked for (its scene request).</summary>
    public void ApplyPending()
    {
        shell.ReportDiagnostics();
        switchScene(() => shell.Coordinator.ApplyPendingTransitionAsync().AsTask().GetAwaiter().GetResult());
        Console.WriteLine($"Activated scene '{Active.Id}' at tick {shell.Tick}.");
    }

    /// <summary>The coordinator's scene becomes the active one and its flow enters it (at launch, and after each switch).</summary>
    public void Activate()
    {
        Active = shell.Coordinator.ActiveScene as LumenGameSceneInstance
            ?? throw new InvalidOperationException("The active scene is not a Lumen scene instance.");
        PerformanceRecorder.Scene = Active.Id.ToString();
        shell.Application.SetWindowTitle($"{Waddamburo.App.Hosting.SelfUpdate.WindowTitle} — {Active.Id}");
        HangWatch.At($"showing {Active.Id}");
        presenter.Activate(Active);
        shell.SelectMemory.Entered(Active.Id);
        HangWatch.At($"starting {Active.Id}");
        flowOf(Active.Id).Enter(Active.Id);
        // Every screen there is room for (the texture budget decides); with upscaled textures only the next screens
        // (an upscale is 9x the bytes: the whole graph would fill a GPU's memory).
        // ponytail: no setting; add one (off/on/auto by device memory) if a device runs short.
        presenter.Want(ScreenGraph.Reachable(Active.Id, shell, shell.Arcade.UpscaleTextures && shell.Application.ShowUpscaled ? 1 : int.MaxValue));
    }

    /// <summary>The scene is going on as another (<see cref="Continue"/>), while the flows leave and enter it: its movies,
    /// music and Don-chan stay as they are.</summary>
    public bool Continuing { get; private set; }

    private SceneId? _continueAs;

    /// <summary>On the next tick the scene on screen goes on as <paramref name="scene"/>, made of the same movies
    /// (<see cref="IScreenCompositions.Continues"/>): only the flow changes.</summary>
    public void Continue(SceneId scene) => _continueAs = scene;

    /// <summary>Between ticks (a movie asks for it while it runs).</summary>
    public void FinishContinue()
    {
        if (_continueAs is not { } scene)
            return;
        _continueAs = null;
        if (shell.Reload.Busy || FadePending || shell.Coordinator.Flow.State != GameFlowState.Active)
            return;
        var from = Active.Id;
        Continuing = true;
        try
        {
            flowOf(from).Exit(from);
            shell.Coordinator.Continue(scene);
            PerformanceRecorder.Scene = scene.ToString();
            shell.Application.SetWindowTitle($"{Waddamburo.App.Hosting.SelfUpdate.WindowTitle} — {scene}");
            shell.SelectMemory.Entered(scene);
            flowOf(scene).Enter(scene);
        }
        finally
        {
            Continuing = false;
        }
        Console.WriteLine($"Scene: {from} goes on as {shell.DescribeScene()} at tick {shell.Tick}.");
    }

    /// <summary>Fades to black (the intermission fade's "in", 1 s at normal speed), then shows <paramref name="scene"/>.</summary>
    public void FadeTo(SceneId scene)
    {
        if (_fadeTarget is not null) return;
        // Results -> revival opens on the revival's own shutter.
        // and a screen of our skin that opens from this one's last picture (scenes.json opensFrom) is a cut.
        if (scene == FlowScenes.Retry || shell.SkinOpensItself(scene))
        {
            Show(scene);
            return;
        }
        HangWatch.At("the fade");
        shell.Overlay.Show(shell.Screens.Fade);
        shell.Overlay.Cover();
        _fadeTarget = scene;
        _fadeStartTick = shell.Tick;
    }

    /// <summary>True while a fade is under way; shows its scene once the screen is black.</summary>
    public bool FinishFade()
    {
        if (_fadeTarget is not { } target) return false;
        if (shell.Tick - _fadeStartTick < 60 / shell.Overlay.Speed) return true;
        // Black on screen first: the switch (loading, the clean-up) draws nothing, so the screen kept the fade's last
        // frame, not quite black.
        if (!presenter.HoldShown)
        {
            presenter.Hold(shell.Tick, black: true, loadingFrame);
            return true;
        }
        _fadeTarget = null;
        Show(target);
        shell.Overlay.Clear();
        return true;
    }

    public bool FadePending => _fadeTarget is not null;

    public void CancelFade()
    {
        _fadeTarget = null;
        shell.Overlay.Clear();
    }

    private void switchScene(Action transition)
    {
        var profile = DiagnosticSwitches.Profile;
        var from = Active.Id;
        var start = Stopwatch.GetTimestamp();
        var allocated = GC.GetTotalAllocatedBytes();
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        presenter.Hold(shell.Tick, black: shell.Overlay.IsShown || Active.Id == FlowScenes.Movie, loadingFrame);
        HangWatch.At($"leaving {from}");
        flowOf(Active.Id).Exit(Active.Id);
        presenter.ReleaseScene(Active.Id != FlowScenes.Boot ? Active : null);
        var released = Stopwatch.GetTimestamp();
        presenter.Switching = true;
        try
        {
            HangWatch.At("loading the next scene");
            transition();
        }
        finally
        {
            presenter.Switching = false;
        }
        var loaded = Stopwatch.GetTimestamp();
        Activate();
        var collect = Stopwatch.GetTimestamp();
        var liveCut = !OnLane && !PlatformInfo.IsSwitch && !shell.Overlay.IsShown && shell.SkinOpensItself(Active.Id, from);
        tidyMemory(liveCut);
        shell.Application.DiscardElapsed();
        // Always: the log says where the game is (a report never has to guess the scene or mode).
        Console.WriteLine($"Scene: {from} -> {shell.DescribeScene()} at tick {shell.Tick}.");
        if (profile || PerformanceRecorder.Current is not null)
        {
            using var process = Process.GetCurrentProcess();
            var line = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Profile switch {from} -> {Active.Id}: "
                + $"exit {Stopwatch.GetElapsedTime(start, released).TotalMilliseconds:F0} ms, "
                + $"load {Stopwatch.GetElapsedTime(released, loaded).TotalMilliseconds:F0} ms, "
                + $"enter {Stopwatch.GetElapsedTime(loaded, collect).TotalMilliseconds:F0} ms, "
                + $"collect {Stopwatch.GetElapsedTime(collect).TotalMilliseconds:F0} ms, "
                + $"allocated {(GC.GetTotalAllocatedBytes() - allocated) / 1048576d:F1} MiB, "
                + $"GC {GC.CollectionCount(0) - gen0}/{GC.CollectionCount(1) - gen1}/{GC.CollectionCount(2) - gen2}, "
                + $"managed {GC.GetTotalMemory(false) / 1048576d:F1} MiB, "
                + $"RSS {process.WorkingSet64 / 1048576d:F1} MiB (peak {process.PeakWorkingSet64 / 1048576d:F1}).");
            if (profile)
                Console.Error.WriteLine(line);
            PerformanceRecorder.Current?.Event(line["Profile ".Length..]);
        }
    }

    // What the mix queues ahead of a collection: what the last ones took (500 ms on a Switch, 75 ms on a PC), so the sound
    // plays through. The first one is a guess.
    private TimeSpan _collectCover = TimeSpan.FromMilliseconds(150);

    private void cover(TimeSpan collected) =>
        _collectCover = TimeSpan.FromMilliseconds(Math.Clamp(Math.Max(collected.TotalMilliseconds * 1.2, _collectCover.TotalMilliseconds * 0.8), 150, 700));

    /// <summary>
    /// A full, compacting collection now: the old scene's archives and decoded pixels are large-object garbage the GC
    /// neither compacts nor returns on its own.
    /// </summary>
    internal static void Collect()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    private long _afterCollect;

    private void tidyMemory(bool liveCut)
    {
        System.Runtime.GCSettings.LatencyMode = OnLane
            ? System.Runtime.GCLatencyMode.SustainedLowLatency
            : System.Runtime.GCLatencyMode.Interactive;
        // Ignored without the concurrent collector (iOS): no full collection at all in a song there, short of low memory.
        if (OnLane && System.Runtime.GCSettings.LatencyMode != System.Runtime.GCLatencyMode.SustainedLowLatency)
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.LowLatency;
        // On an uncovered desktop live cut (scenes.json opensFrom, e.g. entry <-> song-select), skip the ~100 ms
        // blocking compacting Gen2+LOH GC unless managed memory has grown significantly since the last collection.
        // Gameplay starts (under the rainbow), fades, and Switch still collect in full every switch.
        if (liveCut)
        {
            var info = GC.GetGCMemoryInfo();
            var grown = GC.GetTotalMemory(false) - _afterCollect;
            var loh = info.GenerationInfo[3].SizeAfterBytes;
            if (grown < 128L * 1024 * 1024 && loh < 128L * 1024 * 1024)
                return;
        }
        // Every switch, a song's start included (under the standing rainbow), cleans up in full, whatever it costs: the
        // screens ahead load in the background, and their garbage otherwise came due inside the next screen or song (a
        // Switch: 100-500 ms collections, the heap growing 650 -> 1000 MiB a session). Pausing in a switch is fine; the
        // mixer plays on (it is native), and the mix queues past it where it is not.
        var started = Stopwatch.GetTimestamp();
        HangWatch.At("cleaning up memory");
        shell.Audio?.FillAhead(_collectCover);
        Collect();
        _afterCollect = GC.GetTotalMemory(false);
        cover(Stopwatch.GetElapsedTime(started));
    }
}
