using Waddamburo.Game.Flow;

namespace Waddamburo.Game.Tests;

public sealed class ArcadeTests
{
    [Fact]
    public void CustomSongUploadsDefaultOnAndPersistAcrossUpgradesAndMenuSaves()
    {
        Assert.True(ArcadeSettings.Parse("").UploadCustomSongs);
        Assert.True(ArcadeSettings.Parse(ArcadeSettings.Upgrade("config_version = 27\n")).UploadCustomSongs);
        var upgraded = ArcadeSettings.Upgrade("config_version = 27\nupload_custom_songs = false\n");
        Assert.False(ArcadeSettings.Parse(upgraded).UploadCustomSongs);
        Assert.Single(upgraded.Split('\n'), static line => line.StartsWith("upload_custom_songs =", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("upload_custom_songs = invalid"));
        var path = Path.GetTempFileName();
        try
        {
            foreach (var enabled in new[] { true, false })
            {
                ArcadeSettings.SaveMenuSettings(path, new ArcadeSettings { UploadCustomSongs = enabled, CustomUploadNoticeSeen = true });
                Assert.Equal(enabled, ArcadeSettings.Parse(File.ReadAllText(path)).UploadCustomSongs);
                Assert.True(ArcadeSettings.Parse(File.ReadAllText(path)).CustomUploadNoticeSeen);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LanguagesDefaultToTheSystems()
    {
        var japanese = ArcadeSettings.SystemLanguage == "ja";
        Assert.Equal((ArcadeSettings.SystemLanguage, !japanese), (ArcadeSettings.Parse("").Language, ArcadeSettings.Parse("").EnglishTitles));
        Assert.False(ArcadeSettings.Parse("title_language = japanese").EnglishTitles);
        Assert.Equal("ja", ArcadeSettings.Parse("language = JA").Language);
    }

    [Fact]
    public void UpgradeReplacesTheOldTitleLanguageWithTheSystems()
    {
        var upgraded = ArcadeSettings.Upgrade("""
            config_version = 13
            # Song titles in english (translated, when known) or japanese (the original).
            title_language = english
            music_volume = 40
            """);
        var settings = ArcadeSettings.Parse(upgraded);
        Assert.Equal((ArcadeSettings.SystemLanguage, ArcadeSettings.SystemLanguage != "ja", 40),
            (settings.Language, settings.EnglishTitles, settings.MusicVolume));
        Assert.Single(upgraded.Split('\n'), static line => line.StartsWith("title_language", StringComparison.Ordinal));
        Assert.Single(upgraded.Split('\n'), static line => line.StartsWith("# Song titles", StringComparison.Ordinal));
    }

    [Fact]
    public void DefaultFileParsesToTheDefaults() =>
        Assert.Equal(new ArcadeSettings { Version = ArcadeSettings.CurrentVersion, Home = true },
            ArcadeSettings.Parse(ArcadeSettings.DefaultFileText));

    [Fact]
    public void SwitchingFrontendsPreservesTheConfiguredModeAndSkin()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "mode = arcade\nfrontend = nijiiro\nskin = fixture\n");
            var settings = ArcadeSettings.Parse(File.ReadAllText(path));
            Assert.True(settings.NijiiroFrontend);
            Assert.False(settings.WaddamburoFrontend || settings.Home);
            foreach (var kind in new[] { FrontendKind.Waddamburo, FrontendKind.Green, FrontendKind.Nijiiro })
            {
                ArcadeSettings.SaveMenuSettings(path, settings with { Frontend = kind }, mode: true);
                settings = ArcadeSettings.Parse(File.ReadAllText(path));
                Assert.Equal(kind, settings.Frontend);
                Assert.Equal(kind == FrontendKind.Waddamburo, settings.Home);
                Assert.Equal("fixture", settings.SkinFolder);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WaddamburosFrontendRunsHomeButKeepsTheFilesMode()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "mode = arcade\nfrontend = waddamburo\n");
            var settings = ArcadeSettings.Parse(File.ReadAllText(path));
            Assert.True(settings.WaddamburoFrontend && settings.Home && !settings.HomeMode);
            // Switching back to Green (the service menu's switch saves with the mode): arcade again.
            ArcadeSettings.SaveMenuSettings(path, settings with { WaddamburoFrontend = false }, mode: true);
            var back = ArcadeSettings.Parse(File.ReadAllText(path));
            Assert.False(back.WaddamburoFrontend || back.Home);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UpgradeChoosesTheModeFromTheCabinetsOwnSettings()
    {
        // A free-play PC becomes home; a cabinet (coins, or a cabinet token) stays arcade.
        Assert.True(ArcadeSettings.Parse(ArcadeSettings.Upgrade("config_version = 1\nfree_play = true\n")).Home);
        Assert.False(ArcadeSettings.Parse(ArcadeSettings.Upgrade("config_version = 1\ncabinet_token = abc\n")).Home);
        Assert.False(ArcadeSettings.Parse(ArcadeSettings.Upgrade("config_version = 1\nfree_play = false\n")).Home);
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("mode = party"));
    }

    [Fact]
    public void UpgradeKeepsEditsAndAddsNewerSettings()
    {
        // A file written before config_version existed, with the user's own edits.
        var upgraded = ArcadeSettings.Upgrade("""
            # my cabinet
            free_play = false
            songs_per_session = 4
            """);
        Assert.Equal(new ArcadeSettings
        {
            Version = ArcadeSettings.CurrentVersion, FreePlay = false, SongsPerSession = 4,
        }, ArcadeSettings.Parse(upgraded));
        Assert.Contains("# my cabinet", upgraded, StringComparison.Ordinal);
        Assert.Contains("auto_update = true", upgraded, StringComparison.Ordinal);
        Assert.Contains("p1_left_ka = d,", upgraded, StringComparison.Ordinal);
        Assert.Same(upgraded, ArcadeSettings.Upgrade(upgraded));
        Assert.Equal(ArcadeSettings.DefaultFileText, ArcadeSettings.Upgrade(ArcadeSettings.DefaultFileText));
    }

    [Fact]
    public void MenuSettingsAreSavedInPlaceKeepingTheRestOfTheFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "# mine\nfree_play = false\nmusic_volume = 100 # loud\n");
            ArcadeSettings.SaveMenuSettings(path, new ArcadeSettings { MusicVolume = 40, AudioOffsetMs = -25, StereoPanning = false });
            var text = File.ReadAllText(path);
            var saved = ArcadeSettings.Parse(text);
            Assert.Equal((40, -25, 50, false), (saved.MusicVolume, saved.AudioOffsetMs, saved.MasterVolume, saved.FreePlay));
            Assert.False(saved.StereoPanning);
            Assert.True(saved.MuteInBackground);
            Assert.StartsWith("# mine\nfree_play = false\nmusic_volume = 40\n", text, StringComparison.Ordinal);
            Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("master_volume = 101"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UpscalingHasThreeLevelsAndReadsTheOldOnOffKey()
    {
        Assert.Equal(UpscaleLevel.Text, ArcadeSettings.Parse("").Upscale);
        Assert.Equal((UpscaleLevel.Off, 720), (ArcadeSettings.Parse("upscale = off").Upscale, ArcadeSettings.Parse("upscale = off").RenderHeight));
        Assert.True(ArcadeSettings.Parse("upscale = full").UpscaleTextures);
        // Nijiiro's own: Green's upscaled textures are not its, a weak PC's off is until it is chosen.
        static UpscaleLevel nijiiro(string settings) => ArcadeSettings.Parse("frontend = nijiiro\n" + settings).ShownUpscale;
        Assert.Equal((UpscaleLevel.Text, UpscaleLevel.Text, UpscaleLevel.Off), (nijiiro(""), nijiiro("upscale = full"), nijiiro("upscale = off")));
        Assert.Equal((UpscaleLevel.Full, UpscaleLevel.Text), (nijiiro("nijiiro_upscale = full"), nijiiro("upscale = off\nnijiiro_upscale = text")));
        Assert.Equal(UpscaleLevel.Text, ArcadeSettings.Parse("nijiiro_upscale = full").ShownUpscale);
        Assert.Equal((1080, 0), (ArcadeSettings.Parse("frontend = nijiiro\nupscale = off").RenderHeight, ArcadeSettings.Parse("frontend = nijiiro").RenderHeight));
        Assert.Equal(UpscaleLevel.Full, ArcadeSettings.Parse("upscale_textures = true").Upscale);
        Assert.Equal(UpscaleLevel.Text, ArcadeSettings.Parse("upscale_textures = false").Upscale);
        var path = Path.GetTempFileName();
        try
        {
            // The old line is rewritten in place: no second key left to disagree with the new one.
            File.WriteAllText(path, "upscale_textures = true\n");
            ArcadeSettings.SaveMenuSettings(path, new ArcadeSettings { Upscale = UpscaleLevel.Off });
            var text = File.ReadAllText(path);
            Assert.StartsWith("upscale = off\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("upscale_textures", text, StringComparison.Ordinal);
            Assert.Equal(UpscaleLevel.Off, ArcadeSettings.Parse(text).Upscale);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AudioExclusiveBecomesAudioOutput()
    {
        Assert.Equal(AudioOutputMode.Shared, ArcadeSettings.Parse("").AudioOutput);
        Assert.Equal(AudioOutputMode.Exclusive, ArcadeSettings.Parse("audio_exclusive = true").AudioOutput);
        Assert.Equal(AudioOutputMode.Shared, ArcadeSettings.Parse("audio_exclusive = false").AudioOutput);
        var asio = ArcadeSettings.Parse("audio_output = asio\nasio_driver = ASIO4ALL v2\nasio_buffer_frames = 128\nasio_output_pair = 1");
        Assert.Equal((AudioOutputMode.Asio, "ASIO4ALL v2", 128, 1), (asio.AudioOutput, asio.AsioDriver, asio.AsioBufferFrames, asio.AsioOutputPair));
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "audio_exclusive = true\n");
            ArcadeSettings.SaveMenuSettings(path, new ArcadeSettings
            {
                AudioOutput = AudioOutputMode.Exclusive, AudioDevice = "Speakers (Scarlett Solo USB)", AudioExclusivePeriod = 256,
            });
            var text = File.ReadAllText(path);
            Assert.StartsWith("audio_output = exclusive\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("audio_exclusive =", text, StringComparison.Ordinal);
            var saved = ArcadeSettings.Parse(text);
            Assert.Equal((AudioOutputMode.Exclusive, "Speakers (Scarlett Solo USB)", 256),
                (saved.AudioOutput, saved.AudioDevice, saved.AudioExclusivePeriod));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheServiceMenuSavesTheCabinetSettings()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "free_play = true\ncredits_1p = 1\n");
            var cabinet = new ArcadeSettings { FreePlay = false, CreditsOnePlayer = 2, CreditsTwoPlayers = 3, SongsPerSession = 4 };
            ArcadeSettings.SaveMenuSettings(path, cabinet);
            Assert.True(ArcadeSettings.Parse(File.ReadAllText(path)).FreePlay); // the home menu leaves them alone
            ArcadeSettings.SaveMenuSettings(path, cabinet, cabinet: true);
            var saved = ArcadeSettings.Parse(File.ReadAllText(path));
            Assert.Equal((false, 2, 3, 4), (saved.FreePlay, saved.CreditsOnePlayer, saved.CreditsTwoPlayers, saved.SongsPerSession));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ServerDefaultsToTaikOnlineAndEmptyIsOffline()
    {
        var defaults = ArcadeSettings.Parse(ArcadeSettings.DefaultFileText);
        Assert.Equal(new Uri("https://taikonline.com/"), defaults.Server);
        Assert.False(defaults.ServerInsecure);
        Assert.Null(ArcadeSettings.Parse("server =").Server);
    }

    [Fact]
    public void RendererIsAutoOrABackend()
    {
        Assert.Null(ArcadeSettings.Parse(ArcadeSettings.DefaultFileText).Renderer);
        Assert.Equal("gles", ArcadeSettings.Parse("renderer = GLES").Renderer);
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("renderer = d3d9"));
    }

    [Fact]
    public void TimingIndicatorDefaultsToOffAndSavesBack()
    {
        Assert.Equal(TimingIndicator.Off, ArcadeSettings.Parse(ArcadeSettings.DefaultFileText).TimingIndicator);
        Assert.Equal(TimingIndicator.Always, ArcadeSettings.Parse("timing_indicator = Always").TimingIndicator);
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("timing_indicator = sometimes"));
        var path = Path.GetTempFileName();
        try
        {
            var settings = ArcadeSettings.Parse(ArcadeSettings.DefaultFileText) with { TimingIndicator = TimingIndicator.GoodBad };
            ArcadeSettings.SaveMenuSettings(path, settings);
            Assert.Equal(TimingIndicator.GoodBad, ArcadeSettings.Parse(File.ReadAllText(path)).TimingIndicator);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheGameplaySkinDefaultsToAutoAndOlderFilesGainIt()
    {
        Assert.Equal("auto", ArcadeSettings.Parse("").GameplaySkin);
        Assert.Equal("imasCG", ArcadeSettings.Parse("gameplay_skin = imasCG").GameplaySkin);
        var upgraded = ArcadeSettings.Upgrade("config_version = 19\n");
        Assert.Equal(("auto", ArcadeSettings.CurrentVersion), (ArcadeSettings.Parse(upgraded).GameplaySkin, ArcadeSettings.Parse(upgraded).Version));
        Assert.Contains("gameplay_skin = auto", upgraded);
    }

    // Builds wrote config_version 28 with seven blocks more than 28: those files gain nothing twice, and a file really
    // at 28 gains the seven.
    [Fact]
    public void VersionTwentyEightFilesUpgradeWithoutDuplicates()
    {
        var full = ArcadeSettings.DefaultFileText.Replace($"config_version = {ArcadeSettings.CurrentVersion}", "config_version = 28");
        var upgraded = ArcadeSettings.Upgrade(full);
        Assert.Equal(ArcadeSettings.CurrentVersion, ArcadeSettings.Parse(upgraded).Version);
        var comments = upgraded.Split('\n').Where(static line => line.TrimStart().StartsWith('#')).ToList();
        Assert.Equal(comments.Count, comments.Distinct().Count());
        var cut = full[..full.IndexOf("autoplay", StringComparison.Ordinal)];
        cut = cut[..cut.LastIndexOf('#')];
        Assert.Contains("osu_libraries_asked", ArcadeSettings.Upgrade(cut));
    }

    [Fact]
    public void MouseControlsAreOnUnlessTurnedOff()
    {
        Assert.True(ArcadeSettings.Parse("").MouseControls);
        Assert.False(ArcadeSettings.Parse("mouse_controls = false").MouseControls);
        Assert.Contains("mouse_controls = true", ArcadeSettings.Upgrade("config_version = 20\n"));
    }

    [Fact]
    public void DisplaySettingsParseAndSaveBack()
    {
        var settings = ArcadeSettings.Parse("fullscreen_mode = exclusive\nfullscreen_resolution = 1920x1080\nrefresh_rate = 144\nvsync = false\nletterbox_size = 80");
        Assert.Equal((true, 1920, 1080, 144, false, 80),
            (settings.ExclusiveFullscreen, settings.FullscreenWidth, settings.FullscreenHeight, settings.RefreshRate, settings.Vsync, settings.LetterboxSize));
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse("fullscreen_resolution = 1920"));
        var path = Path.GetTempFileName();
        try
        {
            // Two keys on one pad, as the settings menu binds them.
            settings = settings with { Controls = settings.Controls.With(1, "f, g, pad1:south") };
            ArcadeSettings.SaveMenuSettings(path, settings);
            Assert.Equal(settings, ArcadeSettings.Parse(File.ReadAllText(path)) with { Version = settings.Version });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CacheFolderDefaultsToThisPcsUserCache()
    {
        var home = Path.Combine(Path.GetTempPath(), "usb", "waddamburo");
        string root(string text) => ArcadeSettings.CacheRoot(home, ArcadeSettings.Parse(text).CacheFolder);
        Assert.Equal(ArcadeSettings.UserCacheFolder, root(ArcadeSettings.DefaultFileText));
        Assert.Equal(ArcadeSettings.UserCacheFolder, root("cache_folder =\n"));
        Assert.Equal(ArcadeSettings.UserCacheFolder, root("cache_folder = User\n"));
        Assert.Equal(Path.Combine(home, "cache"), root("cache_folder = game\n"));
        var custom = Path.Combine(Path.GetTempPath(), "fast-cache");
        Assert.Equal(custom, root($"cache_folder = {custom}\n"));
    }

    [Fact]
    public void AFileFromANewerBuildMayHoldUnknownSettings() =>
        Assert.True(ArcadeSettings.Parse($"config_version = {ArcadeSettings.CurrentVersion + 1}\nfuture = 1").FreePlay);

    [Fact]
    public void ParsesEverySettingAndIgnoresComments()
    {
        var settings = ArcadeSettings.Parse("""
            free_play = false   # coins
            credits_per_coin = 2
            credits_1p = 2
            credits_2p = 4
            songs_per_session = 3
            """);
        Assert.Equal(new ArcadeSettings
        {
            FreePlay = false, CreditsPerCoin = 2, CreditsOnePlayer = 2, CreditsTwoPlayers = 4, SongsPerSession = 3,
        }, settings);
    }

    [Theory]
    [InlineData("unknown = 1")]
    [InlineData("credits_1p = 0")]
    [InlineData("free_play = maybe")]
    [InlineData("credits_1p = 3\ncredits_2p = 2")]
    public void RejectsInvalidSettings(string text) =>
        Assert.Throws<InvalidDataException>(() => ArcadeSettings.Parse(text));

    [Fact]
    public void CoinsAreCreditedAtOnceAndSpentOnJoin()
    {
        // The traced cabinet: 2 credits per player, 4 for two.
        var bank = new CoinBank(new ArcadeSettings { FreePlay = false, CreditsOnePlayer = 2, CreditsTwoPlayers = 4 });
        bank.InsertCoin();
        Assert.Equal((1, 1), (bank.Credits, bank.Missing(0)));
        Assert.False(bank.TryJoin(0));
        bank.InsertCoin();
        Assert.True(bank.TryJoin(0));
        Assert.Equal((0, 2), (bank.Credits, bank.Missing(1)));
    }

    [Fact]
    public void ServiceCreditsReplaceTheCoinsAndLastUntilUsedUp()
    {
        // Traced: 1 coin, then service: 1 service credit; each press adds one; the service text stays until spent.
        var bank = new CoinBank(new ArcadeSettings { FreePlay = false, CreditsOnePlayer = 1, CreditsTwoPlayers = 2 });
        bank.InsertCoin();
        bank.ServiceCredit();
        Assert.Equal((1, true), (bank.Credits, bank.Service));
        bank.ServiceCredit();
        Assert.True(bank.TryJoin(0) && bank.TryJoin(1));
        Assert.Equal((0, false), (bank.Credits, bank.Service));
        bank.ServiceCredit();
        bank.Clear();
        Assert.Equal((0, false), (bank.Credits, bank.Service));
    }

    [Fact]
    public void UpgradingKeepsASettingTheFileHasAlready()
    {
        // The menu saved menu_volume into a version 17 file before version 18 added it.
        var upgraded = ArcadeSettings.Upgrade("config_version = 17\nfree_play = true\nmenu_volume = 70\n");

        Assert.Equal(70, ArcadeSettings.Parse(upgraded).MenuVolume);
        Assert.Single(upgraded.Split('\n'), static line => line.StartsWith("menu_volume", StringComparison.Ordinal));
        Assert.Contains("button_scores = l, pad1:north", upgraded, StringComparison.Ordinal);
    }
}
