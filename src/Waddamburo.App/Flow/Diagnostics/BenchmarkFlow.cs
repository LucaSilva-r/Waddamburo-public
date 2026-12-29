using System.Diagnostics;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Flow.Diagnostics;

/// <summary>
/// The benchmark's song: the built-in stress chart (Benchmark/stress.tja: dense streams, big notes, rolls,
/// balloons, Go-Go, scroll and BPM changes, branches) on a lane of its own, the bot drumming it, over a click
/// track (no music file to ship). Like the audio calibration, it needs no song library, so every machine plays
/// the same thing. <see cref="Done"/> once the chart has ended.
/// </summary>
internal sealed class BenchmarkFlow(GameShell shell) : FlowScene(shell)
{
    // The chart's BPM (stress.tja's BPM: header); the click only keeps the clock, its beat need not follow changes.
    private static readonly TimeSpan Beat = TimeSpan.FromMinutes(1d / 180);
    private static readonly TimeSpan After = TimeSpan.FromSeconds(3);

    private PlayableChart? _chart;
    private GameplayAutoplay? _bot;
    private GameplayTimeline? _timeline;
    private AudioStreamTransport? _transport;
    // A test play's: notes come up for this long before the first can be hit.
    private static readonly TimeSpan TestLead = TimeSpan.FromSeconds(2);
    private DirectPlayTest? _test;
    private readonly Stopwatch _clock = new(); // without audio

    /// <summary>The chart has ended (and a little after), or <see cref="Limit"/> has passed.</summary>
    public bool Done { get; private set; }

    /// <summary>Both lanes play it (two Don-chans, two lanes' movies): set before <see cref="Scene"/>.</summary>
    public bool TwoPlayers { get; set; }

    /// <summary>--play: this chart and course instead of the stress chart.</summary>
    public DirectPlay? Play { get; set; }

    private long _startTick;

    /// <summary>Chart time it stops at, when shorter than the chart.</summary>
    public TimeSpan Limit { get; set; } = TimeSpan.MaxValue;

    /// <summary>The lane's scene: the regular gameplay's parts, picked the same way every run.</summary>
    public SceneDefinition Scene() =>
        Shell.Screens.Gameplay(FlowScenes.Benchmark, new Random(1), Shell.EnsoLayout,
            Play?.Enso is { } name ? Shell.Skins.Named(name) : null, 0, twoPlayers: TwoPlayers);

    /// <summary>The stress chart, as the TJA reader reads it.</summary>
    public static PlayableChart Chart()
    {
        using var stream = typeof(BenchmarkFlow).Assembly.GetManifestResourceStream("Waddamburo.Benchmark.stress.tja")
            ?? throw new InvalidDataException("The benchmark chart is missing from the build.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return TjaCatalogProvider.ReadChart(bytes.ToArray(),
            new ChartKey(new SongKey(SongSourceKind.Tja, "waddamburo-benchmark"), "oni"), TaikoCourse.Oni);
    }

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Play;

