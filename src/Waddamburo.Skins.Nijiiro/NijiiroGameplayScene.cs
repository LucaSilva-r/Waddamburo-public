using Layout = System.Collections.Generic.IReadOnlyDictionary<int, (string Path, float X, float Y)>;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's gameplay scene from its layout table (datatable enso_post: part, movie, place on the 1920x1080
/// stage), scaled onto the engine's 1280x720 one. Each movie plays the engine's role of the same job (the Green names
/// the lanes address); onp_all plays every note role and the bar line.
/// </summary>
public static class NijiiroGameplayScene
{
    internal const float Scale = 1280f / 1920f;

    private const string Panel = "ai_hit_effect";

    // enso_post part -> the engine's role. Parts left out have no role yet (onp_replace, part 32's second don_enso...).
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
        [26] = ["don_fukidashi"],
        [27] = ["action_fusen_1p"],
        [28] = ["action_kusudama"],
        [29] = ["papamama"],
        [30] = ["skip"],
        [31] = ["action_result"],
        [33] = ["donbg"],
        [34] = ["bg_nomal"],
        [35] = ["dan_rank"],
        [36] = ["dani_enso"],
        [37] = ["gage_don_1p_dani"],
        [38] = ["between"],
        // AI battle's: the panel where the Dons push each other, and what is shared by both lanes.
        [39] = [Panel],
        [40] = ["section_win_icon"],
        [41] = ["time"],
        [42] = ["battle_result"],
        [43] = ["score_board"],
        [44] = ["onp_kiseki_don_1p"],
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
    /// at random from its pool. A part whose movie the install lacks (<paramref name="exists"/> false) keeps enso_post's,
    /// but a song's own dancers' floor is left out: GUMI's songs name one that is not there, and the game shows none.
    /// </summary>
    // ponytail: the two sets picked at random (ensoPartsID1/2 unread); confirm the exe's rule if a song's sets differ visibly.
    public static (Layout First, Layout? Second) ForSong(Layout parts, Layout? second,
        IReadOnlyDictionary<string, string>[]? song, IReadOnlyDictionary<int, string[]> pools, Random random, Func<string, bool>? exists = null)
    {
        var first = new Dictionary<int, (string Path, float X, float Y)>(parts);
        var lower = second is null ? null : new Dictionary<int, (string Path, float X, float Y)>(second);
        var set = song is { Length: > 0 } ? song[random.Next(song.Length)] : null;
        foreach (var (part, (field, pool)) in SongParts)
        {
            if (!first.TryGetValue(part, out var at))
                continue;
            var choices = pools.GetValueOrDefault(pool);
            var index = set is null && choices is { Length: > 0 } ? random.Next(choices.Length) : -1;
            var path = index >= 0 ? choices![index] : set?.GetValueOrDefault(field);
            if (path is not null && exists?.Invoke(path) != false)
                first[part] = at with { Path = path };
            else if (part == 2 && index < 0 && path is not null)
                first.Remove(part);

            if (lower is null || !lower.TryGetValue(part, out var other)) continue;
            // Keep the same song set and roll effect. The two background pools pair by index.
            if (part == 1)
                path = index >= 0 ? pools.GetValueOrDefault(1)?.ElementAtOrDefault(index) : set?.GetValueOrDefault("donBg2p");
            if (path is not null && exists?.Invoke(path) != false)
                lower[part] = other with { Path = path };
        }
        return (first, lower);
    }

    // onp_do, onp_ko and onp_ka: the small notes with the short words of a run (TaikoNoteText).
    private static readonly string[] NoteRoles = ["onp_don", "onp_do", "onp_ko", "onp_katsu", "onp_ka", "onp_don_dai", "onp_katsu_dai", "onp_renda", "onp_renda_dai",
        "onp_fusen", "onp_kusudama", "lane_syousetsu"];

    private const string Notes = "000_default/enso_normal/enso/onpu/onp_all.nulm";

    /// <param name="id">The scene.</param>
    /// <param name="parts">enso_post's selected rows: part -> (its lumen path, x, y).</param>
    /// <param name="second">The second drum's own layout rows, absent in solo play.</param>
    public static SceneDefinition Create(SceneId id, Layout parts, Layout? second = null)
    {
        var layers = new List<SceneLayerDefinition>();
        addLane(parts, GameplaySceneComposition.StaticHostId);
        if (second is not null) addLane(second, GameplaySceneComposition.PlayerTwoHostId);
        return new(SceneDefinition.CurrentVersion, id, layers);

        void addLane(Layout layout, string host)
        {
            // The table places the dojo background before its lane despite its higher part ID.
            // AI battle's panel is its whole backdrop: under everything, though the table has it last.
            // The stage (3, 4) goes under Don-chan's strip: themed ones (Miku, Touhou, IA) come down through it at the clear,
            // a glitch of the real game (its table has the strip first) that we leave out on purpose.
            // The kusudama (28) covers the song's title (seen on the cabinet; the table has the title after it).
            foreach (var (part, at) in layout.OrderBy(static row => row.Key switch { 39 => 0, 3 or 4 => 1, 28 => 3, _ => 2 }))
            {
                if (!Roles.TryGetValue(part, out var roles)) continue;
                foreach (var role in roles)
                {
                    if (host == GameplaySceneComposition.PlayerTwoHostId && (role == Panel || GameplaySceneComposition.SharedRoles.Contains(role))) continue;
                    layers.Add(layer(movie(at.Path), role, at.X, at.Y, host));
                }
            }
            foreach (var role in NoteRoles) layers.Add(layer(Notes, role, 0, 0, host));
        }
    }

    // "lumen/000_default/.../lane.nulstb" -> "000_default/.../lane.nulm" (under the lumen folder).
    private static string movie(string path)
    {
        var relative = path.Replace('\\', '/');
        if (relative.StartsWith("lumen/", StringComparison.OrdinalIgnoreCase))
            relative = relative["lumen/".Length..];
        return Path.ChangeExtension(relative, ".nulm");
    }

    private static SceneLayerDefinition layer(string archive, string role, float x, float y, string host) =>
        new(archive, role, new LumenMatrix(Scale, 0, 0, Scale, x * Scale, y * Scale), host);
}
