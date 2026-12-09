using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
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

    private static bool scripted(SceneId id) => id == FlowScenes.Boot || id == FlowScenes.Entry || id == FlowScenes.SongSelect
        || id == FlowScenes.Result;

    private static SceneDefinition empty(SceneId id) => new(SceneDefinition.CurrentVersion, id, []);

    public IReadOnlyList<SceneDefinition> Initial(IReadOnlyList<SceneDefinition> gameplayAndResults) =>
        [.. ours.Initial(gameplayAndResults).Select(static scene => scripted(scene.Id) ? empty(scene.Id) : scene)];

    public SceneDefinition SongSelect(IReadOnlyList<int> sides, bool waiwai = false, bool aiBattle = false) => empty(FlowScenes.SongSelect);

    public SceneDefinition DaniSelect(int side) => ours.DaniSelect(side);

    public SceneDefinition Gameplay(SceneId id, Random random, Formats.Layout.EnsoLayout layout, GameplaySceneComposition.ThemedSkin? theme = null,
        int side = 0, bool twoPlayers = false, bool dojo = false)
    {
        Video = null;
        // ponytail: one player only; two players, dojo and a missing layout table play Waddamburo's gameplay.
        if (Parts is not { Count: > 0 } parts || twoPlayers || dojo)
            return ours.Gameplay(id, random, layout, theme, side, twoPlayers, dojo);
        var chosen = NijiiroGameplayScene.ForSong(parts, Song is { } song ? SongParts.GetValueOrDefault(song) : null,
            RandomParts, random, exists: path => MovieFolder is null
                || File.Exists(Path.Combine(Path.GetDirectoryName(MovieFolder)!, Path.ChangeExtension(path.Replace('\\', '/'), ".nulm"))));
        // A collaboration's backdrop shows its video (movie/000000NN.wmv, NN its folder's number "lumen/0NN_name/...") in a
        // host-drawn slot.
        if (MovieFolder is not null && chosen.TryGetValue(3, out var backdrop)
            && backdrop.Path.Split('/') is [_, var folder, ..] && int.TryParse(folder.Split('_')[0], out var number) && number > 0
            && Path.Combine(MovieFolder, $"{number:D8}.wmv") is var movie && File.Exists(movie))
            Video = movie;
        return NijiiroGameplayScene.Create(id, chosen);
    }

    /// <summary>Data/x64/movie: collaborations' background videos.</summary>
    public string? MovieFolder { get; set; }

    /// <summary>The gameplay scene's background video (its backdrops draw it in their _level0 slot); null: none.</summary>
    public string? Video { get; private set; }

    /// <summary>enso_post's one-player rows (part -> lumen path, x, y); null: Waddamburo's gameplay.</summary>
    public IReadOnlyDictionary<int, (string Path, float X, float Y)>? Parts { get; set; }

    /// <summary>Songs' own enso parts (music_attribute), by song id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>[]> SongParts { get; set; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>[]>();

    /// <summary>enso_rand_part's pools.</summary>
    public IReadOnlyDictionary<int, string[]> RandomParts { get; set; } = new Dictionary<int, string[]>();

    /// <summary>The Nijiiro song about to be played (its id); null: another library's (random parts).</summary>
    public string? Song { get; set; }

    public SceneDefinition Results => empty(FlowScenes.Result);

    public SceneDefinition DaniResults => ours.DaniResults;

    public SceneDefinition Rainbow => ours.Rainbow;

    public SceneDefinition Shutter => ours.Shutter;

    public SceneDefinition Fade => ours.Fade;

    public SceneDefinition DanCover => ours.DanCover;

    public SceneDefinition DanExitCover => ours.DanExitCover;

    public SceneDefinition DanShutter => ours.DanShutter;
}
