using System.Diagnostics;
using System.Globalization;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Stock;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Home;

internal enum HomeMenuAction
{
    None,
    Resume,
    Restart,
    /// <summary>Review the song played so far (the play is void).</summary>
    InstantReplay,
    /// <summary>Make <see cref="HomeMenu.LayoutName"/> the active layout (null: the stock screen).</summary>
    UseLayout,
    /// <summary>Make <see cref="HomeMenu.LayoutName"/> active and edit it in the layout editor (the play is void).</summary>
    EditLayout,
    /// <summary>A new empty layout, made active and opened in the layout editor.</summary>
    NewLayout,
    /// <summary>Delete <see cref="HomeMenu.LayoutName"/> (the stock screen if it was active).</summary>
    RemoveLayout,
    /// <summary>Report the watched replay's player to the moderators (the replay carries on).</summary>
    Report,
    SongSelect,
    Title,
    /// <summary>Close the game (home menus outside a song, the attract's demo play included).</summary>
    Quit,
    /// <summary>Leave the online room, back to the usual Song Select.</summary>
    LeaveRoom,
    /// <summary>Start upscaling every texture the game uses (the bake page shows it).</summary>
    BakeTextures,
    /// <summary>Close the game and start it again (settings that apply at start, memory after a bake).</summary>
    RestartGame,
    /// <summary>Reopen the audio output with the new settings (back to the attract, every sound stops).</summary>
    SwitchAudio,
    /// <summary>Start the audio calibration (the calibration page shows it).</summary>
    Calibrate,
    /// <summary>The calibration page closed (saved or not): its sound stops.</summary>
    EndCalibration,
    /// <summary>Open the settings overlay (the service menu's home pages) over the pause choices.</summary>
    Settings,
    /// <summary>Start the game again into the benchmark (it starts again as usual after).</summary>
    RunBenchmark,
    /// <summary>Song Select: play the pending rewards' animation.</summary>
    Rewards,
}

/// <summary>
/// Home mode's Escape menu, behind the overlay that draws it (<see cref="OverlayMenu"/>): which choices there are (a
/// song's pause, the entry's and Song Select's, the attract's, online) and what each does (<see cref="Pick"/>,
/// <see cref="Back"/>), the restart and report prompts shown in their place, the texture bake's and the calibration's
/// pages; and the settings' definitions (<see cref="Sections"/>) that the settings overlay shows.
/// </summary>
internal sealed class HomeMenu(Func<ArcadeSettings> get, Action<ArcadeSettings> apply, Action save, Action<bool> drum)
{
    private sealed record Setting(string Label, Func<ArcadeSettings, int> Get, Func<ArcadeSettings, int, ArcadeSettings> Set,
        Func<int, int, int> Step, int Minimum, Func<int, string> Format, int Maximum, AudioBus? Bus = null, string Hint = "")
    {
        /// <summary>The shown value when it depends on other settings (replaces <see cref="Format"/>).</summary>
        public Func<ArcadeSettings, string>? FormatFor { get; init; }
    }

    // One settings row: a section header or a setting; Shown: whether it applies to the current settings (null: always).
    private sealed record Row(string? Header = null, Setting? Setting = null, Func<ArcadeSettings, bool>? Shown = null);

    // Background upscaling may take all threads but one (the game needs its own).
    private static readonly int UpscaleThreadsMaximum = Math.Max(1, Environment.ProcessorCount - 1);

    /// <summary>The display's exclusive fullscreen modes, largest first (set once by the host).</summary>
    // ponytail: read once at start; a different monitor plugged in later needs a restart.
    public static IReadOnlyList<(int Width, int Height, int RefreshRate)> DisplayModes { get; set; } = [];

    // The Exclusive Period row's choices: the device's minimum (its default when the minimum proves too short), its
    // default, then frames.
    private static readonly int[] ExclusivePeriods = [0, -1, 32, 64, 128, 256, 512, 1024, 2048];

    /// <summary>The exclusive or ASIO output the game runs (its buffer setting and device or driver, the frames it took), or null.</summary>
    public static Func<(AudioOutputMode Mode, int Setting, string? Device, int Frames, int Rate)?>? OutputInUse { get; set; }

    /// <summary>The running ASIO driver's outputs (mono channels); 0 before one ran.</summary>
    public static int AsioOutputs { get; set; }

    /// <summary>The installed ASIO drivers' names (read again as the settings open).</summary>
    public static IReadOnlyList<string> AsioDrivers { get; set; } = [];

    // The ASIO Driver row's choices after the first: the drivers, and the saved one when it is not installed.
    private static string[] asioDrivers(ArcadeSettings s) =>
        s.AsioDriver is { } saved && !AsioDrivers.Contains(saved) ? [.. AsioDrivers, saved] : [.. AsioDrivers];

    // The ASIO Buffer row's choices: the driver's preferred size, then frames (the driver takes the nearest it allows).
    private static readonly int[] AsioBuffers = [0, 32, 64, 128, 256, 512, 1024, 2048];

    /// <summary>The playback devices' names (read again as the settings open).</summary>
    public static IReadOnlyList<string> AudioDevices { get; set; } = [];

    /// <summary>Linux: the ALSA playback PCMs exclusive output lists (read again as the settings open).</summary>
    public static IReadOnlyList<string> AlsaDevices { get; set; } = [];

    // The Audio Device row's choices after the default: the devices (ALSA's for exclusive output on Linux), and the saved
    // one when it is not plugged in.
    private static string[] audioDevices(ArcadeSettings s)
    {
        var devices = OperatingSystem.IsLinux() && s.AudioOutput == AudioOutputMode.Exclusive ? AlsaDevices : AudioDevices;
        return s.AudioDevice is { } saved && !devices.Contains(saved) ? [.. devices, saved] : [.. devices];
    }

    /// <summary>The saved layouts' names (the Layouts page lists them).</summary>
    public static Func<IReadOnlyList<string>> LayoutNames { get; set; } = static () => [];

