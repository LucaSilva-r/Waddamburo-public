using Waddamburo.App.Home;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Sound;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Providers.Stock;
using Waddamburo.Game.Don;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

internal static partial class FrontendModules
{
    static partial void addNijiiro(List<FrontendModule> modules) => modules.Add(new NijiiroModule());
}

/// <summary>Taiko Nijiiro's frontend: the player's own installation, its Lua scenes and our scripts on its movies.</summary>
internal sealed class NijiiroModule : FrontendModule
{
    /// <summary>What the frontend offers.</summary>
    public static Frontend Offers { get; } = new("nijiiro", GameMovies: false, GameSounds: false, Mascot: true, Attract: false,
        Waiwai: false, AiBattle: false, Rewards: false, ScriptedScreens: true);

    /// <summary>Our scripts and packages for it (skins/nijiiro).</summary>
    public static string Scripts => Path.Combine(InstalledSkins.ContentDirectory, "skins", "nijiiro");

    public override FrontendKind Kind => FrontendKind.Nijiiro;

    public override Frontend Frontend => Offers;

    public override IScreenCompositions Screens => NijiiroScreens.Instance;

    public override ISkin CreateSkin() => new NijiiroSkin
    {
        Translator = static movie => GameShell.SkinScript(Scripts, movie, "translate.as"),
    };

    public override string? PackageRoot => Scripts;

    public override string? Problem(ArcadeSettings arcade, bool full)
    {
        if (NijiiroSceneFlow.DataFolder(arcade) is not { } data || !File.Exists(Path.Combine(data, "script", "attract", "title.tlb")))
            return Strings.T("service.nijiiro_setup");
        return full ? HomeMenu.NijiiroProblemText(new NijiiroCatalogProvider(data,
            keys: NijiiroKeys.Parse(arcade.NijiiroDatatableKey, arcade.NijiiroFumenKey))) : null;
    }

    public override string? MovieRoot(ArcadeSettings arcade) =>
        NijiiroSceneFlow.DataFolder(arcade) is { } data ? Path.Combine(data, "lumen") : null;

    // Its own Don-chan: Data/x64's model and animation folders.
    public override string? DonRoot(ArcadeSettings arcade, string? installed) => NijiiroSceneFlow.DataFolder(arcade);

    // Its own banks, the skin's for the names it has no sound for.
    public override ISoundSet Sounds(ArcadeSettings arcade, ISoundSet skin) =>
        NijiiroSceneFlow.DataFolder(arcade) is { } data ? new NijiiroSoundSet(Path.Combine(data, "sound"), skin) : skin;

    public override string? SelectMusic(ArcadeSettings arcade, bool aiBattle) => NijiiroSceneFlow.DataFolder(arcade) is { } data
        && Path.Combine(data, "sound", (aiBattle ? "bgm_aisenkyoku_v12g" : "bgm_senkyoku_v12a") + ".nus3bank") is var path
        && File.Exists(path) ? path : null;

    public override void SetUpDon(GameShell shell)
    {
        if (shell.Don is not { } don || shell.DonRenderer is not { } renderer)
            return;
        if (shell.Skin.Gameplay is NijiiroGameplaySkin skin)
            skin.Don = (layer, lane, overlays, movie) =>
            {
                // Both lanes face the notes (menu scripts can leave the second character mirrored); on AI battle's
                // panel AI-Don faces Don-chan. Under a kusudama Katsu-chan turns to the centre (a balloon turns nobody).
                var mirrored = movie.Label is null && lane == 1;
                renderer.SetReversed(lane, mirrored);
                // A lone right-drum player is 1P here, drawn with the second model: Don-chan's colours unless they chose some.
                if (shell.Credit.PlayerSide == 1 && !shell.Credit.TwoPlayers && lane == 0 && TaikoGuest.Profiles[1]?.Look?.Colors is null)
                    renderer.SetColors(1, GameShell.DonColors);
                return new TaikoDonPresentation(don, layer, lane, stage: movie.Label is null, overlays, movie)
                {
                    InOverlay = lane == 1 ? inside => renderer.SetReversed(lane, inside != mirrored) : null,
                };
            };
        NijiiroLuaScreen.Don = new(don.GetSurface, () =>
            {
                don.Reset(DonPresentationLayout.Standard);
                renderer.SetCameraLayout(DonCameraLayout.Frame);
                for (var side = 0; side < 2; side++)
                {
                    renderer.SetPaused(side, false);
                    renderer.SetReversed(side, side == 1);
                }
            },
            (player, oneShot, loop) => don.SetMotion(new(player, oneShot, loop)),
            (player, reversed) => renderer.SetReversed(player, reversed),
            (player, paused) => renderer.SetPaused(player, paused),
            // Don-chan's colours (face red, body teal) and Katsu-chan's (swapped).
            (player, kind) => renderer.SetColors(player, kind == 0 ? GameShell.DonColors : (0x6CC3C6u, 0xF94C2Cu, 0xF8F0DCu)),
            don.SetLook);
    }

