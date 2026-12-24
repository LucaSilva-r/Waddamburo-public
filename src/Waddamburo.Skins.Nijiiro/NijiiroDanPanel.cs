using System.Globalization;
using Waddamburo.Game.Dan;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>The course runner owns pass/fail and the counts. Green's exams apply to the entire course.</summary>
internal sealed class NijiiroDanPanel(LumenPlayer detail, LumenPlayer? rank, LumenPlayer gauge, LumenPlayer? between,
    IReadOnlyDictionary<string, string>? words)
{
    private string _title = "", _subtitle = "";

    public void ShowSong()
    {
        if (between is null) return;
        between.TryGotoLabel("main", "start", play: true);
        between.SetInstanceText("main/next_song_name/text_kanban_title_song", _title);
        between.SetInstanceText("main/next_song_name/text_song_title_sub", _subtitle);
    }

    private readonly record struct Count(string Type, int Value, int Target, int Gold, bool Possible);

    private sealed class Exam
    {
        public Count Now = new("", 0, 0, 0, true);
        public Count? Ended; // the last song's, for a rule counted song by song: it moves to its small bar
        public bool PerSong;
        public bool Dirty;
    }

    private readonly Exam[] _exams = [new(), new(), new()];
    private readonly Dictionary<string, string> _labels = [];
    private int _song = 1;

    public void State(string name, LumenHostValue value)
    {
        if (name == "song.title") _title = value.AsString();
        if (name == "song.subtitle") _subtitle = value.Kind == LumenHostValueKind.Text ? value.AsString() : "";
        if (name == "dan.rank")
        {
            var level = (int)value.AsNumber();
            // The installed rank movie starts at fifth kyu. Earlier Green ranks have no equivalent crest.
            rank?.TryGotoLabel("main/dani_mc", level switch
            {
                >= 6 and <= 10 => $"{11 - level}kyuu",
                >= 11 and <= 24 => $"{level - 10}dan",
                DanRanks.Challenge => "gaiden",
                _ => "none",
            }, play: false);
        }
        if (name == "dan.exam.count") _count = (int)value.AsNumber();
        if (name == "dan.gauge" && value.Kind == LumenHostValueKind.Number)
        {
            var target = (int)value.AsNumber();
            gauge.TryGotoLabel("gauge_mc", $"border_{(target + 1) / 2}", play: false);
            gauge.SetInstanceText("gauge_mc/gauge_border/tx_tamashii/tx_tamashii", words?.GetValueOrDefault("clear_theme_soul_gauge") ?? "Soul Gauge");
            gauge.SetInstanceText("gauge_mc/gauge_border/tx_border", Requirement(words, "soul_gauge", target));
        }
        if (name == "dan.song" && (int)value.AsNumber() is var song && song != _song)
        {
            _song = song;
            foreach (var exam in _exams.Where(static exam => exam.PerSong))
                exam.Ended = exam.Now;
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

    private int _count;

    public void Item(string name, int index, LumenHostValue value)
    {
        if ((uint)index >= _exams.Length) return;
        var exam = _exams[index];
        switch (name)
        {
            case "dan.exam.type": exam.Now = exam.Now with { Type = value.AsString() }; break;
            case "dan.exam.target": exam.Now = exam.Now with { Target = (int)value.AsNumber() }; break;
            case "dan.exam.gold": exam.Now = exam.Now with { Gold = (int)value.AsNumber() }; break;
            case "dan.exam.value": exam.Now = exam.Now with { Value = (int)value.AsNumber() }; break;
            case "dan.exam.possible": exam.Now = exam.Now with { Possible = value.AsBoolean() }; break;
            case "dan.exam.perSong": exam.PerSong = value.AsBoolean(); break;
            default: return;
        }
        exam.Dirty = true;
    }

    public void Update()
    {
        var rows = 0;
        foreach (var exam in _exams.Take(_count))
        {
            // The gauge has its own bar (dan.gauge).
            if (exam.Now.Type == "soul_gauge") continue;
            var row = $"main/gage{++rows}";
            go(row, exam.PerSong ? "01" : "all", play: false);
            var main = row + (exam.PerSong ? "/score_01_mc" : "/score_all_mc");
            if (exam.PerSong && _song == 1) go(main, "1st", play: false);
            if (exam.Ended is { } ended)
            {
                exam.Ended = null;
                draw($"{main}/score_gauge_s{_song - 1}_mc", ended);
                go(main, _song == 2 ? "1st_end" : "2nd_end", play: true);
            }
            // The big bar fades out, its new song's in from these frames (2nd_start, 3rd_start).
            if (exam.PerSong && _song > 1 && detail.InstanceFrame(main) is { } at && at.Frame < (_song == 2 ? 75 : 160)) continue;
            if (!exam.Dirty || exam.Now.Type.Length == 0) continue;
            exam.Dirty = false;
            var key = exam.Now.Type switch
            {
                "goods" => "ryo", "oks" => "ka", "bads" => "fuka", "hits" => "total_hit", "rolls" => "renda",
                _ => exam.Now.Type,
            };
            detail.SetInstanceText(row + "/txt_theme_name/tx_detail_label", words?.GetValueOrDefault("clear_theme_" + key) ?? exam.Now.Type);
            detail.SetInstanceText(main + "/score_border_tx/tx_border", Requirement(words, exam.Now.Type, exam.Now.Target));
            draw(main, exam.Now);
        }
        for (var row = rows + 1; row <= _exams.Length; row++)
            go($"main/gage{row}", "none", play: false);
    }

    private void draw(string root, Count exam)
    {
        // "Less than": bar and number are what is left of it, as on the game's results.
        var under = exam.Type is "bads" or "oks";
        var shown = Math.Clamp(under ? exam.Target - exam.Value : exam.Value, 0, 9_999_999);
        var percent = exam.Target <= 0 ? 100 : (int)Math.Min(shown * 100L / exam.Target, 100); // a song can ask for 0
        // The colours of dani_result's script; up_95 is this movie's own, taken as "nearly".
        // ponytail: its max_soon and fail_soon warnings are not shown, nobody knows when they start.
        var state = !exam.Possible ? "fail" : percent == 0 ? "empty"
            : under ? percent < 30 ? "down_80" : exam.Gold == 0 || exam.Value < exam.Gold ? "down_100" : "up_80"
            : exam.Gold > 0 && exam.Value >= exam.Gold ? "max"
            : percent switch { 100 => "up_100", >= 80 => "up_95", >= 50 => "up_80", _ => "up_50" };
        var (bar, number) = (root + "/score_gauge_bar_mc", root + "/score_gauge_num_mc");
        go(bar, state, play: true);
        go(number, state, play: true);
        var direction = under ? "down" : "up";
        go(bar + "/score_gauge_bar_type_mc", "type_" + direction, play: false);
        go($"{bar}/score_gauge_bar_type_mc/score_gauge_bar_{direction}_mc", $"gauge_{percent}", play: false);
        // From the bar's left end, which is the seventh digit's place.
        var digits = shown.ToString(CultureInfo.InvariantCulture);
        foreach (var layer in new[] { "back", "front", "add" })
            for (var place = 0; place < 7; place++)
            {
                var used = place < digits.Length; // a digit jumps as it changes; "none" would run on into 0
                go($"{number}/score_{layer}_mc/digit{7 - place}", used ? $"num{digits[place]}" : "none", play: used);
            }
        detail.SetInstanceText(number + "/score_m_gauge_tx_fail/tx_fail", words?.GetValueOrDefault("dani_norma_fail") ?? "Failed");
    }

    // A label already shown is left alone: its animation has run.
    private void go(string path, string label, bool play)
    {
        if (_labels.GetValueOrDefault(path) == label) return;
        _labels[path] = label;
        detail.TryGotoLabel(path, label, play);
    }
}
