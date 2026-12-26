using System.Globalization;
using Waddamburo.App.Cli;
using Waddamburo.App.Hosting;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Game.Sound;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Skins.Green.Sound;

namespace Waddamburo.App.Flow;

// The pieces the constructor puts together: the scene catalog, Song Select's setup, the screen hosts, the sounds, the flows.
internal sealed partial class GameShell
{
    // --start-scene=result-fail/-almost/-clear show these results; --start-scene=waiwai-result shows Waiwai's
    // (WADDAMBURO_WAIWAI_RESULT=segments,duet%,rare hits, e.g. 30,70,10).
    private static (TaikoPlayResult? Result, WaiwaiOutcome? Waiwai) diagnosticResults(StartScene start)
    {
        TaikoPlayResult? result = start switch
        {
            StartScene.ResultFail => new TaikoPlayResult(TaikoCourse.Normal, 0, 0, 0, 100, 0, 0, 0, false),
            StartScene.ResultAlmost => new TaikoPlayResult(TaikoCourse.Normal, 250_000, 60, 20, 40, 30, 0, 20, false),
            StartScene.ResultClear => new TaikoPlayResult(TaikoCourse.Normal, 500_000, 90, 7, 3, 80, 0, 45, true),
            _ => null,
        };
        WaiwaiOutcome? waiwai = start == StartScene.WaiwaiResult
            ? DiagnosticSwitches.WaiwaiResult?.Split(',') is [var segments, var duet, .. var rest]
                ? new(int.Parse(segments, CultureInfo.InvariantCulture), int.Parse(duet, CultureInfo.InvariantCulture), [.. string.Concat(rest).Select(static hit => hit == '1')])
                : new(50, 90, [true])
            : null;
        return (result, waiwai);
    }

