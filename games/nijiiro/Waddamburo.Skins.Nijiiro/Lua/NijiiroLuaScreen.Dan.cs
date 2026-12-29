using System.Globalization;
using Waddamburo.Game.Dan;
using Waddamburo.Skins.Nijiiro.Interpreter;

namespace Waddamburo.Skins.Nijiiro.Lua;

public sealed partial class NijiiroLuaScreen
{
    internal static void InstallDan(LuaTable globals, LuaTable records, IReadOnlyList<DanCourseStatus> courses,
        NijiiroCatalogData catalog, IReadOnlyDictionary<string, int>? medals)
    {
        var cabinet = globals["Cabinet"].Table!;
        globals["SpeedTypes"] = enumeration("kNormal");
        globals["NormaType"] = enumeration("kNone", "kGoodNum", "kOkNum", "kBadNum", "kScore", "kDramrollNum", "kHitNum", "kMaxComboNum");
        globals["daniGaidenOdaiId_entry"] = -1;
        globals["DaniNum"] = cabinet["DaniNum"] = courses.Count;
        var ranks = new LuaTable { MissingIndex = static (_, _) => 0 };
        records["normal_rank"] = ranks;
        records["gaiden_rank"] = new LuaTable { MissingIndex = static (_, _) => 0 };
        records["normal_score"] = records["gaiden_score"] = new LuaTable
        {
            MissingIndex = static (_, _) => table(("total_gauge", 0), ("arrival_song_cnt", 0)),
        };
        var boards = new LuaTable();
        var songs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in catalog.Songs) songs.TryAdd(song.Id, song.UniqueId);
        for (var index = 1; index <= courses.Count; index++)
        {
            var status = courses[index - 1];
            var course = status.Course;
            ranks[index] = medals?.GetValueOrDefault(course.Hash) ?? 0;
            var tracks = new LuaTable();
            for (var i = 0; i < status.Songs.Count; i++)
            {
                var song = status.Songs[i].Song;
                tracks[i + 1] = table(("uid", songs.GetValueOrDefault(song.SongKey, -1)), ("course", song.Course + 1)) /* EnsoLevelType + 1 */;
            }
            var borders = new LuaTable();
            for (var i = 0; i < 4; i++)
            {
                var exam = course.Requirements.ElementAtOrDefault(i);
                var type = exam?.Type switch
                {
                    "goods" => 1, "oks" => 2, "bads" => 3, "score" => 4, "rolls" => 5, "hits" => 6, "combo" => 7, _ => 0,
                };
                borders[i + 1] = table(("cond_type", type), ("is_gothrough", exam?.Red.Length == 1));
            }
            boards[index] = table(("title", status.Playable ? course.Name : $"{course.Name} ×"),
                ("songs", tracks), ("is_hiddens", list(false, false, false)), ("borders", borders));
        }
        cabinet["DaniInfo"] = fn("DaniInfo", c => c.Return(boards[c.Int(0)]));
        // The script builds a placeholder even when no QR challenge was scanned.
        cabinet["GaidenDaniInfo"] = fn("GaidenDaniInfo", c => c.Return(boards[1]));
    }

    // The movie has fixed rank artwork from fifth kyu to Tatsujin. Green's earlier
    // ranks and challenges share the final (extra course) board.
    private const int Extra = 20;
    private readonly IReadOnlyList<DanCourseStatus>? _courses;
    private int _extraIndex = Extra;
    private LuaTable? _picker;
    private int _displayedDan;

    public static DanCourseStatus[] DanBoards(IEnumerable<DanCourseStatus> courses) =>
        [.. courses.Where(c => c.Songs.Count == 3).OrderBy(c => c.Course.Rank is >= 6 and <= 24 ? c.Course.Rank : int.MaxValue)];

    public bool BrowsingDan => _picker?["is_inputEnable"].IsTruthy == true
        && _picker["State_"].Table?["state_"].String == "Main";

    public int SelectedDan => _picker?["currentDaniIndex"].Number == Extra ? _extraIndex : (int)_lua.Globals["daniId"].Number;

    private void updateDan()
    {
        var g = _lua.Globals;
        if (g["daniselectdani_"].Table is not { } picker || g["daniData"].Table is not { } data
            || picker["tbl_Is_applyDaniKanban"].Table is not { } enabled || data.Length == 0 || !picker["is_inputEnable"].IsTruthy || SelectedDan < 1) return;
        if (_picker != picker)
        {
            _picker = picker;
            for (var index = Extra; index <= data.Length; index++)
                if (data[index].Table is { } challenge)
                {
                    challenge["panel_genre_id"] = "gaiden";
                    challenge["dani_level"] = Extra;
                }
            // Keep the script's cursor, slide and confirmation states. At the extra
            // board, advance through the additional courses before wrapping.
            foreach (var direction in new[] { -1, 1 })
            {
                var key = direction < 0 ? "LeftSearchNextEnableDani" : "RightSearchNextEnableDani";
                var search = picker[key];
                picker[key] = fn(key, c =>
                {
                    if (c.Int(1) == Extra && _extraIndex + direction >= Extra && _extraIndex + direction <= _courses!.Count)
                    {
                        _extraIndex += direction;
                        picker["currentDaniIndex"] = Extra;
                        return;
                    }
                    foreach (var result in c.State.Call(search, c.Args))
                        c.Return(result);
                    if (picker["currentDaniIndex"].Number == Extra) _extraIndex = direction < 0 ? _courses!.Count : Extra;
                });
            }
            var panel = picker["GetPanelData"];
            picker["GetPanelData"] = fn("GetPanelData", c =>
            {
                if (c.Int(1) == Extra) c.Return(data[_extraIndex]);
                else foreach (var result in c.State.Call(panel, c.Args)) c.Return(result);
            });
        }
        for (var slot = 1; slot <= Extra; slot++) enabled[slot] = slot <= _courses!.Count;
        picker["is_openGaiden"] = _courses!.Count >= Extra;
        if (_courses.ElementAtOrDefault(SelectedDan - 1) is not { } course) return;
        if (_displayedDan == SelectedDan) return;
        _displayedDan = SelectedDan;
        var movie = _movies[0];
        for (var slot = 1; slot <= Extra; slot++)
            movie.TryGotoLabel($"main/board_all/normal/board_{slot}",
                _courses.ElementAtOrDefault((slot == Extra ? _extraIndex : slot) - 1) is { Playable: true } ? "init" : "lock", false);
        foreach (var panel in new[] { 1, 2 })
        {
            var root = $"main/board_detail_{panel}/normal";
            void label(string path, string field, string text) => movie.SetInstanceText($"{root}/{path}/{field}/{field}", text);
            for (var song = 0; song < course.Songs.Count; song++)
            {
                var track = course.Songs[song];
                var title = _catalog.Wordlist.GetValueOrDefault("song_" + track.Song.SongKey) ?? track.Song.Title ?? track.Song.SongKey;
                label($"set_song_{song + 1}", "txt_song_name", track.State == DanSongState.Playable ? title : $"× {title}");
            }
            var row = 0;
            foreach (var exam in course.Course.Requirements)
            {
                if (exam.Type == "soul_gauge")
                {
                    label("set_gauge", "txt_num_border_gauge", Requirement(_catalog.Wordlist, exam.Type, exam.Red[0]));
                    continue;
                }
                row++;
                for (var i = 0; i < exam.Red.Length; i++)
                    label($"set_score_{row}/set_theme_{i + 1}", "txt_need_score",
                        Requirement(_catalog.Wordlist, exam.Type, exam.Red[i]));
            }
            if (SelectedDan >= Extra)
                movie.SetInstanceText($"main/task_name_{panel}/txt_task_name/txt_clear_label", course.Course.Name);
        }
    }

    /// <summary>A requirement as the game words it: "34 or more", "Less than 8", "100% or higher".</summary>
    internal static string Requirement(IReadOnlyDictionary<string, string>? words, string type, long target)
    {
        var (key, fallback) = type switch
        {
            "soul_gauge" => ("requirement_soul_gauge_pre", "%s%% or higher"),
            "bads" or "oks" => ("requirement_less_than_pre", "Less than %s"),
            _ => ("requirement_or_higher_pre", "%s or more"),
        };
        var format = words?.GetValueOrDefault(key) is { Length: > 0 } word ? word : fallback;
        return format.Replace("%s", target.ToString(CultureInfo.InvariantCulture)).Replace("%%", "%");
    }
}
