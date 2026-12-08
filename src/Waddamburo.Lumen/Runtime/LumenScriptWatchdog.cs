namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// A skin's script that locks the game: one entry into the scripts (a frame's actions, an event, a callback) ran out of
/// <see cref="LumenRuntimeLimits.MaxInstructionsPerEntry"/> and its calls were refused from then on. The game asks
/// <see cref="Take"/> each tick and shows what locked (the movie and the calls under way) so the skin's maker can fix
/// it, offering the bundled skin instead.
/// </summary>
public static class LumenScriptWatchdog
{
    public sealed record Hang(string Movie, string Calls, long Instructions);

    private static (string Movie, string Calls)? _caught;
    private static Hang? _hang;

    internal static bool Caught => _caught is not null;

    // The first refused call of the entry: what was running then.
    internal static void Catch(string? movie, string calls) => _caught = (movie ?? "a movie", calls);

    // The entry is over, past its budget: a lock if a call was refused (one that just finished long is only slow).
    internal static void Spent(long instructions)
    {
        if (_caught is { } caught)
            _hang ??= new Hang(caught.Movie, caught.Calls, instructions);
        _caught = null;
    }

    /// <summary>The lock seen since the last call, if any.</summary>
    public static Hang? Take()
    {
        var hang = _hang;
        _hang = null;
        return hang;
    }
}
