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
                    : _diagnosticWaiwai is null ? Screens.Results : Screens.WaiwaiResults,
            ]),
            Module?.Routes ?? Frontends.FrontendModule.EntryRoute);

    private string? besideSettings(string file) =>
        Options.ArcadePath is { } arcade ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcade))!, file) : null;

    private SongSelectSetup createSelect(SongCatalogSnapshot snapshot) =>
        new(Credit, snapshot, Titles, Previews is null ? TracePreviewController.Instance : Previews, PlayRequests, () => Arcade)
        {
            // Next to the settings file (USRDIR/waddamburo); memory only without one. Home only: the list is
            // the machine's, not a player's, so a cabinet's guests and card players get no folder (#6).
            Favourites = !Arcade.Home ? null : new SongFavourites(besideSettings("favourites.txt")),
            DifficultyChoices = new DifficultyChoices(besideSettings("difficulty_choices.txt")),
            PlayChoices = new PlayChoices(besideSettings("play_options.txt")),
            RecentCharts = side => Sync.Scores is not { } scores ? null
                : TaikoGuest.Profiles[side] is { } profile ? scores.RecentCharts(profile.Baid)
                : Arcade.Home ? scores.RecentCharts(ScoreProfile.LocalGuestBaid) : null,
            Dan = Dan,
            // Art this Green lacks: the folder's name is drawn instead (a missing art's fill would be unresolvable).
            HasAiChallengeArt = () => _art.Game?.HasFeatureBoard(SongSelectCatalogView.AiChallengeArt) == true,
            AiChallenge = () => AiBattle.Ranks.RankOf(AiBattle.Standing().Points) == 10 ? Events.AiChallenge : null,
            Event = () => Events.Current is { Art: { } art } running && _art.Game?.HasFeatureBoard(art) != true ? running with { Art = null } : Events.Current,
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

    // The frontend's screen hosts: a game's (its movies) or Waddamburo's (ours, on the provider).
    private IScreenHosts createHosts(GameFlowSession flow, SongCatalogSnapshot snapshot, TaikoPlayResult? diagnosticResult,
        Func<SongDescriptor, int[]> supportCounts)
    {
        var select = Select = createSelect(snapshot);
        Rankings = Sync.Online ? new Waddamburo.Features.Rankings.RankingsModule(Sync.RankingClient, ChartHashes) : null;
        return Module?.Hosts(this, flow, snapshot, supportCounts)
            ?? new Frontends.WaddamburoScreenHosts(Credit, select.CreateSession, Players.Join, () => Options.Countdown && !Arcade.TimerFreeze) { Coins = Coins };
    }

    // The sounds the engine's names play, the first that has one: the user's pack (USRDIR/waddamburo/sounds), the skin's
    // (movies/sounds beside the executable, or the user's / in-development skin) when free_movies is on or there is no game sound data, then the game's (never on
    // Waddamburo's frontend).
    // ponytail: free_movies is read once, at start.
    // sound.play requests so far: a drum press a movie answers with its own sound plays no ui.don / ui.ka.
    private int _skinSounds;
    private string? _lastSkinSound;

    private GameSounds createSounds(AudioEngine audio, string? soundRoot, string? arcadePath)
    {
        // A frontend that plays none of a game's sounds: a name no pack has is silent.
        var game = Module?.GameSounds(soundRoot);
        ISoundSet set = soundRoot is null || game is null ? new SilentSoundSet() : game;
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
        set = Module?.Sounds(Arcade, set) ?? set;
        if (arcadePath is not null && SoundPack.Load(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(arcadePath))!, "sounds"), set) is { } own)
            set = own;
        var sounds = new GameSounds(audio, set);
        Module?.SetUpSounds(sounds);
        // Any movie of ours may ask for a sound by name, for a drum's side and tone or centred.
        WdRequests.App = new WdRequests("app").Handle("sound.play", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } name, ..])
                return "sound.play takes a sound's name";
            int? drum = arguments.Length > 1 && arguments[1].Kind == LumenHostValueKind.Number && arguments[1].AsNumber() is 1 or 2
                ? (int)arguments[1].AsNumber() - 1 : null;
            sounds.Play(new SoundRequest(name.AsString(), drum, drum is { } side ? TaikoGuest.Tones[side] : 0,
                Mode: Credit.AiBattle ? "ai" : Credit.Waiwai ? "waiwai" : null), trace: name.AsString() != _lastSkinSound); // a count's ticks: said once
            _lastSkinSound = name.AsString();
            _skinSounds++;
            return null;
        }).Handle("screen.music", arguments =>
        {
            if (arguments is [] or [{ Kind: LumenHostValueKind.Undefined }, ..])
            {
                sounds.StopScreenMusic();
                return null;
            }
            if (arguments is not [{ Kind: LumenHostValueKind.Text } track, ..])
                return "screen.music takes a track's name, or none";
            sounds.StartScreenMusic(track.AsString(), loop: arguments is not [_, { Kind: LumenHostValueKind.Boolean } once, ..] || !once.AsBoolean());
            return null;
        }).Handle("sound.stop", _ =>
        {
            sounds.StopAll();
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
}
