using Waddamburo.Catalog;

namespace Waddamburo.Game.Gameplay;

/// <summary>
/// The end-of-song banner (action_result labels). The host jumps the movie to fail / success / fullcombo
/// 80 frames after the chart's last note or roll ends, not at the audio's end (traced session36: 1331 ms after
/// a closing balloon's end; arcade videos: 1.33-1.36 s after the last hit; Don's combo voice ends first).
/// The shutter then closes <see cref="ShutterDelay"/> later.
/// </summary>
public static class TaikoResultBanner
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(80 / 60.0);

    /// <summary>Banner to shutter close: 9.0 s in both traced songs, while the song's audio had already ended.</summary>
    public static readonly TimeSpan ShutterDelay = TimeSpan.FromSeconds(9);

    public static TimeSpan Time(PlayableChart chart) => LastNoteEnd(chart) + Delay;

    /// <summary>
    /// A dan song's banner: 0.8 s, the delay before it was retraced. ponytail: the course's song spacing and the
    /// recorded dan replays (rescored by the server) follow it; move it only with a replay format bump.
    /// </summary>
    public static TimeSpan DanTime(PlayableChart chart) => LastNoteEnd(chart) + TimeSpan.FromSeconds(0.8);

    /// <summary>When the chart's last note or roll ends.</summary>
    public static TimeSpan LastNoteEnd(PlayableChart chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        // Asked every tick: a loop, not LINQ.
        var last = TimeSpan.Zero;
        var any = false;
        foreach (var note in chart.HitObjects)
            (last, any) = (any && last >= note.StartTime ? last : note.StartTime, true);
        foreach (var note in chart.LongNotes)
            (last, any) = (any && last >= note.EndTime ? last : note.EndTime, true);
        return last;
    }

    public static string Label(bool cleared, bool fullCombo) =>
        !cleared ? "fail" : fullCombo ? "fullcombo" : "success";
}
