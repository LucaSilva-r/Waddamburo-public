namespace Waddamburo.Platform.Sdl;

/// <summary>What kind of device the game runs on: phones and tablets hide the desktop-only settings and features.</summary>
public static class PlatformInfo
{
    // Before IsMobile: static initialisers run in order, and IsMobile reads it.
    /// <summary>WADDAMBURO_MOBILE=1 on a desktop: the mouse acts as a finger, and its cursor shows.</summary>
    public static bool Emulated { get; } = !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS()
        && Environment.GetEnvironmentVariable("WADDAMBURO_MOBILE") == "1";

    /// <summary>Android or iOS: touch drum, the game's files in the app's own storage, no second process.</summary>
    // WADDAMBURO_MOBILE=1: a desktop acts as a phone (touch buttons, sizes) to look at them.
    public static bool IsMobile { get; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || Emulated;

    /// <summary>
    /// The Switch build (.NET sees a Linux there): plenty of memory and a slow SD card. Its build sets the option
    /// (Waddamburo.Switch, a RuntimeHostConfigurationOption).
    /// </summary>
    public static bool IsSwitch { get; } = AppContext.TryGetSwitch("Waddamburo.Switch", out var value) && value;

    /// <summary>The layout and modchart editors: they draw with ImGui, which only the desktop builds have.</summary>
    public static bool HasEditors => !IsMobile && !IsSwitch;

    /// <summary>
    /// The audio output's native burst in frames (Android: AudioManager's OUTPUT_FRAMES_PER_BUFFER), set by the
    /// platform before audio opens; 0 unknown.
    /// </summary>
    public static int AudioBurstFrames { get; set; }

    /// <summary>Where the screen keyboard starts, as a share of the window's height (0 top, 1 bottom); null while
    /// none is up or the platform does not say (set by the Android and iOS apps).</summary>
    /// ponytail: written on Android's UI thread, read on the game's; an 8-byte value, a stale read is one frame late.
    public static float? KeyboardTop { get; set; }

    /// <summary>
    /// Whether the system grants low-latency audio to a stream like the game's (Android: a probe track at start); null
    /// unknown or not applicable.
    /// </summary>
    public static bool? LowLatencyAudio { get; set; }

    /// <summary>
    /// The requested audio period snapped to whole bursts. Android's mixer pulls whole bursts (and periods of several):
    /// a period that doesn't divide them (256 against 240) leaves SDL's three-period ring short on some pulls, heard as
    /// crackling with no underrun counted anywhere.
    /// </summary>
    public static int SnapAudioFrames(int requested, int burst) =>
        burst <= 0 ? requested : Math.Max(1, (int)Math.Round((double)requested / burst)) * burst;
}
