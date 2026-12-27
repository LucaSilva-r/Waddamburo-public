using ImGuiNET;

namespace Waddamburo.Editor;

// "Chart Properties": the file's headers and the open difficulty's.
public sealed partial class ChartEditorSession
{
    private static readonly string[] Courses = ["Easy", "Normal", "Hard", "Oni", "Edit"], CourseNames = ["Easy", "Normal", "Hard", "Oni", "Oni-Ura"];
    private static readonly (string Suffix, string Name)[] Languages = [("JA", "Japanese"), ("EN", "English"), ("CN", "Chinese (Simplified)"), ("TW", "Chinese (Traditional)"), ("KO", "Korean")];
    private static readonly HashSet<string> OwnHeaders = new(["TITLE", "SUBTITLE", "MAKER", "WAVE", "PREIMAGE", "BGMOVIE", "MOVIEOFFSET", "SONGVOL", "SEVOL", "OFFSET", "DEMOSTART", "BPM",
        "COURSE", "LEVEL", "STYLE", "BALLOON", "BALLOONNOR", "BALLOONEXP", "BALLOONMAS", .. Languages.SelectMany(static language => (string[])["TITLE" + language.Suffix, "SUBTITLE" + language.Suffix]),
        .. Enumerable.Range(0, 7).Select(static index => $"NOTESDESIGNER{index}")], StringComparer.OrdinalIgnoreCase);
    private string _newHeader = "", _newCourseHeader = "";

    private static int courseIndex(string? course) => course?.Trim().ToUpperInvariant() switch
    {
        "0" or "EASY" => 0,
        "1" or "NORMAL" => 1,
        "2" or "HARD" => 2,
        "4" or "EDIT" or "URA" => 4,
        null or "" or "3" or "ONI" => 3,
        _ => -1,
    };

    private int style(int chart) => ChartEditing.Number(_chart.Document.Header(chart, "STYLE")) is > 1 and < 100 and var players ? (int)players
        : _chart.Document.Header(chart, "STYLE")?.Trim().Equals("Double", StringComparison.OrdinalIgnoreCase) == true || _chart.Document.Charts[chart].Player.Length > 0 ? 2 : 1;

    // "Oni ★7 Single", as PeepoDrumKit names its tabs.
    private string chartName(int chart)
    {
        var course = _chart.Document.Header(chart, "COURSE");
        var name = courseIndex(course) is >= 0 and var index ? CourseNames[index] : course;
        var player = _chart.Document.Charts[chart].Player;
        var players = style(chart);
        return $"{name} ★{_chart.Document.Header(chart, "LEVEL") ?? "1"} {(players == 1 ? "Single" : $"{(players == 2 ? "Double" : $"{players}P")}{(player.Length > 0 ? $" {player}" : "")}")}";
    }

    private void set(string name, string value) => _chart.Change(_chart.Document.WithHeader(_chart.Chart, name, value), merge: name);

    private void text(string label, string name, Func<string, string>? made = null)
    {
        row(label);
        textValue(name, made);
    }

    private void textValue(string name, Func<string, string>? made = null)
    {
        var value = _chart.Document.Header(_chart.Chart, name) ?? "";
        if (!ImGui.InputTextWithHint($"##{name}", "n/a", ref value, 1024)) return;
        value = value.ReplaceLineEndings("");
        set(name, made?.Invoke(value) ?? value);
    }

    private void file(string label, string name, PickKind kind)
    {
        row(label);
        var width = ImGui.GetFrameHeight() * 1.4f;
        ImGui.SetNextItemWidth(-1 - width - ImGui.GetStyle().ItemInnerSpacing.X);
        textValue(name);
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        if (ImGui.Button($"...##{name}", new(width, 0))) pick(kind);
    }

    private void percent(string label, string name)
    {
        row(label);
        var value = (float)(ChartValues.Number(_chart.Document.Header(_chart.Chart, name)) ?? 100);
        if (ImGui.SliderFloat($"##{name}", ref value, 0, 200, "%.0f%%") && float.IsFinite(value)) set(name, ChartValues.Number(Math.Round(Math.Clamp(value, 0, 1000))));
    }

