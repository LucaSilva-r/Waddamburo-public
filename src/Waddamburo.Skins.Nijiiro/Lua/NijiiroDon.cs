using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>The app's Don-chan as the Lua screens drive it: each player's render target, a fresh view, a motion
/// (one-shot ending into a loop; either may be null), facing the other way (CameraReverse), frozen (PauseAnimation),
/// and which character it is (Don.kType_*: 0 Don-chan, 1 Katsu-chan).</summary>
public sealed record NijiiroDon(Func<int, LumenNativeSurfaceKey> Surface, Action Reset, Action<int, string?, string?> Motion,
    Action<int, bool> Reverse, Action<int, bool> Pause, Action<int, int> Kind);