    // The scenes the flows show, and the routes the movies' own scene requests take.
    private SceneCatalog createSceneCatalog(StartScene start) =>
        new(
            Screens.Initial([
                Screens.Gameplay(FlowScenes.Gameplay, Random.Shared, EnsoLayout),
                // Placeholder: the audio calibration replaces it with a fresh lane each time.
                Screens.Gameplay(FlowScenes.Calibration, Random.Shared, EnsoLayout),
                // Placeholder too: the benchmark puts its lane here.
                Screens.Gameplay(FlowScenes.Benchmark, Random.Shared, EnsoLayout),
                start is StartScene.DaniResultFail or StartScene.DaniResultClear ? Screens.DaniResults
                    : _diagnosticWaiwai is null ? Screens.Results : Waddamburo.Skins.Green.GreenScenes.WaiwaiResults,
            ]),
            // The entry's start (ours asks the same): Song Select. Waddamburo's frontend has no other way out of it.
            !Frontend.GameMovies ? [new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(1, 0, 0), FlowScenes.SongSelect),
                // Nijiiro's AI battle board.
                .. Frontend.ScriptedScreens ? [new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(10, 0, 0), FlowScenes.SongSelect)]
                    : Array.Empty<SceneTransitionRoute>()] : [
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(1, 0, 0), FlowScenes.SongSelect),
                // Mode select's AI battle (traced SetNextScene(10, 0, 0)): its own song select (Players.ChooseMode).
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(10, 0, 0), FlowScenes.SongSelect),
                // Mode select's ごほうびショップ (traced SetNextScene(3, 0, 0)): the reward shop, then Song Select.
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(3, 0, 0), FlowScenes.RewardShop),
                // The entry gives up (a card declined, or its dialog timed out, with nobody joined and no
                // credits: TerminateEntry -> SetNextScene(0)): back to the attract loop.
                new SceneTransitionRoute(FlowScenes.Entry, new LumenSceneRequest(0, 0, 0), FlowScenes.Logo),
            ]);

    private string? besideSettings(string file) =>
        Options.ArcadePath is { } arcade ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcade))!, file) : null;

    private SongSelectSetup createSelect(SongCatalogSnapshot snapshot) =>
        new(Credit, snapshot, Titles, Previews is null ? TracePreviewController.Instance : Previews, PlayRequests, () => Arcade)
        {
            // Next to the settings file (USRDIR/waddamburo); memory only without one. Home only: the list is
            // the machine's, not a player's, so a cabinet's guests and card players get no folder (#6).
            Favourites = !Arcade.Home ? null : new SongFavourites(besideSettings("favourites.txt")),
            DifficultyChoices = new DifficultyChoices(besideSettings("difficulty_choices.txt")),
            RecentCharts = side => Sync.Scores is not { } scores ? null
                : TaikoGuest.Profiles[side] is { } profile ? scores.RecentCharts(profile.Baid)
                : Arcade.Home ? scores.RecentCharts(ScoreProfile.LocalGuestBaid) : null,
            Dan = Dan,
            // Art this Green lacks: the folder's name is drawn instead (a missing art's fill would be unresolvable).
            HasAiChallengeArt = () => _art.HasFeatureBoard(SongSelectCatalogView.AiChallengeArt),
            AiChallenge = () => AiBattle.Ranks.RankOf(AiBattle.Standing().Points) == 10 ? Events.AiChallenge : null,
            Event = () => Events.Current is { Art: { } art } running && !_art.HasFeatureBoard(art) ? running with { Art = null } : Events.Current,
            InOnlineRoom = () => Room.Session is not null,
            Received = ReceivedSongs.Find,
            RandomSongFolder = () => Arcade.RandomSongFolder,
            LibraryTree = () => Frontend.LibraryTree,
            GreenFolders = !Frontend.ScriptedScreens,
            HomeLibrary = Frontend.ScriptedScreens ? SongSourceKind.Nijiiro : null,
            HomeTutorialSeen = () => Arcade.Home && Arcade.TutorialSeen,
        };

    // The movies' hosts (the game side of every Lumen movie): what they ask the game and what it answers.
    private TaikoPlayResult? _diagnosticResult;

    /// <summary>The last song's plays for its results (an online partner's beside this player's; a diagnostic start's).</summary>
    // With arcade_score they carry the chart's own score, as the song showed it (no best then: it's on the other scale).
    public IReadOnlyList<TaikoPlayResult> PlayResults() => Arcade.ArcadeScore
        ? [.. playResults().Select(static play => play with { Score = play.ArcadeScore })] : playResults();

    private IReadOnlyList<TaikoPlayResult> playResults() => Gameplay.Results is { Count: > 0 } results ? Match.WithPartnerResult(results)
        // ponytail: WADDAMBURO_RESULT_PLAYERS=2 shows the diagnostic result for both players.
        : _diagnosticResult is { } diagnostic
            ? DiagnosticSwitches.ResultPlayers == "2" ? [diagnostic, diagnostic] : [diagnostic]
            : [];

    // The frontend's screen hosts: Green's (the game's movies, traced) or Waddamburo's (ours, on the provider).
    private IScreenHosts createHosts(GameFlowSession flow, SongCatalogSnapshot snapshot, TaikoPlayResult? diagnosticResult,
        Func<SongDescriptor, int[]> supportCounts)
    {
        var select = Select = createSelect(snapshot);
        var rankings = Rankings = Sync.Online ? new Waddamburo.Features.Rankings.RankingsModule(Sync.RankingClient, ChartHashes) : null;
        if (!Frontend.GameMovies)
            return new Frontends.WaddamburoScreenHosts(Credit, select.CreateSession, Players.Join, () => Options.Countdown && !Arcade.TimerFreeze) { Coins = Coins };
        return new Waddamburo.Skins.Green.GreenScreenHosts(
            Credit,
            Shop,
            Rewards,
            AiBattle,
            Dan,
            select.CreateSession,
            flow,
            snapshot,
            Titles,
            GreenSounds,
            Don,
            Previews is null ? TracePreviewController.Instance : Previews,
            Options.Countdown,
            PlayResults,
            () => Arcade,
            Coins)
        {
            Favourites = select.Favourites,
            RankingWanted = rankings is null ? null : rankings.Want,
            Rankings = rankings is null ? null : rankings.For,
            SupportCounts = supportCounts,
            ShowOni = () => Arcade.ShowOni,
            HideArcadeHud = () => HideArcadeHud,
            TimerFreeze = () => Arcade.TimerFreeze,
            CopyrightPages = _art.CopyrightPages,
            Crowns = Crowns,
            CardClaimed = CardClaimed,
            // A card given to the drum, or the account chosen for it in the home player setup.
            PlayerLook = side => TaikoGuest.Profiles[side]?.Look,
            // An account owns every costume but what "Only what I earned" still locks.
            OwnedCostumes = (side, set) => TaikoGuest.Profiles[side] is not { } profile ? null
                : Enumerable.Range(0, _art.CostumeCount(set)).Except(set switch
                {
                    0 => profile.Locked?.Kigurumi ?? [],
                    1 => profile.Locked?.Head ?? [],
                    _ => profile.Locked?.Body ?? [],
                }).ToArray(),
            ServerOnline = () => Sync.Health?.State == Waddamburo.App.Online.LinkState.Online,
            OnlineAvailable = () => Lobby.Available,
            StartOnline = () => StartOnline() is not { } refused || refusedOnline(refused),
            // Home boards show the account's public name (or Guest), drawn by the entry overlay.
            PlayerName = side => Arcade.Home ? TaikoGuest.Profiles[side]?.DisplayName ?? Strings.T("setup.guest") : TaikoGuest.Profiles[side]?.DisplayName,
            LayerLoading = host =>
            {
                // Online songs and ghost battles return to the original solo drum.
                if (host is "song-select" && Players.OnlineTwoPlayers)
                    Players.PlayOnlineAsTwoPlayers(false);
                if (Don is null) return;
                if (host is "result" or "retry" or GameplaySceneComposition.StaticHostId)
                    Don.MapPlayerZero = Credit.PlayerSide == 1 && !Credit.TwoPlayers;
                else if (host is "player-entry" or "song-select" or "gameover" or "tutorial" or "dani-select")
                    Don.MapPlayerZero = false;
            },
            CardDialog = open => _indicators?.CardDialog(open),
            ReturnToAttract = () => _returnToAttract = true,
            PaidDrums = Players.JoinedSides,
            EntryJoined = side =>
            {
                Players.Join(side);
                // Home: the player setup drives the panels itself (SetupPanels).
                if (Coins is not null || _indicators?.Rejoin == true || !Arcade.Home)
                    _indicators?.EntryJoined();
            },
        };
    }

    // The sounds the engine's names play, the first that has one: the user's pack (USRDIR/waddamburo/sounds), the skin's
    // (movies/sounds beside the executable, or the user's / in-development skin) when free_movies is on or there is no game sound data, then the game's (never on
    // Waddamburo's frontend).
    // ponytail: free_movies is read once, at start.
    // sound.play requests so far: a drum press a movie answers with its own sound plays no ui.don / ui.ka.
    private int _skinSounds;

    private GameSounds createSounds(AudioEngine audio, string? soundRoot, string? arcadePath)
    {
        var green = new GreenSoundSet(soundRoot ?? Path.Combine(AppContext.BaseDirectory, "sounds"));
        // Waddamburo's frontend never plays the game's sounds: a name no pack has is silent.
        ISoundSet set = soundRoot is null || !Frontend.GameSounds ? new SilentSoundSet() : green;
        if (soundRoot is null || Arcade.FreeMovies || !Frontend.GameSounds)
        {
            // The skin's sounds (drums, coins, its menus' cues; an empty list silences a name): the bundled skin, then the
            // user's movies folder or the skin in development.
            // Waddamburo's frontend: the user's movies folder does not override the bundled skin (InstalledSkins.Choose).
            string?[] packs = [Path.Combine(InstalledSkins.Bundled, "sounds"),
                arcadePath is null || !Frontend.GameMovies ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcadePath))!, "movies", "sounds"),
                InstalledSkins.Choose(arcadePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(arcadePath)),
                    Arcade.WaddamburoFrontend ? Arcade.SkinFolder : "", SkinDevReload.Folder, embedded: !Frontend.GameMovies).Root is { } packRoot ? Path.Combine(packRoot, "sounds") : null];
            foreach (var pack in packs)
                if (pack is not null && SoundPack.Load(pack, set) is { } loaded)
                    set = loaded;
        }
        // Nijiiro's frontend: its own banks, the skin's for the names it has no sound for.
        if (Frontend == Frontends.Frontend.Nijiiro && Frontends.NijiiroSceneFlow.DataFolder(Arcade) is { } nijiiro)
            set = new Waddamburo.Skins.Nijiiro.NijiiroSoundSet(Path.Combine(nijiiro, "sound"), set);
        if (arcadePath is not null && SoundPack.Load(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcadePath))!, "sounds"), set) is { } own)
            set = own;
        var sounds = new GameSounds(audio, set);
        GreenSounds = !Frontend.GameSounds ? null
            : new GreenScreenSounds(new Waddamburo.Skins.Green.Sound.GreenSounds(green, sounds.Bank), sounds.StopAll);
        // Any movie of ours may ask for a sound by name, for a drum's side and tone or centred.
        WdRequests.App = new WdRequests("app").Handle("sound.play", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } name, ..])
                return "sound.play takes a sound's name";
            int? drum = arguments.Length > 1 && arguments[1].Kind == LumenHostValueKind.Number && arguments[1].AsNumber() is 1 or 2
                ? (int)arguments[1].AsNumber() - 1 : null;
            sounds.Play(new SoundRequest(name.AsString(), drum, drum is { } side ? TaikoGuest.Tones[side] : 0,
                Mode: Credit.AiBattle ? "ai" : Credit.Waiwai ? "waiwai" : null));
            _skinSounds++;
            return null;
        }).Handle("notices.open", _ =>
        {
            // The skin's bell: the notices panel opens (or closes), as E / F8.
            if (_notices is null)
                return "no notices here";
            _notices.Toggle();
            return null;
        }).Handle("app.back", _ =>
        {
            // The skin's pause / back button: Escape, as the touch back button was.
            Application.InjectPress(SdlKeyboardKey.Escape);
            return null;
        });
        return sounds;
    }

    // Waddamburo's frontend: its own boot and results; the entry, Song Select and gameplay are the engine's.
    private Dictionary<SceneId, FlowScene> waddamburoFlows(EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay,
        CalibrationFlow calibration, BenchmarkFlow benchmark) => new()
    {
        [FlowScenes.Boot] = new Frontends.WaddamburoBootFlow(this),
        [FlowScenes.Entry] = entry,
        [FlowScenes.SongSelect] = songSelect,
        [FlowScenes.Tutorial] = songSelect,
        [FlowScenes.DaniSelect] = songSelect,
        [FlowScenes.Gameplay] = gameplay,
        [FlowScenes.Calibration] = calibration,
        [FlowScenes.Benchmark] = benchmark,
        [FlowScenes.Result] = new Frontends.WaddamburoResultFlow(this, gameplay),
        [FlowScenes.Online] = new OnlineFlow(this),
    };

    // Nijiiro's frontend: its Lua scenes around the engine's gameplay (Song Select's flow starts the songs it picks).
    private Dictionary<SceneId, FlowScene> nijiiroFlows(EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay, CalibrationFlow calibration,
        BenchmarkFlow benchmark)
    {
        var scenes = new Frontends.NijiiroSceneFlow(this, entry, songSelect);
        Select.Folders = scenes.SongFolders;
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
            [FlowScenes.Online] = new Frontends.NijiiroSceneFlow.OnlineLobbyFlow(this, scenes),
            [FlowScenes.DonRoom] = DonRoom = new Frontends.NijiiroSceneFlow.TaikOnlineFlow(this, scenes),
        };
    }

    // Which flow runs each scene.
    private static Dictionary<SceneId, FlowScene> flowTable(AttractFlow attract, EntryFlow entry, SongSelectFlow songSelect,
        GameplayFlow gameplay, CalibrationFlow calibration, BenchmarkFlow benchmark, CreditEndFlow ending, OnlineFlow online, DonRoomFlow donRoom) => new()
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
        [FlowScenes.Online] = online,
        [FlowScenes.DonRoom] = donRoom,
    };
}
