namespace Waddamburo.Lumen.Runtime;

public sealed record LumenRuntimeLimits
{
    public static LumenRuntimeLimits Default { get; } = new();

    public LumenRuntimeLimits(
        // Against runaway loops only: a menu's enter-frame layout runs past 10,000 (and an infinite loop at 100,000
        // costs a few milliseconds a frame).
        int maxInstructionsPerAction = 100_000,
        int maxStackValues = 4_096,
        int maxPendingActions = 4_096,
        int maxRegisters = 256,
        int maxCallDepth = 64,
        // Against a script that locks the game: what one entry into the scripts (a frame's actions, an event, a callback)
        // may run with every call it makes, about a second of script on a slow PC.
        long maxInstructionsPerEntry = 20_000_000)
    {
        MaxInstructionsPerEntry = maxInstructionsPerEntry > 0 ? maxInstructionsPerEntry : throw new ArgumentOutOfRangeException(nameof(maxInstructionsPerEntry));
        MaxInstructionsPerAction = requirePositive(maxInstructionsPerAction, nameof(maxInstructionsPerAction));
        MaxStackValues = requirePositive(maxStackValues, nameof(maxStackValues));
        MaxPendingActions = requirePositive(maxPendingActions, nameof(maxPendingActions));
        MaxRegisters = requirePositive(maxRegisters, nameof(maxRegisters));
        MaxCallDepth = requirePositive(maxCallDepth, nameof(maxCallDepth));
    }

    public int MaxInstructionsPerAction { get; }

    public long MaxInstructionsPerEntry { get; }

    public int MaxStackValues { get; }

    public int MaxPendingActions { get; }

    public int MaxRegisters { get; }

    public int MaxCallDepth { get; }

    private static int requirePositive(int value, string parameterName)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, parameterName);
        return value;
    }
}
