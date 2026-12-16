using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Platform.Sdl;

public enum LumenInputMode
{
    AuthoredControls,
    PresentationOnly,
}

public static class LumenInputAdapter
{
    public static LumenInputSnapshot CreateSnapshot(
        SdlKeyboardSnapshot keyboard,
        LumenInputMode mode = LumenInputMode.AuthoredControls)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        // Native gameplay owns input and drives movies through semantic callbacks.
        // Forwarding menu keys as well can activate authored preview/debug handlers.
        if (mode == LumenInputMode.PresentationOnly)
            return LumenInputSnapshot.Empty;
        if (mode != LumenInputMode.AuthoredControls)
            throw new ArgumentOutOfRangeException(nameof(mode));
        // A key tapped since the last tick counts as down for this one: movies poll Key.isDown, and a tap that went
        // down and up between two ticks (slow frames, a quick tap) would otherwise never be seen.
        return new LumenInputSnapshot(keyboard.PressedKeys.Concat(keyboard.Presses.Select(static press => press.Key)).SelectMany(mapKey));
    }

    private static IEnumerable<int> mapKey(SdlKeyboardKey key) => key switch
    {
        // Physical Taiko layout -> authored per-player left/right/decide polling.
        SdlKeyboardKey.D => [(int)SdlKeyboardKey.A],
        SdlKeyboardKey.K => [(int)SdlKeyboardKey.S],
        SdlKeyboardKey.F or SdlKeyboardKey.J => [(int)SdlKeyboardKey.Z],
        SdlKeyboardKey.Z => [(int)SdlKeyboardKey.D],
        SdlKeyboardKey.V => [(int)SdlKeyboardKey.F],
        SdlKeyboardKey.X or SdlKeyboardKey.C => [(int)SdlKeyboardKey.C],
        // A wheel notch (menus only) is player 1's left/right ka in every movie (profiles, difficulties),
        // and stays a wheel notch for song select's own list scrolling.
        SdlKeyboardKey.WheelUp => [(int)SdlKeyboardKey.A, (int)key],
        SdlKeyboardKey.WheelDown => [(int)SdlKeyboardKey.S, (int)key],
        _ => [(int)key],
    };
}
