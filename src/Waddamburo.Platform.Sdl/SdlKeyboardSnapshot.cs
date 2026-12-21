using System.Collections.Immutable;

namespace Waddamburo.Platform.Sdl;

/// <summary>Portable keyboard state captured after SDL event processing.</summary>
public sealed class SdlKeyboardSnapshot
{
    private readonly ImmutableHashSet<SdlKeyboardKey> _pressedKeys;

    public static SdlKeyboardSnapshot Empty { get; } = new([]);

    public SdlKeyboardSnapshot(IEnumerable<SdlKeyboardKey> pressedKeys,
        IEnumerable<SdlKeyPress>? presses = null, TimeSpan timestamp = default)
    {
        ArgumentNullException.ThrowIfNull(pressedKeys);
        // Nothing held (most frames): the shared empty set, without walking the source.
        _pressedKeys = pressedKeys is ICollection<SdlKeyboardKey> { Count: 0 } ? [] : pressedKeys.ToImmutableHashSet();
        Presses = presses switch
        {
            null or ICollection<SdlKeyPress> { Count: 0 } => [],
            // Snapshots made from snapshots (most, every tick): their presses are in order already.
            ImmutableArray<SdlKeyPress> ordered when inOrder(ordered) => ordered,
            _ => [.. presses.OrderBy(static press => press.Timestamp)],
        };
        Timestamp = timestamp;
    }

    private static bool inOrder(ImmutableArray<SdlKeyPress> presses)
    {
        for (var index = 1; index < presses.Length; index++)
            if (presses[index].Timestamp < presses[index - 1].Timestamp)
                return false;
        return true;
    }

    /// <summary>No key down and no press: nothing a filter or a mapping would change.</summary>
    public bool IsEmpty => _pressedKeys.IsEmpty && Presses.IsEmpty;

    public TimeSpan Timestamp { get; }
    public ImmutableArray<SdlKeyPress> Presses { get; }

    public bool IsDown(SdlKeyboardKey key) => _pressedKeys.Contains(key);

    public ImmutableArray<SdlKeyboardKey> PressedKeys => [.. _pressedKeys.Order()];
}

public readonly record struct SdlKeyPress(SdlKeyboardKey Key, TimeSpan Timestamp);

public enum SdlKeyboardKey
{
    Backspace = 8,
    Tab = 9,
    Enter = 13,
    // Either Shift key.
    Shift = 16,
    Escape = 27,
    Space = 32,
    PageUp = 33,
    PageDown = 34,
    Left = 37,
    Up = 38,
    Right = 39,
    Down = 40,
    Delete = 46,
    Digit0 = 48,
    Digit1 = 49,
    Digit2 = 50,
    Digit3 = 51,
    Digit4 = 52,
    Digit5 = 53,
    Digit6 = 54,
    Digit7 = 55,
    Digit8 = 56,
    Digit9 = 57,
    A = 65,
    B = 66,
    C = 67,
    D = 68,
    E = 69,
    F = 70,
    G = 71,
    H = 72,
    I = 73,
    J = 74,
    K = 75,
    L = 76,
    M = 77,
    N = 78,
    O = 79,
    P = 80,
    Q = 81,
    R = 82,
    S = 83,
    T = 84,
    U = 85,
    V = 86,
    W = 87,
    X = 88,
    Y = 89,
    Z = 90,
    F1 = 112,
    F2 = 113,
    F3 = 114,
    F5 = 116,
    F7 = 118,
    F8 = 119,
    F12 = 123,
    // Not keys: a notch of the mouse wheel, as a press (menus only).
    WheelUp = 1001,
    WheelDown = 1002,
    // Not keys: the card shortcuts' buttons (arcade), bound to whatever the player picks.
    CardP1 = 1003,
    CardP2 = 1004,
    // Not a key: Shift+Escape, or a controller's Start and B together: the game's built-in settings, whatever the skin.
    BuiltInMenu = 1005,
}

/// <summary>A media key of the keyboard (<see cref="SdlApplication.MediaKey"/>).</summary>
public enum SdlMediaKey
{
    PlayPause,
    Next,
    Previous,
}
