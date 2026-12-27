using System.Collections.Concurrent;
using System.Text;
using ImGuiNET;
using Waddamburo.Catalog;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// Opening and saving, the questions asked on the way.
public sealed partial class ChartEditorSession
{
    private const string SongTypes = "ogg;wav;mp3;flac;opus;m4a;aac;wma";

    private enum PendingKind { New, Pick, Open, Quit }
    private enum PickKind { Open, Save, Song, NewFromSong, Jacket, Movie }

    /// <summary>What waits for an answer about unsaved changes.</summary>
    private sealed record Pending(PendingKind Kind, string? Path = null);

    private readonly ConcurrentQueue<string> _requests = new();
    private string? _path, _message, _title;
    private Pending? _pending;
    private (PickKind Kind, Task<string?> Path)? _picker;
    private Action? _afterSave;
    private bool _quitting;
    private TjaTimeline? _checked;
    private Task<string?>? _checking;
    private string? _readProblem;

    private string? SongFile => _chart.Document.Header(0, "WAVE") is { Length: > 0 } wave
        ? Path.GetFullPath(wave, Path.GetDirectoryName(_path) ?? Environment.CurrentDirectory) : null;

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
            case PendingKind.New: replace(create("", ""), null); break;
            case PendingKind.Pick: pick(PickKind.Open); break;
            case PendingKind.Open: open(pending.Path!); break;
            case PendingKind.Quit: _quitting = true; break;
        }
    }

    private void pick(PickKind kind)
    {
        if (_picker is not null) return;
        var (description, types) = kind switch
        {
            PickKind.Open => ("Chart", "tja;osu;osz;mc;mcz;zip"),
            PickKind.Save => ("TJA chart", "tja"),
            PickKind.Jacket => ("Picture", "png;jpg;jpeg;bmp;webp"),
            PickKind.Movie => ("Video", "mp4;webm;mkv;avi;wmv;mpg"),
            _ => ("Song", SongTypes),
        };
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
                    case PickKind.Song: useFile("WAVE", path); break;
                    case PickKind.Jacket: useFile("PREIMAGE", path); break;
                    case PickKind.Movie: useFile("BGMOVIE", path); break;
                    case PickKind.NewFromSong: ask(new(PendingKind.Open, path)); break;
                }
            else _afterSave = null;
        }
        while (_requests.TryDequeue(out var dropped))
            // A song dropped on a chart that has none is its song.
            if (isSong(dropped) && _path is not null && SongFile is null) useFile("WAVE", dropped);
            else ask(new(PendingKind.Open, dropped));
        loadSong(SongFile);
        updateTitle();
        checkChart();
    }

    private static bool isChart(string path) => Path.GetExtension(path).Equals(".tja", StringComparison.OrdinalIgnoreCase);

    private static bool isSong(string path) => SongTypes.Split(';').Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    // The charts of a folder or an archive, when there is more than one to open.
    private (string[] Paths, bool Unpacked)? _choices;

    private void open(string path, bool unpacked = false)
    {
        path = Path.GetFullPath(path);
        try
        {
            if (Directory.Exists(path) || ChartImport.IsArchive(path))
            {
                var packed = !Directory.Exists(path);
                // ponytail: unpacked on the window's own thread; in the background if anybody's archives take long.
                var charts = ChartImport.Find(packed ? ChartImport.Extract(path) : path);
                if (charts.Length == 0) _message = $"There is no chart in {Path.GetFileName(path)}.";
                // A song's difficulties, a file each.
                else if (charts.All(ChartImport.IsForeign) && charts.All(chart => Path.GetDirectoryName(chart) == Path.GetDirectoryName(charts[0]))) import(charts);
                else if (charts.Length == 1) open(charts[0], packed);
                else _choices = (charts, packed);
                return;
            }
            if (ChartImport.IsForeign(path))
            {
                import([path]);
                return;
            }
            if (isSong(path))
            {
                replace(create(Path.GetFileNameWithoutExtension(path), path), null);
                return;
            }
            if (!isChart(path))
            {
                _message = $"{Path.GetFileName(path)} is neither a chart nor a song.";
                return;
            }
            var document = TjaDocument.Read(File.ReadAllBytes(path));
            if (document.Charts.IsEmpty) _message = $"{Path.GetFileName(path)} has no #START.";
            else if (unpacked)
            {
                // Not to be saved in a temporary folder: a new chart, with its song's place.
                foreach (var header in Files)
                    if (document.Header(0, header) is { Length: > 0 } name) document = document.WithHeader(0, header, Path.GetFullPath(name.Replace('\\', '/'), Path.GetDirectoryName(path)!));
                replace(document, null);
            }
            else
            {
                replace(document, path);
                _settings.AddRecent(path);
                if (File.Exists(rescuePath(path))) _message = $"Changes that were never saved are in {Path.GetFileName(rescuePath(path))}.";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException or InvalidOperationException or ArgumentException or OverflowException)
        {
            _message = $"{Path.GetFileName(path)} could not be opened: {error.Message}";
        }
    }

    private static readonly string[] Files = ["WAVE", "PREIMAGE", "BGMOVIE"];

    private void import(string[] paths)
    {
        var document = ChartImport.Convert(paths, out var skipped);
        replace(document, null);
        _message = "Imported: check the difficulties and their stars, then save it as a TJA." + (skipped > 0 ? $" {skipped} of {paths.Length} were left out." : "");
    }

    private void replace(TjaDocument document, string? path)
    {
        if (_playing) stop();
        _chart = editing(document);
        _comparing.Clear();
        (_path, _message, _camera, _cameraTo, _roll) = (path, null, -Margin, -Margin, null);
    }

    private TjaDocument create(string title, string song)
    {
        var document = TjaDocument.Create(title, song, 120);
        return _settings.Creator.Length > 0 ? document.WithHeader(0, "MAKER", _settings.Creator) : document;
    }

    // Beside the chart only its name; a file from elsewhere is copied there when the chart is saved.
    private void useFile(string header, string path) => _chart.Change(_chart.Document.WithHeader(0, header,
        Path.GetDirectoryName(_path) == Path.GetDirectoryName(path) ? Path.GetFileName(path) : path), name: $"Change {header}");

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
            foreach (var header in Files)
            {
                if (document.Header(0, header) is not { Length: > 0 } name) continue;
                var file = Path.GetFullPath(name, Path.GetDirectoryName(_path) ?? Environment.CurrentDirectory);
                if (!File.Exists(file) || file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                var beside = Path.Combine(folder, Path.GetFileName(file));
                if (!File.Exists(beside)) File.Copy(file, beside);
                document = document.WithHeader(0, header, Path.GetFileName(file));
            }
            EffectEditorFiles.AtomicWrite(path, document.ToBytes());
            if (!ReferenceEquals(document, _chart.Document)) _chart.Change(document);
            _path = path;
            _chart.MarkSaved();
            _settings.AddRecent(path);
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

        delayDialog();
        if (_choices is var (paths, unpacked))
        {
            const string title = "Open which chart?";
            if (!ImGui.IsPopupOpen(title)) ImGui.OpenPopup(title);
            var asking = true;
            ImGui.SetNextWindowSize(new System.Numerics.Vector2(560, 360) * _ui, ImGuiCond.Appearing);
            if (ImGui.BeginPopupModal(title, ref asking))
            {
                foreach (var path in paths)
                    if (ImGui.Selectable($"{Path.GetFileName(path)}##{path}"))
                    {
                        _choices = null;
                        this.open(path, unpacked);
                        break;
                    }
                    else tooltip(path);
                if (ImGui.IsKeyPressed(ImGuiKey.Escape)) asking = false;
                if (!asking || _choices is null) ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
            if (!asking) _choices = null;
        }

        void finish(Pending pending)
        {
            proceed(pending);
            if (pending.Kind == PendingKind.Quit) _application.RequestQuit();
        }
    }
}
