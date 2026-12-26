using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Nijiiro's frontend's screens: Waddamburo's, except that boot, entry, Song Select and results load no movie of ours.
/// Nijiiro's Lua scenes draw those themselves (<see cref="NijiiroSceneFlow"/>); the shell keeps an empty scene under them.
/// </summary>
internal sealed class NijiiroScreens : IScreenCompositions
{
    public static NijiiroScreens Instance { get; } = new();

    private static readonly WaddamburoScreens ours = WaddamburoScreens.Instance;

    private static bool scripted(SceneId id) => id == FlowScenes.Boot || id == FlowScenes.Entry || id == FlowScenes.SongSelect || id == FlowScenes.DaniSelect;

    private static SceneDefinition empty(SceneId id) => new(SceneDefinition.CurrentVersion, id, []);

    public IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults) =>
        [.. ours.Initial(gameplayAndResults).Select(scene => scene.Id == FlowScenes.SongSelect ? SongSelect([])
            : scripted(scene.Id) ? empty(scene.Id) : scene), empty(FlowScenes.AiStory), empty(FlowScenes.AiTutorial)];

    public SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false) => !OwnSongSelect
        ? empty(FlowScenes.SongSelect)
        : new(SceneDefinition.CurrentVersion, FlowScenes.SongSelect, [new SceneLayerDefinition(
            aiBattle ? NijiiroSongSelectRewrite.AiMovie : NijiiroSongSelectRewrite.Movie, "song-select",
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), "song-select")]);

    /// <summary>Song Select runs our script, not the game's Lua.</summary>
    public static bool OwnSongSelect => NijiiroSongSelectRewrite.Script is not null;

    /// <summary>The entry runs our script too.</summary>
    public static bool OwnEntry => NijiiroEntryRewrite.Script is not null;

    /// <summary>The entry on our script (the shell puts it in the catalog once it knows there is one).</summary>
    public static SceneDefinition Entry => new(SceneDefinition.CurrentVersion, FlowScenes.Entry, [new SceneLayerDefinition(
        NijiiroEntryRewrite.Movie, "entry", new LumenMatrix(Scale, 0, 0, Scale, 0, 0), "player-entry")]);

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

    /// <summary>The results' way out (loading_kuro_result, a slower black).</summary>
    public SceneDefinition ResultFade => field ??= loading("result-fade", "loading_kuro_result", ours.Fade);

    public SceneDefinition DanShutter => field ??= loading("dan-shutter", "loading_kuro", ours.DanShutter);

    public SceneDefinition DanSong => field ??= MovieFolder is not null
        && File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, "lumen/000_default/enso_dani/loading_dani/loading_dani_song.nulm"))
        ? loading("dan-song", "loading_dani_song", ours.Rainbow, "enso_dani/loading_dani") : Fade;

    /// <summary>An AI battle song's loading screen.</summary>
    public SceneDefinition AiSong => field ??= MovieFolder is not null
        && File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, "lumen/000_default/enso_ai/loading/loading_ai.nulm"))
        ? loading("ai-song", "loading_ai", ours.Rainbow, "enso_ai/loading") : Rainbow;

    private SceneDefinition loading(string id, string name, SceneDefinition ours, string folder = "loading") => MovieFolder is null ? ours
        : new(SceneDefinition.CurrentVersion, new SceneId(id), [new SceneLayerDefinition($"000_default/{folder}/{name}.nulm", name,
            new LumenMatrix(Scale, 0, 0, Scale, 0, 0), RainbowTransitionComposition.StaticHostId)]);

    private const float Scale = 1280f / 1920;
}
