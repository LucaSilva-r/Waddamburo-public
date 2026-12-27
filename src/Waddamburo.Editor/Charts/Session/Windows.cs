using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// The smaller panels: undo history, stats, lyrics, comments, templates, the text itself.
public sealed partial class ChartEditorSession
{
    private void historyWindow()
    {
        if (!ImGui.BeginTable("history", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInner | ImGuiTableFlags.ScrollY)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Description", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 6);
        ImGui.TableHeadersRow();
        var position = _chart.Position;
        int? wanted = null;
        foreach (var ((name, at), index) in _chart.History.Prepend(("Initial State", TimeSpan.Zero)).Select(static (step, index) => (step, index)))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.Text, index > position ? .45f : 1));
            if (ImGui.Selectable($"{name}##{index}", index == position, ImGuiSelectableFlags.SpanAllColumns)) wanted = index;
            if (index == position && _historyAt != position) ImGui.SetScrollHereY();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(clock(at.TotalSeconds));
            ImGui.PopStyleColor();
        }
        _historyAt = position;
        ImGui.EndTable();
        if (wanted is { } step) _chart.GoTo(step);
    }

    private int _historyAt = -1;

    private void statsWindow()
    {
        if (!ImGui.BeginChild("stats", default, ImGuiChildFlags.Borders)) { ImGui.EndChild(); return; }
        var (green, red) = (new Vector4(.72f, .85f, .58f, 1), new Vector4(.93f, .73f, .61f, 1));
        ImGui.SetWindowFontScale(1.2f);
        ImGui.TextColored(green, _chart.Document.Header(0, "TITLE") is { Length: > 0 } title ? title : "Untitled");
        ImGui.SetWindowFontScale(1);
        ImGui.TextColored(green, (_chart.Document.Header(0, "SUBTITLE") ?? "").TrimStart('-', '+'));
        ImGui.TextColored(green, $"Charter: {_chart.Document.Header(_chart.Chart, $"NOTESDESIGNER{Math.Max(0, courseIndex(_chart.Document.Header(_chart.Chart, "COURSE")))}") ?? _chart.Document.Header(0, "MAKER")}");
        ImGui.TextColored(green, chartName(_chart.Chart));
        ImGui.Separator();

        // Of the range selection when there is one.
        var range = _chart.FullRange;
        var notes = _chart.Timeline.Items.Where(item => item.Row == TjaRow.Notes && (range is not var (start, end) || (item.Start <= end && item.End >= start))).ToArray();
        int count(string symbols) => notes.Count(note => symbols.Contains(char.ToUpperInvariant(note.Value[0])));
        double seconds(string symbols) => notes.Where(note => symbols.Contains(char.ToUpperInvariant(note.Value[0]))).Sum(note =>
            _chart.Timeline.TimeAt((range is var (_, end) ? TjaBeat.Min(note.End, end) : note.End).Value) - _chart.Timeline.TimeAt((range is var (start, _) ? TjaBeat.Max(note.Start, start) : note.Start).Value));
        var (don, bigDon, ka, bigKa, both) = (count("1"), count("3A"), count("2"), count("4B"), count("G"));
        var combo = don + bigDon + ka + bigKa + both;
        var duration = rangeSeconds() ?? _chart.Timeline.TimeAt(_chart.Timeline.End.Value);
        ImGui.SetWindowFontScale(1.2f);
        ImGui.TextColored(red, $"Max Combo: {combo}{(range is null ? "" : " (range)")}");
        ImGui.SetWindowFontScale(1);
        ImGui.TextColored(red, $"Duration: {duration:0.00} s");
        ImGui.TextColored(red, $"Density: {(duration > 0 ? combo / duration : 0):0.00} notes/s");
        var (donColor, kaColor) = (new Vector4(1, .48f, .48f, 1), new Vector4(.45f, .75f, 1, 1));
        ImGui.TextColored(donColor, $"Don: {don + bigDon} (small {don}, big {bigDon})");
        ImGui.TextColored(kaColor, $"Ka: {ka + bigKa} (small {ka}, big {bigKa})");
        var all = don + bigDon + ka + bigKa;
        ImGui.TextUnformatted(all == 0 ? "Don / Ka: N/A" : $"Don / Ka: {100d * (don + bigDon) / all:0.0}% / {100d * (ka + bigKa) / all:0.0}%");
        ImGui.TextUnformatted($"Drumrolls: {count("56")}, {seconds("56"):0.00} s");
        ImGui.TextUnformatted($"Balloons: {count("79D")}, {seconds("79D"):0.00} s, {notes.Where(isBalloon).Sum(static note => note.Hits)} hits");
        if (both > 0) ImGui.TextUnformatted($"KaDon: {both}");
        if (count("F") > 0) ImGui.TextUnformatted($"Adlib: {count("F")}");
        if (count("C") > 0) ImGui.TextDisabled($"Bomb: {count("C")}");
        ImGui.EndChild();
    }

    // Lyrics

    private void lyricsWindow()
    {
        if (header("Lyrics Overview"))
        {
            if (ImGui.BeginChild("lyrics", new(0, Math.Max(ImGui.GetFrameHeight() * 4, ImGui.GetContentRegionAvail().Y * .6f)), ImGuiChildFlags.Borders))
            {
                var here = _chart.Timeline.Items.LastOrDefault(item => item.Row == TjaRow.Lyric && item.Start <= _chart.Cursor);
                foreach (var item in _chart.Timeline.Items.Where(static item => item.Row == TjaRow.Lyric))
                    if (ImGui.Selectable($"{clock(shownTime(_chart.Timeline.TimeAt(item.Start.Value)))} > {item.Value}##{item.Start}", ReferenceEquals(item, here))) go(item.Start);
                if (!has(TjaRow.Lyric)) ImGui.TextDisabled("(No Lyrics)");
            }
            ImGui.EndChild();
        }
        if (!header("Edit Line")) return;
        var height = Math.Max(ImGui.GetFrameHeight(), ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeightWithSpacing());
        eventText("##lyric", TjaRow.Lyric, height, removeEmpty: false);
        var width = (ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X * 2) / 2;
        if (ImGui.Button("Clear", new(width, 0))) _chart.SetEvent(TjaRow.Lyric, "");
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        var there = _chart.EventAt(TjaRow.Lyric);
        ImGui.BeginDisabled(there is null);
        if (ImGui.Button("Remove", new(width, 0))) _chart.Edit([there!], []);
        ImGui.EndDisabled();
        insertIcon(TjaRow.Lyric);
    }

    // The text at the cursor over some lines; a file has "\n" for a new one.
    private void eventText(string id, TjaRow row, float height, bool removeEmpty)
    {
        var there = _chart.EventAt(row);
        var text = ((row == TjaRow.Lyric ? _chart.Timeline.ValueAt(row, _chart.Cursor) : there?.Value) ?? "").Replace("\\n", "\n", StringComparison.Ordinal);
        if (!ImGui.InputTextMultiline(id, ref text, 4096, new(-1, height))) return;
        text = text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        if (text.Length == 0 && removeEmpty)
        {
            if (there is not null) _chart.Edit([there], []);
        }
        else _chart.SetEvent(row, text, row.ToString());
    }

    // Comments

    private void commentsWindow()
    {
        _settings.ShowComments = check("Show comments in preview", _settings.ShowComments);
        var size = _settings.CommentSize;
        if (ImGui.SliderInt("Preview text size", ref size, 12, 128, "%d", ImGuiSliderFlags.AlwaysClamp)) _settings.CommentSize = size;
        lines("Song comments", null);
        lines("Course comments", _chart.Chart);
        if (header("Comment at cursor")) eventText("##comment", TjaRow.Comment, ImGui.GetFrameHeightWithSpacing() * 4, removeEmpty: true);

        void lines(string name, int? chart)
        {
            if (!header(name)) return;
            var text = string.Join('\n', _chart.Document.Comments(chart));
            if (ImGui.InputTextMultiline($"##{name}", ref text, 16384, new(-1, ImGui.GetFrameHeightWithSpacing() * 3)))
                _chart.Change(_chart.Document.WithComments(chart, text.Length == 0 ? [] : text.Replace("\r", "", StringComparison.Ordinal).Split('\n')), merge: name);
        }
    }

    // Templates

    private string _templateName = "", _templateCategory = "", _templateMemo = "", _templateFilter = "";

    private void templatesWindow()
    {
        if (ImGui.CollapsingHeader("Save Template"))
        {
            ImGui.InputTextWithHint("Name", "Template name", ref _templateName, 128);
            ImGui.InputTextWithHint("Category", "None", ref _templateCategory, 128);
            ImGui.InputTextMultiline("Memo", ref _templateMemo, 1024, new(ImGui.CalcItemWidth(), ImGui.GetFrameHeight() * 3));
            var copied = _chart.Selected.Count > 0;
            ImGui.BeginDisabled(_templateName.Trim().Length == 0);
            if (ImGui.Button(copied ? "Save the selected items" : "Save the clipboard"))
            {
                var text = copied ? _chart.Copy() : ImGui.GetClipboardText() ?? "";
                if (ChartClipboard.Read(text) is not { Count: > 0 }) say("There are no copied items in the clipboard.");
                else
                {
                    _settings.Templates.RemoveAll(template => template.Name == _templateName.Trim());
                    _settings.Templates.Add(new(_templateName.Trim(), _templateCategory.Trim(), _templateMemo.Trim(), text));
                    say("Template saved.");
                    (_templateName, _templateMemo) = ("", "");
                }
            }
            ImGui.EndDisabled();
        }
        if (!header("Templates")) return;
        if (ImGui.BeginCombo("Show", _templateFilter.Length == 0 ? "All categories" : _templateFilter))
        {
            if (ImGui.Selectable("All categories", _templateFilter.Length == 0)) _templateFilter = "";
            foreach (var category in _settings.Templates.Select(static template => template.Category).Where(static category => category.Length > 0).Distinct().Order())
                if (ImGui.Selectable(category, category == _templateFilter)) _templateFilter = category;
            ImGui.EndCombo();
        }
        ImGui.TextDisabled("Click one to paste it at the cursor, right-click for more.");
        if (_settings.Templates.Count == 0) ImGui.TextDisabled("No templates yet: select items and save them above.");
        else if (ImGui.BeginTable("templates", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders | ImGuiTableFlags.Resizable))
        {
            foreach (var template in _settings.Templates.Where(template => _templateFilter.Length == 0 || template.Category == _templateFilter)
                .OrderByDescending(static template => template.Favorite).ThenBy(static template => template.Name, StringComparer.CurrentCultureIgnoreCase).ToArray())
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{(template.Favorite ? "★ " : "")}{template.Name}", false, ImGuiSelectableFlags.SpanAllColumns)) _chart.Paste(template.Text);
                if (ImGui.BeginPopupContextItem())
                {
                    var at = _settings.Templates.IndexOf(template);
                    if (ImGui.MenuItem("Favorite", "", template.Favorite)) _settings.Templates[at] = template with { Favorite = !template.Favorite };
                    if (ImGui.MenuItem("Copy to clipboard")) ImGui.SetClipboardText(template.Text);
                    if (ImGui.MenuItem("Delete")) _settings.Templates.RemoveAt(at);
                    ImGui.EndPopup();
                }
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(template.Memo);
            }
            ImGui.EndTable();
        }
    }

    // The file as text

    private string? _text;
    private TjaDocument? _textOf;

    private void textWindow()
    {
        var changed = _text is not null && !ReferenceEquals(_textOf, _chart.Document);
        if (ImGui.Button("Read") || _text is null) (_text, _textOf) = (_chart.Document.ToString().ReplaceLineEndings("\n"), _chart.Document);
        tooltip("Takes the chart as it is now into the text.");
        ImGui.SameLine();
        if (ImGui.Button("Write"))
        {
            var ending = _chart.Document.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var document = _chart.Document.WithText(_text.ReplaceLineEndings(ending));
            if (document.Charts.IsEmpty) say("The text has no #START.");
            else if (_chart.Change(document, name: "Edit Text"))
            {
                _textOf = _chart.Document;
                say("Wrote the text to the chart.");
            }
        }
        tooltip("Makes the text the chart. It is one step to undo.");
        ImGui.SameLine();
        ImGui.TextDisabled(changed ? "The chart was changed since: Read takes it again." : "The whole TJA file");
        ImGui.InputTextMultiline("##text", ref _text, 4_000_000, new(-1, -1), ImGuiInputTextFlags.AllowTabInput);
    }

    // BPM & Offset

    private readonly List<long> _taps = [];
    private Task<(double Tempo, double FirstBeat)[]>? _analyzing;
    private (double Tempo, double FirstBeat)[]? _guesses;
    private bool _fixedTempo;
    private double _fixedTo = 120;

    private void tempoWindow()
    {
        if (_analyzing is { IsCompleted: true } done) (_guesses, _analyzing) = (done.IsCompletedSuccessfully ? done.Result : [], null);
        if (header("Automatic measurement"))
        {
            ImGui.Checkbox("Fixed BPM", ref _fixedTempo);
            if (_fixedTempo && spin("fixed", ref _fixedTo, 1, 10, "%.6g BPM")) _fixedTo = Math.Clamp(_fixedTo, 60, 300);
            ImGui.BeginDisabled(_analyzing is not null || _pcm is null);
            if (ImGui.Button("Analyze audio", new(ImGui.CalcItemWidth(), 0)))
            {
                var (pcm, format, tempo) = (_pcm!, _audio?.Mixer.Format ?? SilentFormat, _fixedTempo ? _fixedTo : (double?)null);
                _analyzing = Task.Run(() => TempoGuess.Analyze(pcm, format.Channels, format.SampleRate, tempo));
            }
            ImGui.EndDisabled();
            if (_analyzing is not null) ImGui.TextDisabled("Analyzing...");
            else if (_pcm is null) ImGui.TextDisabled("Load a song first.");
            else if (_guesses is { Length: 0 }) ImGui.TextDisabled("No steady beat found.");
            else foreach (var (tempo, beat) in _guesses ?? [])
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted($"{tempo:0.###} BPM / {beat * 1000:0} ms");
                ImGui.SameLine();
                if (!ImGui.Button($"Apply##{tempo}")) continue;
                if (_chart.Timeline.Items.FirstOrDefault(static item => item is { Row: TjaRow.Tempo, Start.Numerator: 0 }) is { } first)
                    _chart.Edit([first], [first with { Value = ChartValues.Number(tempo) }], merge: "guess", name: "Apply BPM & Offset");
                _chart.Change(_chart.Document.WithHeader(_chart.Chart, "OFFSET", ChartValues.Number(Math.Round(-beat, 3))), merge: "guess");
            }
            ImGui.Separator();
            var offset = SongStart * 1000;
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Song offset");
            ImGui.SameLine();
            if (spin("offset", ref offset, 1, 10, "%.6g ms")) setOffset(offset / 1000);
            var bpm = tempoAt(0);
            ImGui.TextUnformatted($"Offset shift (initial BPM {bpm:0.000})");
            foreach (var (name, beats) in ((string, double)[])[("-1 beat", -1), ("-1/2 beat", -.5), ("-1/4 beat", -.25), ("+1/4 beat", .25), ("+1/2 beat", .5), ("+1 beat", 1)])
            {
                if (ImGui.Button(name) && bpm != 0) setOffset(Math.Round(SongStart + 60 / Math.Abs(bpm) * beats, 3));
                ImGui.SameLine();
            }
            ImGui.NewLine();
            if (ImGui.Button("First measure at the cursor")) setOffset(Math.Round(SongStart - _time, 3));
            tooltip("Moves the chart so that it starts where the song is now.");
        }
        if (!header("Manual measurement")) return;
        var taps = tapped();
        var since = _taps.Count > 0 ? Stopwatch.GetElapsedTime(_taps[^1]).TotalSeconds : 9;
        var glow = _taps.Count > 0 ? (float)Math.Clamp(1 - since / (taps is { } now ? 60 / now.Tempo : .5), 0, 1) : 0;
        var plain = ImGui.GetStyle().Colors[(int)ImGuiCol.Header];
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Lerp(plain, EditorTheme.Accent, glow));
        ImGui.SetWindowFontScale(1.4f);
        if (ImGui.Button($"{(_taps.Count == 0 ? "Tap" : taps is { } measured ? $"{measured.Tempo:0.00} BPM" : "First Beat")}##tap", new(-1, ImGui.GetFrameHeight() * 2.4f))) tap();
        ImGui.SetWindowFontScale(1);
        ImGui.PopStyleColor();
        ImGui.BeginDisabled(_taps.Count == 0);
        if (ImGui.Button("Reset", new(-1, 0))) resetTaps();
        ImGui.EndDisabled();
        if (!table("taps")) return;
        row("Nearest Whole"); ImGui.TextUnformatted(taps is { } a ? $"{Math.Round(a.Tempo)} BPM" : "--.-- BPM");
        row("Nearest"); ImGui.TextUnformatted(taps is { } b ? $"{b.Tempo:0.00} BPM" : "--.-- BPM");
        row("Min and Max"); ImGui.TextUnformatted(taps is { } c ? $"{c.Least:0.00} - {c.Most:0.00} BPM" : "--.-- BPM");
        row("Timing Taps"); ImGui.TextUnformatted(_taps.Count == 1 ? "First Beat" : _taps.Count.ToString(CultureInfo.InvariantCulture));
        ImGui.EndTable();
    }

    private void tap()
    {
        // After a pause it is another song.
        if (_taps.Count > 0 && Stopwatch.GetElapsedTime(_taps[^1]).TotalSeconds > 2) _taps.Clear();
        _taps.Add(Stopwatch.GetTimestamp());
        if (_tick is { } clip) _audio?.Mixer.Play(clip, Waddamburo.Platform.Sdl.Media.AudioBus.MenuSound, _settings.Master * _settings.MetronomeVolume);
    }

    private void resetTaps() => _taps.Clear();

    private (double Tempo, double Least, double Most)? tapped()
    {
        if (_taps.Count < 2) return null;
        var averages = Enumerable.Range(1, _taps.Count - 1).Select(index => 60 * index / Math.Max(.001, Stopwatch.GetElapsedTime(_taps[0], _taps[index]).TotalSeconds)).ToArray();
        return (averages[^1], averages.Min(), averages.Max());
    }
}

/// <summary>Copied items kept to paste again.</summary>
public sealed record ChartTemplate(string Name, string Category, string Memo, string Text, bool Favorite = false);