    private void properties()
    {
        if (header("Chart") && table("chart"))
        {
            text("Chart Title", "TITLE");
            if (_settings.ShowTranslations) translations("Title", "TITLE");
            // "--": the game shows it in the song's list only, as most charts have it.
            text("Chart Subtitle", "SUBTITLE", value => _settings.PrefixSubtitle && value.Length > 0 && !value.StartsWith("--", StringComparison.Ordinal) && !value.StartsWith("++", StringComparison.Ordinal) && value is not ("-" or "+") ? "--" + value : value);
            if (_settings.ShowTranslations) translations("Subtitle", "SUBTITLE");
            text("Chart Creator", "MAKER");
            file("Song File Name", "WAVE", PickKind.Song);
            if (_loading is not null || _songProblem is not null) ImGui.TextDisabled(_songProblem ?? "Loading...");
            file("Jacket File Name", "PREIMAGE", PickKind.Jacket);
            file("Video File Name", "BGMOVIE", PickKind.Movie);
            if (_chart.Document.Header(0, "BGMOVIE") is { Length: > 0 })
            {
                var offset = (ChartValues.Number(_chart.Document.Header(0, "MOVIEOFFSET")) ?? 0) * 1000;
                if (row("Video Offset", ref offset, 1) | spin("movie", ref offset, 1, 10, "%.6g ms")) set("MOVIEOFFSET", ChartValues.Number(offset / 1000));
            }
            percent("Song Volume", "SONGVOL");
            percent("Sound Effect Volume", "SEVOL");
            if (_settings.ShowOtherHeaders) others(course: false, ref _newHeader);
            ImGui.EndTable();
        }
        if (!header("Selected Course") || !table("course")) return;
        var course = courseIndex(_chart.Document.Header(_chart.Chart, "COURSE"));
        row("Difficulty Type");
        if (ImGui.Combo("##course", ref course, CourseNames, CourseNames.Length)) set("COURSE", Courses[course]);
        row("Difficulty Level");
        var level = (float)(ChartValues.Number(_chart.Document.Header(_chart.Chart, "LEVEL")) ?? 1);
        if (ImGui.SliderFloat("##level", ref level, 1, 10, level == MathF.Round(level) ? "★%.0f" : "★%.2f") && float.IsFinite(level))
            set("LEVEL", ChartValues.Number(ImGui.GetIO().WantTextInput ? Math.Round(level, 2) : Math.Round(level)));
        tooltip("Ctrl+Click to type a level with decimals.");
        row("Player Side/Count");
        var (side, count) = (_chart.Document.Charts[_chart.Chart].Player is ['P', .. var number] && int.TryParse(number, out var parsed) ? parsed : 1, style(_chart.Chart));
        int[] players = [side, count];
        if (ImGui.SliderInt2("##players", ref players[0], 1, 2)) setPlayers(players[0], players[1], bySide: players[0] != side);
        text("Course Creator", $"NOTESDESIGNER{Math.Max(0, course)}");
        if (_settings.ShowOtherHeaders) others(course: true, ref _newCourseHeader);
        ImGui.EndTable();
    }

    private void setPlayers(int side, int count, bool bySide)
    {
        if (bySide && side > count) count = side;
        side = Math.Min(side, count);
        _chart.Change(_chart.Document.WithPlayer(_chart.Chart, count == 1 ? "" : $"P{side}").WithHeader(_chart.Chart, "STYLE", count == 1 ? "Single" : "Double"), merge: "players", name: "Change Player Side");
    }

    private void translations(string label, string name)
    {
        foreach (var (suffix, language) in Languages) text($"  {label} ({language})", name + suffix);
    }

    // The headers no row above is for.
    private void others(bool course, ref string added)
    {
        row(course ? "Other Course Metadata" : "Other Chart Metadata");
        ImGui.NewLine();
        foreach (var (name, _) in _chart.Document.Headers(course ? _chart.Chart : null).Where(static header => !OwnHeaders.Contains(header.Name)).ToArray()) text($"  {name}", name);
        row("  New header");
        if (ImGui.InputTextWithHint(course ? "##new course" : "##new", "NAME, then Enter", ref added, 64, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.CharsNoBlank)
            && added.Length > 0 && added.All(static letter => char.IsAsciiLetterOrDigit(letter) || letter == '_') && _chart.Document.Header(_chart.Chart, added) is null)
        {
            _chart.Change(_chart.Document.WithHeader(course ? _chart.Chart : 0, added, "", course), name: $"Add {added}");
            added = "";
        }
    }
}
