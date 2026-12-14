using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow.Gameplay;

internal sealed partial class GameplayFlow
{
    // The playing chart's background video (BackgroundVideo), opened when a song that has one is drawn.
    // ponytail: it stays open after the song until the next song's first frame replaces or closes it.
    private BackgroundVideo? _video;
    private static readonly TimeSpan VideoFade = TimeSpan.FromSeconds(0.5);

    /// <summary>The background video's frame, for the scene's native fill.</summary>
    public RenderTextureId? ResolveVideo(LumenNativeSurfaceKey surface) => _video?.Resolve(surface);

    // Each frame: the video of the chart at that time, its frame, and where the scene draws it.
    private void showVideo(TimeSpan chartTime)
    {
        var mode = Shell.Arcade.BackgroundVideo;
        var wanted = mode == BackgroundVideoMode.Off || Demo ? null : _mode.Video(chartTime);
        // Nijiiro's collaboration backdrops draw their own video (in their slot, under the dancers), looped.
        var scene = wanted is null && mode != BackgroundVideoMode.Off && !Demo && Shell.Frontend == Frontends.Frontend.Nijiiro
            ? Frontends.NijiiroScreens.Instance.Video : null;
        if (scene is not null)
        {
            if (_video?.Path != scene)
            {
                _video?.Dispose();
                _video = BackgroundVideo.Open(Shell.Application, new Waddamburo.Catalog.ChartVideo(scene, TimeSpan.Zero), 360,
                    Shell.Arcade.BackgroundVideoFps);
            }
            var at = chartTime < TimeSpan.Zero ? TimeSpan.Zero : chartTime;
            _video?.Show(_video.Duration is { Ticks: > 0 } length ? TimeSpan.FromTicks(at.Ticks % length.Ticks) : at);
            Shell.Gameplay.Video = null;
            return;
        }
        if (wanted?.Video.Path != _video?.Path)
        {
            _video?.Dispose();
            _video = wanted is { } open ? BackgroundVideo.Open(Shell.Application, open.Video,
                open.Video.Area?.Height ?? (mode == BackgroundVideoMode.UnderLane && _play.Charts.Length == 1 ? 372 : 720),
                Shell.Arcade.BackgroundVideoFps) : null;
        }
        var fade = 1f;
        if (_video is not null && wanted is { } shown)
        {
            _video.Show(shown.Time);
            // Half a second in from its start and out to its end: an opaque one from and to black, a keyed one from and
            // to nothing (the dancers stay away after it).
            fade = (float)(Math.Clamp(shown.Time / VideoFade, 0, 1)
                * (_video.Duration is { } length ? Math.Clamp((length - shown.Time) / VideoFade, 0, 1) : 1));
        }
        // An opaque video (not added nor keyed) covers the backdrops from the song's start: before its first frame they
        // are black, not the skin's (a video starting later in the song).
        Shell.Gameplay.Video = _video is { } video && (video.Visible || !video.HidesDancers)
            ? new(video.Width / video.Height, mode == BackgroundVideoMode.UnderLane && _play.Charts.Length == 1,
                Shell.Arcade.BackgroundVideoDim / 100f, video.Additive, video.Area, video.HidesDancers, video.LumaCurve,
                video.Visible, fade, Shell.Arcade.VideoLaneBottom, Shell.Arcade.VideoLaneOpacity / 100f,
                Squeezed: Shell.Application.Squeeze43, Scaling: Shell.Arcade.VideoScaling,
                UiOpacity: Shell.Arcade.VideoUiOpacity / 100f)
            : null;
    }
}
