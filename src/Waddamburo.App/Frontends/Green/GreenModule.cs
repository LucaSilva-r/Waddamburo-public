using Waddamburo.App.Hosting;
using Waddamburo.App.Presentation;
using Waddamburo.Catalog;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Sound;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Skins.Green;
using Waddamburo.Skins.Green.Screens;
using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.App.Frontends;

internal static partial class FrontendModules
{
    static partial void addGreen(List<FrontendModule> modules) => modules.Add(new GreenModule());
}

/// <summary>Taiko Green's frontend: the player's own installation, its movies on their traced hosts, two of them on our scripts.</summary>
internal sealed class GreenModule : FrontendModule
{
    private static readonly Frontend Offers = new("green", GameMovies: true, GameSounds: true, Mascot: true, Attract: true, Waiwai: true,
        AiBattle: true, Rewards: true)
    {
        TakesPointer = false, // ponytail: its screens keep the old mouse and the touch drum until they get touch layouts
        Layouts = true,
        JoinsThroughEntry = true,
        FolderFirst = true,
        RollBoard = true,
    };

    private readonly LobbyArtwork _lobbyArt = new();
    private GreenSoundSet? _set;
    private GreenScreenSounds? _sounds;

    public override FrontendKind Kind => FrontendKind.Green;

    public override Frontend Frontend => Offers;

    public override IScreenCompositions Screens => GreenScreens.Instance;

    public override bool Offered => Boot.HasGreenData;

    public override string? Problem(ArcadeSettings arcade, bool full) => Boot.HasGreenData ? null : Strings.T("service.import_green");

    public override ISkin CreateSkin() => new GreenSkin();

    public override string? DonRoot(ArcadeSettings arcade, string? greenDonRoot) => greenDonRoot;

    public override void SetUpDon(GameShell shell)
    {
        if (shell.Skin is GreenSkin skin)
            skin.Don = shell.Don;
    }

    // Without sound data the bank still stands (its cues find nothing).
    public override ISoundSet GameSounds(string? soundRoot) => _set = new GreenSoundSet(soundRoot ?? Path.Combine(AppContext.BaseDirectory, "sounds"));

    public override void SetUpSounds(GameSounds sounds) => _sounds = new(new GreenSounds(_set!, sounds.Bank), sounds.StartScreenMusic, sounds.StopScreenMusic);

    public override IGameArt Art(SdlApplication application, string fontPath, string dataRoot) => new GreenArt(application, fontPath, dataRoot);

    public override Func<string, string, string, Func<string, int, LumenTextureContent?>?> OverlayArt => _lobbyArt.ForPackage;

    public override ILumenHostBinding ViewerHost => ViewerHostBinding.Instance;

    // The player entry and song select run our scripts (the --skin-dev folder's first, so edits need no build).
    public override void SetUpMovies(GameShell shell)
    {
        if (shell.Skin is not GreenSkin skin)
            return;
        skin.EntryBackup = Path.Combine(shell.MovieContent.AssetRoot, "entry", "packeddata.orig.ddp");
        skin.EntryScript = GameShell.SkinScript(InstalledSkins.GreenOverlays, "entry");
        skin.Translator = static screen => GameShell.SkinScript(InstalledSkins.GreenOverlays, screen, "translate.as");
        GreenSongSelectRewrite.Script = GameShell.SkinScript(InstalledSkins.GreenOverlays, "song_select");
    }

    public override FrontendIndicators Indicators(GameShell shell) => new(SystemIndicators.Definition, scene => new SystemIndicators(scene)
    {
        Coins = shell.Coins,
        HideCoinType = () => shell.HideArcadeHud,
        HideCard = () => shell.Arcade.Home,
        AiBattle = shell.Credit.AiBattle,
    });

    public override IReadOnlyList<SceneTransitionRoute> Routes =>
    [
        .. EntryRoute,
        // Mode select's AI battle (traced SetNextScene(10, 0, 0)): its own song select (Players.ChooseMode).
        new(FlowScenes.Entry, new LumenSceneRequest(10, 0, 0), FlowScenes.SongSelect),
        // Mode select's ごほうびショップ (traced SetNextScene(3, 0, 0)): the reward shop, then Song Select.
        new(FlowScenes.Entry, new LumenSceneRequest(3, 0, 0), FlowScenes.RewardShop),
        // The entry gives up (a card declined, or its dialog timed out, with nobody joined and no
        // credits: TerminateEntry -> SetNextScene(0)): back to the attract loop.
        new(FlowScenes.Entry, new LumenSceneRequest(0, 0, 0), FlowScenes.Logo),
    ];

