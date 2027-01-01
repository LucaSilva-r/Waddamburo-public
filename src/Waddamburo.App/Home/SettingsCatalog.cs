using System.Globalization;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Home;

/// <summary>Pages shared by the settings catalog and the service menu.</summary>
internal enum SettingsPage
{
    Main, General, Game, Video, Lyrics, Drums, Controller, Pads, Buttons, BanapassCards, Touch, Io,
    Sound, AudioAdvanced, Display, Scaling, Performance, Skin, SongSelect, Visuals, Stage, Lane, Hud,
    Libraries, GreenGame, AddSongs, TjaFolders, Releases, WiiReleases, NijiiroInstalls, Network, Connection, Coin, Cards, Bookkeeping, Developer
}

/// <summary>
/// Every option the settings offer, once: its page, its choices and when it applies (home or arcade, the frontend, the
/// platform, other options). The settings menu (<see cref="ServiceMenu"/>) lists a page's options that apply; the
/// built-in look and a skin's menu both draw that.
/// </summary>
internal static class SettingsCatalog
{
    /// <summary>
    /// One option: an index into its choices (Get/Set), stepped by the arrows within Minimum..Maximum, shown by Format (or
    /// FormatFor when the shown value depends on other settings).
    /// </summary>
    public sealed record Setting(string Label, Func<ArcadeSettings, int> Get, Func<ArcadeSettings, int, ArcadeSettings> Set,
        Func<int, int, int> Step, int Minimum, Func<int, string> Format, int Maximum, string Hint = "")
    {
        /// <summary>The shown value when it depends on other settings (replaces <see cref="Format"/>).</summary>
        public Func<ArcadeSettings, string>? FormatFor { get; init; }

        /// <summary>Whether it applies to these settings (the mode, the frontend, other options); null: always.</summary>
        public Func<ArcadeSettings, bool>? Shown { get; init; }

        public string Show(ArcadeSettings s) => FormatFor?.Invoke(s) ?? Format(Math.Clamp(Get(s), Minimum, Maximum));
    }

    // One row of the list: a page's start (Page) or a setting; Shown: whether it applies to the current settings.
    private sealed record Row(SettingsPage? Page = null, Setting? Setting = null, Func<ArcadeSettings, bool>? Shown = null);

    // Background upscaling may take all threads but one (the game needs its own).
    private static readonly int UpscaleThreadsMaximum = Math.Max(1, Environment.ProcessorCount - 1);

    /// <summary>The display's exclusive fullscreen modes, largest first, refreshed when settings open.</summary>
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

    /// <summary>The serial ports a card reader can be on (read when the service menu opens).</summary>
    public static IReadOnlyList<string> SerialPorts { get; set; } = [];

    // The Card Reader row's choices after none: the ports, and the saved one if it is unplugged.
    private static string[] cardReaders(ArcadeSettings s) =>
        s.CardReader is { } saved && !SerialPorts.Contains(saved) ? [.. SerialPorts, saved] : [.. SerialPorts];

    // The Audio Device row's choices after the default: the devices (ALSA's for exclusive output on Linux), and the saved
    // one when it is not plugged in.
    private static string[] audioDevices(ArcadeSettings s)
    {
        var devices = OperatingSystem.IsLinux() && s.AudioOutput == AudioOutputMode.Exclusive ? AlsaDevices : AudioDevices;
        return s.AudioDevice is { } saved && !devices.Contains(saved) ? [.. devices, saved] : [.. devices];
    }

    // Exclusive fullscreen exists on Windows only (Linux compositors only emulate it).
    private static readonly bool ExclusiveAvailable = OperatingSystem.IsWindows();

    private static bool exclusive(ArcadeSettings s) => ExclusiveAvailable && s.Fullscreen && s.ExclusiveFullscreen;

    // The Resolution row's choices (0 = native) and the Refresh Rate row's for the chosen one (0 = highest).
    private static (int Width, int Height)[] resolutions => [.. DisplayModes.Select(static m => (m.Width, m.Height)).Distinct()];

