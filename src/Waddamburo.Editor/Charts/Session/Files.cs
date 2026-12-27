using System.Collections.Concurrent;
using System.Text;
using ImGuiNET;
using Waddamburo.Catalog;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// The menu, opening and saving, the questions asked on the way.
public sealed partial class ChartEditorSession
{
    private const string SongTypes = "ogg;wav;mp3;flac;opus;m4a;aac;wma";

    private enum PendingKind { New, Pick, Open, Quit }
    private enum PickKind { Open, Save, Song, NewFromSong }

    /// <summary>What waits for an answer about unsaved changes.</summary>
    private sealed record Pending(PendingKind Kind, string? Path = null);

    private readonly ConcurrentQueue<string> _requests = new();
    private string? _path, _message, _title;
    private Pending? _pending;
    private (PickKind Kind, Task<string?> Path)? _picker;
    private Action? _afterSave;
    private bool _quitting, _showHelp;
    private TjaTimeline? _checked;
    private Task<string?>? _checking;
    private string? _readProblem;

    private string? SongFile => _chart.Document.Header(0, "WAVE") is { Length: > 0 } wave
        ? Path.GetFullPath(wave, Path.GetDirectoryName(_path) ?? Environment.CurrentDirectory) : null;

    private void menu()
    {
        if (!ImGui.BeginMainMenuBar()) return;
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("New", "Ctrl+N")) ask(new(PendingKind.New));
            if (ImGui.MenuItem("New from a song...")) pick(PickKind.NewFromSong);
            if (ImGui.MenuItem("Open...", "Ctrl+O")) ask(new(PendingKind.Pick));
            if (ImGui.MenuItem("Open the folder", "Ctrl+Shift+O", false, _path is not null)) openFolder();
            ImGui.Separator();
            if (ImGui.MenuItem("Save", "Ctrl+S")) save(asNew: false);
            if (ImGui.MenuItem("Save as...", "Ctrl+Shift+S")) save(asNew: true);
            ImGui.Separator();
            if (ImGui.MenuItem("Quit") && !ask(new(PendingKind.Quit))) _application.RequestQuit();
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Edit"))
        {
            if (ImGui.MenuItem("Undo", "Ctrl+Z", false, _chart.CanUndo)) _chart.Undo();
            if (ImGui.MenuItem("Redo", "Ctrl+Y", false, _chart.CanRedo)) _chart.Redo();
            ImGui.Separator();
            var some = _chart.Selected.Count > 0;
            if (ImGui.MenuItem("Cut", "Ctrl+X", false, some)) copy(cut: true);
            if (ImGui.MenuItem("Copy", "Ctrl+C", false, some)) copy(cut: false);
            if (ImGui.MenuItem("Paste", "Ctrl+V")) paste();
            if (ImGui.MenuItem("Delete", "Del", false, some)) _chart.DeleteSelected();
            ImGui.Separator();
            if (ImGui.MenuItem("Select all", "Ctrl+A")) _chart.SelectAll();
            for (var index = 0; index < Patterns.Length; index++)
                if (ImGui.MenuItem($"Keep selected by {Patterns[index]}", $"Shift+{index + 2}", false, some)) _chart.SelectPattern(Patterns[index]);
            ImGui.Separator();
            if (ImGui.MenuItem("Don / ka", "W", false, some)) _chart.FlipSelected();
            if (ImGui.MenuItem("Small / big", "Q", false, some)) _chart.ResizeSelected();
            if (ImGui.MenuItem("To the grid", "Ctrl+Q", false, some)) _chart.QuantizeSelected();
            if (ImGui.MenuItem("Scroll speeds at the selection", "Shift+`", false, some)) _chart.SelectedToScroll();
            ImGui.EndMenu();
        }
        if (_testPlay is not null && ImGui.BeginMenu("Test play"))
        {
            if (ImGui.MenuItem("From the beginning", "Ctrl+Shift+P")) testPlay(0);
            if (ImGui.MenuItem("From the cursor", "Ctrl+P")) testPlay(_chart.Cursor);
            if (ImGui.MenuItem("From the range's start", "Alt+P", false, _chart.Range is not null)) testPlay(_chart.FullRange?.Start ?? _chart.Range!.Value.Start);
            ImGui.EndMenu();
        }
        if (ImGui.MenuItem("Keys")) _showHelp = true;
        ImGui.Separator();
        for (var chart = 0; chart < _chart.Document.Charts.Length; chart++)
            if (ImGui.MenuItem($"{chartName(chart)}##{chart}", "", chart == _chart.Chart)) _chart.Open(chart);
        ImGui.EndMainMenuBar();
    }

    /// <summary>Does it now, or asks about the changes first; true: it asks.</summary>
    private bool ask(Pending pending)
    {
        if (_chart.IsChanged)
        {
            _pending = pending;
            return true;
        }
        proceed(pending);
        return false;
    }

    private void proceed(Pending pending)
    {
        _pending = null;
        switch (pending.Kind)
        {
            case PendingKind.New: replace(TjaDocument.Create("", "", 120), null); break;
            case PendingKind.Pick: pick(PickKind.Open); break;
            case PendingKind.Open: open(pending.Path!); break;
            case PendingKind.Quit: _quitting = true; break;
        }
    }

    private void pick(PickKind kind)
    {
        if (_picker is not null) return;
        var (description, types) = kind is PickKind.Open or PickKind.Save ? ("TJA chart", "tja") : ("Song", SongTypes);
        var folder = Path.GetDirectoryName(_path ?? _songPath);
        var start = kind == PickKind.Save && folder is not null
            ? Path.Combine(folder, Path.GetFileName(_path) ?? $"{fileName(_chart.Document.Header(0, "TITLE"))}.tja") : folder;
        try { _picker = (kind, _application.PickFileAsync(kind == PickKind.Save, description, types, start)); }
        catch (InvalidOperationException error) { _message = error.Message; }
    }

    private static string fileName(string? title) =>
        string.Concat((title is { Length: > 0 } ? title : "chart").Select(static letter => Path.GetInvalidFileNameChars().Contains(letter) || "\\/:*?\"<>|".Contains(letter) ? '_' : letter));

    private void pollFiles()
    {
        if (_picker is ({ } kind, { IsCompleted: true } picked))
        {
            _picker = null;
            if (picked.IsFaulted) _message = picked.Exception!.GetBaseException().Message;
            else if (picked.Result is { } path)
                switch (kind)
                {
                    case PickKind.Open: open(path); break;
                    case PickKind.Save: write(path.EndsWith(".tja", StringComparison.OrdinalIgnoreCase) ? path : path + ".tja"); break;
                    case PickKind.Song: useSong(path); break;
                    case PickKind.NewFromSong: ask(new(PendingKind.Open, path)); break;
                }
            else _afterSave = null;
        }
        while (_requests.TryDequeue(out var dropped))
            // A song dropped on a chart that has none is its song.
            if (!isChart(dropped) && _path is not null && SongFile is null) useSong(dropped);
            else ask(new(PendingKind.Open, dropped));
        loadSong(SongFile);
        updateTitle();
        checkChart();
    }

    private static bool isChart(string path) => Path.GetExtension(path).Equals(".tja", StringComparison.OrdinalIgnoreCase);

    private void open(string path)
    {
        path = Path.GetFullPath(path);
        if (!isChart(path))
        {
            replace(TjaDocument.Create(Path.GetFileNameWithoutExtension(path), path, 120), null);
            return;
        }
        try
        {
            var document = TjaDocument.Read(File.ReadAllBytes(path));
            if (document.Charts.IsEmpty) _message = $"{Path.GetFileName(path)} has no #START.";
            else
            {
                replace(document, path);
                if (File.Exists(rescuePath(path))) _message = $"Changes that were never saved are in {Path.GetFileName(rescuePath(path))}.";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            _message = $"{Path.GetFileName(path)} could not be opened: {error.Message}";
        }
    }

    private void replace(TjaDocument document, string? path)
    {
        if (_playing) stop();
        _chart = new(document) { Division = _chart.Division, GridFromBar = _chart.GridFromBar, StepAfterNote = _chart.StepAfterNote };
        (_path, _message, _camera, _cameraTo, _roll) = (path, null, -Margin, -Margin, null);
    }

    private void useSong(string path)
    {
        var folder = Path.GetDirectoryName(_path);
        // Beside the chart only its name; a song from elsewhere is copied there when the chart is saved.
        _chart.Change(_chart.Document.WithHeader(0, "WAVE", folder == Path.GetDirectoryName(path) ? Path.GetFileName(path) : path));
    }

    private void save(bool asNew)
    {
        if (asNew || _path is null) pick(PickKind.Save);
        else write(_path);
    }

    private void write(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            var document = _chart.Document;
            if (SongFile is { } song && File.Exists(song) && !Path.GetFullPath(song).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                var beside = Path.Combine(folder, Path.GetFileName(song));
                if (!File.Exists(beside)) File.Copy(song, beside);
                document = document.WithHeader(0, "WAVE", Path.GetFileName(song));
            }
            EffectEditorFiles.AtomicWrite(path, document.ToBytes());
            if (!ReferenceEquals(document, _chart.Document)) _chart.Change(document);
            _path = path;
            _chart.MarkSaved();
            _message = null;
            var after = _afterSave;
            _afterSave = null;
            after?.Invoke();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _afterSave = null;
            _message = $"Not saved: {error.Message}";
        }
    }

    private void openFolder()
    {
        if (Path.GetDirectoryName(_path) is { } folder) Waddamburo.Platform.Sdl.SdlApplication.OpenUrl(new Uri(folder));
    }

    private void updateTitle()
    {
        var title = $"{(_chart.IsChanged ? "* " : "")}{Path.GetFileName(_path) ?? "New chart"} - Waddamburo chart editor";
        if (title != _title) _application.SetWindowTitle(_title = title);
    }

    // What the game would say to the chart, read in the background after each change.
    private void checkChart()
    {
        if (_checking is { IsCompleted: true }) (_readProblem, _checking) = (_checking.IsCompletedSuccessfully ? _checking.Result : null, null);
        if (_checking is not null || ReferenceEquals(_checked, _chart.Timeline)) return;
        _checked = _chart.Timeline;
        var (document, index) = (_chart.Document, Math.Max(0, courseIndex(_chart.Document.Header(_chart.Chart, "COURSE"))));
        _checking = Task.Run(string? () =>
        {
            try { TjaCatalogProvider.ReadChart(document.ToBytes(), new ChartKey(new SongKey(SongSourceKind.Tja, "editor"), "editor"), (TaikoCourse)index); }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or FormatException or OverflowException or ArgumentException)
            {
                return $"The game would not play this: {error.Message}";
            }
            return null;
        });
    }

    private void testPlay(TjaBeat from)
    {
        if (_testPlay is null) return;
        if (_playing) stop();
        try
        {
            // Not the chart's own file: what is played need not be saved.
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Waddamburo")).FullName, $"test-play-{Environment.ProcessId}.tja");
            File.WriteAllBytes(path, _chart.Document.ToBytes());
            var course = ((TaikoCourse)Math.Max(0, courseIndex(_chart.Document.Header(_chart.Chart, "COURSE")))).ToString();
            _testPlay(path, new(course, SongFile is { } song && File.Exists(song) ? song : null, _chart.Timeline.TimeAt(from.Value)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _message = $"The test play did not start: {error.Message}";
        }
    }

    private void dialogs()
    {
        if (_pending is not null && !ImGui.IsPopupOpen("Unsaved changes")) ImGui.OpenPopup("Unsaved changes");
        var open = true;
        if (ImGui.BeginPopupModal("Unsaved changes", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted($"{Path.GetFileName(_path) ?? "The new chart"} has changes that are not saved.");
            if (_pending is { } pending)
            {
                if (ImGui.Button("Save"))
                {
                    _pending = null;
                    _afterSave = () => finish(pending);
                    save(asNew: false);
                }
                ImGui.SameLine();
                if (ImGui.Button("Do not save"))
                {
                    finish(pending);
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel") || ImGui.IsKeyPressed(ImGuiKey.Escape)) _pending = null;
            }
            if (_pending is null) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (!open) _pending = null;

        if (_showHelp) ImGui.OpenPopup("Keys");
        _showHelp = false;
        var shown = true;
        if (!ImGui.BeginPopupModal("Keys", ref shown, ImGuiWindowFlags.AlwaysAutoResize)) return;
        if (ImGui.BeginTable("keys", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg))
        {
            foreach (var index in Enumerable.Range(0, (Help.Length + 1) / 2).SelectMany(row => (int[])[row, row + (Help.Length + 1) / 2]))
            {
                var (keys, what) = index < Help.Length ? Help[index] : ("", "");
                ImGui.TableNextColumn(); ImGui.TextColored(new(.65f, .78f, .91f, 1), keys);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(what + "    ");
            }
            ImGui.EndTable();
        }
        if (ImGui.Button("Close") || ImGui.IsKeyPressed(ImGuiKey.Escape)) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();

        void finish(Pending pending)
        {
            proceed(pending);
            if (pending.Kind == PendingKind.Quit) _application.RequestQuit();
        }
    }

    private static readonly (string Keys, string What)[] Help =
    [
        ("F J / D K", "Don / ka"), ("E I / R U", "Balloon / roll, held to its end"), ("Alt + those", "Big"), ("Shift + F J D K", "Fill the range"),
        ("W / Q", "Selected: don or ka / small or big"), ("Ctrl+Q", "Selected to the grid"), ("Delete", "Remove the selected"), ("G H", "Rest (with F7 on)"),
        ("Left Right", "Cursor by the grid (Shift: a beat)"), ("Up Down", "Grid finer, coarser (Shift: rough, Alt: every one)"), ("1 to 6", "Grid 1/12 1/16 1/24 1/32 1/20 1/28"),
        ("Home End", "Start, end"), ("Space", "Play, pause"), ("C / Z", "Faster / slower (Shift: more, Alt: less)"), ("7 8 9 0", "Speed 100, 75, 50, 25%"), ("M", "Metronome"),
        ("Tab", "Range start, then its end"), ("F6 F7", "Grid from each bar, cursor goes on after a note"), ("F8 F9", "View follows, loop the range"),
        ("Ctrl+Z / Ctrl+Y", "Undo / redo"), ("Ctrl+A X C V", "Select all, cut, copy, paste"), ("Ctrl+Left Right", "Select the neighbours"),
        ("Shift+2 3 4 5", "Keep xo xoo xooo xxoo of the selected"), ("Shift+`", "Scroll speeds at the selected"), ("Ctrl+1 2 3", "Branch Normal, Expert, Master"),
        ("Ctrl+P / Ctrl+Shift+P", "Test play from the cursor / the start"), ("Alt+P", "Test play from the range"),
        ("Left click", "Cursor; drag the selected, or its end"), ("Right drag", "Select (Shift: add, Alt: take out, both: swap)"), ("Middle drag", "Move the view"),
        ("Wheel", "Scroll (Shift: more, Ctrl: up and down, Alt: zoom)"),
    ];
}
