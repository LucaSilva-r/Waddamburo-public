using Waddamburo.App.Cli;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Providers.Stock;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;
using Waddamburo.Skins.Nijiiro.Screens;

namespace Waddamburo.App.Tools;

/// <summary>
/// Standalone 1080p Nijiiro adapter host (<c>--nijiiro=&lt;Data/x64&gt;</c>): runs Nijiiro's real LuaJIT 2.0
/// scene scripts (<c>attract/title.tlb</c>, <c>entry/entry.tlb</c>, <c>song_select/song_select.tlb</c>)
/// and playable Enso gameplay live on Waddamburo's Lumen + Vulkan/bgfx BC7 pipeline.
/// </summary>
internal static class NijiiroShell
{
    public static int Run(string nijiiroRoot, string? configPath, int windowWidth, int windowHeight, int? frameLimit, int? tickLimit,
        string? screenshotPath, SdlKeyboardTimeline inputTimeline)
    {
        var source = new NijiiroMovieSource(nijiiroRoot);
        var (catalogProvider, catalogData) = loadCatalog(source.DataRoot, configPath);

        using var application = new SdlApplication(
            "Waddamburo — Nijiiro",
            windowWidth,
            windowHeight,
            debugGpu: false,
            resizable: screenshotPath is null,
            highPixelDensity: screenshotPath is null);
        Console.WriteLine($"Renderer: {application.GpuDriver} (Nijiiro root: {source.LumenRoot})");
        Console.WriteLine("Controls: Left/Right or D/K = scroll/Ka, Enter/Space/F/J = confirm/Don, Backspace/Esc = back");

        var textures = new NijiiroTexturePool(application);
        var builder = new NijiiroMovieBuilder(source, textures);
        var fontPath = BundledFonts.Extract(Path.Combine(Path.GetDirectoryName(ReleaseConsole.CrashFolder)!, "fonts")).Title;
        using var textFields = new Presentation.TextFieldTextures(application, fontPath);
        using var audio = new NijiiroAudioPlayer(source.DataRoot, headless: screenshotPath is not null);

        INijiiroScreen createScreen(NijiiroScreenId id, NijiiroSongSelection? selection = null, NijiiroEnsoResult? ensoResult = null)
        {
            if (id == NijiiroScreenId.Enso && selection is not null && catalogProvider is not null)
            {
                try
                {
                    return new NijiiroEnsoScreen(selection, catalogProvider, catalogData, source, builder, audio);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Enso] Could not start '{selection.SongId}': {ex.Message}");
                    id = NijiiroScreenId.SongSelect;
                }
            }
            return id switch
            {
                NijiiroScreenId.Title => new NijiiroLuaScreen(NijiiroScreenId.Title, "attract/title", source, builder, audio, catalogData),
                NijiiroScreenId.Entry => new NijiiroLuaScreen(NijiiroScreenId.Entry, "entry/entry", source, builder, audio, catalogData),
                NijiiroScreenId.SongSelect => new NijiiroLuaScreen(NijiiroScreenId.SongSelect, "song_select/song_select", source, builder, audio, catalogData),
                NijiiroScreenId.Result => new NijiiroLuaScreen(NijiiroScreenId.Result, "result/Result", source, builder, audio, catalogData, ensoResult),
                _ => new NijiiroLuaScreen(NijiiroScreenId.Title, "attract/title", source, builder, audio, catalogData),
            };
        }

        // Diagnostic: WADDAMBURO_NIJIIRO_START=result opens on the results with made-up numbers.
        INijiiroScreen screen = Environment.GetEnvironmentVariable("WADDAMBURO_NIJIIRO_START") == "result"
            ? createScreen(NijiiroScreenId.Result, ensoResult: new NijiiroEnsoResult("10jiku", 2, 905_080, 593, 0, 0, 593, 68, 50, true))
            : createScreen(NijiiroScreenId.Title);
        var tick = 0;

        RenderFrame createFrame(double interpolationFraction) =>
            LumenRenderFrameAdapter.Compose(
                screen.Scene.CreateRenderSnapshot((float)interpolationFraction),
                RenderColor.Black,
                textures.Resolve,
                textFields.Resolve);