    public static (int Width, int Height) NativeResolution { get; set; }

    private static int[] rates(ArcadeSettings s) =>
        [.. DisplayModes.Where(m => (m.Width, m.Height) == (s.FullscreenWidth == 0 ? NativeResolution : (s.FullscreenWidth, s.FullscreenHeight)) && m.RefreshRate > 0)
            .Select(static m => m.RefreshRate).Distinct().OrderDescending()];

    // The Render Resolution row's choices: these below the screen's own lines, then the screen's.
    private static readonly int[] RenderHeights = [360, 480, 540, 720, 900, 1080, 1440, 2160];

    /// <summary>The lines the stage has on the whole screen (kept by the host).</summary>
    public static int ScreenLines { get; set; } = 1080;

    private static int drawnLines(ArcadeSettings s) => s.RenderHeight == 0 ? ScreenLines : Math.Min(s.RenderHeight, ScreenLines);

    private static string named(int lines) => lines == 2160 ? "4K" : $"{lines}p";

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

    // Built on first use and again when the language changes: the rows hold their labels and hints as text, the class can be
    // touched before the language is known, and a restart (another language) runs in the same process.
    private static (string Language, Row[] Rows)? _rows;

    private static Row[] rows()
    {
        if (_rows is not { } built || built.Language != Strings.Language)
            _rows = built = (Strings.Language, build());
        return built.Rows;
    }