    /// <summary>The active layout for the song's player count, and whether that count is two (the page's title says so).</summary>
    public static Func<string?> ActiveLayout { get; set; } = static () => null;
    public static Func<bool> TwoPlayerLayouts { get; set; } = static () => false;

    /// <summary>The layout the picked layout action is for (null: the stock screen).</summary>
    public string? LayoutName { get; private set; }

    // The Layouts page (stock, each saved layout, new), then a picked layout's actions. Names are shown as they are:
    // a choice starting with '=' is literal text, not a string key.
    private bool _layoutsPage;
    private string? _layoutPick;
    private bool _removePrompt; // "Remove <layout>?" before it's deleted

    // Exclusive fullscreen exists on Windows only (Linux compositors only emulate it).
    private static readonly bool ExclusiveAvailable = OperatingSystem.IsWindows();

    private static bool exclusive(ArcadeSettings s) => ExclusiveAvailable && s.Fullscreen && s.ExclusiveFullscreen;

    // The Resolution row's choices (0 = native) and the Refresh Rate row's for the chosen one (0 = highest).
    private static (int Width, int Height)[] resolutions => [.. DisplayModes.Select(static m => (m.Width, m.Height)).Distinct()];

    private static int[] rates(ArcadeSettings s) =>
        [.. DisplayModes.Where(m => (m.Width, m.Height) == (s.FullscreenWidth, s.FullscreenHeight))
            .Select(static m => m.RefreshRate).Distinct().OrderDescending()];

    private static readonly int[] FpsCaps = [0, 60, 120, 144, 165, 240, 360, 480, 1000];

    /// <summary>The gameplay skins in the player's data, by name (set once by the host).</summary>
    public static IReadOnlyList<string> Skins { get; set; } = [];

    /// <summary>The languages the texture translation has strings in (set once by the host).</summary>
    public static IReadOnlyList<string> TextureLanguages { get; set; } = [];

    // The Gameplay Skin row's value: 0 automatic, 1 original, then each skin (a name the data lacks shows as automatic).
    public static Game.Scenes.InstalledSkin[] Installed { get; set; } = [];

    private static int skinIndex(ArcadeSettings s) => s.GameplaySkin.ToLowerInvariant() switch
    {
        "auto" => 0,
        "original" => 1,
        var name => Skins.Select(static skin => skin.ToLowerInvariant()).ToList().IndexOf(name) is var index and >= 0 ? index + 2 : 0,
    };

    /// <summary>The section of Taiko Green's own settings (its frontend's skin page, not the general settings).</summary>
    public static readonly string GreenSection = T("section.green");

