using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's frontend's screens: its entry and Song Select movies with our scripts, and Waddamburo's for the rest, except
/// that boot, the dan select, AI battle's story and the results load no movie of ours: Nijiiro's Lua scenes draw those
/// themselves (<see cref="NijiiroSceneFlow"/>) and the shell keeps an empty scene under them.
/// </summary>
internal sealed class NijiiroScreens : IScreenCompositions
{
    public static NijiiroScreens Instance { get; } = new();

    private static readonly WaddamburoScreens ours = WaddamburoScreens.Instance;

    private static bool scripted(SceneId id) => id == FlowScenes.Boot || id == FlowScenes.DaniSelect;

    private static SceneDefinition empty(SceneId id) => new(SceneDefinition.CurrentVersion, id, []);

    public IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults) =>
        [.. ours.Initial(gameplayAndResults).Select(scene => scene.Id == FlowScenes.SongSelect ? SongSelect([])
            : scene.Id == FlowScenes.Entry || scene.Id == FlowScenes.Online ? entry(scene.Id)
            : scripted(scene.Id) ? empty(scene.Id) : scene), DonRoom, empty(FlowScenes.AiStory), empty(FlowScenes.AiTutorial)];

    /// <inheritdoc/>
    // Online play is the entry's screen with other boards.
    public bool Continues(SceneId shown, SceneId coming) =>
        shown == FlowScenes.Entry && coming == FlowScenes.Online || shown == FlowScenes.Online && coming == FlowScenes.Entry;

    // TaikOnline's screen: Green's pages in Nijiiro's art (its shared parts), the smoke of the entry's outfits over Don-chan
    // and the player's name plate under him.
    private static SceneDefinition DonRoom => new(SceneDefinition.CurrentVersion, FlowScenes.DonRoom, [
        new SceneLayerDefinition("online/packeddata.ddp", "don/don.lm", LumenMatrix.Identity, "don-room"),
        new SceneLayerDefinition("000_default/entry/costume.nulm", "don-room-effect", new LumenMatrix(0.6f, 0, 0, 0.6f, -47, 23), "don-room-effect"),
        plate("don-room-board", 210, 566)]);

    private static SceneLayerDefinition plate(string role, float x, float y) =>
        new("000_default/common/name_plate.nulm", role, new LumenMatrix(Scale, 0, 0, Scale, x, y), role);

    public SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false) =>
        new(SceneDefinition.CurrentVersion, FlowScenes.SongSelect, [new SceneLayerDefinition(
            aiBattle ? NijiiroSongSelectRewrite.AiMovie : NijiiroSongSelectRewrite.Movie, "song-select",
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), "song-select")]);

    // The mode boards, online play's too; over them the rooms, questions and prompts of online play (games/nijiiro/skin/online/lobby).
    private static SceneDefinition entry(SceneId id) => new(SceneDefinition.CurrentVersion, id, [
        new SceneLayerDefinition(NijiiroEntryRewrite.Movie, "entry", new LumenMatrix(Scale, 0, 0, Scale, 0, 0), "player-entry"),
        new SceneLayerDefinition("online/packeddata.ddp", "lobby/lobby.lm", LumenMatrix.Identity, "online-lobby")]);

    public SceneDefinition DaniSelect(int side) => empty(FlowScenes.DaniSelect);

    public SceneDefinition Gameplay(SceneId id, Random random, Formats.Layout.EnsoLayout layout, GameplaySceneComposition.ThemedSkin? theme = null,
        int side = 0, bool twoPlayers = false, bool dojo = false)
    {
        if (dojo && DojoParts is { Count: > 0 } course)
            return NijiiroGameplayScene.Create(id, course);
        if ((twoPlayers ? DuetParts : Parts) is not { Count: > 0 } parts || dojo || (twoPlayers && SecondParts is not { Count: > 0 }))
            return ours.Gameplay(id, random, layout, theme, side, twoPlayers, dojo);
        var (chosen, second) = NijiiroGameplayScene.ForSong(parts, twoPlayers ? SecondParts : null, Song is { } song ? SongParts.GetValueOrDefault(song) : null,
            RandomParts, random, exists: path => MovieFolder is null
                || File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, Path.ChangeExtension(path.Replace('\\', '/'), ".nulm"))));
        return NijiiroGameplayScene.Create(id, chosen, second);
    }

    public SceneDefinition AiBattle(SceneId id, Formats.Layout.EnsoLayout layout) => AiParts is { Count: > 0 } parts
        ? NijiiroGameplayScene.Create(id, parts, AiSecondParts) : GameplaySceneComposition.CreateAiBattle(id, layout);

    /// <summary>Data/x64/movie (the attract's adverts); its parent holds the lumen folder.</summary>
    public string? MovieFolder { get; set; }

    /// <summary>enso_post's one-player rows (part -> lumen path, x, y); null: Waddamburo's gameplay.</summary>
    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? Parts { get; set; }

    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? DuetParts { get; set; }

    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? SecondParts { get; set; }

    /// <summary>AI battle's rows: the player's lane, and AI-Don's.</summary>
    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? AiParts { get; set; }

    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? AiSecondParts { get; set; }

    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? DojoParts { get; set; }

    /// <summary>Songs' own enso parts (music_attribute), by song id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>[]> SongParts { get; set; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>[]>();

    /// <summary>enso_rand_part's pools.</summary>
    public IReadOnlyDictionary<int, string[]> RandomParts { get; set; } = new Dictionary<int, string[]>();

    /// <summary>The Nijiiro song about to be played (its id); null: another library's (random parts).</summary>
    public string? Song { get; set; }

    public SceneDefinition Results => empty(FlowScenes.Result);

    public SceneDefinition DaniResults => Results;

    // Nijiiro's own intermissions (loading/*.nulm, 1920x1080 art, driven by NijiiroSkin's transitions): the rainbow loading
    // screen before a song, its black fade elsewhere. The shutter is the short black one: the shell
    // switches to the results 70 ticks after it starts, loading_kuro_result takes 109 to go black.
    // Cached: the overlay keeps its preloaded intermissions by reference. No Nijiiro data: ours.
    public SceneDefinition Rainbow => field ??= loading("rainbow-transition", "loading_song", ours.Rainbow);

    public SceneDefinition Shutter => field ??= loading("shutter", "loading_kuro", ours.Shutter);

    public SceneDefinition Fade => field ??= loading("fade", "loading_kuro", ours.Fade);

    public SceneDefinition DanCover => field ??= loading("dan-cover", "loading_kuro", ours.DanCover);

    public SceneDefinition DanExitCover => field ??= loading("dan-exit-cover", "loading_kuro", ours.DanExitCover);

    public SceneDefinition DanShutter => field ??= loading("dan-shutter", "loading_kuro", ours.DanShutter);

    public SceneDefinition DanSong => field ??= MovieFolder is not null
        && File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, "lumen/000_default/enso_dani/loading_dani/loading_dani_song.nulm"))
        ? loading("dan-song", "loading_dani_song", ours.Rainbow, "enso_dani/loading_dani") : Fade;

    public IEnumerable<SceneDefinition> OwnIntermissions => [DanSong, AiSong];

    public SceneDefinition SongCover(bool dan, bool aiBattle) => dan ? DanSong : aiBattle ? AiSong : Rainbow;

    public bool CoverShowsDanRank => true;

    /// <summary>An AI battle song's loading screen.</summary>
    public SceneDefinition AiSong => field ??= MovieFolder is not null
        && File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, "lumen/000_default/enso_ai/loading/loading_ai.nulm"))
        ? loading("ai-song", "loading_ai", ours.Rainbow, "enso_ai/loading") : Rainbow;

    private SceneDefinition loading(string id, string name, SceneDefinition ours, string folder = "loading") => MovieFolder is null ? ours
        : new(SceneDefinition.CurrentVersion, new SceneId(id), [new SceneLayerDefinition($"000_default/{folder}/{name}.nulm", name,
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), RainbowTransitionComposition.StaticHostId)]);

    private const float Scale = 1280f / 1920;
}
