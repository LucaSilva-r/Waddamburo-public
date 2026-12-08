using System.Diagnostics;

namespace Waddamburo.Lumen.Runtime;

/// <summary>What a skin's scripts cost, per movie and per function, for its author (--skin-dev, F5). Off unless
/// enabled: then every script function call and movie tick is timed on the thread that enabled it. A function is named
/// by the name it was first called by (`layout`, `onEnterFrame`), as anonymous methods have none.
/// ponytail: one stopwatch read per call (~20 ns, about 10% on a call-heavy skin); only on while authoring.</summary>
public static class LumenScriptProfiler
{
    public readonly record struct Entry(string Name, bool Movie, double AverageMs, double SelfMs, double WorstMs, double Calls);

    private sealed class Stat(string name, bool movie)
    {
        public readonly string Name = name;
        public readonly bool Movie = movie;
        public int Active;
        public long TickInclusive, TickSelf, SumInclusive, SumSelf, Worst, Calls;
    }

    private struct Frame
    {
        public Stat Stat;
        public long Start, Child;
    }

    private static readonly Dictionary<string, Stat> s_functions = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Stat> s_movies = new(StringComparer.Ordinal);
    private static readonly Frame[] s_stack = new Frame[512];
    private static int s_depth, s_thread, s_ticks;

    public static bool Enabled { get; private set; }

    /// <summary>Times scripts from now on, on the calling thread (the game's).</summary>
    public static void Enable()
    {
        s_thread = Environment.CurrentManagedThreadId;
        Enabled = true;
    }

    /// <summary>Whether something is being timed (a movie tick or a call): a call from the engine starts its movie.</summary>
    internal static bool Inside => s_depth > 0;

    internal static bool EnterMovie(string? name) => enter(s_movies, name is null ? "movie" : Path.GetFileNameWithoutExtension(name), movie: true);

    internal static bool EnterFunction(string name) => enter(s_functions, name, movie: false);

    private static bool enter(Dictionary<string, Stat> stats, string name, bool movie)
    {
        if (!Enabled || Environment.CurrentManagedThreadId != s_thread || s_depth == s_stack.Length)
            return false;
        if (!stats.TryGetValue(name, out var stat))
            stats[name] = stat = new Stat(name, movie);
        stat.Active++;
        stat.Calls++;
        s_stack[s_depth++] = new Frame { Stat = stat, Start = Stopwatch.GetTimestamp() };
        return true;
    }

    /// <summary>Ends what the matching Enter (that returned true) started.</summary>
    internal static void Exit()
    {
        var frame = s_stack[--s_depth];
        var spent = Stopwatch.GetTimestamp() - frame.Start;
        var stat = frame.Stat;
        stat.TickSelf += spent - frame.Child;
        if (--stat.Active == 0) // a recursive call's time is in its outermost call's
            stat.TickInclusive += spent;
        if (s_depth > 0)
            s_stack[s_depth - 1].Child += spent;
    }

    /// <summary>One game tick done (the shell calls it): its times join the window's.</summary>
    public static void EndTick()
    {
        if (!Enabled) return;
        s_ticks++;
        fold(s_functions);
        fold(s_movies);

        static void fold(Dictionary<string, Stat> stats)
        {
            foreach (var stat in stats.Values)
            {
                stat.SumInclusive += stat.TickInclusive;
                stat.SumSelf += stat.TickSelf;
                stat.Worst = Math.Max(stat.Worst, stat.TickInclusive);
                stat.TickInclusive = stat.TickSelf = 0;
            }
        }
    }

    /// <summary>The window since the last take, per tick: movies first, then the costliest functions by their own time.
    /// Starts a new window.</summary>
    public static IReadOnlyList<Entry> Take(int functions)
    {
        var ticks = Math.Max(1, s_ticks);
        var toMs = 1000.0 / Stopwatch.Frequency;
        Entry entry(Stat stat) => new(stat.Name, stat.Movie, stat.SumInclusive * toMs / ticks, stat.SumSelf * toMs / ticks,
            stat.Worst * toMs, (double)stat.Calls / ticks);
        // Movies costing at least 0.02 ms a tick (0.25 ms on a Switch), at most four.
        var result = s_movies.Values.Select(entry).Where(static each => each.AverageMs >= 0.02)
            .OrderByDescending(static each => each.AverageMs).Take(4)
            .Concat(s_functions.Values.Where(static stat => stat.SumSelf > 0).Select(entry)
                .OrderByDescending(static each => each.SelfMs).Take(functions))
            .ToList();
        foreach (var stat in s_movies.Values.Concat(s_functions.Values))
            stat.SumInclusive = stat.SumSelf = stat.Worst = stat.Calls = 0;
        s_ticks = 0;
        return result;
    }
}
