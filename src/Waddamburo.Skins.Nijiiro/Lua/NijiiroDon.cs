using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>The app's Don-chan as the Lua screens drive it: each player's render target, a fresh view, a motion
/// (one-shot ending into a loop; either may be null), facing the other way (CameraReverse), frozen (PauseAnimation),
/// and which character it is (Don.kType_*: 0 Don-chan, 1 Katsu-chan).</summary>
public sealed record NijiiroDon(Func<int, LumenNativeSurfaceKey> Surface, Action Reset, Action<int, string?, string?> Motion,
    Action<int, bool> Reverse, Action<int, bool> Pause, Action<int, int> Kind,
    Action<int, Waddamburo.Game.Scores.DonLook?>? Appearance = null);

/// <summary>Lua can request a gesture and its following loop in either order during one screen tick.</summary>
internal sealed class DonMotionTick
{
    private string? _oneShot;
    private string? _loop;

    // Entry requests the same loop and spin twice. The final flag changes from false at
    // credit confirmation to true on exit. Treat true as cancelling the earlier loop so
    // the renderer holds the last pose. A later SetLoop can still supply a follow-up.
    public void SetOneShot(string name, bool hold)
    {
        _oneShot = name;
        if (hold)
            _loop = null;
    }

    // The animation table names both the introduction and the repeating section. A request
    // for the latter directly (or for a standalone loop) has no introduction.
    public void SetLoop(string name, IEnumerable<string> motions)
    {
        var repeat = name + "_loop";
        if (motions.Contains(repeat, StringComparer.Ordinal))
        {
            _oneShot ??= name;
            _loop = repeat;
        }
        else
            _loop = name;
    }

    public void Apply(int side, Action<int, string?, string?> motion)
    {
        if (_oneShot is null && _loop is null)
            return;
        // An unpaired exit holds its last pose instead of returning to the previous idle.
        motion(side, _oneShot, _loop);
        _oneShot = _loop = null;
    }
}
