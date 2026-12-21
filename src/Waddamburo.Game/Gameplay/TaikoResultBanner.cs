using Waddamburo.Catalog;

namespace Waddamburo.Game.Gameplay;

/// <summary>
/// The end-of-song banner (action_result labels). Traced in the original game (easy to oni, 120 to
/// 212 BPM): the host jumps the movie to fail / success / fullcombo 0.8 s after the chart's last
/// note or roll ends (816-817 ms after the last hit, whatever the tempo), not at the audio's end.
/// The shutter then closes <see cref="ShutterDelay"/> later.
/// </summary>
public static class TaikoResultBanner
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(0.8);

    /// <summary>Banner to shutter close: 9.0 s in both traced songs, while the song's audio had already ended.</summary>
    public static readonly TimeSpan ShutterDelay = TimeSpan.FromSeconds(9);

    public static TimeSpan Time(PlayableChart chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        // Asked every tick: a loop, not LINQ.
        var last = TimeSpan.Zero;
        var any = false;
        foreach (var note in chart.HitObjects)
            (last, any) = (any && last >= note.StartTime ? last : note.StartTime, true);
        foreach (var note in chart.LongNotes)
            (last, any) = (any && last >= note.EndTime ? last : note.EndTime, true);
        return last + Delay;
    }

    public static string Label(bool cleared, bool fullCombo) =>
        !cleared ? "fail" : fullCombo ? "fullcombo" : "success";
}
