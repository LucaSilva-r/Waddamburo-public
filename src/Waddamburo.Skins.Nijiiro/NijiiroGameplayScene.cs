using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's one-player gameplay scene from its layout table (datatable enso_post: part, movie, place on the 1920x1080
/// stage), scaled onto the engine's 1280x720 one. Each movie plays the engine's role of the same job (the Green names
/// the lanes address); onp_all plays every note role and the bar line.
/// </summary>
public static class NijiiroGameplayScene
{
    internal const float Scale = 1280f / 1920f;

    // enso_post part -> the engine's role. Parts left out have no role yet (onp_replace, skip, part 32's second don_enso...).
    private static readonly Dictionary<int, string[]> Roles = new()
    {
        [1] = ["donbg"],
        [2] = ["bg_dai"],
        [3] = ["bg_nomal"],
        [4] = ["bg_fever"],
        [5] = ["dance"],
        [6] = ["gogo_effect"],
        [7] = ["fever"],
        [8] = ["renda"],
        [9] = ["gage_don_1p_easy", "gage_don_1p_normal", "gage_don_1p_hard"],
        [10] = ["lane"],
        [11] = ["lane_obi"],
        [13] = ["onp_kiseki_don_1p"],
        [14] = ["taiko"],
        [15] = ["don3d"],
        [16] = ["song_info"],
        [17] = ["player_name"],
        [18] = ["lane_hit"],
        [19] = ["lane_hit_effect"],
        [20] = ["course"],
        [21] = ["option"],
        [22] = ["combo_number"],
        [23] = ["score"],
        [24] = ["renda_num"],
        [27] = ["action_fusen_1p"],
        [28] = ["action_kusudama"],
        [31] = ["action_result"],
    };

    /// <summary>
    /// The parts a song may bring (music_attribute's fields) and the enso_rand_part pool a song without them picks from:
    /// enso_post part -> (field, pool). enso_post's own path is each pool's first.
    /// </summary>
    public static IReadOnlyDictionary<int, (string Field, int Pool)> SongParts { get; } = new Dictionary<int, (string, int)>
    {
        [1] = ("donBg1p", 0),
        [2] = ("dancerDai", 2),
        [3] = ("danceNormalBg", 4),
        [4] = ("danceFeverBg", 5),
        [5] = ("dancer", 3),
        [7] = ("fever", 7),
        [8] = ("rendaEffect", 6),
    };

    /// <summary>
    /// The song's parts over enso_post's: its own set (one of its two at random when it has two), else each part picked
    /// at random from its pool. A part whose movie the install lacks (<paramref name="exists"/> false) keeps enso_post's.
    /// </summary>
    // ponytail: the two sets picked at random (ensoPartsID1/2 unread); confirm the exe's rule if a song's sets differ visibly.
    public static Dictionary<int, (string Path, float X, float Y)> ForSong(IReadOnlyDictionary<int, (string Path, float X, float Y)> parts,
        IReadOnlyDictionary<string, string>[]? song, IReadOnlyDictionary<int, string[]> pools, Random random, Func<string, bool>? exists = null)
    {
        var result = parts.ToDictionary(static pair => pair.Key, static pair => pair.Value);
        var set = song is { Length: > 0 } ? song[random.Next(song.Length)] : null;
        foreach (var (part, (field, pool)) in SongParts)
        {
            if (!result.TryGetValue(part, out var at))
                continue;
            var path = set is not null ? set.GetValueOrDefault(field)
                : pools.TryGetValue(pool, out var choices) && choices.Length > 0 ? choices[random.Next(choices.Length)] : null;
            if (path is not null && exists?.Invoke(path) != false)
                result[part] = at with { Path = path };
        }
        return result;
    }

    private static readonly string[] NoteRoles = ["onp_don", "onp_katsu", "onp_don_dai", "onp_katsu_dai", "onp_renda", "onp_renda_dai",
        "onp_fusen", "onp_kusudama", "lane_syousetsu"];

    private const string Notes = "000_default/enso_normal/enso/onpu/onp_all.nulm";

    /// <param name="id">The scene.</param>
    /// <param name="parts">enso_post's one-player rows: part -> (its lumen path, x, y).</param>
    public static SceneDefinition Create(SceneId id, IReadOnlyDictionary<int, (string Path, float X, float Y)> parts)
    {
        var layers = new List<SceneLayerDefinition>();
        foreach (var (part, roles) in Roles.OrderBy(static pair => pair.Key))
            if (parts.TryGetValue(part, out var at))
                foreach (var role in roles)
                    layers.Add(layer(movie(at.Path), role, at.X, at.Y));
        layers.AddRange(NoteRoles.Select(static role => layer(Notes, role, 0, 0)));
        return new(SceneDefinition.CurrentVersion, id, layers);
    }

    // "lumen/000_default/.../lane.nulstb" -> "000_default/.../lane.nulm" (under the lumen folder).
    private static string movie(string path)
    {
        var relative = path.Replace('\\', '/');
        if (relative.StartsWith("lumen/", StringComparison.OrdinalIgnoreCase))
            relative = relative["lumen/".Length..];
        return Path.ChangeExtension(relative, ".nulm");
    }

    private static SceneLayerDefinition layer(string archive, string role, float x, float y) =>
        new(archive, role, new LumenMatrix(Scale, 0, 0, Scale, x * Scale, y * Scale), GameplaySceneComposition.StaticHostId);
}
