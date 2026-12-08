using System.Diagnostics;

namespace Waddamburo.Platform.Sdl.Timing;

public readonly record struct FixedStepUpdate(int ExecutedTicks, int DroppedTicks);

/// <summary>Converts elapsed wall time into bounded fixed-rate simulation ticks.</summary>
public sealed class FixedStepAccumulator
{
    private double _accumulatedTicks;
    private readonly Func<long> _timestamp;

    /// <param name="ticksPerSecond">The fixed steps per second.</param>
    /// <param name="maximumCatchUpTicks">The most steps run in one go after a stall.</param>
    /// <param name="timestamp">Stopwatch-frequency clock that times the ticks (tests pass their own).</param>
    public FixedStepAccumulator(double ticksPerSecond = 60, int maximumCatchUpTicks = 5, Func<long>? timestamp = null)
    {
        _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        if (!double.IsFinite(ticksPerSecond) || ticksPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCatchUpTicks);
        TicksPerSecond = ticksPerSecond;
        MaximumCatchUpTicks = maximumCatchUpTicks;
    }

    public double TicksPerSecond { get; }

    public int MaximumCatchUpTicks { get; }

    public double InterpolationFraction => _accumulatedTicks - Math.Floor(_accumulatedTicks);

    public FixedStepUpdate AddElapsed(TimeSpan elapsed, Action tick, int remainingTickLimit = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(tick);
        ArgumentOutOfRangeException.ThrowIfNegative(remainingTickLimit);

        _accumulatedTicks += elapsed.TotalSeconds * TicksPerSecond;
        var pending = checked((int)Math.Min(Math.Floor(_accumulatedTicks), int.MaxValue));
        if (pending == 0 || remainingTickLimit == 0)
            return default;

        var relevantPending = Math.Min(pending, remainingTickLimit);
        var allowed = Math.Min(relevantPending, MaximumCatchUpTicks);
        // Another tick runs only while this frame's ticks, that one included (its cost taken as the last one's), fit in
        // a tick's worth of real time. When ticks are expensive (a slow CPU, the Switch's song select at 13 ms a tick),
        // running the backlog makes every frame longer and the next backlog bigger (two ticks a frame: 37 ms frames;
        // five: 10 fps). Dropping it keeps one tick a frame and the game a little slow instead. Cheap ticks (well under
        // a millisecond on a PC) still catch up after a hitch. Not under a tick limit (headless runs stay deterministic).
        var budget = remainingTickLimit == int.MaxValue ? (long)(Stopwatch.Frequency / TicksPerSecond) : long.MaxValue;
        var start = _timestamp();
        var executed = 0;
        var last = start;
        while (executed < allowed)
        {
            tick();
            executed++;
            var now = _timestamp();
            if (budget != long.MaxValue && now - start + (now - last) > budget)
                break;
            last = now;
        }
        var dropped = remainingTickLimit < pending
            ? 0
            : pending - executed;
        _accumulatedTicks -= executed + dropped;
        return new FixedStepUpdate(executed, dropped);
    }
}
