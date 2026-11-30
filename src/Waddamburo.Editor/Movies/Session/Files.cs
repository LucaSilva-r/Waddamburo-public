using ImGuiNET;

namespace Waddamburo.Editor;

public sealed partial class MovieInspectorSession
{
    public Action<string, string?>? OpenMovie { get; set; }
    public Func<string, IReadOnlyList<string>>? ArchiveMovies { get; set; }
    public Func<IReadOnlyList<(string Label, string FullPath)>>? GameDataArchives { get; set; }
    private Task<string?>? _moviePicker;
    private bool _pickingArchive, _showArchivePicker, _showArchiveBrowser, _showUnsaved;
    private string? _openMoviePath;
    private string? _openArchiveMovie;
    private IReadOnlyList<string> _archiveMovieNames = [];
    private IReadOnlyList<(string Label, string FullPath)>? _gameDataArchiveList;
    private string _archiveSearch = "", _archiveMovieSearch = "";
    private bool _closing, _unsavedDialogOpen;

    private bool saveDocument()
    {
        try { _document?.Save(); _notice = null; return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { _notice = "Could not save: " + error.Message; return false; }
    }

    private void openArchive()
    {
        if (OpenMovie is null) return;
        _gameDataArchiveList ??= GameDataArchives?.Invoke() ?? [];
        if (_gameDataArchiveList.Count > 0)
        {
            _archiveSearch = "";
            _showArchiveBrowser = true;
        }
        else
            pickMovie(true);
    }

    private void selectArchivePath(string path)
    {
        _openMoviePath = path;
        _openArchiveMovie = null;
        if (Path.GetExtension(path).Equals(".nut", StringComparison.OrdinalIgnoreCase))
        {
            _openArchiveMovie = "";
            requestOpenOrClose(false);
            return;
        }
        _archiveMovieNames = ArchiveMovies?.Invoke(path) ?? [];
        if (_archiveMovieNames.Count == 0)
            throw new InvalidOperationException("The archive contains no movies.");
        if (_archiveMovieNames.Count == 1)
        {
            _openArchiveMovie = _archiveMovieNames[0];
            requestOpenOrClose(false);
        }
        else
        {
            _archiveMovieSearch = "";
            _showArchivePicker = true;
        }
    }

    private void pickMovie(bool archive)
    {
        if (_moviePicker is not null || OpenMovie is null) return;
        _pickingArchive = archive;
        try { _moviePicker = _application.PickFileAsync(false, archive ? "Lumen archive or NUT pack" : "Movie package", archive ? "ddp;nut" : "json"); }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { _notice = "Could not open the file picker: " + error.Message; }
    }

    private void pollMovieFiles()
    {
        if (_moviePicker is not { IsCompleted: true } picker) return;
        _moviePicker = null;
        try
        {
            if (picker.GetAwaiter().GetResult() is not { } path) return;
            if (_pickingArchive)
                selectArchivePath(path);
            else
            {
                _openMoviePath = path;
                _openArchiveMovie = null;
                requestOpenOrClose(false);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or ArgumentException or System.Text.Json.JsonException)
        { _notice = "Could not open movie: " + error.Message; }
    }

    private bool confirmWindowClose()
    {
        if (_document?.IsDirty != true) return _previousClose?.Invoke() != false;
        requestOpenOrClose(true);
        return false;
    }

    private void requestOpenOrClose(bool close)
    {
        _closing = close;
        if (_document?.IsDirty == true) _showUnsaved = true;
        else finishOpenOrClose();
    }

    private void finishOpenOrClose()
    {
        try
        {
            if (_closing) _application.RequestQuit();
            else if (_openMoviePath is { } path) OpenMovie?.Invoke(path, _openArchiveMovie);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or ArgumentException or System.Text.Json.JsonException)
        { _notice = "Could not open movie: " + error.Message; }
    }

    private void movieDialogs()
    {
        if (_showUnsaved) { ImGui.OpenPopup("Unsaved changes"); _showUnsaved = false; _unsavedDialogOpen = true; }
        if (ImGui.BeginPopupModal("Unsaved changes", ref _unsavedDialogOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Save changes before " + (_closing ? "closing?" : "opening another movie?"));
            if (ImGui.Button("Save") && saveDocument()) { ImGui.CloseCurrentPopup(); finishOpenOrClose(); }
            ImGui.SameLine();
            if (ImGui.Button("Discard")) { ImGui.CloseCurrentPopup(); finishOpenOrClose(); }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (_showArchiveBrowser) { ImGui.OpenPopup("Open Bandai Lumen archive"); _showArchiveBrowser = false; }
        bool archiveBrowserOpen = true;
        ImGui.SetNextWindowSize(new(520, 460), ImGuiCond.Appearing);
        if (ImGui.BeginPopupModal("Open Bandai Lumen archive", ref archiveBrowserOpen))
        {
            ImGui.SetNextItemWidth(-145);
            ImGui.InputTextWithHint("##archive search", "Search game archives (.ddp)...", ref _archiveSearch, 128);
            ImGui.SameLine();
            if (ImGui.Button("Browse file...", new(-1, 0)))
            {
                ImGui.CloseCurrentPopup();
                pickMovie(true);
            }
            ImGui.Separator();
            ImGui.BeginChild("##archive list", new(0, -ImGui.GetFrameHeightWithSpacing()));
            foreach (var (label, fullPath) in _gameDataArchiveList ?? [])
            {
                if (_archiveSearch.Length > 0 && !label.Contains(_archiveSearch, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable(label))
                {
                    ImGui.CloseCurrentPopup();
                    try { selectArchivePath(fullPath); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or ArgumentException)
                    { _notice = "Could not open archive: " + error.Message; }
                    break;
                }
            }
            ImGui.EndChild();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (_showArchivePicker) { ImGui.OpenPopup("Open Lumen movie"); _showArchivePicker = false; }
        bool moviePickerOpen = true;
        ImGui.SetNextWindowSize(new(440, 380), ImGuiCond.Appearing);
        if (ImGui.BeginPopupModal("Open Lumen movie", ref moviePickerOpen))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##movie search", "Filter movies in archive...", ref _archiveMovieSearch, 128);
            ImGui.Separator();
            ImGui.BeginChild("##archive movies", new(0, -ImGui.GetFrameHeightWithSpacing()));
            foreach (var name in _archiveMovieNames)
            {
                if (_archiveMovieSearch.Length > 0 && !name.Contains(_archiveMovieSearch, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable(name))
                {
                    _openArchiveMovie = name;
                    ImGui.CloseCurrentPopup();
                    requestOpenOrClose(false);
                    break;
                }
            }
            ImGui.EndChild();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }
}