    private static readonly Row[] Rows_ =
    [
        new(T("section.language")),
        // Each language by its own name, so a player who cannot read the current one still finds theirs.
        new(Setting: new(T("settings.language"),
            static s => Math.Max(0, Array.IndexOf(Available, s.Language == "auto" ? Language : s.Language)),
            static (s, v) => s with { Language = Available[v] }, static (value, step) => value + Math.Sign(step), 0,
            static value => Name(Available[value]), Available.Length - 1, Hint: T("settings.language.hint"))),
        new(Setting: new(T("settings.title_language"), static s => s.EnglishTitles ? 0 : 1, static (s, v) => s with { EnglishTitles = v == 0 },
            static (value, _) => 1 - value, 0, static value => Name(value == 0 ? "en" : "ja"), 1, Hint: T("settings.title_language.hint"))),
        // The skin: in the Language section, which the settings show in OTHERS (beside the frontend switch).
        new(Shown: static s => s.WaddamburoFrontend, Setting: new(T("settings.skin"),
            static s => Array.FindIndex(Installed, skin => skin.Folder == s.SkinFolder) + 1,
            static (s, v) => s with { SkinFolder = v == 0 ? "" : Installed[v - 1].Folder },
            static (value, step) =>
            {
                var next = value + Math.Sign(step);
                while (next > 0 && next <= Installed.Length && !Installed[next - 1].Compatible)
                    next += Math.Sign(step);
                return next > Installed.Length ? value : Math.Max(0, next);
            }, 0, static v => v == 0 ? T("settings.skin.default") : Installed[v - 1].Name, int.MaxValue, Hint: T("settings.skin.hint"))),
        new(T("section.songs")),
        new(Setting: toggle("settings.autoplay", static s => s.Autoplay, static (s, v) => s with { Autoplay = v })),
        new(Setting: toggle("settings.mouse_controls", static s => s.MouseControls, static (s, v) => s with { MouseControls = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: toggle("settings.discord_presence", static s => s.DiscordPresence, static (s, v) => s with { DiscordPresence = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: toggle("settings.upload_custom_songs", static s => s.UploadCustomSongs, static (s, v) => s with { UploadCustomSongs = v })),
        new(Setting: toggle("settings.upload_banner", static s => s.UploadBanner, static (s, v) => s with { UploadBanner = v })),
        // Cache folder: this PC's user cache (the default; follows the user wherever the game is), the game
        // folder, or a path written in config.cfg (shown as custom, kept when chosen again).
        new(Setting: new(T("settings.cache_folder"),
            static s => ArcadeSettings.IsUserCache(s.CacheFolder) ? 0 : ArcadeSettings.IsGameCache(s.CacheFolder) ? 1 : 2,
            static (s, v) => v switch
            {
                0 => s with { CacheFolder = ArcadeSettings.UserCacheValue },
                1 => s with { CacheFolder = ArcadeSettings.GameCacheValue },
                _ => ArcadeSettings.IsUserCache(s.CacheFolder) || ArcadeSettings.IsGameCache(s.CacheFolder)
                    ? s with { CacheFolder = ArcadeSettings.GameCacheValue } : s,
            },
            static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 0 => "settings.cache_folder.user", 1 => "settings.cache_folder.game", _ => "settings.cache_folder.custom" }),
            2, Hint: T("settings.cache_folder.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(T("section.volume")),
        new(Setting: volume("settings.master_volume", static s => s.MasterVolume, static (s, v) => s with { MasterVolume = v }, AudioBus.Bgm)),
        new(Setting: volume("settings.music_volume", static s => s.MusicVolume, static (s, v) => s with { MusicVolume = v }, AudioBus.Bgm)),
        new(Setting: volume("settings.drum_volume", static s => s.DrumVolume, static (s, v) => s with { DrumVolume = v }, null)),
        new(Setting: volume("settings.effects_volume", static s => s.EffectsVolume, static (s, v) => s with { EffectsVolume = v },
            AudioBus.MenuSound)),
        new(Setting: volume("settings.voice_volume", static s => s.VoiceVolume, static (s, v) => s with { VoiceVolume = v }, AudioBus.Voice),
            Shown: static s => Frontends.Frontend.For(s).Mascot), // Don-chan's voice
        new(Setting: volume("settings.menu_volume", static s => s.MenuVolume, static (s, v) => s with { MenuVolume = v }, AudioBus.Bgm)),
        new(Setting: volume("settings.attract_volume", static s => s.AttractVolume, static (s, v) => s with { AttractVolume = v }, AudioBus.Bgm),
            Shown: static s => Frontends.Frontend.For(s).Attract),
        new(T("section.timing")),
        new(Setting: offset("settings.audio_offset", static s => s.AudioOffsetMs, static (s, v) => s with { AudioOffsetMs = v })),
        new(Setting: offset("settings.input_offset", static s => s.InputOffsetMs, static (s, v) => s with { InputOffsetMs = v })),
        new(Setting: new(T("settings.timing_indicator"), static s => (int)s.TimingIndicator,
            static (s, v) => s with { TimingIndicator = (TimingIndicator)v }, static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 0 => "value.off", 1 => "settings.timing_indicator.good_bad", _ => "settings.timing_indicator.always" }), 2,
            Hint: T("settings.timing_indicator.hint"))),
        new(Setting: new(T("settings.drum_debounce"), static s => s.DrumDebounceMs, static (s, v) => s with { DrumDebounceMs = v },
            static (value, step) => value + step, 0,
            static value => value == 0 ? T("value.off") : T("settings.drum_debounce.value", value, 2000 / value), 100,
            Hint: T("settings.drum_debounce.hint"))),
        new(Setting: new(T("settings.retry_hold"), static s => s.RetryHoldMs, static (s, v) => s with { RetryHoldMs = v },
            static (value, step) => value + 50 * Math.Sign(step), 0,
            static value => value == 0 ? T("settings.retry_hold.instant") : T("settings.retry_hold.value", value), 1000,
            Hint: T("settings.retry_hold.hint"))),
        new(Setting: toggle("settings.record_performance", static s => s.RecordPerformance, static (s, v) => s with { RecordPerformance = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(T("section.controls")),
        new(T("section.sound")),
        new(Setting: toggle("settings.stereo_panning", static s => s.StereoPanning, static (s, v) => s with { StereoPanning = v })),
        new(Setting: toggle("settings.mute_in_background", static s => s.MuteInBackground, static (s, v) => s with { MuteInBackground = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: toggle("settings.drum_sound_in_songs", static s => s.DrumSoundInSongs, static (s, v) => s with { DrumSoundInSongs = v })),
        // The output: applied at start (leaving the settings asks for the restart).
        new(T("section.audio_advanced")),
        // Exclusive output: WASAPI on Windows, direct ALSA on Linux; ASIO on Windows only.
        new(Setting: new(T("settings.audio_output"), static s => (int)s.AudioOutput, static (s, v) => s with { AudioOutput = (AudioOutputMode)v },
            static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 1 => "settings.audio_output.exclusive", 2 => "settings.audio_output.asio", _ => "settings.audio_output.shared" }),
            OperatingSystem.IsWindows() ? 2 : 1, Hint: T("settings.audio_output.hint")),
            Shown: static _ => OperatingSystem.IsWindows() || OperatingSystem.IsLinux()),
        // 0 = the system's default, then each device (a saved one that is unplugged listed last).
        new(Setting: new(T("settings.audio_device"), static s => s.AudioDevice is { } name ? Array.IndexOf(audioDevices(s), name) + 1 : 0,
            static (s, v) => audioDevices(s) is var devices && v == 0 || devices.Length == 0 ? s with { AudioDevice = null }
                : s with { AudioDevice = devices[Math.Min(v, devices.Length) - 1] },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue, Hint: T("settings.audio_device.hint"))
        {
            FormatFor = static s => s.AudioDevice is not { } device ? T("settings.audio_device.default")
                : OperatingSystem.IsLinux() && s.AudioOutput == AudioOutputMode.Exclusive ? AlsaOutput.Label(device) : device,
        }, Shown: static s => !PlatformInfo.IsMobile && s.AudioOutput != AudioOutputMode.Asio),
        // ASIO: the driver (0 = the first installed, then each; a saved one no longer installed listed last) and its buffer.
        new(Setting: new(T("settings.asio_driver"), static s => s.AsioDriver is { } name ? Array.IndexOf(asioDrivers(s), name) + 1 : 0,
            static (s, v) => asioDrivers(s) is var drivers && v == 0 || drivers.Length == 0 ? s with { AsioDriver = null }
                : s with { AsioDriver = drivers[Math.Min(v, drivers.Length) - 1] },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue, Hint: T("settings.asio_driver.hint"))
        {
            FormatFor = static s => s.AsioDriver ?? (AsioDrivers.Count == 0 ? T("settings.asio_driver.none") : T("settings.asio_driver.first")),
        }, Shown: static s => s.AudioOutput == AudioOutputMode.Asio),
        // The pairs the running driver has (eight before one ran: up to outputs 15-16).
        new(Setting: new(T("settings.asio_outputs"), static s => s.AsioOutputPair, static (s, v) => s with { AsioOutputPair = v },
            static (value, step) => Math.Clamp(value + Math.Sign(step), 0, AsioOutputs >= 2 ? AsioOutputs / 2 - 1 : 7), 0,
            static value => $"{value * 2 + 1}-{value * 2 + 2}", 63, Hint: T("settings.asio_outputs.hint")),
            Shown: static s => s.AudioOutput == AudioOutputMode.Asio),
        new(Setting: new(T("settings.asio_buffer"), static s => Math.Max(0, Array.IndexOf(AsioBuffers, s.AsioBufferFrames)),
            static (s, v) => s with { AsioBufferFrames = AsioBuffers[v] },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", AsioBuffers.Length - 1, Hint: T("settings.asio_buffer.hint"))
        {
            // The size the driver took, in frames and milliseconds (it may round a requested one).
            FormatFor = static s => (s.AsioBufferFrames == 0 ? T("settings.asio_buffer.preferred") : T("settings.audio_buffer.value", s.AsioBufferFrames))
                + (OutputInUse?.Invoke() is { Mode: AudioOutputMode.Asio } use && use.Setting == s.AsioBufferFrames && use.Device == s.AsioDriver
                    ? T("settings.exclusive_period.in_use", use.Frames, (1000.0 * use.Frames / use.Rate).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)) : ""),
        }, Shown: static s => s.AudioOutput == AudioOutputMode.Asio),
        new(Setting: new(T("settings.audio_buffer"), static s => s.AudioBufferFrames, static (s, v) => s with { AudioBufferFrames = v },
            static (value, step) => step > 0 ? value * 2 : value / 2, 64,
            static value => T("settings.audio_buffer.value", value), 2048, Hint: T("settings.audio_buffer.hint")),
            Shown: static s => s.AudioOutput == AudioOutputMode.Shared),
        new(Setting: new(T("settings.exclusive_period"), static s => Math.Max(0, Array.IndexOf(ExclusivePeriods, s.AudioExclusivePeriod)),
            static (s, v) => s with { AudioExclusivePeriod = ExclusivePeriods[v] },
            static (value, step) => value + Math.Sign(step), 0, static value => ExclusivePeriods[value] switch
            {
                0 => T("settings.exclusive_period.minimum"),
                -1 => T("settings.exclusive_period.default"),
                var frames => T("settings.audio_buffer.value", frames),
            }, ExclusivePeriods.Length - 1, Hint: T("settings.exclusive_period.hint"))
        {
            // Device minimum or default, as the game runs it now: the period it picked, in frames and milliseconds.
            FormatFor = static s => ExclusivePeriods[Math.Max(0, Array.IndexOf(ExclusivePeriods, s.AudioExclusivePeriod))] switch
            {
                0 or -1 when OutputInUse?.Invoke() is { Mode: AudioOutputMode.Exclusive } use && use.Setting == s.AudioExclusivePeriod && use.Device == s.AudioDevice
                    => T(s.AudioExclusivePeriod == 0 ? "settings.exclusive_period.minimum" : "settings.exclusive_period.default")
                        + T("settings.exclusive_period.in_use", use.Frames, (1000.0 * use.Frames / use.Rate).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)),
                0 => T("settings.exclusive_period.minimum"),
                -1 => T("settings.exclusive_period.default"),
                var frames => T("settings.audio_buffer.value", frames),
            },
        },
            Shown: static s => s.AudioOutput == AudioOutputMode.Exclusive),
        new(T("section.display")),
        new(Setting: new(T("settings.fullscreen"), static s => !s.Fullscreen ? 0 : exclusive(s) ? 2 : 1,
            static (s, v) => s with { Fullscreen = v != 0, ExclusiveFullscreen = v == 2 ? true : v == 1 ? false : s.ExclusiveFullscreen },
            static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 0 => "value.off", 1 => "settings.fullscreen.borderless", _ => "settings.fullscreen.exclusive" }),
            ExclusiveAvailable ? 2 : 1,
            Hint: T(ExclusiveAvailable ? "settings.fullscreen.hint_exclusive" : "settings.fullscreen.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Shown: static s => !PlatformInfo.IsMobile && exclusive(s), Setting: new(T("settings.resolution"),
            static s => Array.IndexOf(resolutions, (s.FullscreenWidth, s.FullscreenHeight)) + 1,
            static (s, v) => (v = Math.Min(v, resolutions.Length)) == 0
                ? s with { FullscreenWidth = 0, FullscreenHeight = 0, RefreshRate = 0 }
                : s with { FullscreenWidth = resolutions[v - 1].Width, FullscreenHeight = resolutions[v - 1].Height, RefreshRate = 0 },
            static (value, step) => value + Math.Sign(step), 0,
            static value => value == 0 || value > resolutions.Length ? T("settings.resolution.native") : $"{resolutions[value - 1].Width}x{resolutions[value - 1].Height}",
            int.MaxValue, Hint: T("settings.resolution.hint"))),
        new(Shown: static s => !PlatformInfo.IsMobile && exclusive(s) && s.FullscreenWidth > 0, Setting: new(T("settings.refresh_rate"),
            static s => Array.IndexOf(rates(s), s.RefreshRate) + 1,
            static (s, v) => s with { RefreshRate = Math.Min(v, rates(s).Length) is var index and > 0 ? rates(s)[index - 1] : 0 },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue,
            Hint: T("settings.refresh_rate.hint"))
        {
            FormatFor = static s => s.RefreshRate == 0 ? T("settings.refresh_rate.highest") : T("settings.refresh_rate.value", s.RefreshRate),
        }),
        new(Setting: toggle("settings.vsync", static s => s.Vsync, static (s, v) => s with { Vsync = v })),
        new(Shown: static s => s.Vsync, Setting: new(T("settings.frame_latency"), static s => s.FrameLatency,
            static (s, v) => s with { FrameLatency = v }, static (value, step) => Math.Clamp(value + Math.Sign(step), 1, 3), 1,
            static value => T("settings.frame_latency.value", value), 3, Hint: T("settings.frame_latency.hint"))),
        new(Shown: static s => !exclusive(s), Setting: new(T("settings.frame_limit"),
            static s => Math.Max(0, Array.IndexOf(FpsCaps, s.FpsCap)),
            static (s, v) => s with { FpsCap = FpsCaps[Math.Min(v, FpsCaps.Length - 1)] },
            static (value, step) => value + Math.Sign(step), 0,
            static value => value == 0 ? T("value.off") : T("settings.frame_limit.value", FpsCaps[value]), FpsCaps.Length - 1,
            Hint: T("settings.frame_limit.hint"))),
        new(Setting: new(T("settings.ui_size"), static s => s.UiSize, static (s, v) => s with { UiSize = v },
            static (value, step) => value == 0 ? (step > 0 ? 100 : 0) : value + Math.Sign(step) * 10 is var next && next < 100 ? 0 : Math.Min(next, 200),
            0, static value => value == 0 ? T("value.auto") : T("value.percent", value), 200, Hint: T("settings.ui_size.hint")),
            Shown: static s => s.WaddamburoFrontend),
        new(Setting: new(T("settings.letterbox_size"), static s => s.LetterboxSize, static (s, v) => s with { LetterboxSize = v },
            static (value, step) => value + step, 20, static value => value == 100 ? T("value.off") : T("value.percent", value), 100,
            Hint: T("settings.letterbox_size.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Shown: static s => !PlatformInfo.IsMobile && s.LetterboxSize < 100, Setting: new(T("settings.letterbox_x"), static s => s.LetterboxX,
            static (s, v) => s with { LetterboxX = v }, static (value, step) => value + step, 0, static value => T("value.percent", value), 100,
            Hint: T("settings.letterbox_x.hint"))),
        new(Shown: static s => !PlatformInfo.IsMobile && s.LetterboxSize < 100, Setting: new(T("settings.letterbox_y"), static s => s.LetterboxY,
            static (s, v) => s with { LetterboxY = v }, static (value, step) => value + step, 0, static value => T("value.percent", value), 100,
            Hint: T("settings.letterbox_y.hint"))),
        new(Setting: toggle("settings.performance_overlay", static s => s.PerformanceOverlay, static (s, v) => s with { PerformanceOverlay = v })),
        new(T("section.graphics")),
        new(Setting: new(T("settings.upscale"), static s => (int)s.Upscale, static (s, v) => s with { Upscale = (UpscaleLevel)v },
            static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 0 => "value.off", 1 => "settings.upscale.text", _ => "settings.upscale.full" }), 2,
            Hint: T("settings.upscale.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: new(T("settings.background_upscaling"), static s => s.UpscaleThreads, static (s, v) => s with { UpscaleThreads = v },
            static (value, step) => value + Math.Sign(step), 0,
            static value => value == 0 ? T("value.off") : value == 1 ? T("settings.background_upscaling.one")
                : T("settings.background_upscaling.many", value), UpscaleThreadsMaximum,
            Hint: T("settings.background_upscaling.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: new(T("settings.long_titles"), static s => s.SquashTitles ? 1 : 0, static (s, v) => s with { SquashTitles = v != 0 },
            static (value, _) => 1 - value, 0, static value => T(value != 0 ? "settings.long_titles.squash" : "settings.long_titles.shrink"), 1,
            Hint: T("settings.long_titles.hint"))),
        // Taiko Green's own (its movies, song skins, tutorials, HUD): the TAIKO GREEN page of the settings, shown only
        // on Green's frontend (frontends.md).
        new(GreenSection),
        new(Setting: toggle("settings.random_song_folder", static s => s.RandomSongFolder, static (s, v) => s with { RandomSongFolder = v })),
        new(Setting: toggle("settings.arcade_hud", static s => s.ArcadeHud, static (s, v) => s with { ArcadeHud = v })),
        // 0 follows the menus' language, then each language the translation project has text in.
        new(Setting: new(T("settings.texture_language"),
            static s => s.TextureLanguage == "auto" ? 0 : TextureLanguages.ToList().IndexOf(s.TextureLanguage) + 1,
            static (s, v) => s with { TextureLanguage = v == 0 || v > TextureLanguages.Count ? "auto" : TextureLanguages[v - 1] },
            static (value, step) => Math.Clamp(value + Math.Sign(step), 0, TextureLanguages.Count), 0,
            static value => value == 0 || value > TextureLanguages.Count ? T("settings.texture_language.auto") : Name(TextureLanguages[value - 1]),
            int.MaxValue, Hint: T("settings.texture_language.hint")), Shown: static _ => TextureLanguages.Count > 1),
        new(Setting: toggle("settings.show_oni", static s => s.ShowOni, static (s, v) => s with { ShowOni = v })),
        new(Setting: toggle("settings.fast_song_scroll", static s => s.FastSongScroll, static (s, v) => s with { FastSongScroll = v })),
        new(Setting: new(T("settings.gameplay_skin"), skinIndex,
            static (s, v) => s with { GameplaySkin = (v = Math.Min(v, Skins.Count + 1)) switch { 0 => "auto", 1 => "original", _ => Skins[v - 2] } },
            static (value, step) => Math.Min(value + Math.Sign(step), Skins.Count + 1), 0,
            static value => value switch
            {
                0 => T("settings.gameplay_skin.auto"),
                1 => T("settings.gameplay_skin.original"),
                _ => value - 2 < Skins.Count ? Skins[value - 2] : T("settings.gameplay_skin.auto"),
            },
            int.MaxValue, Hint: T("settings.gameplay_skin.hint"))),
        new(Setting: toggle("settings.hide_tutorials", static s => s.TutorialSeen, static (s, v) => s with { TutorialSeen = v })),
        // Development builds only.
        .. BuildInfo.Dev ? (Row[])[
            new(T("section.developer")),
            new(Setting: toggle("settings.dev_autoplay", static s => s.DevAutoplay, static (s, v) => s with { DevAutoplay = v })),
            new(Setting: toggle("settings.dev_no_focus_pause", static s => s.DevNoFocusPause, static (s, v) => s with { DevNoFocusPause = v })),
        ] : [],
        new(),
    ];

    /// <summary>One of the settings page's settings, for the arcade service menu (which draws and edits it its own way).</summary>
    public sealed record SharedSetting(string Label, Func<ArcadeSettings, int> Get, Func<ArcadeSettings, int, ArcadeSettings> Set,
        Func<int, int, int> Step, int Minimum, int Maximum, Func<ArcadeSettings, string> Show, Func<ArcadeSettings, bool>? Shown, string Hint);

    /// <summary>The settings page's sections (by their title) and their settings; its commands (libraries, controls,
    /// calibration, the bake) are left out.</summary>
    public static IReadOnlyList<(string Title, SharedSetting[] Settings)> Sections { get; } = sections();

    private static List<(string Title, SharedSetting[] Settings)> sections()
    {
        var result = new List<(string Title, SharedSetting[] Settings)>();
        string? title = null;
        var settings = new List<SharedSetting>();
        foreach (var row in Rows_.Append(new Row(Header: "")))
        {
            if (row.Header is not null)
            {
                if (title is not null && settings.Count != 0)
                    result.Add((title, [.. settings]));
                (title, settings) = (row.Header, []);
            }
            else if (row.Setting is { } setting)
                settings.Add(new(setting.Label, setting.Get, setting.Set, setting.Step, setting.Minimum, setting.Maximum,
                    setting.FormatFor ?? (s => setting.Format(Math.Clamp(setting.Get(s), setting.Minimum, setting.Maximum))),
                    row.Shown, setting.Hint));
        }
        return result;
    }

    /// <summary>The buttons beside the drum's label and hint keys, in ArcadeSettings.Buttons order (the coin switches after).</summary>
    public static IReadOnlyList<(string Label, string Hint)> ButtonLabels => ButtonNames;

    // Label and hint keys, in ArcadeSettings.Buttons order.
    private static readonly (string Label, string Hint)[] ButtonNames =
    [
        ("buttons.back", "buttons.back.hint"), ("buttons.search", "buttons.search.hint"),
        ("buttons.scores", "buttons.scores.hint"), ("buttons.practise", "buttons.practise.hint"),
        ("buttons.notices", "buttons.notices.hint"), ("buttons.restart", "buttons.restart.hint"),
        ("buttons.confirm", "buttons.confirm.hint"), ("buttons.screenshot", "buttons.screenshot.hint"),
    ];

    /// <summary>Why a Nijiiro installation can't be read, in the player's language; null when it can.</summary>
    public static string? NijiiroProblemText(NijiiroCatalogProvider installation) =>
        !installation.Exists ? T("library.no_nijiiro")
        : installation.Problem is not { } problem ? null
        : installation.KeysMissing ? T("library.no_keys") : problem;

    private string[] _choices = [];

    public bool IsOpen { get; private set; }

    public int Selection { get; private set; }

    public string Title => T(Bake is not null ? "menu.title.bake" : Calibration is not null ? "menu.title.calibration"
        : _restartPrompt ? "menu.title.restart" : _audioPrompt ? "menu.title.audio" : _reportPrompt ? "menu.title.report"
        : _quitPrompt ? "menu.title.quit" : _layoutsPage ? TwoPlayerLayouts() ? "menu.title.layouts_two" : "menu.title.layouts"
        : "menu.title.paused") is var title
        && _layoutPick is { } pick ? _removePrompt ? T("menu.title.remove_layout", pick) : pick : title;

    /// <summary>The texture bake shown instead of the choices (running or finished).</summary>
    public Presentation.TextureBake? Bake
    {
        get => _bake;
        set
        {
            _bake = value;
            _baked |= value is not null;
        }
    }

    private Presentation.TextureBake? _bake;
    private bool _baked;

    /// <summary>A finished audio calibration, shown instead of the pause choices until saved or discarded.</summary>
    public LatencyCalibration? Calibration
    {
        get;
        set
        {
            field = value;
            _calibrationDoneAt = value is null ? 0 : Stopwatch.GetTimestamp();
        }
    }

    // When the calibration's result showed: a drum hit right after its last one does not save.
    private long _calibrationDoneAt;

    /// <summary>A line above the choices (the restart prompt's reason), or null.</summary>
    public string? Message => _restartPrompt ? T("menu.restart_message") : _audioPrompt ? T("menu.audio_message") : null;

    /// <summary>What the player picked to report the replay for (with <see cref="HomeMenuAction.Report"/>): a server reason.</summary>
    public string ReportReason { get; private set; } = "cheating";

    // The report page: the reasons a replay can be reported for (each choice is "report.{server reason}").
    private bool _reportPrompt;
    private static readonly string[] ReportChoices = ["report.autoplay", "report.macro", "report.cheating", "menu.back"];

    // Quit Game asks first: Yes closes the game, No (the one selected) goes back.
    private bool _quitPrompt;

    // Leaving the settings asks for a restart when a setting that applies at start changed, or after a
    // bake (the memory it used goes back with the restart); "Later" is not asked again for the same state.
    private readonly ArcadeSettings _atStart = get();
    private bool _restartPrompt;
    // Leaving the settings after an audio output change asks to apply it now (back to the attract) or at the next start;
    // "Later" is not asked again for the same settings.
    private bool _audioPrompt;
    private (AudioOutputMode, string?, int, int, string?, int, int)? _audioDeclined;

    /// <summary>The audio output settings the game runs with (set by the host).</summary>
    public static Func<(AudioOutputMode, string?, int, int, string?, int, int)> RunningAudio { get; set; } = static () => default;
    private string? _declined;
    private string[] _pauseChoices = [];

    private string restartState()
    {
        var now = get();
        var changed = now.TjaFolder != _atStart.TjaFolder || now.NijiiroFolder != _atStart.NijiiroFolder || now.OsuFolder != _atStart.OsuFolder || now.OsuStableFolder != _atStart.OsuStableFolder
            || now.StockFolders != _atStart.StockFolders
            || now.CacheFolder != _atStart.CacheFolder
            || now.Language != _atStart.Language || now.EnglishTitles != _atStart.EnglishTitles;
        return changed || _baked
            ? $"{now.TjaFolder}|{now.NijiiroFolder}|{now.StockFolders}|{now.OsuFolder}|{now.OsuStableFolder}|{now.CacheFolder}|{now.Language}|{now.EnglishTitles}|{_baked}" : "";
    }

    /// <summary>The choices shown (the pause choices, or a prompt's).</summary>
    public string[] Rows => [.. _choices.Select(static choice => choice.StartsWith('=') ? choice[1..] : T(choice))];

    // The calibration runs on the gameplay lane and ends in Song Select: offered from there only.
    private bool _calibrationOffered;

    /// <remarks>
    /// <paramref name="replayable"/>: a song's pause menu offers the instant replay of what was played.
    /// <paramref name="reviewing"/>: a replay or practice is on: restarting plays the song for real.
    /// <paramref name="reportable"/>: another player's downloaded replay: its player can be reported.
    /// <paramref name="noResume"/>: a dan course: its pause can't be resumed, only restarted or left.
    /// <paramref name="quit"/>: desktop home mode can close the game outside a song (including the attract demo).
    /// <paramref name="layout"/>: the song can open the layout editor (a local single-player song).
    /// </remarks>
    public void Open(bool gameplay, bool attract = false, bool songSelect = false, bool replayable = false, bool reviewing = false,
        bool reportable = false, bool noResume = false, bool inRoom = false, bool quit = false, bool layout = false, bool rewards = false)
    {
        _noResume = noResume;
        _calibrationOffered = songSelect;
        var restart = reviewing ? "menu.play_song" : "menu.restart_song";
        _choices = gameplay ? replayable
                ? ["menu.resume", restart, "menu.instant_replay", "menu.settings", "menu.song_select"]
                : ["menu.resume", restart, "menu.settings", "menu.song_select"]
            : attract ? ["menu.resume", "menu.settings"] : ["menu.resume", "menu.settings", "menu.return_to_title"];
        if (gameplay && layout)
            _choices = [.. _choices[..^2], "menu.layouts", .. _choices[^2..]];
        if (reportable)
            _choices = [.. _choices[..^1], "menu.report_player", _choices[^1]];
        if (noResume)
            _choices = [restart, "menu.settings", "menu.song_select"];
        // In an online room: a way out of it, back to the usual Song Select. A song with the other player can't be
        // restarted or replayed alone, so that's all its menu offers besides the settings.
        if (inRoom && !gameplay)
            _choices = [.. _choices[..^1], "online.leave", _choices[^1]];
        else if (inRoom)
            _choices = ["menu.resume", "menu.settings", "online.leave"];
        if (quit && !gameplay && !PlatformInfo.IsMobile)
            _choices = [.. _choices, "menu.quit_game"];
        // A phone's files (config.cfg, logs, custom songs) in the system's file screen, which MIUI and others hide.
        if (!gameplay && Boot.OpenGameFiles is not null)
            _choices = [.. _choices, "menu.game_files"];
        // Only while there are rewards to show (Song Select).
        if (rewards && songSelect && !inRoom)
            _choices = [_choices[0], "menu.new_rewards", .. _choices[1..]];
        IsOpen = true;
        Selection = 0;
        _restartPrompt = _audioPrompt = _reportPrompt = _quitPrompt = _layoutsPage = _removePrompt = false;
        _layoutPick = null;
        VgmstreamCli.Recheck(); // it may have been installed while the game ran
    }

    private bool _noResume;

    /// <summary>The calibration can start from here (Song Select's menu: it runs on its own lane and ends there).</summary>
    public bool CalibrationOffered => _calibrationOffered;

    /// <summary>The texture bake's page shows (started from the settings overlay).</summary>
    public void ShowBake(Presentation.TextureBake bake) => Bake = bake;

    /// <summary>
    /// The settings overlay closed: its settings are saved and, when one that applies at start changed, the restart
    /// prompt shows as after the settings page.
    /// </summary>
    public void SettingsOverlayClosed()
    {
        Selection = Array.IndexOf(_choices, "menu.settings");
        save();
        // A restart reopens the audio too, so the prompt comes first.
        if (restartState() is { Length: > 0 } state && state != _declined)
        {
            _restartPrompt = true;
            _pauseChoices = _choices;
            _choices = ["menu.restart_now", "menu.later"];
            Selection = 0;
            return;
        }
        if (get().AudioOutputSettings is var audio && audio != RunningAudio() && audio != _audioDeclined)
        {
            _audioPrompt = true;
            _pauseChoices = _choices;
            _choices = ["menu.apply_now", "menu.later"];
            Selection = 0;
        }
    }

    /// <summary>
    /// The choice at <paramref name="index"/> of the pause choices (or of the restart or report prompt shown in their
    /// place) is picked: what the shell should do, or None when the menu itself goes on (a prompt opening or closing).
    /// </summary>
    public HomeMenuAction Pick(int index)
    {
        Selection = Math.Clamp(index, 0, _choices.Length - 1);
        if (_restartPrompt)
        {
            if (Selection == 0)
                return close(HomeMenuAction.RestartGame);
            return Back();
        }
        if (_audioPrompt)
        {
            if (Selection == 0)
                return close(HomeMenuAction.SwitchAudio);
            return Back();
        }
        if (_reportPrompt)
        {
            if (_choices[Selection] is var reason && reason != "menu.back")
            {
                ReportReason = reason["report.".Length..];
                return close(HomeMenuAction.Report);
            }
            return Back();
        }
        if (_quitPrompt)
            return Selection == 0 ? close(HomeMenuAction.Quit) : Back();
        if (_removePrompt)
            return Selection == 0 ? close(HomeMenuAction.RemoveLayout) : Back();
        if (_layoutPick is { } layout)
        {
            LayoutName = layout;
            if (_choices[Selection] == "layouts.remove")
            {
                _removePrompt = true;
                _choices = ["menu.yes", "menu.no"];
                Selection = 1;
                return HomeMenuAction.None;
            }
            return _choices[Selection] switch
            {
                "layouts.use" => close(HomeMenuAction.UseLayout),
                "layouts.edit" => close(HomeMenuAction.EditLayout),
                _ => Back(),
            };
        }
        if (_layoutsPage)
        {
            switch (_choices[Selection])
            {
                case "layouts.stock": LayoutName = null; return close(HomeMenuAction.UseLayout);
                case "layouts.new": return close(HomeMenuAction.NewLayout);
                case "menu.back": return Back();
            }
            _layoutPick = _layoutsNames[Selection - 1];
            _choices = PlatformInfo.IsMobile ? ["layouts.use", "layouts.remove", "menu.back"] : ["layouts.use", "layouts.edit", "layouts.remove", "menu.back"];
            Selection = 0;
            return HomeMenuAction.None;
        }
        switch (_choices[Selection])
        {
            case "menu.settings":
                return HomeMenuAction.Settings;
            case "menu.restart_song" or "menu.play_song": return close(HomeMenuAction.Restart);
            case "menu.instant_replay": return close(HomeMenuAction.InstantReplay);
            case "menu.layouts":
                _layoutsPage = true;
                _pauseChoices = _choices;
                showLayouts();
                return HomeMenuAction.None;
            case "menu.report_player":
                _reportPrompt = true;
                _pauseChoices = _choices;
                _choices = ReportChoices;
                Selection = 0;
                return HomeMenuAction.None;
            case "menu.song_select": return close(HomeMenuAction.SongSelect);
            case "menu.new_rewards": return close(HomeMenuAction.Rewards);
            case "menu.return_to_title": return close(HomeMenuAction.Title);
            case "menu.quit_game":
                _quitPrompt = true;
                _pauseChoices = _choices;
                _choices = ["menu.yes", "menu.no"];
                Selection = 1;
                return HomeMenuAction.None;
            case "online.leave": return close(HomeMenuAction.LeaveRoom);
            case "menu.game_files":
                Boot.OpenGameFiles?.Invoke();
                return HomeMenuAction.None;
            default: return close(HomeMenuAction.Resume);
        }
    }

    /// <summary>Escape (or the back button) on the pause choices: a prompt goes back to them, else the menu resumes.</summary>
    // The Layouts page: the stock screen, each saved layout (the active one marked), a new one, back.
    private string[] _layoutsNames = [];
    private void showLayouts()
    {
        var active = ActiveLayout();
        _layoutsNames = [.. LayoutNames()];
        _choices = ["layouts.stock", .. _layoutsNames.Select(name => "=" + (name == active ? "● " : "") + name),
            .. PlatformInfo.IsMobile ? (string[])[] : ["layouts.new"], "menu.back"]; // the layout editor is desktop-only (ImGui)
        Selection = active is null ? 0 : Math.Max(0, Array.IndexOf(_layoutsNames, active) + 1);
    }

    public HomeMenuAction Back()
    {
        if (_removePrompt)
        {
            _removePrompt = false;
            _choices = PlatformInfo.IsMobile ? ["layouts.use", "layouts.remove", "menu.back"] : ["layouts.use", "layouts.edit", "layouts.remove", "menu.back"];
            Selection = 2;
            return HomeMenuAction.None;
        }
        if (_layoutPick is { } picked)
        {
            _layoutPick = null;
            showLayouts();
            Selection = Array.IndexOf(_layoutsNames, picked) + 1;
            return HomeMenuAction.None;
        }
        if (_layoutsPage)
        {
            _layoutsPage = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.layouts");
            return HomeMenuAction.None;
        }
        if (_restartPrompt)
        {
            _declined = restartState();
            _restartPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.settings");
            return HomeMenuAction.None;
        }
        if (_audioPrompt)
        {
            _audioDeclined = get().AudioOutputSettings;
            _audioPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.settings");
            return HomeMenuAction.None;
        }
        if (_reportPrompt)
        {
            _reportPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.report_player");
            return HomeMenuAction.None;
        }
        if (_quitPrompt)
        {
            _quitPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.quit_game");
            return HomeMenuAction.None;
        }
        return _noResume ? HomeMenuAction.None : close(HomeMenuAction.Resume);
    }

    /// <summary>
    /// The texture bake's page: its one choice stops a running bake, or leaves a finished one (back to the settings
    /// overlay when it was started there).
    /// </summary>
    public HomeMenuAction BakeChoice()
    {
        if (Bake is not { } bake)
            return HomeMenuAction.None;
        drum(true);
        if (bake.Running)
        {
            bake.Stop();
            return HomeMenuAction.None;
        }
        Bake = null;
        return HomeMenuAction.Settings; // back to the settings it was started from
    }

    /// <summary>
    /// The calibration's result: saved (<paramref name="save"/>) or not, and the menu closes. A pick in the first half
    /// second after it ends is ignored (a last drum hit of the calibration).
    /// </summary>
    public HomeMenuAction FinishCalibration(bool save)
    {
        if (Calibration is not { } calibration)
            return HomeMenuAction.None;
        if (save && Stopwatch.GetElapsedTime(_calibrationDoneAt) < TimeSpan.FromSeconds(0.5))
            return HomeMenuAction.None;
        if (save)
            apply(get() with { AudioOffsetMs = calibration.AudioOffsetMs });
        Calibration = null;
        return close(HomeMenuAction.EndCalibration);
    }

    /// <summary>The pause choices (or a prompt in their place) are showing, not one of the menu's own pages.</summary>
    public bool ShowsChoices => IsOpen && Bake is null && Calibration is null;

    /// <summary>Closed from outside (the service menu resets the game).</summary>
    public void Close() => IsOpen = false;

    private HomeMenuAction close(HomeMenuAction action)
    {
        IsOpen = false;
        return action;
    }

    // The label is key's text and the hint key.hint's.
    private static Setting volume(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write,
        AudioBus? bus) =>
        new(T(key), read, write, static (value, step) => value + step, 0, static value => T("value.percent", value), 100, bus,
            T(key + ".hint"));

    private static Setting toggle(string key, Func<ArcadeSettings, bool> read, Func<ArcadeSettings, bool, ArcadeSettings> write) =>
        new(T(key), s => read(s) ? 1 : 0, (s, v) => write(s, v != 0), static (value, _) => 1 - value, 0,
            static value => T(value != 0 ? "value.on" : "value.off"), 1, Hint: T(key + ".hint"));

    private static Setting offset(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write) =>
        new(T(key), read, write, static (value, step) => value + step, -500,
            static value => T("value.ms", value.ToString("+0;-0;0", CultureInfo.InvariantCulture)), 500, Hint: T(key + ".hint"));
}
