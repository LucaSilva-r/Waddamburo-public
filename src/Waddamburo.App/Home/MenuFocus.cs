using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Home;

/// <summary>A cursor step: the arrows' four directions, or a drum's rims through every stop in order.</summary>
internal enum FocusMove { None, Left, Right, Up, Down, Previous, Next }

/// <summary>
/// The one set of rules for a screen's cursor. The screen lists its lines from the top, each with how many stops it has
/// (buttons side by side) and which one is current; <see cref="Read"/> says what the keys or the drum ask and
/// <see cref="Move"/> where the cursor goes. Moving only points: the screen acts when the centre presses the stop.
/// <list type="bullet">
/// <item>Left and Right stay in the line; Up and Down go to the next line that has stops, on its current one.</item>
/// <item>The rims (a drum alone) walk every stop, line after line, so nothing is out of a drum's reach.</item>
/// </list>
/// </summary>
internal static class MenuFocus
{
    public readonly record struct Line(int Count, int Current = 0);

    public readonly record struct Stop(int Line, int Index);

    /// <summary>
    /// The step this tick asks for. In the menus an arrow is also a rim hit (GameShell.menuKeys), for the movies that only
    /// know the drum: the arrow is read first, and its rim is not a second step.
    /// </summary>
    public static FocusMove Read(SdlKeyboardSnapshot keys)
    {
        if (keys.IsDown(SdlKeyboardKey.Left)) return FocusMove.Left;
        if (keys.IsDown(SdlKeyboardKey.Right)) return FocusMove.Right;
        if (keys.IsDown(SdlKeyboardKey.Up)) return FocusMove.Up;
        if (keys.IsDown(SdlKeyboardKey.Down)) return FocusMove.Down;
        var pads = SdlInputBindings.Pads;
        if (keys.IsDown(pads[0]) || keys.IsDown(pads[4])) return FocusMove.Previous;
        return keys.IsDown(pads[3]) || keys.IsDown(pads[7]) ? FocusMove.Next : FocusMove.None;
    }

    /// <summary>The centre (or Enter, a controller's confirm) presses the stop under the cursor.</summary>
    public static bool Picks(SdlKeyboardSnapshot keys)
    {
        var pads = SdlInputBindings.Pads;
        return GameActions.Down(keys, GameAction.Confirm)
            || keys.IsDown(pads[1]) || keys.IsDown(pads[2]) || keys.IsDown(pads[5]) || keys.IsDown(pads[6]);
    }

    /// <summary>What a menu sounds for these keys: true don (the centre), false ka (a step), null nothing.</summary>
    public static bool? Sound(SdlKeyboardSnapshot keys) => Picks(keys) ? true : Read(keys) != FocusMove.None ? false : null;

    /// <summary>Where a step from a stop leads; the same stop at the edges.</summary>
    public static Stop Move(IReadOnlyList<Line> lines, Stop at, FocusMove move)
    {
        if (move == FocusMove.None)
            return at;
        // The lines may have changed since (a list loading again): a stop that is gone counts as the nearest one left.
        var count = at.Line >= 0 && at.Line < lines.Count ? lines[at.Line].Count : 0;
        var back = move is FocusMove.Left or FocusMove.Up or FocusMove.Previous;
        if (move is FocusMove.Left or FocusMove.Right or FocusMove.Previous or FocusMove.Next)
        {
            var index = Math.Min(at.Index, count) + (back ? -1 : 1);
            if (index >= 0 && index < count)
                return at with { Index = index };
            if (move is FocusMove.Left or FocusMove.Right)
                return at;
        }
        for (var line = Math.Min(at.Line, lines.Count) + (back ? -1 : 1); line >= 0 && line < lines.Count; line += back ? -1 : 1)
            if (lines[line].Count > 0)
                return new(line, move switch
                {
                    FocusMove.Previous => lines[line].Count - 1,
                    FocusMove.Next => 0,
                    _ => Math.Clamp(lines[line].Current, 0, lines[line].Count - 1),
                });
        return at;
    }
}
