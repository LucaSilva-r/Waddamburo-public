using Waddamburo.Game.Dan;
using Waddamburo.Lumen.Lua;

namespace Waddamburo.Skins.Nijiiro.Lua;

public sealed partial class NijiiroLuaScreen
{
    // The movie requests the current course's thresholds as dynamic word-list keys.
    internal static string? DanTarget(DanCourse course, string key, IReadOnlyDictionary<string, string>? words)
    {
        if (key == "requirement_soul_gauge")
            return course.Requirements.Find(e => e.Type == "soul_gauge") is { Red.Length: > 0 } gauge
                ? NijiiroDanPanel.Requirement(words, gauge.Type, gauge.Red[0]) : "";
        if (key.Split('_') is not ["requirement", _, _, var row, var song]
            || !int.TryParse(row, out var index) || index is < 1 or > 3
            || !int.TryParse(song, out var column) || column is < 1 or > 3
            || course.Requirements.Where(e => e.Type != "soul_gauge").ElementAtOrDefault(index - 1) is not { Red.Length: > 0 } exam)
            return null;
        return NijiiroDanPanel.Requirement(words, exam.Type, DanExams.Target(exam.Red, column - 1));
    }

    internal static void InstallDanResult(LuaTable g, DanCourseResult result)
    {
        var course = result.Course;
        var rank = course.Rank is >= 6 and <= 24 ? course.Rank - 5 : Extra;
        g["Cabinet"].Table!["DaniInfo"] = fn("DaniInfo", c => c.Return(table(("is_hiddens", list(false, false, false)))));
        g["g_joinSide_"] = 1;
        g["g_odaiDani_"] = rank;
        g["g_dispDani_"] = false;
        g["g_playerDani_"] = 0;
        g["g_isGaiden_"] = false;
        g["g_arrivalSongCnt_"] = result.SongsPlayed;
        g["g_consistentMaxComboNum_"] = result.Total.MaxCombo;
        g["g_tamashiiGaugeValue_"] = result.Total.GaugePercent;
        g["g_tamashiiGauge_"] = result.Total.GaugePercent / 2;
        var gauge = course.Requirements.Find(e => e.Type == "soul_gauge");
        g["g_gaugeBorderValue_"] = gauge?.Red.FirstOrDefault() ?? 0;
        g["g_gaugeBorder_"] = g["g_gaugeBorderValue_"].Number / 2;
        g["g_gaugeGoodBorder_"] = gauge?.Gold.FirstOrDefault() ?? 0;
        g["g_odaiResult_"] = result.Level;
        foreach (var name in new[] { "getRewardNum", "noticeRewardNum", "optionSpeed", "optionRandomlv", "optionNoteDrawAdjust" })
            g[$"g_{name}_"] = 0;
        g["g_optionReverse_"] = g["g_optionDron_"] = false;
        g["g_daniRank_"] = new LuaTable { MissingIndex = static (_, _) => 0 };

        // Song ends are cumulative. The last song can end early when an exam fails.
        DanProgress end(int i) => i < 0 ? default : i >= result.SongsPlayed - 1 ? result.Total : result.SongEnds.ElementAtOrDefault(i);
        LuaTable rows(Func<int, LuaValue> value) => list(value(0), value(1), value(2));
        DanSongResult song(int i) => result.Songs.ElementAtOrDefault(i);
        g["g_songTitle_"] = rows(i => course.Songs.ElementAtOrDefault(i)?.SongKey ?? "");
        g["g_difficulty_"] = rows(i => song(i).Course);
        g["g_diffRank_"] = rows(i => song(i).Level);
        g["g_goodNum_"] = rows(i => song(i).Counts.Goods);
        g["g_okNum_"] = rows(i => song(i).Counts.Oks);
        g["g_badNum_"] = rows(i => song(i).Counts.Bads);
        g["g_dramrollNum_"] = rows(i => song(i).Counts.Rolls);
        g["g_totalScore_"] = rows(i => end(i).Score - end(i - 1).Score);
        g["g_maxComboNum_"] = rows(i => song(i).MaxCombo);
        g["g_HiScore_"] = list(0, 0, 0);
        g["g_isHidden_"] = list(false, false, false);
        g["g_unreach_"] = rows(i => i >= result.SongsPlayed);

        // Results have a dedicated gauge and three exam rows. Their type IDs differ from selection.
        var exams = course.Requirements.Where(e => e.Type != "soul_gauge").ToArray();
        DanRequirement? exam(int i) => exams.ElementAtOrDefault(i);
        g["g_odaiType_"] = rows(i => exam(i)?.Red.Length > 1 ? 3 : 0);
        g["g_odaiGaugeType_"] = rows(i => exam(i)?.Type is "bads" or "oks" ? 1 : 0);
        g["g_odaiBorder_"] = rows(i => rows(j => exam(i)?.Red.ElementAtOrDefault(j) ?? 0));
        g["g_odaiGoodBorder_"] = rows(i => rows(j => exam(i)?.Gold.ElementAtOrDefault(j) ?? 0));
        g["g_odaiNum_"] = rows(i => rows(j => exam(i) is not { } e ? 0 : e.Red.Length == 1
            ? j == 0 ? DanExams.ValueOf(e.Type, result.Total) : 0 : DanExams.ValueOf(e, end(j), end(j - 1))));
        g["g_odaiClearType_"] = rows(i => exam(i)?.Type switch
        {
            "goods" => 2, "oks" => 3, "bads" => 4, "combo" => 5, "rolls" => 6, "score" => 7, "hits" => 8, _ => 0,
        });
    }
}