        try
        {
            var result = application.Run(
                createFrame,
                keyboard =>
                {
                    tick++;
                    keyboard = inputTimeline.Apply(tick, keyboard);
                    NijiiroScreenId? forcedNext = null;
                    foreach (var press in keyboard.Presses)
                    {
                        if (press.Key == SdlKeyboardKey.F1) { forcedNext = NijiiroScreenId.Title; continue; }
                        if (press.Key == SdlKeyboardKey.F2) { forcedNext = NijiiroScreenId.Entry; continue; }
                        if (press.Key == SdlKeyboardKey.F3) { forcedNext = NijiiroScreenId.SongSelect; continue; }
                        if (press.Key == SdlKeyboardKey.F5) { forcedNext = NijiiroScreenId.Result; continue; }

                        if (screen is NijiiroEnsoScreen enso)
                        {
                            if (press.Key == SdlKeyboardKey.Escape)
                            {
                                enso.HandleInput(NijiiroInputAction.Cancel);
                                continue;
                            }
                            var drum = press.Key switch
                            {
                                SdlKeyboardKey.D => (TaikoInputAction?)TaikoInputAction.LeftKa,
                                SdlKeyboardKey.F => TaikoInputAction.LeftDon,
                                SdlKeyboardKey.J => TaikoInputAction.RightDon,
                                SdlKeyboardKey.K => TaikoInputAction.RightKa,
                                _ => null,
                            };
                            if (drum is { } hit)
                                enso.HandleDrumInput(hit);
                            continue;
                        }

                        var action = press.Key switch
                        {
                            SdlKeyboardKey.Left or SdlKeyboardKey.D => (NijiiroInputAction?)NijiiroInputAction.Left,
                            SdlKeyboardKey.Right or SdlKeyboardKey.K => NijiiroInputAction.Right,
                            SdlKeyboardKey.Enter or SdlKeyboardKey.Space or SdlKeyboardKey.F or SdlKeyboardKey.J => NijiiroInputAction.Confirm,
                            SdlKeyboardKey.Backspace or SdlKeyboardKey.Escape => NijiiroInputAction.Cancel,
                            _ => null,
                        };
                        if (action is { } a)
                        {
                            if (screen.Id == NijiiroScreenId.Title && a == NijiiroInputAction.Confirm)
                                forcedNext = NijiiroScreenId.Entry;
                            else
                                screen.HandleInput(a);
                        }
                    }

                    var next = forcedNext ?? screen.PendingTransition;
                    if (next is { } target)
                    {
                        var selection = (screen as NijiiroLuaScreen)?.SelectedSong;
                        var ensoResult = (screen as NijiiroEnsoScreen)?.BuildResult();
                        audio.StopAll();
                        (screen as IDisposable)?.Dispose();
                        screen = createScreen(target, selection, ensoResult);
                        Console.WriteLine($"Nijiiro screen -> {screen.Id}");
                    }

                    audio.Pump();
                    screen.Advance(LumenInputAdapter.CreateSnapshot(keyboard));
                },
                frameLimit,
                tickLimit,
                screenshotPath is null ? null : capture => ScreenshotWriter.Write(screenshotPath, capture));

            if (screenshotPath is not null)
                Console.WriteLine($"Screenshot: {screenshotPath}");
            return 0;
        }
        finally
        {
            (screen as IDisposable)?.Dispose();
        }
    }

    private static (NijiiroCatalogProvider? Provider, NijiiroCatalogData Data) loadCatalog(string dataRoot, string? configPath)
    {
        var keys = loadKeys(configPath);
        var provider = new NijiiroCatalogProvider(dataRoot, keys: keys);
        if (!provider.Exists)
            return (null, NijiiroCatalogData.Empty);

        try
        {
            var wordlist = provider.ReadWordlist(preferEnglish: false);
            var entries = provider.ReadMusicEntries();
            var songs = entries.Select(static e => new NijiiroSongEntry(
                e.UniqueId, e.Id, e.GenreNo, e.Stars, e.Branches, e.IsPapaMama, e.SongBankName) { AiSections = e.AiSections }).ToArray();
            Console.WriteLine($"Nijiiro catalog: {songs.Length} songs, {wordlist.Count} wordlist strings loaded.");
            return (provider, new NijiiroCatalogData(wordlist, songs));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Nijiiro catalog: {ex.Message}");
            Console.Error.WriteLine("Hint: pass --config=<path/to/config.cfg> containing nijiiro_datatable_key and nijiiro_fumen_key.");
            return (provider, NijiiroCatalogData.Empty);
        }
    }

    private static NijiiroKeys loadKeys(string? configPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configPath))
            candidates.Add(Path.GetFullPath(configPath));
        if (Boot.UserHome is { Length: > 0 } userHome)
        {
            var defaultCfg = Path.Combine(userHome, "config.cfg");
            if (File.Exists(defaultCfg))
                candidates.Add(defaultCfg);
        }

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;
            try
            {
                var settings = ArcadeSettings.LoadOrCreate(path);
                var keys = NijiiroKeys.Parse(settings.NijiiroDatatableKey, settings.NijiiroFumenKey);
                if (keys.Datatable is not null || keys.Fumen is not null)
                {
                    Console.WriteLine($"Nijiiro keys loaded from: {path}");
                    return keys;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Could not read config '{path}': {ex.Message}");
            }
        }
        return NijiiroKeys.None;
    }
}