    public override void Enter(SceneId scene)
    {
        Done = false;
        // One player and two report apart (the shell named the scene just before).
        PerformanceRecorder.Scene = TwoPlayers ? "benchmark-2p" : "benchmark-1p";
        // ponytail: TJA only, which is what the test charts are; a fumen would need the stock reader.
        _chart = Play is { } play ? TjaCatalogProvider.ReadChart(File.ReadAllBytes(play.Chart),
            new ChartKey(new SongKey(SongSourceKind.Tja, play.Chart), play.Course.ToString().ToLowerInvariant()), play.Course) : Chart();
        var authored = _chart;
        if (Play?.Layout is { } path)
        {
            if (!Shell.Frontend.Layouts)
                throw new ArgumentException("--play-layout needs a frontend with layouts (Green's).");
            var tracks = ChartModFile.ReadTracks(File.ReadAllBytes(path), null);
            _chart = ChartModFile.ApplyLayout(_chart, tracks);
            Shell.Application.Squeeze43 = tracks.TryGetValue("camera.aspect", out var aspect) && aspect.Any(key => key.Value < 1);
        }
        _test = Play?.Test;
        if (_test is not null)
            _chart = _chart.From(_test.From);
        _timeline = new GameplayTimeline(_chart.AuthoredOffset, Beat * 8);
        PlayableChart[] charts = TwoPlayers ? [_chart, _chart] : [_chart];
        if (TwoPlayers && Play?.Layout is not null)
            for (var lane = 0; lane < charts.Length; lane++)
                charts[lane] = Gameplay.GameplayFlow.SplitLayout(authored, _chart, lane);
        var course = Play?.Course ?? TaikoCourse.Oni;
        Shell.Gameplay.Start(charts, Shell.Active, [.. charts.Select(_ => course)]);
        _startTick = Shell.Tick;
        Shell.ShotsFrom = Shell.Tick;
        // Only the song runs flat out: boot and loading wait on real time, and ticks raced through them would differ.
        Shell.Application.OneTickPerFrame = Play is not null && Shell.Headless;
        _bot = new GameplayAutoplay(charts, 0);
        _clock.Restart();
        // --play headless keeps time by ticks: no click to follow.
        if (_test is not null && Shell.Audio is { } output)
        {
            var song = new EditorPlayback(output.Mixer.Format);
            if (_test.Song is { } file)
                song.SetSong(EditorPlayback.Decode(file, output.Mixer.Format));
            song.Play((_test.From - TestLead - _chart.AuthoredOffset).TotalSeconds, 1);
            _transport = output.PlayTransport(new ScheduledAudioSource(song, TimeSpan.Zero, TimeSpan.Zero));
        }
        else if (Shell.Audio is { } audio && !(Play is not null && Shell.Headless))
        {
            var clicks = new ClickTrack(audio.Mixer.Format, Beat, ClickTrack.Tone(audio.Mixer.Format, 2000), ClickTrack.Tone(audio.Mixer.Format, 1000));
            _transport = audio.PlayTransport(new ScheduledAudioSource(clicks, TimeSpan.Zero, TimeSpan.Zero), AudioBus.Metronome);
        }
        Console.WriteLine($"Benchmark song started ({(TwoPlayers ? 2 : 1)}P): {_chart.NoteCount} notes, {_chart.Duration.TotalSeconds:F0} s.");
    }

    public override void Exit(SceneId scene)
    {
        if (_transport is { } transport)
            Shell.Audio?.Mixer.Stop(transport.Handle);
        _transport = null;
        Shell.Gameplay.Stop();
        if (Play?.Layout is not null) Shell.Application.Squeeze43 = false;
        Shell.Application.OneTickPerFrame = false;
    }

    // Headless: by ticks, so a run repeats exactly.
    private TimeSpan chartTime() => _test is { } test
        ? (_transport is { } song ? Shell.Audio!.GetPosition(song) : _clock.Elapsed) + test.From - TestLead - TimeSpan.FromMilliseconds(Shell.Arcade.AudioOffsetMs)
        : _timeline!.ChartTime(_transport is { } transport && Shell.Audio is { } audio
        ? audio.GetPosition(transport) : Shell.Headless ? TimeSpan.FromSeconds((Shell.Tick - _startTick) / 60d) : _clock.Elapsed);

    public override void Advance(LumenInputSnapshot input)
    {
        var frames = Shell.Gameplay.AdvanceAnimations(chartTime(), input);
        Shell.DonRenderer?.Advance(frames);
    }

    public override void Tick(FlowInput input)
    {
        if (Shell.Overlay.Player is { IsPlaying: false })
            Shell.Overlay.Clear();
    }

    public override LumenRenderSnapshot CreateSnapshot(float interpolation) =>
        Shell.Gameplay.CreateSnapshot(chartTime(), interpolation);

    // The bot's presses only: the player's keys do nothing here, but in a test play.
    public override void UpdateFrame(SdlKeyboardSnapshot keys)
    {
        if (_chart is null)
            return;
        var time = chartTime();
        if (_test is null)
            Shell.Gameplay.Advance(_bot!.Apply(new SdlKeyboardSnapshot([], null, keys.Timestamp), time), time);
        else
            Shell.Gameplay.Advance(keys, time - TimeSpan.FromMilliseconds(Shell.Arcade.InputOffsetMs));
        if (_test is not null && keys.Presses.Any(static press => press.Key == SdlKeyboardKey.Escape))
            Done = true;
        if (time > _chart.Duration + After || time > Limit)
            Done = true;
    }
}
