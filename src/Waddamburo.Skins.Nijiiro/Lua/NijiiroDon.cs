using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>The app's Don-chan as the Lua screens drive it: each player's render target, a fresh view, a motion
/// (one-shot ending into a loop; either may be null), facing the other way (CameraReverse), frozen (PauseAnimation),
/// and which character it is (Don.kType_*: 0 Don-chan, 1 Katsu-chan).</summary>
public sealed record NijiiroDon(Func<int, LumenNativeSurfaceKey> Surface, Action Reset, Action<int, string?, string?> Motion,
    Action<int, bool> Reverse, Action<int, bool> Pause, Action<int, int> Kind);

/// <summary>Lua can request a gesture and its following loop in either order during one screen tick.</summary>
internal sealed class DonMotionTick
{
    public string? OneShot { get; set; }
    private string? _loop;

    // The animation table names both the introduction and the repeating section. A request
    // for the latter directly (or for a standalone loop) has no introduction.
    public void SetLoop(string name, IEnumerable<string> motions)
    {
        var repeat = name + "_loop";
        if (motions.Contains(repeat, StringComparer.Ordinal))
        {
            OneShot ??= name;
            _loop = repeat;
        }
        else
            _loop = name;
    }

    public void Apply(int side, Action<int, string?, string?> motion)
    {
        if (OneShot is null && _loop is null)
            return;
        // An unpaired exit holds its last pose instead of returning to the previous idle.
        motion(side, OneShot, _loop);
        OneShot = _loop = null;
    }
}
