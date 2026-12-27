namespace Waddamburo.Formats.Diagnostics;

/// <summary>
/// Where the game's main thread is, for the log of a game that hangs: such a game leaves no crash file, and its log just
/// ends. The main loop beats once a pass and names the slow things it starts; the log's own thread asks
/// <see cref="Check()"/> and writes what the main thread was at when it stopped.
/// </summary>
public static class HangWatch
{
    public const long HungAfterMs = 5000;
    private const int Kept = 8;

    private static readonly object Gate = new();
    private static readonly (string Step, long At)[] Steps = new (string, long)[Kept];
    private static int s_thread = -1, s_count;
    private static long s_beat;
    private static bool s_told;

    /// <summary>A pass of the main loop starts, on the thread to watch.</summary>
    public static void Beat() => Beat(Environment.TickCount64);

    public static void Beat(long now)
    {
        lock (Gate)
            (s_thread, s_beat, s_count) = (Environment.CurrentManagedThreadId, now, 0);
    }

    /// <summary>The main thread starts this now (anything from another thread is left out: movies load on workers too).</summary>
    public static void At(string step) => At(step, Environment.TickCount64);

    public static void At(string step, long now)
    {
        if (Environment.CurrentManagedThreadId != Volatile.Read(ref s_thread))
            return;
        lock (Gate)
            Steps[s_count++ % Kept] = (step, now);
    }

    /// <summary>The line to log: once when the main thread has stood still too long, once when it goes on; else null.</summary>
    public static string? Check() => Check(Environment.TickCount64);

    public static string? Check(long now)
    {
        lock (Gate)
        {
            var hung = now - s_beat >= HungAfterMs;
            if (s_thread == -1 || hung == s_told)
                return null;
            s_told = hung;
            if (!hung)
                return "Hang: the game goes on.";
            var trail = Enumerable.Range(Math.Max(0, s_count - Kept), Math.Min(s_count, Kept))
                .Select(static index => Steps[index % Kept]).Select(step => $"{step.Step} ({now - step.At} ms ago)");
            return $"Hang: the game has stood still for {now - s_beat} ms. It started, the last one unfinished: {string.Join(", ", trail)}. "
                + $"Pool threads {ThreadPool.ThreadCount}, waiting work {ThreadPool.PendingWorkItemCount}, "
                + $"memory {Environment.WorkingSet >> 20} MiB, GC paused {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms in all.";
        }
    }
}