    // The game's movies, traced.
    public override IScreenHosts Hosts(GameShell shell, GameFlowSession flow, SongCatalogSnapshot songs, Func<SongDescriptor, int[]> supportCounts) =>
        new GreenScreenHosts(
            shell.Credit,
            shell.Shop,
            shell.Rewards,
            shell.AiBattle,
            shell.Dan,
            shell.Select.CreateSession,
            flow,
            songs,
            shell.Titles,
            shell.Sounds is null ? null : _sounds,
            shell.Don,
            shell.Previews is null ? TracePreviewController.Instance : shell.Previews,
            shell.Options.Countdown,
            shell.PlayResults,
            () => shell.Arcade,
            shell.Coins)
        {
            LobbyArt = _lobbyArt,
            Favourites = shell.Select.Favourites,
            RankingWanted = shell.Rankings is { } wanted ? wanted.Want : null,
            Rankings = shell.Rankings is { } rankings ? rankings.For : null,
            SupportCounts = supportCounts,
            ShowOni = () => shell.Arcade.ShowOni,
            HideArcadeHud = () => shell.HideArcadeHud,
            TimerFreeze = () => shell.Arcade.TimerFreeze,
            CopyrightPages = shell.Art.Game?.CopyrightPages ?? 0,
            Crowns = shell.Crowns,
            CardClaimed = shell.CardClaimed,
            // A card given to the drum, or the account chosen for it in the home player setup.
            PlayerLook = side => TaikoGuest.Profiles[side]?.Look,
            // An account owns every costume but what "Only what I earned" still locks.
            OwnedCostumes = (side, set) => TaikoGuest.Profiles[side] is not { } profile ? null
                : Enumerable.Range(0, shell.Art.Game?.CostumeCount(set) ?? 0).Except(set switch
                {
                    0 => profile.Locked?.Kigurumi ?? [],
                    1 => profile.Locked?.Head ?? [],
                    _ => profile.Locked?.Body ?? [],
                }).ToArray(),
            ServerOnline = () => shell.Sync.Health?.State == LinkState.Online,
            OnlineAvailable = () => shell.Lobby.Available,
            StartOnline = () => shell.StartOnline() is not { } refused || GameShell.RefusedOnline(refused),
            // Home boards show the account's public name (or Guest), drawn by the entry overlay.
            PlayerName = side => shell.Arcade.Home ? TaikoGuest.Profiles[side]?.DisplayName ?? Strings.T("setup.guest") : TaikoGuest.Profiles[side]?.DisplayName,
            LayerLoading = host =>
            {
                // Online songs and ghost battles return to the original solo drum.
                if (host is "song-select" && shell.Players.OnlineTwoPlayers)
                    shell.Players.PlayOnlineAsTwoPlayers(false);
                if (shell.Don is not { } don) return;
                if (host is "result" or "retry" or GameplaySceneComposition.StaticHostId)
                    don.MapPlayerZero = shell.Credit.PlayerSide == 1 && !shell.Credit.TwoPlayers;
                else if (host is "player-entry" or "song-select" or "gameover" or "tutorial" or "dani-select")
                    don.MapPlayerZero = false;
            },
            CardDialog = open => shell.Indicators?.CardDialog(open),
            ReturnToAttract = shell.ReturnToAttract,
            PaidDrums = shell.Players.JoinedSides,
            EntryJoined = side =>
            {
                shell.Players.Join(side);
                // Home: the player setup drives the panels itself (SetupPanels).
                if (shell.Coins is not null || shell.Indicators?.Rejoin == true || !shell.Arcade.Home)
                    shell.Indicators?.EntryJoined();
            },
        };

    // The game's own attract loop and end of a credit around the engine's entry, Song Select and gameplay.
    public override Dictionary<SceneId, FlowScene> Flows(GameShell shell, EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay,
        CalibrationFlow calibration, BenchmarkFlow benchmark)
    {
        var assets = shell.MovieContent.AssetRoot;
        var videos = Path.GetFullPath(Path.Combine(assets, "..", "..", "movie"));
        var attract = new AttractFlow(shell, gameplay, AttractMovie.Discover(videos),
            AttractMovie.Opening(videos, Path.Combine(assets, "attract", "title", "packeddata.ddp")));
        var ending = new CreditEndFlow(shell, gameplay);
        return new()
        {
            [FlowScenes.Boot] = attract,
            [FlowScenes.Logo] = attract,
            [FlowScenes.Title] = attract,
            [FlowScenes.Caution] = attract,
            [FlowScenes.Movie] = attract,
            [FlowScenes.Entry] = entry,
            [FlowScenes.SongSelect] = songSelect,
            [FlowScenes.Tutorial] = songSelect,
            [FlowScenes.WaiwaiTutorial] = songSelect,
            [FlowScenes.AiTutorial] = songSelect,
            [FlowScenes.AiStory] = songSelect,
            [FlowScenes.DaniSelect] = songSelect,
            [FlowScenes.Gameplay] = gameplay,
            [FlowScenes.Calibration] = calibration,
            [FlowScenes.Benchmark] = benchmark,
            [FlowScenes.Result] = ending,
            [FlowScenes.Retry] = ending,
            [FlowScenes.GameOver] = ending,
            [FlowScenes.AiRemind] = ending,
            [FlowScenes.AiRankUp] = ending,
            [FlowScenes.AiReward] = ending,
            [FlowScenes.RewardShop] = ending,
            [FlowScenes.Online] = new OnlineFlow(shell),
            [FlowScenes.DonRoom] = shell.DonRoom,
        };
    }
}