    private static Row[] build() =>
    [
        new(SettingsPage.General),
        // Each language by its own name, so a player who cannot read the current one still finds theirs.
        new(Setting: new(T("settings.language"),
            static s => Math.Max(0, Array.IndexOf(Available, s.Language == "auto" ? Language : s.Language)),
            static (s, v) => s with { Language = Available[v] }, static (value, step) => value + Math.Sign(step), 0,
            static value => Name(Available[value]), Available.Length - 1, Hint: T("settings.language.hint"))),
        new(Setting: new(T("settings.title_language"), static s => s.EnglishTitles ? 0 : 1, static (s, v) => s with { EnglishTitles = v == 0 },
            static (value, _) => 1 - value, 0, static value => Name(value == 0 ? "en" : "ja"), 1, Hint: T("settings.title_language.hint"))),
        // The skin: first on SKIN, above the skin's own options (ServiceMenu).
        new(SettingsPage.Skin),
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
        new(SettingsPage.Game),
        new(Setting: toggle("settings.autoplay", static s => s.Autoplay, static (s, v) => s with { Autoplay = v })),
        new(Setting: toggle("settings.arcade_score", static s => s.ArcadeScore, static (s, v) => s with { ArcadeScore = v })),
        new(SettingsPage.Drums),
        new(Setting: toggle("settings.mouse_controls", static s => s.MouseControls, static (s, v) => s with { MouseControls = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(SettingsPage.General),
        new(Setting: toggle("settings.notifications", static s => s.Notifications, static (s, v) => s with { Notifications = v })),
        new(SettingsPage.Network),
        new(Setting: toggle("settings.discord_presence", static s => s.DiscordPresence, static (s, v) => s with { DiscordPresence = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: toggle("settings.upload_custom_songs", static s => s.UploadCustomSongs, static (s, v) => s with { UploadCustomSongs = v })),
        new(Setting: toggle("settings.upload_banner", static s => s.UploadBanner, static (s, v) => s with { UploadBanner = v })),
        new(Setting: toggle("settings.online_relay_only", static s => s.OnlineRelayOnly, static (s, v) => s with { OnlineRelayOnly = v })),
        // A cabinet without the other libraries has the game's own songs alone.
        new(SettingsPage.GreenGame),
        new(Setting: toggle("settings.green_songs", static s => s.GreenSongs, static (s, v) => s with { GreenSongs = v }),
            Shown: static s => s.EveryLibrary && Boot.HasGreenData),
        new(SettingsPage.NijiiroInstalls),
        new(Setting: toggle("settings.nijiiro_songs", static s => s.NijiiroSongs, static (s, v) => s with { NijiiroSongs = v }),
            Shown: static s => !string.IsNullOrEmpty(s.NijiiroFolder)),
        new(SettingsPage.Libraries),
        new(Setting: toggle("settings.arcade_libraries", static s => s.ArcadeLibraries, static (s, v) => s with { ArcadeLibraries = v }),
            Shown: static s => !s.Home),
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
        new(SettingsPage.Sound),
        new(Setting: volume("settings.master_volume", static s => s.MasterVolume, static (s, v) => s with { MasterVolume = v })),
        new(Setting: volume("settings.music_volume", static s => s.MusicVolume, static (s, v) => s with { MusicVolume = v })),
        new(Setting: volume("settings.drum_volume", static s => s.DrumVolume, static (s, v) => s with { DrumVolume = v })),
        new(Setting: volume("settings.effects_volume", static s => s.EffectsVolume, static (s, v) => s with { EffectsVolume = v })),
        new(Setting: volume("settings.voice_volume", static s => s.VoiceVolume, static (s, v) => s with { VoiceVolume = v }),
            Shown: static s => Frontends.Frontend.For(s).Mascot), // Don-chan's voice
        new(Setting: volume("settings.menu_volume", static s => s.MenuVolume, static (s, v) => s with { MenuVolume = v })),
        new(Setting: volume("settings.attract_volume", static s => s.AttractVolume, static (s, v) => s with { AttractVolume = v }),
            Shown: static s => Frontends.Frontend.For(s).Attract),
        new(SettingsPage.Game),
        new(Setting: offset("settings.audio_offset", static s => s.AudioOffsetMs, static (s, v) => s with { AudioOffsetMs = v })),
        new(Setting: offset("settings.input_offset", static s => s.InputOffsetMs, static (s, v) => s with { InputOffsetMs = v })),
        new(Setting: new(T("settings.timing_indicator"), static s => (int)s.TimingIndicator,
            static (s, v) => s with { TimingIndicator = (TimingIndicator)v }, static (value, step) => value + Math.Sign(step), 0,
            static value => T(value switch { 0 => "value.off", 1 => "settings.timing_indicator.good_bad", _ => "settings.timing_indicator.always" }), 2,
            Hint: T("settings.timing_indicator.hint"))),
        new(SettingsPage.Drums),
        new(Setting: new(T("settings.drum_debounce"), static s => s.DrumDebounceMs, static (s, v) => s with { DrumDebounceMs = v },
            static (value, step) => value + step, 0,
            static value => value == 0 ? T("value.off") : T("settings.drum_debounce.value", value, 2000 / value), 100,
            Hint: T("settings.drum_debounce.hint"))),
        new(Setting: new(T("settings.retry_hold"), static s => s.RetryHoldMs, static (s, v) => s with { RetryHoldMs = v },
            static (value, step) => value + 50 * Math.Sign(step), 0,
            static value => value == 0 ? T("settings.retry_hold.instant") : T("settings.retry_hold.value", value), 1000,
            Hint: T("settings.retry_hold.hint"))),
        new(SettingsPage.Performance),
        new(Setting: toggle("settings.record_performance", static s => s.RecordPerformance, static (s, v) => s with { RecordPerformance = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(SettingsPage.Sound),
        new(Setting: toggle("settings.stereo_panning", static s => s.StereoPanning, static (s, v) => s with { StereoPanning = v })),
        new(Setting: toggle("settings.mute_in_background", static s => s.MuteInBackground, static (s, v) => s with { MuteInBackground = v }),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(Setting: toggle("settings.drum_sound_in_songs", static s => s.DrumSoundInSongs, static (s, v) => s with { DrumSoundInSongs = v })),
        // The output: applied at start (leaving the settings asks for the restart).
        new(SettingsPage.AudioAdvanced),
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
        new(SettingsPage.Display),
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
        new(Shown: static s => !PlatformInfo.IsMobile && exclusive(s), Setting: new(T("settings.refresh_rate"),
            static s => Array.IndexOf(rates(s), s.RefreshRate) + 1,
            static (s, v) => s with { RefreshRate = Math.Min(v, rates(s).Length) is var index and > 0 ? rates(s)[index - 1] : 0 },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue,
            Hint: T("settings.refresh_rate.hint"))
        {
            FormatFor = static s => s.RefreshRate == 0 ? T("settings.refresh_rate.highest") : T("settings.refresh_rate.value", s.RefreshRate),
        }),
        new(Shown: static _ => !PlatformInfo.IsMobile, Setting: new(T("settings.render_resolution"),
            static s => RenderHeights.TakeWhile(lines => lines < drawnLines(s)).Count(),
            static (s, v) => s with { RenderHeight = v < RenderHeights.Length && RenderHeights[v] < ScreenLines ? RenderHeights[v] : 0 },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue, Hint: T("settings.render_resolution.hint"))
        {
            FormatFor = static s => s.RenderHeight == 0 || s.RenderHeight >= ScreenLines
                ? T("settings.render_resolution.native", named(ScreenLines)) : named(s.RenderHeight),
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
            static (value, step) => value == 0 ? (step > 0 ? 100 : 0) : value + Math.Sign(step) * 10 is var next && next < 100 ? 0 : Math.Min(next, 150),
            0, static value => value == 0 ? T("value.auto") : T("value.percent", value), 150, Hint: T("settings.ui_size.hint"))),
        new(SettingsPage.Scaling),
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
        new(SettingsPage.Performance),
        new(Setting: toggle("settings.performance_overlay", static s => s.PerformanceOverlay, static (s, v) => s with { PerformanceOverlay = v })),
        new(SettingsPage.Scaling),
        new(Setting: toggle("settings.upscale", static s => s.Upscale, static (s, v) => s with { Upscale = v }),
            Shown: static s => !PlatformInfo.IsMobile && !s.NijiiroFrontend),
        new(Setting: toggle("settings.nijiiro_upscale", static s => s.NijiiroUpscale, static (s, v) => s with { NijiiroUpscale = v }),
            Shown: static s => !PlatformInfo.IsMobile && s.NijiiroFrontend),
        new(Setting: choice("settings.nijiiro_filtering", static s => (int)s.NijiiroFiltering, static (s, v) => s with { NijiiroFiltering = (TextureFiltering)v },
            "value.auto", "value.on", "value.off"), Shown: static s => s.NijiiroFrontend),
        new(Setting: new(T("settings.background_upscaling"), static s => s.UpscaleThreads, static (s, v) => s with { UpscaleThreads = v },
            static (value, step) => value + Math.Sign(step), 0,
            static value => value == 0 ? T("value.off") : value == 1 ? T("settings.background_upscaling.one")
                : T("settings.background_upscaling.many", value), UpscaleThreadsMaximum,
            Hint: T("settings.background_upscaling.hint")),
            Shown: static _ => !PlatformInfo.IsMobile),
        new(SettingsPage.Display),
        new(Setting: new(T("settings.long_titles"), static s => s.SquashTitles ? 1 : 0, static (s, v) => s with { SquashTitles = v != 0 },
            static (value, _) => 1 - value, 0, static value => T(value != 0 ? "settings.long_titles.squash" : "settings.long_titles.shrink"), 1,
            Hint: T("settings.long_titles.hint"))),
        // Song Select is only linked on Green's frontend, Gameplay visuals on a game's.
        new(SettingsPage.SongSelect),
        new(Setting: toggle("settings.random_song_folder", static s => s.RandomSongFolder, static (s, v) => s with { RandomSongFolder = v }), Shown: static s => !s.NijiiroFrontend),
        new(SettingsPage.Visuals),
        new(Setting: toggle("settings.arcade_hud", static s => s.ArcadeHud, static (s, v) => s with { ArcadeHud = v })),
        // 0 follows the menus' language, then each language the translation project has text in.
        new(SettingsPage.General),
        new(Setting: new(T("settings.texture_language"),
            static s => s.TextureLanguage == "auto" ? 0 : TextureLanguages.ToList().IndexOf(s.TextureLanguage) + 1,
            static (s, v) => s with { TextureLanguage = v == 0 || v > TextureLanguages.Count ? "auto" : TextureLanguages[v - 1] },
            static (value, step) => Math.Clamp(value + Math.Sign(step), 0, TextureLanguages.Count), 0,
            static value => value == 0 || value > TextureLanguages.Count ? T("settings.texture_language.auto") : Name(TextureLanguages[value - 1]),
            int.MaxValue, Hint: T("settings.texture_language.hint")), Shown: static s => Frontends.Frontend.For(s).GameMovies && TextureLanguages.Count > 1),
        new(SettingsPage.SongSelect),
        new(Setting: toggle("settings.show_oni", static s => s.ShowOni, static (s, v) => s with { ShowOni = v }), Shown: static s => !s.NijiiroFrontend),
        new(SettingsPage.Visuals),
        new(Setting: new(T("settings.gameplay_skin"), skinIndex,
            static (s, v) => s with { GameplaySkin = (v = Math.Min(v, Skins.Count + 1)) switch { 0 => "auto", 1 => "original", _ => Skins[v - 2] } },
            static (value, step) => Math.Min(value + Math.Sign(step), Skins.Count + 1), 0,
            static value => value switch
            {
                0 => T("settings.gameplay_skin.auto"),
                1 => T("settings.gameplay_skin.original"),
                _ => value - 2 < Skins.Count ? Skins[value - 2] : T("settings.gameplay_skin.auto"),
            },
            int.MaxValue, Hint: T("settings.gameplay_skin.hint")), Shown: static s => !s.NijiiroFrontend),
        new(SettingsPage.SongSelect),
        new(Setting: toggle("settings.hide_tutorials", static s => s.TutorialSeen, static (s, v) => s with { TutorialSeen = v }), Shown: static s => !s.NijiiroFrontend),
        // Development builds only.
        .. BuildInfo.Dev ? (Row[])[
            new(SettingsPage.Developer),
            new(Setting: toggle("settings.dev_autoplay", static s => s.DevAutoplay, static (s, v) => s with { DevAutoplay = v })),
            new(Setting: toggle("settings.dev_no_focus_pause", static s => s.DevNoFocusPause, static (s, v) => s with { DevNoFocusPause = v })),
        ] : [],
        new(SettingsPage.Drums),
        new(Setting: toggle("settings.green_mouse_buttons", static s => s.GreenMouseButtons, static (s, v) => s with { GreenMouseButtons = v }),
            Shown: static s => Frontends.Frontend.For(s) is { TakesPointer: false } or { CornerButtons: false } && s.Home && !PlatformInfo.IsMobile),
        new(SettingsPage.Game),
        new(Shown: static s => !s.WaddamburoFrontend, Setting: toggle("service.timer_freeze", static s => s.TimerFreeze, static (s, v) => s with { TimerFreeze = v })),
        new(Shown: static s => Frontends.Frontend.For(s).Waiwai, Setting: toggle("settings.waiwai_first", static s => s.WaiwaiFirst, static (s, v) => s with { WaiwaiFirst = v })),
        new(Shown: static s => s.NijiiroFrontend, Setting: toggle("settings.glitch_ura", static s => s.GlitchUra, static (s, v) => s with { GlitchUra = v })),
        new(SettingsPage.Visuals),
        new(Setting: choice("settings.green_visual_preset", static s => (int)s.Visuals.Preset,
            static (s, v) => s.WithVisuals(s.Visuals with { Preset = (GameplayVisualPreset)v }),
            "settings.green_visual_preset.full", "settings.green_visual_preset.simple",
            "settings.green_visual_preset.super_simple", "settings.green_visual_preset.custom")),
        .. visualRows(),
        // Arcade only: the cabinet's coins and stages.
        new(SettingsPage.Coin),
        new(Setting: new(T("service.coin_value"), static s => s.CreditsPerCoin, static (s, v) => s with { CreditsPerCoin = v },
            static (value, step) => wrap(value, step, 1, 9), 1, static value => T("service.coin_value.value", value), 9)),
        new(Setting: new(T("service.game_cost_one"), static s => s.CreditsOnePlayer,
            static (s, v) => s with { CreditsOnePlayer = v, CreditsTwoPlayers = Math.Max(v, s.CreditsTwoPlayers) },
            static (value, step) => wrap(value, step, 1, 9), 1, static value => T("service.credits.value", value), 9)),
        // Two players never cost less than one (the settings file refuses it).
        new(Setting: new(T("service.game_cost_two"), static s => s.CreditsTwoPlayers,
            static (s, v) => s with { CreditsTwoPlayers = Math.Max(v, s.CreditsOnePlayer) },
            static (value, step) => wrap(value, step, 1, 9), 1, static value => T("service.credits.value", value), 9)),
        new(Setting: toggle("service.free_play", static s => s.FreePlay, static (s, v) => s with { FreePlay = v })),
        // The BANAPASSPORT reader's serial port: 0 = none, then each port (desktop only; switched live).
        new(SettingsPage.Cards),
        new(Setting: new(T("service.card_reader"), static s => s.CardReader is { } port ? Array.IndexOf(cardReaders(s), port) + 1 : 0,
            static (s, v) => cardReaders(s) is var ports && v == 0 || ports.Length == 0 ? s with { CardReader = null }
                : s with { CardReader = ports[Math.Min(v, ports.Length) - 1] },
            static (value, step) => value + Math.Sign(step), 0, static _ => "", int.MaxValue, Hint: T("service.card_reader.hint"))
        {
            FormatFor = static s => s.CardReader ?? T("service.card_reader.none"),
        }, Shown: static _ => !PlatformInfo.IsMobile && !PlatformInfo.IsSwitch),
        // Off together: a BANAPASSPORT (the reader) is the only way to log in.
        new(Setting: toggle("service.pairing_code", static s => s.PairingCode, static (s, v) => s with { PairingCode = v })),
        new(Setting: toggle("service.card_linking", static s => s.CardLinking, static (s, v) => s with { CardLinking = v }),
            Shown: static s => s.PairingCode),
        new(SettingsPage.Game),
        new(Shown: static s => !s.Home, Setting: new(T("service.stages"), static s => s.SongsPerSession, static (s, v) => s with { SongsPerSession = v },
            static (value, step) => wrap(value, step, 1, 5), 1, static value => T("service.stages.value", value), 5)),
        new(SettingsPage.Video),
        new(Setting: choice("service.background_video", static s => (int)s.BackgroundVideo, static (s, v) => s with { BackgroundVideo = (BackgroundVideoMode)v },
            "value.on", "service.background_video.under_lane", "value.off")),
        new(Setting: number("service.background_video_dim", static s => s.BackgroundVideoDim, static (s, v) => s with { BackgroundVideoDim = v }, 0, 90, "%")),
        new(Setting: choice("service.video_scaling", static s => (int)s.VideoScaling, static (s, v) => s with { VideoScaling = (VideoScaling)v },
            "service.video_scaling.cover", "service.video_scaling.fit", "service.video_scaling.stretch")),
        new(Setting: toggle("service.video_lane_bottom", static s => s.VideoLaneBottom, static (s, v) => s with { VideoLaneBottom = v })),
        new(Setting: number("service.video_lane_opacity", static s => s.VideoLaneOpacity, static (s, v) => s with { VideoLaneOpacity = v }, 0, 100, "%")),
        new(Setting: number("service.video_ui_opacity", static s => s.VideoUiOpacity, static (s, v) => s with { VideoUiOpacity = v }, 0, 100, "%")),
        new(Setting: new(T("service.background_video_fps"), static s => s.BackgroundVideoFps >= 60 ? 1 : 0,
            static (s, v) => s with { BackgroundVideoFps = v == 1 ? 60 : 30 }, static (value, _) => 1 - value, 0,
            static value => value == 1 ? "60" : "30", 1, hint("service.background_video_fps"))),
        // A song's lyrics (#45): on/off and their look, previewed over the menu while their page is open.
        new(SettingsPage.Lyrics),
        new(Setting: toggle("service.lyrics", static s => s.Lyrics, static (s, v) => s with { Lyrics = v })),
        new(Setting: number("service.lyrics_x", static s => s.LyricsX, static (s, v) => s with { LyricsX = v }, -640, 640)),
        new(Setting: number("service.lyrics_y", static s => s.LyricsY, static (s, v) => s with { LyricsY = v }, -700, 0)),
        new(Setting: number("service.lyrics_scale", static s => s.LyricsScale, static (s, v) => s with { LyricsScale = v }, 50, 200, "%")),
        new(Setting: number("service.lyrics_red", static s => s.LyricsOutline >> 16 & 0xFF,
            static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0x00FFFF | v << 16 }, 0, 255)),
        new(Setting: number("service.lyrics_green", static s => s.LyricsOutline >> 8 & 0xFF,
            static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0xFF00FF | v << 8 }, 0, 255)),
        new(Setting: number("service.lyrics_blue", static s => s.LyricsOutline & 0xFF,
            static (s, v) => s with { LyricsOutline = s.LyricsOutline & 0xFFFF00 | v }, 0, 255)),
        new(Setting: number("service.lyrics_background", static s => s.LyricsBackground, static (s, v) => s with { LyricsBackground = v }, 0, 100, "%")),
        new(SettingsPage.Controller),
        new(Setting: new(T("service.controller_menus"), static s => s.PadMenusAsDrum ? 0 : 1, static (s, v) => s with { PadMenusAsDrum = v == 0 },
            static (value, _) => 1 - value, 0, static value => T(value == 0 ? "service.controller_menus.drum" : "service.controller_menus.gamepad"), 1,
            hint("service.controller_menus"))),
        new(Setting: choice("service.vibration", static s => (int)s.ControllerVibration, static (s, v) => s with { ControllerVibration = (ControllerVibration)v },
            "value.off", "service.vibration.big_notes", "service.vibration.all_notes", "service.vibration.every_hit")),
        new(Setting: new(T("service.first_controller"), static s => s.FirstControllerP2 ? 1 : 0, static (s, v) => s with { FirstControllerP2 = v == 1 },
            static (value, _) => 1 - value, 0, static value => value == 1 ? "2P" : "1P", 1, hint("service.first_controller"))),
        new(SettingsPage.Touch),
        new(Setting: choice("settings.touch_drum", static s => (int)s.TouchDrum, static (s, v) => s with { TouchDrum = (TouchDrumMode)v },
            "value.auto", "value.on", "value.off")),
        new(Setting: choice("settings.touch_drum_layout", static s => (int)s.TouchDrumLayout, static (s, v) => s with { TouchDrumLayout = (TouchDrumLayout)v },
            "settings.touch_drum_layout.single", "settings.touch_drum_layout.split")),
        new(Shown: static s => s.TouchDrumLayout == TouchDrumLayout.Whole, Setting: new(T("settings.touch_drum_size"), static s => s.TouchDrumSize,
            static (s, v) => s with { TouchDrumSize = v }, static (value, step) => value + 10 * step, 50, static value => T("value.percent", value), 150,
            hint("settings.touch_drum_size"))),
        new(Shown: static s => s.TouchDrumLayout == TouchDrumLayout.Whole, Setting: new(T("settings.touch_drum_tilt"), static s => s.TouchDrumTilt,
            static (s, v) => s with { TouchDrumTilt = v }, static (value, step) => value + 10 * step, 0, static value => T("value.percent", value), 60,
            hint("settings.touch_drum_tilt"))),
        new(Shown: static s => s.TouchDrumLayout == TouchDrumLayout.Whole, Setting: new(T("settings.touch_drum_lower"), static s => s.TouchDrumLower,
            static (s, v) => s with { TouchDrumLower = v }, static (value, step) => value + 10 * step, 0, static value => T("value.percent", value), 50,
            hint("settings.touch_drum_lower"))),
        new(Setting: new(T("settings.touch_drum_opacity"), static s => s.TouchDrumOpacity,
            static (s, v) => s with { TouchDrumOpacity = v }, static (value, step) => value + 10 * step, 20, static value => T("value.percent", value), 100,
            hint("settings.touch_drum_opacity"))),
    ];

    private static IEnumerable<Row> visualRows()
    {
        foreach (var group in ArcadeSettings.VisualOptions().GroupBy(option => visualPage(option.Visual)))
        {
            yield return new(group.Key);
            foreach (var (visual, key) in group)
                yield return new(Setting: toggle("settings." + key, s => s.Shows(visual), (s, show) => s.WithVisibility(visual, show)),
                    Shown: s => Frontends.Frontend.For(s).LayoutRules is not { } rules || (rules.Visuals & visual) != 0);
        }
    }

    private static SettingsPage visualPage(GameplayVisual visual) => visual switch
    {
        GameplayVisual.Background or GameplayVisual.Stage or GameplayVisual.Dancers or GameplayVisual.Crowd or GameplayVisual.Runners
            or GameplayVisual.RollDancers or GameplayVisual.CharacterBackdrop or GameplayVisual.Character => SettingsPage.Stage,
        GameplayVisual.GoGo or GameplayVisual.NoteMotion or GameplayVisual.DrumLights or GameplayVisual.Flashes or GameplayVisual.HitRings
            or GameplayVisual.Flights or GameplayVisual.NoteText or GameplayVisual.Bars or GameplayVisual.Great or GameplayVisual.Good
            or GameplayVisual.Miss => SettingsPage.Lane,
        _ => SettingsPage.Hud,
    };

    /// <summary>The options on a page that apply to these settings, in order.</summary>
    public static IEnumerable<Setting> On(SettingsPage page, ArcadeSettings settings)
    {
        SettingsPage? at = null;
        foreach (var row in rows())
        {
            if (row.Page is { } start)
                at = start;
            else if (at == page && row.Setting is { } setting && (row.Shown?.Invoke(settings) ?? true))
                yield return setting;
        }
    }

    /// <summary>Whether the page has an option for these settings (an empty page is left out of the menu).</summary>
    public static bool Any(SettingsPage page, ArcadeSettings settings) => On(page, settings).Any();

    // The label is key's text and the hint key.hint's.
    private static Setting volume(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write) =>
        new(T(key), read, write, static (value, step) => value + step, 0, static value => T("value.percent", value), 100, hint(key));

    private static Setting toggle(string key, Func<ArcadeSettings, bool> read, Func<ArcadeSettings, bool, ArcadeSettings> write) =>
        new(T(key), s => read(s) ? 1 : 0, (s, v) => write(s, v != 0), static (value, _) => 1 - value, 0,
            static value => T(value != 0 ? "value.on" : "value.off"), 1, Hint: hint(key));

    private static Setting offset(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write) =>
        new(T(key), read, write, static (value, step) => value + step, -500,
            static value => T("value.ms", value.ToString("+0;-0;0", CultureInfo.InvariantCulture)), 500, Hint: hint(key));

    // key.hint's text, empty when there is none.
    private static string hint(string key) => T(key + ".hint") is var text && text != key + ".hint" ? text : "";

    // Steps that go round: past the last back to the first.
    private static int wrap(int value, int step, int min, int max) =>
        value + Math.Sign(step) > max ? min : value + Math.Sign(step) < min ? max : value + Math.Sign(step);

    // An enum's values by their names' keys, in order; the arrows go round.
    private static Setting choice(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write, params string[] names) =>
        new(T(key), read, write, (value, step) => wrap(value, step, 0, names.Length - 1), 0, value => T(names[value]), names.Length - 1, hint(key));

    // A number within its range, stepped by one.
    private static Setting number(string key, Func<ArcadeSettings, int> read, Func<ArcadeSettings, int, ArcadeSettings> write,
        int minimum, int maximum, string unit = "") =>
        new(T(key), read, write, static (value, step) => value + step, minimum,
            value => value.ToString(CultureInfo.InvariantCulture) + unit, maximum, hint(key));
}
