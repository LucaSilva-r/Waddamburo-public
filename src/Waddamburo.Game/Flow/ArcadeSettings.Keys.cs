using System.Globalization;

namespace Waddamburo.Game.Flow;

public sealed partial record ArcadeSettings
{
    // Which save writes a key back: the in-game menu's, the arcade service menu's too, a mode switch's, or none (the
    // file's own: server, token, version...).
    private enum Saved { Menu, Cabinet, Mode, Never }

    /// <summary>
    /// One config.cfg key: how its value sets the settings (with the file's line number for errors), how it is written
    /// back, and the older key whose line a save rewrites in place.
    /// </summary>
    private sealed record Key(string Name, Func<ArcadeSettings, string, int, ArcadeSettings> Read,
        Func<ArcadeSettings, string>? Write, Saved Saved = Saved.Menu, string? Replaces = null);

    private static string format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static Key flag(string name, Func<ArcadeSettings, bool> get, Func<ArcadeSettings, bool, ArcadeSettings> set,
        Saved saved = Saved.Menu) =>
        new(name, (s, value, line) => set(s, boolean(value, line)), s => get(s) ? "true" : "false", saved);

    private static Key number(string name, Func<ArcadeSettings, int> get, Func<ArcadeSettings, int, ArcadeSettings> set,
        int minimum, int maximum) =>
        new(name, (s, value, line) => set(s, integer(value, line, minimum, maximum)), s => format(get(s)));

    private static Key atLeast(string name, Func<ArcadeSettings, int> get, Func<ArcadeSettings, int, ArcadeSettings> set,
        int minimum, Saved saved) =>
        new(name, (s, value, line) => set(s, count(value, line, minimum)), s => format(get(s)), saved);

    // A folder, a device, a name: empty is none.
    private static Key optional(string name, Func<ArcadeSettings, string?> get, Func<ArcadeSettings, string?, ArcadeSettings> set) =>
        new(name, (s, value, _) => set(s, value.Length == 0 ? null : value), s => get(s) ?? "");

    private static Key text(string name, Func<ArcadeSettings, string> get, Func<ArcadeSettings, string, ArcadeSettings> set) =>
        new(name, (s, value, _) => set(s, value), get);

    // One of a few names (any case); the first name for a value is the one written. Aliases read but are not listed.
    private static Key choice<T>(string name, Func<ArcadeSettings, T> get, Func<ArcadeSettings, T, ArcadeSettings> set,
        (string Name, T Value)[] names, (string Name, T Value)[]? aliases = null, Saved saved = Saved.Menu)
    {
        var listed = names.Length == 1 ? names[0].Name
            : string.Join(", ", names[..^1].Select(static entry => entry.Name)) + " or " + names[^1].Name;
        return new(name, (s, value, line) =>
        {
            var lower = value.ToLowerInvariant();
            foreach (var entry in aliases is null ? names : [.. names, .. aliases])
                if (entry.Name == lower)
                    return set(s, entry.Value);
            throw new InvalidDataException($"{FileName} line {line}: {name} is {listed}, not '{value}'.");
        }, s => names.First(entry => EqualityComparer<T>.Default.Equals(entry.Value, get(s))).Name, saved);
    }

