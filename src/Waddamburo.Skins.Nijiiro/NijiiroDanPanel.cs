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

    private sealed class Exam
    {
        public string Type = "";
        public int Value, Target, Gold;
        public bool Possible = true;
        public bool Dirty;
    }

    private readonly Exam[] _exams = [new(), new(), new()];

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
    }

    private int _count;
    private int _visibleRows = -1;

    public void Item(string name, int index, LumenHostValue value)
    {
        if ((uint)index >= _exams.Length) return;
        var exam = _exams[index];
        switch (name)
        {
            case "dan.exam.type": exam.Type = value.AsString(); break;
            case "dan.exam.target": exam.Target = (int)value.AsNumber(); break;
            case "dan.exam.gold": exam.Gold = (int)value.AsNumber(); break;
            case "dan.exam.value": exam.Value = (int)value.AsNumber(); break;
            case "dan.exam.possible": exam.Possible = value.AsBoolean(); break;
            default: return;
        }
        exam.Dirty = true;
    }

    public void Update()
    {
        var rows = 0;
        for (var index = 0; index < Math.Min(_count, _exams.Length); index++)
        {
            var exam = _exams[index];
            if (exam.Type == "soul_gauge")
            {
                if (exam.Dirty && exam.Target > 0)
                {
                    gauge.TryGotoLabel("gauge_mc", $"border_{(exam.Target + 1) / 2}", play: false);
                    gauge.SetInstanceText("gauge_mc/gauge_border/tx_tamashii/tx_tamashii",
                        words?.GetValueOrDefault("clear_theme_soul_gauge") ?? "Soul Gauge");
                    gauge.SetInstanceText("gauge_mc/gauge_border/tx_border", $"≥ {exam.Target}%");
                    exam.Dirty = false;
                }
                continue;
            }
            var row = $"main/gage{++rows}";
            if (!exam.Dirty || exam.Target <= 0) continue;
            exam.Dirty = false;
            var key = exam.Type switch
            {
                "goods" => "ryo", "oks" => "ka", "bads" => "fuka", "hits" => "total_hit", "rolls" => "renda",
                _ => exam.Type,
            };
            detail.SetInstanceText(row + "/txt_theme_name/tx_detail_label", words?.GetValueOrDefault("clear_theme_" + key) ?? exam.Type);
            var under = exam.Type is "bads" or "oks";
            var score = row + "/score_all_mc/";
            var target = under ? $"< {exam.Target}" : $"≥ {exam.Target}";
            if (exam.Gold > 0 && exam.Gold != exam.Target)
                target += $" / {exam.Gold}";
            detail.SetInstanceText(score + "score_border_tx/tx_border", target);
            var percent = Math.Clamp((int)(exam.Value * 100L / exam.Target), 0, 100);
            var state = !exam.Possible ? "fail" : under ? "down_80"
                : percent >= 100 ? "max" : percent >= 95 ? "up_100" : percent >= 80 ? "up_95" : percent >= 50 ? "up_80" : "up_50";
            var bar = score + "score_gauge_bar_mc";
            var number = score + "score_gauge_num_mc";
            detail.TryGotoLabel(bar, state, play: false);
            detail.TryGotoLabel(number, state, play: false);
            var kind = bar + "/score_gauge_bar_type_mc";
            var direction = under ? "down" : "up";
            detail.TryGotoLabel(kind, "type_" + direction, play: false);
            detail.TryGotoLabel($"{kind}/score_gauge_bar_{direction}_mc", $"gauge_{(under ? 100 - percent : percent)}", play: false);
            var digits = 1;
            var remaining = exam.Value;
            for (var digit = 1; digit <= 7; digit++, remaining /= 10)
            {
                if (remaining > 0) digits = digit;
                var label = digit > 1 && remaining == 0 ? "none" : $"num{remaining % 10}";
                detail.TryGotoLabel($"{number}/score_front_mc/digit{digit}", label, play: false);
                detail.TryGotoLabel($"{number}/score_back_mc/digit{digit}", label, play: false);
            }
            centerDigits(number + "/score_front_mc", digits);
            centerDigits(number + "/score_back_mc", digits);
            detail.SetInstanceText(number + "/score_m_gauge_tx_fail/tx_fail", words?.GetValueOrDefault("dani_norma_fail") ?? "Failed");
        }
        if (_visibleRows == rows) return;
        _visibleRows = rows;
        for (var i = 0; i < _exams.Length; i++)
            detail.TryGotoLabel($"main/gage{i + 1}", i < rows ? "all" : "none", play: false);
    }

    // Centre only the occupied digit slots around the number clip's origin, using the movie's own spacing.
    private void centerDigits(string group, int digits)
    {
        if (detail.TryGetInstanceTransform(group, out var parent) && parent.M11 != 0
            && detail.TryGetInstanceTransform(group + "/digit1", out var ones)
            && detail.TryGetInstanceTransform($"{group}/digit{digits}", out var leading))
            detail.SetInstanceTransform(group, (parent.X - (ones.X + leading.X) / 2) / parent.M11, 0, scale: false);
    }
}