    public override void SetUpMovies(GameShell shell)
    {
        var movies = shell.MovieContent;
        NijiiroSongSelectRewrite.Script = GameShell.SkinScript(Scripts, "song_select");
        NijiiroEntryRewrite.Script = GameShell.SkinScript(Scripts, "entry");
        movies.Compose = static (archive, content, load) =>
            NijiiroEntryRewrite.Compose(archive, NijiiroSongSelectRewrite.Compose(archive, content, load), load);
        NijiiroSceneFlow.UseEnsoMovies(movies, shell.Arcade);
        // Our own screens' packages wear Nijiiro's art (read again for each load, then let go).
        if (movies.NulmRoot is { } lumen)
            movies.FrontendTextures = (_, archive, _) => archive.StartsWith("online/", StringComparison.Ordinal)
                || archive.StartsWith("indicator/", StringComparison.Ordinal) ? new NijiiroArtwork(Scripts, lumen)
                {
                    Sharpen = shell.Upscale is { } tool ? texture => tool.Enlarged(texture, shell.Application.SupportsBc7) : null,
                }.Texture : null;
    }

    // The game's own indicator movies, when its data is there.
    public override FrontendIndicators? Indicators(GameShell shell) => shell.MovieContent.NulmRoot is null ? null
        : new(NijiiroIndicators.Definition, scene => new NijiiroIndicators(scene, () => shell.Coins?.Credits,
            () => shell.Arcade.Home ? null : shell.Sync.CardsTaken, () => shell.Sync.Notices.Banner ?? shell.Arcade.AttractMessage,
            () => shell.Arcade.SongsPerSession), NijiiroIndicators.ResumeTimer);

    public override IReadOnlyList<SceneTransitionRoute> Routes => [.. EntryRoute,
        // The AI battle board.
        new(FlowScenes.Entry, new LumenSceneRequest(10, 0, 0), FlowScenes.SongSelect)];

    // Its Lua scenes around the engine's gameplay (Song Select's flow starts the songs it picks).
    public override Dictionary<SceneId, FlowScene> Flows(GameShell shell, EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay,
        CalibrationFlow calibration, BenchmarkFlow benchmark)
    {
        var scenes = new NijiiroSceneFlow(shell, entry, songSelect);
        shell.Select.Folders = scenes.SongFolders;
        return new()
        {
            [FlowScenes.Boot] = scenes,
            [FlowScenes.Entry] = scenes,
            [FlowScenes.SongSelect] = scenes,
            [FlowScenes.Result] = scenes,
            [FlowScenes.DaniSelect] = scenes,
            [FlowScenes.AiStory] = scenes,
            [FlowScenes.AiTutorial] = scenes,
            [FlowScenes.Gameplay] = gameplay,
            [FlowScenes.Calibration] = calibration,
            [FlowScenes.Benchmark] = benchmark,
            [FlowScenes.Online] = new NijiiroSceneFlow.OnlineLobbyFlow(shell, scenes),
            [FlowScenes.DonRoom] = shell.DonRoom = new NijiiroSceneFlow.TaikOnlineFlow(shell, scenes),
        };
    }

    public override void MovieRead(string path, LumenMovieContent content) => NijiiroPixelArt.Mark(path, content);
}