    // A touch circle: "x, y, radius" (stage 0-1, radius in stage heights).
    private static Key circle(string name, Func<ArcadeSettings, (float X, float Y, float R)> get,
        Func<ArcadeSettings, (float X, float Y, float R), ArcadeSettings> set) =>
        new(name, (s, value, line) => value.Split(',') is [var x, var y, var r]
            && float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var cx) && cx is >= 0 and <= 1
            && float.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var cy) && cy is >= 0 and <= 1
            && float.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out var radius) && radius is > 0 and <= 1
                ? set(s, (cx, cy, radius))
                : throw new InvalidDataException($"{FileName} line {line}: {name} is x, y, radius (0-1), not '{value}'."),
            s => string.Create(CultureInfo.InvariantCulture, $"{get(s).X:0.###}, {get(s).Y:0.###}, {get(s).R:0.###}"));

    // The keys in the order a save appends the missing ones (the menu's, the cabinet's, the mode); then the file-only ones.
    private static readonly Key[] Keys =
    [
        number("master_volume", static s => s.MasterVolume, static (s, v) => s with { MasterVolume = v }, 0, 100),
        number("music_volume", static s => s.MusicVolume, static (s, v) => s with { MusicVolume = v }, 0, 100),
        number("drum_volume", static s => s.DrumVolume, static (s, v) => s with { DrumVolume = v }, 0, 100),
        number("effects_volume", static s => s.EffectsVolume, static (s, v) => s with { EffectsVolume = v }, 0, 100),
        number("voice_volume", static s => s.VoiceVolume, static (s, v) => s with { VoiceVolume = v }, 0, 100),
        number("menu_volume", static s => s.MenuVolume, static (s, v) => s with { MenuVolume = v }, 0, 100),
        number("attract_volume", static s => s.AttractVolume, static (s, v) => s with { AttractVolume = v }, 0, 100),
        number("audio_offset_ms", static s => s.AudioOffsetMs, static (s, v) => s with { AudioOffsetMs = v }, -1000, 1000),
        number("input_offset_ms", static s => s.InputOffsetMs, static (s, v) => s with { InputOffsetMs = v }, -1000, 1000),
        number("audio_buffer_frames", static s => s.AudioBufferFrames, static (s, v) => s with { AudioBufferFrames = v }, 16, 8192),
        choice("audio_output", static s => s.AudioOutput, static (s, v) => s with { AudioOutput = v },
            [("shared", AudioOutputMode.Shared), ("exclusive", AudioOutputMode.Exclusive), ("asio", AudioOutputMode.Asio)])
            with { Replaces = "audio_exclusive" },
        optional("audio_device", static s => s.AudioDevice, static (s, v) => s with { AudioDevice = v }),
        number("audio_exclusive_period", static s => s.AudioExclusivePeriod, static (s, v) => s with { AudioExclusivePeriod = v }, -1, 8192),
        optional("asio_driver", static s => s.AsioDriver, static (s, v) => s with { AsioDriver = v }),
        number("asio_buffer_frames", static s => s.AsioBufferFrames, static (s, v) => s with { AsioBufferFrames = v }, 0, 8192),
        number("asio_output_pair", static s => s.AsioOutputPair, static (s, v) => s with { AsioOutputPair = v }, 0, 63),
        flag("stereo_panning", static s => s.StereoPanning, static (s, v) => s with { StereoPanning = v }),
        new("render_resolution", static (s, value, line) => s with
        {
            RenderHeight = value.Equals("native", StringComparison.OrdinalIgnoreCase) ? 0 : integer(value, line, 180, 4320),
        }, static s => s.RenderHeight == 0 ? "native" : format(s.RenderHeight)),
        flag("upscale_textures", static s => s.Upscale, static (s, v) => s with { Upscale = v }) with { Replaces = "upscale" },
        flag("nijiiro_upscale_textures", static s => s.NijiiroUpscale, static (s, v) => s with { NijiiroUpscale = v }) with { Replaces = "nijiiro_upscale" },
        choice("nijiiro_texture_filtering", static s => s.NijiiroFiltering, static (s, v) => s with { NijiiroFiltering = v },
            [("auto", TextureFiltering.Auto), ("on", TextureFiltering.On), ("off", TextureFiltering.Off)]),
        number("upscale_threads", static s => s.UpscaleThreads, static (s, v) => s with { UpscaleThreads = v }, 0, 1024),
        flag("squash_titles", static s => s.SquashTitles, static (s, v) => s with { SquashTitles = v }),
        flag("mute_in_background", static s => s.MuteInBackground, static (s, v) => s with { MuteInBackground = v }),
        flag("drum_sound_in_songs", static s => s.DrumSoundInSongs, static (s, v) => s with { DrumSoundInSongs = v }),
        choice("controller_vibration", static s => s.ControllerVibration, static (s, v) => s with { ControllerVibration = v },
            [("off", ControllerVibration.Off), ("big", ControllerVibration.BigNotes), ("notes", ControllerVibration.AllNotes),
                ("all", ControllerVibration.EveryHit)],
            [("false", ControllerVibration.Off), ("true", ControllerVibration.BigNotes)]),
        flag("online_warning_accepted", static s => s.OnlineWarningAccepted, static (s, v) => s with { OnlineWarningAccepted = v }),
        flag("online_relay_only", static s => s.OnlineRelayOnly, static (s, v) => s with { OnlineRelayOnly = v }),
        flag("share_warning_accepted", static s => s.ShareWarningAccepted, static (s, v) => s with { ShareWarningAccepted = v }),
        // ponytail: '#' starts a comment, so a folder path cannot contain one.
        optional("tja_folder", static s => s.TjaFolder, static (s, v) => s with { TjaFolder = v }),
        optional("layout", static s => s.Layout, static (s, v) => s with { Layout = v }),
        optional("layout_2p", static s => s.Layout2P, static (s, v) => s with { Layout2P = v }),
        optional("nijiiro_layout", static s => s.NijiiroLayout, static (s, v) => s with { NijiiroLayout = v }),
        optional("nijiiro_layout_2p", static s => s.NijiiroLayout2P, static (s, v) => s with { NijiiroLayout2P = v }),
        optional("nijiiro_folder", static s => s.NijiiroFolder, static (s, v) => s with { NijiiroFolder = v }),
        flag("green_songs", static s => s.GreenSongs, static (s, v) => s with { GreenSongs = v }),
        flag("nijiiro_songs", static s => s.NijiiroSongs, static (s, v) => s with { NijiiroSongs = v }),
        text("nijiiro_datatable_key", static s => s.NijiiroDatatableKey, static (s, v) => s with { NijiiroDatatableKey = v }),
        text("nijiiro_fumen_key", static s => s.NijiiroFumenKey, static (s, v) => s with { NijiiroFumenKey = v }),
        optional("stock_folders", static s => s.StockFolders, static (s, v) => s with { StockFolders = v }),
        optional("osu_folder", static s => s.OsuFolder, static (s, v) => s with { OsuFolder = v }),
        optional("osu_stable_folder", static s => s.OsuStableFolder, static (s, v) => s with { OsuStableFolder = v }),
        optional("cache_folder", static s => s.CacheFolder, static (s, v) => s with { CacheFolder = v }),
        // An unknown grouping or order keeps the current one.
        new("osu_group", static (s, value, _) => s with
        {
            OsuBrowse = s.OsuBrowse with
            {
                Group = Enum.TryParse<SongSelect.SongGroupMode>(value, true, out var group) ? group : s.OsuBrowse.Group,
            },
        }, static s => s.OsuBrowse.Group.ToString().ToLowerInvariant()),
        new("osu_sort", static (s, value, _) => s with
        {
            OsuBrowse = s.OsuBrowse with
            {
                Sort = Enum.TryParse<SongSelect.SongSortMode>(value, true, out var sort) ? sort : s.OsuBrowse.Sort,
            },
        }, static s => s.OsuBrowse.Sort.ToString().ToLowerInvariant()),
        flag("fullscreen", static s => s.Fullscreen, static (s, v) => s with { Fullscreen = v }),
        flag("vsync", static s => s.Vsync, static (s, v) => s with { Vsync = v }),
        number("frame_latency", static s => s.FrameLatency, static (s, v) => s with { FrameLatency = v }, 1, 3),
        number("fps_cap", static s => s.FpsCap, static (s, v) => s with { FpsCap = v }, 0, 10000),
        flag("performance_overlay", static s => s.PerformanceOverlay, static (s, v) => s with { PerformanceOverlay = v }),
        choice("fullscreen_mode", static s => s.ExclusiveFullscreen, static (s, v) => s with { ExclusiveFullscreen = v },
            [("borderless", false), ("exclusive", true)]),
        new("fullscreen_resolution", static (s, value, line) => resolution(value, line) is var (width, height)
                ? s with { FullscreenWidth = width, FullscreenHeight = height } : s,
            static s => s.FullscreenWidth == 0 ? "native" : $"{format(s.FullscreenWidth)}x{format(s.FullscreenHeight)}"),
        number("refresh_rate", static s => s.RefreshRate, static (s, v) => s with { RefreshRate = v }, 0, 1000),
        number("ui_size", static s => s.UiSize, static (s, v) => s with { UiSize = v is > 0 and < 100 ? 100 : Math.Min(v, 150) }, 0, 200),
        number("letterbox_size", static s => s.LetterboxSize, static (s, v) => s with { LetterboxSize = v }, 20, 100),
        number("letterbox_x", static s => s.LetterboxX, static (s, v) => s with { LetterboxX = v }, 0, 100),
        number("letterbox_y", static s => s.LetterboxY, static (s, v) => s with { LetterboxY = v }, 0, 100),
        number("drum_debounce_ms", static s => s.DrumDebounceMs, static (s, v) => s with { DrumDebounceMs = v }, 0, 100),
        number("retry_hold_ms", static s => s.RetryHoldMs, static (s, v) => s with { RetryHoldMs = v }, 0, 1000),
        flag("record_performance", static s => s.RecordPerformance, static (s, v) => s with { RecordPerformance = v }),
        flag("fast_song_scroll", static s => s.FastSongScroll, static (s, v) => s with { FastSongScroll = v }),
        flag("show_oni", static s => s.ShowOni, static (s, v) => s with { ShowOni = v }),
        flag("arcade_libraries", static s => s.ArcadeLibraries, static (s, v) => s with { ArcadeLibraries = v }),
        flag("random_song_folder", static s => s.RandomSongFolder, static (s, v) => s with { RandomSongFolder = v }),
        flag("waiwai_first", static s => s.WaiwaiFirst, static (s, v) => s with { WaiwaiFirst = v }),
        flag("glitch_ura", static s => s.GlitchUra, static (s, v) => s with { GlitchUra = v }),
        flag("autoplay", static s => s.Autoplay, static (s, v) => s with { Autoplay = v }),
        flag("arcade_score", static s => s.ArcadeScore, static (s, v) => s with { ArcadeScore = v }),
        flag("arcade_hud", static s => s.ArcadeHud, static (s, v) => s with { ArcadeHud = v }),
        flag("tutorial_seen", static s => s.TutorialSeen, static (s, v) => s with { TutorialSeen = v }),
        flag("timer_freeze", static s => s.TimerFreeze, static (s, v) => s with { TimerFreeze = v }),
        flag("dev_autoplay", static s => s.DevAutoplay, static (s, v) => s with { DevAutoplay = v }),
        flag("dev_no_focus_pause", static s => s.DevNoFocusPause, static (s, v) => s with { DevNoFocusPause = v }),
        flag("mouse_controls", static s => s.MouseControls, static (s, v) => s with { MouseControls = v }),
        choice("touch_drum", static s => s.TouchDrum, static (s, v) => s with { TouchDrum = v },
            [("auto", TouchDrumMode.Auto), ("on", TouchDrumMode.On), ("off", TouchDrumMode.Off)],
            [("true", TouchDrumMode.On), ("false", TouchDrumMode.Off)]),
        number("touch_drum_size", static s => s.TouchDrumSize, static (s, v) => s with { TouchDrumSize = v }, 50, 150),
        number("touch_drum_tilt", static s => s.TouchDrumTilt, static (s, v) => s with { TouchDrumTilt = v }, 0, 60),
        number("touch_drum_lower", static s => s.TouchDrumLower, static (s, v) => s with { TouchDrumLower = v }, 0, 50),
        number("touch_drum_opacity", static s => s.TouchDrumOpacity, static (s, v) => s with { TouchDrumOpacity = v }, 20, 100),
        choice("touch_drum_layout", static s => s.TouchDrumLayout, static (s, v) => s with { TouchDrumLayout = v },
            [("single", TouchDrumLayout.Whole), ("split", TouchDrumLayout.Split)]),
        circle("touch_don_left", static s => s.TouchDonLeft, static (s, v) => s with { TouchDonLeft = v }),
        circle("touch_don_right", static s => s.TouchDonRight, static (s, v) => s with { TouchDonRight = v }),
        flag("custom_upload_notice_seen", static s => s.CustomUploadNoticeSeen, static (s, v) => s with { CustomUploadNoticeSeen = v }),
        flag("osu_libraries_asked", static s => s.OsuLibrariesAsked, static (s, v) => s with { OsuLibrariesAsked = v }),
        flag("upload_custom_songs", static s => s.UploadCustomSongs, static (s, v) => s with { UploadCustomSongs = v }),
        flag("upload_banner", static s => s.UploadBanner, static (s, v) => s with { UploadBanner = v }),
        flag("discord_presence", static s => s.DiscordPresence, static (s, v) => s with { DiscordPresence = v }),
        flag("notifications", static s => s.Notifications, static (s, v) => s with { Notifications = v }),
        .. visualKeys("green", static s => s.GreenVisuals, static (s, v) => s with { GreenVisuals = v }),
        .. visualKeys("nijiiro", static s => s.NijiiroVisuals, static (s, v) => s with { NijiiroVisuals = v }),
        flag("green_mouse_buttons", static s => s.GreenMouseButtons, static (s, v) => s with { GreenMouseButtons = v }),
        new("skin", static (s, value, _) => s with { SkinFolder = value }, static s => s.SkinFolder),
        new("gameplay_skin", static (s, value, _) => s with { GameplaySkin = value.Length > 0 ? value : "auto" }, static s => s.GameplaySkin),
        optional("card_1p", static s => s.Card1P, static (s, v) => s with { Card1P = v }),
        optional("card_2p", static s => s.Card2P, static (s, v) => s with { Card2P = v }),
        optional("card_reader", static s => s.CardReader, static (s, v) => s with { CardReader = v }),
        flag("lyrics", static s => s.Lyrics, static (s, v) => s with { Lyrics = v }),
        choice("background_video", static s => s.BackgroundVideo, static (s, v) => s with { BackgroundVideo = v },
            [("on", BackgroundVideoMode.On), ("under_lane", BackgroundVideoMode.UnderLane), ("off", BackgroundVideoMode.Off)]),
        number("background_video_dim", static s => s.BackgroundVideoDim, static (s, v) => s with { BackgroundVideoDim = v }, 0, 90),
        choice("video_scaling", static s => s.VideoScaling, static (s, v) => s with { VideoScaling = v },
            [("cover", VideoScaling.Cover), ("fit", VideoScaling.Fit), ("stretch", VideoScaling.Stretch)]),
        flag("video_lane_bottom", static s => s.VideoLaneBottom, static (s, v) => s with { VideoLaneBottom = v }),
        number("video_lane_opacity", static s => s.VideoLaneOpacity, static (s, v) => s with { VideoLaneOpacity = v }, 0, 100),
        number("video_ui_opacity", static s => s.VideoUiOpacity, static (s, v) => s with { VideoUiOpacity = v }, 0, 100),
        number("don_resolution", static s => s.DonResolution, static (s, v) => s with { DonResolution = v }, 25, 100),
        number("background_video_fps", static s => s.BackgroundVideoFps, static (s, v) => s with { BackgroundVideoFps = v }, 30, 60),
        number("lyrics_x", static s => s.LyricsX, static (s, v) => s with { LyricsX = v }, -640, 640),
        number("lyrics_y", static s => s.LyricsY, static (s, v) => s with { LyricsY = v }, -700, 0),
        number("lyrics_scale", static s => s.LyricsScale, static (s, v) => s with { LyricsScale = v }, 50, 200),
        new("lyrics_outline", static (s, value, _) => s with
            {
                LyricsOutline = int.TryParse(value.TrimStart('#'), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var rgb) ? rgb & 0xFFFFFF : 0x25248E,
            }, static s => s.LyricsOutline.ToString("X6", System.Globalization.CultureInfo.InvariantCulture)),
        number("lyrics_background", static s => s.LyricsBackground, static (s, v) => s with { LyricsBackground = v }, 0, 100),
        choice("timing_indicator", static s => s.TimingIndicator, static (s, v) => s with { TimingIndicator = v },
            [("off", TimingIndicator.Off), ("good_bad", TimingIndicator.GoodBad), ("always", TimingIndicator.Always)]),
        choice("pad_menus", static s => s.PadMenusAsDrum, static (s, v) => s with { PadMenusAsDrum = v },
            [("gamepad", false), ("drum", true)]),
        choice("first_controller", static s => s.FirstControllerP2, static (s, v) => s with { FirstControllerP2 = v },
            [("1p", false), ("2p", true)]),
        new("language", static (s, value, _) => s with { Language = value.Length > 0 ? value.ToLowerInvariant() : SystemLanguage },
            static s => s.Language),
        new("texture_language", static (s, value, _) => s with { TextureLanguage = value.Length > 0 ? value.ToLowerInvariant() : "auto" },
            static s => s.TextureLanguage),
        choice("title_language", static s => s.EnglishTitles, static (s, v) => s with { EnglishTitles = v },
            [("english", true), ("japanese", false)]),

        // The arcade service menu's.
        flag("free_play", static s => s.FreePlay, static (s, v) => s with { FreePlay = v }, Saved.Cabinet),
        flag("pairing_code", static s => s.PairingCode, static (s, v) => s with { PairingCode = v }, Saved.Cabinet),
        flag("card_linking", static s => s.CardLinking, static (s, v) => s with { CardLinking = v }, Saved.Cabinet),
        atLeast("credits_per_coin", static s => s.CreditsPerCoin, static (s, v) => s with { CreditsPerCoin = v }, 1, Saved.Cabinet),
        atLeast("credits_1p", static s => s.CreditsOnePlayer, static (s, v) => s with { CreditsOnePlayer = v }, 1, Saved.Cabinet),
        atLeast("credits_2p", static s => s.CreditsTwoPlayers, static (s, v) => s with { CreditsTwoPlayers = v }, 1, Saved.Cabinet),
        atLeast("songs_per_session", static s => s.SongsPerSession, static (s, v) => s with { SongsPerSession = v }, 1, Saved.Cabinet),

        choice("mode", static s => s.HomeMode, static (s, v) => s with { HomeMode = v }, [("home", true), ("arcade", false)], saved: Saved.Mode),

        // The file's own: never saved by the game.
        new("server", static (s, value, line) => s with { Server = value.Length == 0 ? null : server(value, line) }, null, Saved.Never),
        new("server_insecure", static (s, value, line) => s with { ServerInsecure = boolean(value, line) }, null, Saved.Never),
        new("cabinet_token", static (s, value, _) => s with { CabinetToken = value.Length == 0 ? null : value }, null, Saved.Never),
        new("attract_message", static (s, value, _) => s with { AttractMessage = value.Length == 0 ? null : value }, null, Saved.Never),
        new("config_version", static (s, value, line) => s with { Version = count(value, line, 0) }, null, Saved.Never),
        new("dan_series", static (s, value, _) => s with { DanSeries = value }, null, Saved.Never),
        new("console", static (s, value, line) => s with { ShowConsole = boolean(value, line) }, null, Saved.Never),
        new("auto_update", static (s, value, line) => s with { AutoUpdate = boolean(value, line) }, null, Saved.Never),
        new("free_movies", static (s, value, line) => s with { FreeMovies = boolean(value, line) }, null, Saved.Never),
        choice("frontend", static s => s.Frontend, static (s, v) => s with { Frontend = v },
            [("green", FrontendKind.Green), ("waddamburo", FrontendKind.Waddamburo), ("nijiiro", FrontendKind.Nijiiro)], saved: Saved.Mode),
        new("renderer", static (s, value, line) => s with
        {
            Renderer = value.ToLowerInvariant() switch
            {
                "auto" => null,
                "vulkan" or "gles" or "opengl" or "d3d11" or "metal" => value.ToLowerInvariant(),
                _ => throw new InvalidDataException($"{FileName} line {line}: renderer is auto, vulkan, gles, opengl, d3d11 or metal, not '{value}'."),
            },
        }, null, Saved.Never),
        // Before audio_output (true = exclusive), and before render_resolution and upscale_textures (one key for both: off
        // was 720 lines, text the screen's, full that and the textures): a save rewrites their lines as the new keys.
        new("audio_exclusive", static (s, value, line) => boolean(value, line) ? s with { AudioOutput = AudioOutputMode.Exclusive } : s,
            null, Saved.Never),
        new("upscale", static (s, value, line) => value.ToLowerInvariant() switch
        {
            "off" => s with { Upscale = false, RenderHeight = 720 },
            "text" => s with { Upscale = false },
            "full" => s with { Upscale = true },
            _ => throw new InvalidDataException($"{FileName} line {line}: upscale is off, text or full, not '{value}'."),
        }, null, Saved.Never),
        new("nijiiro_upscale", static (s, value, _) => s with { NijiiroUpscale = value.Equals("full", StringComparison.OrdinalIgnoreCase) },
            null, Saved.Never),
    ];

    private static readonly Dictionary<string, Key> KeysByName = Keys.ToDictionary(static key => key.Name);

    // A game's gameplay visuals: its preset, and the custom switches, independent of the selected preset in either file order.
    private static IEnumerable<Key> visualKeys(string game, Func<ArcadeSettings, VisualChoice> get, Func<ArcadeSettings, VisualChoice, ArcadeSettings> set) =>
    [
        choice(game + "_visual_preset", s => get(s).Preset, (s, v) => set(s, get(s) with { Preset = v }),
            [("full", GameplayVisualPreset.Full), ("simple", GameplayVisualPreset.Simple),
             ("super_simple", GameplayVisualPreset.SuperSimple), ("custom", GameplayVisualPreset.Custom)]),
        .. VisualOptions().Select(option => flag(game + option.Key["green".Length..], s => (get(s).CustomHidden & option.Visual) == 0,
            (s, show) => set(s, get(s) with { CustomHidden = show ? get(s).CustomHidden & ~option.Visual : get(s).CustomHidden | option.Visual }))),
    ];
}
