using System.Numerics;
using ImGuiNET;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Editor;

public sealed partial class MovieInspectorSession
{
    public string? TranslationProjectRoot { get; set; }
    public Action<string>? SetTranslationProject { get; set; }
    public Action? ReloadTranslationStyles { get; set; }
    public Func<TranslationOverviewReport>? ScanTranslationOverview { get; set; }

    /// <summary>Started as the Translation Studio (--translate): its own menus and overview home, no skin pages.</summary>
    public bool TranslationStudio { get; set; }

    private Task<TranslationOverviewReport>? _overviewScan;
    private TranslationOverviewReport? _overviewReport;
    private string? _overviewError;
    private string _overviewSearch = "";
    private Task<string?>? _projectFolderPicker;
    private Task<string?>? _copyProjectPicker;
    private Task<string?>? _shareZipPicker;
    private Task<string?>? _mergeProjectPicker;
    private (string SourceFolder, TranslationMergeResult Preview)? _pendingMerge;
    private bool _showMergeModal;
    private static readonly Vector2 PreviewBox = new(256, 72); // one thumbnail; original above, translation below
    // Before/after thumbnails of the shown report's translations, uploaded on first draw, released with the report.
    private readonly Dictionary<TranslationPreview, RenderTextureId> _previewTextures = new(ReferenceEqualityComparer.Instance);

    private void releasePreviews()
    {
        foreach (var texture in _previewTextures.Values) _application.ReleaseTexture(texture);
        _previewTextures.Clear();
    }

    // A thumbnail fitted in a box (aspect kept); hovering shows it full size.
    private void previewImage(TranslationPreview? preview, Vector2 box)
    {
        if (preview is null)
        {
            ImGui.Dummy(box);
            return;
        }
        if (!_previewTextures.TryGetValue(preview, out var texture))
            _previewTextures[preview] = texture = _application.UploadRgba8((uint)preview.Width, (uint)preview.Height, preview.Rgba);
        var scale = Math.Min(box.X / preview.Width, box.Y / preview.Height);
        var size = new Vector2(preview.Width, preview.Height) * Math.Min(1, scale);
        var at = ImGui.GetCursorPos();
        ImGui.SetCursorPos(at + (box - size) / 2);
        ImGui.Image((nint)texture.Value, size);
        if (ImGui.IsItemHovered() && ImGui.BeginTooltip())
        {
            var big = Math.Min(1, 512f / Math.Max(preview.Width, preview.Height));
            ImGui.Image((nint)texture.Value, new Vector2(preview.Width, preview.Height) * big);
            ImGui.TextDisabled($"{preview.Width}x{preview.Height}");
            ImGui.EndTooltip();
        }
        ImGui.SetCursorPos(at);
        ImGui.Dummy(box);
    }

    public void ShowTranslationOverview()
    {
        _page = Page.Translation;
        startOverviewScan();
    }

    private void startOverviewScan()
    {
        if (ScanTranslationOverview is not { } scan || _overviewScan is not null) return;
        _overviewError = null;
        _overviewScan = Task.Run(scan);
    }

    private void startPickTranslationProject()
    {
        if (_projectFolderPicker is not null || SetTranslationProject is null) return;
        attempt(() => _projectFolderPicker = _application.PickFolderAsync(TranslationProjectRoot));
    }

    private void startCopyTranslationProject()
    {
        if (_copyProjectPicker is not null || SetTranslationProject is null || TranslationProjectRoot is null) return;
        attempt(() => _copyProjectPicker = _application.PickFolderAsync(TranslationProjectRoot));
    }

    private void startShareTranslationZip()
    {
        if (_shareZipPicker is not null || TranslationProjectRoot is null) return;
        attempt(() => _shareZipPicker = _application.PickFileAsync(true, "Shareable translation project", "zip", TranslationProjectRoot));
    }

    private void startMergeTranslationProject(bool fromZip = false)
    {
        if (_mergeProjectPicker is not null || TranslationProjectRoot is null) return;
        attempt(() => _mergeProjectPicker = fromZip
            ? _application.PickFileAsync(false, "Translation project zip", "zip", TranslationProjectRoot)
            : _application.PickFolderAsync(TranslationProjectRoot));
    }

    private void finishMerge(string sourceFolder, bool overwriteConflicts)
    {
        if (TranslationProjectRoot is null) return;
        attempt(() =>
        {
            var result = TranslationProject.Merge(sourceFolder, TranslationProjectRoot, overwriteConflicts);
            ReloadTranslationStyles?.Invoke();
            var parts = new List<string>();
            if (result.AddedOverrides > 0) parts.Add($"{result.AddedOverrides} added");
            if (result.OverwrittenOverrides > 0) parts.Add($"{result.OverwrittenOverrides} overwritten");
            if (result.KeptExistingOverrides > 0) parts.Add($"{result.KeptExistingOverrides} kept existing");
            if (result.IdenticalOverrides > 0) parts.Add($"{result.IdenticalOverrides} identical");
            if (result.AddedStyles > 0) parts.Add($"{result.AddedStyles} styles");
            if (result.AddedFonts > 0) parts.Add($"{result.AddedFonts} fonts");
            _packStatus = parts.Count > 0 ? "Merged: " + string.Join(", ", parts) : "Merge: nothing new to import.";
            _overviewReport = null;
            if (_page == Page.Translation) startOverviewScan();
        });
    }

    private void pollTranslationProject()
    {
        if (_overviewScan is { IsCompleted: true } scan)
        {
            _overviewScan = null;
            try
            {
                releasePreviews();
                _overviewReport = scan.GetAwaiter().GetResult();
                _overviewError = null;
            }
            catch (Exception error)
            {
                _overviewError = error.Message;
            }
        }
        if (_projectFolderPicker is { IsCompleted: true } pickedProject)
        {
            _projectFolderPicker = null;
            attempt(() =>
            {
                if (pickedProject.GetAwaiter().GetResult() is { } folder && SetTranslationProject is { } setProject)
                {
                    setProject(folder);
                    _packStatus = $"Translation project: {TranslationProjectRoot}";
                    _overviewReport = null;
                    if (_page == Page.Translation) startOverviewScan();
                }
            });
        }
        if (_copyProjectPicker is { IsCompleted: true } pickedCopy)
        {
            _copyProjectPicker = null;
            attempt(() =>
            {
                if (pickedCopy.GetAwaiter().GetResult() is { } folder && TranslationProjectRoot is { } current && SetTranslationProject is { } setProject)
                {
                    var copied = TranslationProject.CopyTo(current, folder);
                    setProject(folder);
                    _packStatus = $"Copied {copied.AddedOverrides + copied.OverwrittenOverrides} translations to {TranslationProjectRoot}";
                    _overviewReport = null;
                    if (_page == Page.Translation) startOverviewScan();
                }
            });
        }
        if (_shareZipPicker is { IsCompleted: true } pickedZip)
        {
            _shareZipPicker = null;
            attempt(() =>
            {
                if (pickedZip.GetAwaiter().GetResult() is { } zipPath && TranslationProjectRoot is { } current)
                {
                    int files = TranslationProject.ExportZip(current, zipPath);
                    _packStatus = $"Shared project ({files} files) to {Path.GetFileName(Path.HasExtension(zipPath) ? zipPath : zipPath + ".zip")}";
                }
            });
        }
        if (_mergeProjectPicker is { IsCompleted: true } pickedMerge)
        {
            _mergeProjectPicker = null;
            attempt(() =>
            {
                if (pickedMerge.GetAwaiter().GetResult() is { } folder && TranslationProjectRoot is { } current)
                {
                    var preview = TranslationProject.PreviewMerge(folder, current);
                    if (preview.ConflictKeys.Count == 0)
                        finishMerge(folder, overwriteConflicts: false);
                    else
                    {
                        _pendingMerge = (folder, preview);
                        _showMergeModal = true;
                    }
                }
            });
        }
    }

    private void translationMergeModal()
    {
        if (_showMergeModal)
        {
            ImGui.OpenPopup("Merge translation project");
            _showMergeModal = false;
        }
        if (_pendingMerge is not { } pending) return;
        bool open = true;
        ImGui.SetNextWindowSize(new(520, 0), ImGuiCond.Appearing);
        if (ImGui.BeginPopupModal("Merge translation project", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            var p = pending.Preview;
            ImGui.TextWrapped($"Merging from: {pending.SourceFolder}");
            ImGui.Spacing();
            ImGui.TextUnformatted($"New translations: {p.AddedOverrides}");
            ImGui.TextUnformatted($"Already identical: {p.IdenticalOverrides}");
            ImGui.TextColored(new(1, .75f, .3f, 1), $"Conflicts (different edits to the same texture): {p.ConflictKeys.Count}");
            if (p.AddedStyles > 0 || p.AddedFonts > 0)
                ImGui.TextUnformatted($"New text styles: {p.AddedStyles}, new fonts: {p.AddedFonts}");
            ImGui.Spacing();
            ImGui.BeginChild("##merge conflicts", new(480, Math.Min(160, 24 + p.ConflictKeys.Count * 20)), ImGuiChildFlags.Borders);
            foreach (var key in p.ConflictKeys)
                ImGui.TextUnformatted(key);
            ImGui.EndChild();
            ImGui.Spacing();
            if (ImGui.Button("Merge (keep mine on conflicts)"))
            {
                _pendingMerge = null;
                ImGui.CloseCurrentPopup();
                finishMerge(pending.SourceFolder, overwriteConflicts: false);
            }
            ImGui.SameLine();
            if (ImGui.Button("Merge (use theirs on conflicts)"))
            {
                _pendingMerge = null;
                ImGui.CloseCurrentPopup();
                finishMerge(pending.SourceFolder, overwriteConflicts: true);
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _pendingMerge = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        else if (!open)
            _pendingMerge = null;
    }

    private void translationOverviewPage(Vector2 size)
    {
        var top = translationMenuBar();
        if (panel("##translation overview", new(0, top, size.X, size.Y - top),
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            ImGui.SeparatorText("Translation Project");
            var projectRoot = TranslationProjectRoot ?? "(none)";
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Project folder:");
            ImGui.SameLine();
            ImGui.TextColored(new(.7f, .88f, 1f, 1f), projectRoot);
            ImGui.Separator();

            if (_overviewError is not null)
                ImGui.TextColored(new(1, .45f, .35f, 1), $"Scan failed: {_overviewError}");

            if (_overviewScan is not null && _overviewReport is null)
            {
                ImGui.TextDisabled("Scanning game .ddp and .nut archives to map saved translations...");
            }
            else if (_overviewReport is { Overrides.Count: 0 })
            {
                ImGui.Spacing();
                ImGui.TextDisabled("No translations in this project yet.");
                ImGui.BeginDisabled(OpenMovie is null);
                if (ImGui.Button("Open a game archive (.ddp / .nut)...", new(320, 0))) openArchive();
                ImGui.EndDisabled();
            }
            else if (_overviewReport is { } report)
            {
                ImGui.TextUnformatted(
                    $"{report.Overrides.Count} translation{(report.Overrides.Count == 1 ? "" : "s")}  ·  " +
                    $"{report.Archives.Count} affected archive{(report.Archives.Count == 1 ? "" : "s")} " +
                    $"({report.TotalAffectedSlots} texture slot{(report.TotalAffectedSlots == 1 ? "" : "s")})" +
                    (report.UnmatchedOverrides > 0 ? $"  ·  {report.UnmatchedOverrides} unmatched" : "") +
                    $"  (scanned {report.ScannedArchives} archives)");

                ImGui.SetNextItemWidth(340);
                ImGui.InputTextWithHint("##overview search", "Filter by translated text, .ddp archive, or size...", ref _overviewSearch, 128);
                if (_overviewSearch.Length > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Clear")) _overviewSearch = "";
                }
                ImGui.Spacing();

                var byKey = report.Overrides.ToDictionary(static o => o.Key, StringComparer.Ordinal);
                bool matchesSearch(TranslationOverrideEntry entry) =>
                    _overviewSearch.Length == 0
                    || entry.Summary.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase)
                    || entry.Kind.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase)
                    || $"{entry.Width}x{entry.Height}".Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase)
                    || entry.Key.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase)
                    || entry.Matches.Any(m => m.RelativePath.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase));

                bool archiveMatchesSearch(TranslationArchiveSummary archive) =>
                    _overviewSearch.Length == 0
                    || archive.RelativePath.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase)
                    || archive.OverrideKeys.Any(k => byKey.TryGetValue(k, out var e) && matchesSearch(e));

                if (ImGui.BeginTabBar("##translation overview tabs"))
                {
                    var visibleArchives = report.Archives.Where(archiveMatchesSearch).ToArray();
                    if (ImGui.BeginTabItem($"Affected archives ({visibleArchives.Length})###archives tab"))
                    {
                        ImGui.BeginChild("##archives scroll", Vector2.Zero);
                        if (visibleArchives.Length == 0)
                        {
                            ImGui.TextDisabled("No affected archives match the current filter.");
                        }
                        else if (ImGui.BeginTable("##archives table", 4,
                            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY))
                        {
                            ImGui.TableSetupScrollFreeze(0, 1);
                            ImGui.TableSetupColumn("Archive", ImGuiTableColumnFlags.WidthStretch, 0.35f);
                            ImGui.TableSetupColumn("Slots", ImGuiTableColumnFlags.WidthFixed, 95);
                            ImGui.TableSetupColumn("Translations", ImGuiTableColumnFlags.WidthStretch, 0.65f);
                            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 64);
                            ImGui.TableHeadersRow();

                            foreach (var archive in visibleArchives)
                            {
                                ImGui.TableNextRow();
                                ImGui.PushID(archive.RelativePath);

                                ImGui.TableSetColumnIndex(0);
                                bool expanded = ImGui.TreeNodeEx(
                                    $"{(archive.IsNut ? "[NUT] " : "[DDP] ")}{archive.RelativePath}",
                                    ImGuiTreeNodeFlags.SpanFullWidth);

                                ImGui.TableSetColumnIndex(1);
                                ImGui.TextUnformatted($"{archive.TranslatedSlots} / {archive.TotalTextures}");

                                ImGui.TableSetColumnIndex(2);
                                var previewItems = archive.OverrideKeys
                                    .Select(k => byKey.TryGetValue(k, out var e) ? e.Summary : k)
                                    .Take(4);
                                var previewText = string.Join(" · ", previewItems);
                                if (archive.OverrideKeys.Count > 4)
                                    previewText += $" (+{archive.OverrideKeys.Count - 4} more)";
                                ImGui.TextUnformatted(previewText);

                                ImGui.TableSetColumnIndex(3);
                                ImGui.BeginDisabled(OpenMovie is null);
                                if (ImGui.SmallButton("Open"))
                                    attempt(() => selectArchivePath(archive.FullPath));
                                ImGui.EndDisabled();

                                if (expanded)
                                {
                                    foreach (var key in archive.OverrideKeys)
                                    {
                                        if (!byKey.TryGetValue(key, out var entry)) continue;
                                        ImGui.TableNextRow();
                                        ImGui.TableSetColumnIndex(0);
                                        ImGui.Indent(16);
                                        ImGui.TextDisabled($"{entry.Width}x{entry.Height}  [{entry.Kind}]");
                                        ImGui.Unindent(16);
                                        ImGui.TableSetColumnIndex(1);
                                        var match = entry.Matches.FirstOrDefault(m => m.RelativePath == archive.RelativePath);
                                        if (match is not null && match.SlotCount > 1)
                                            ImGui.TextDisabled($"{match.SlotCount} slots");
                                        ImGui.TableSetColumnIndex(2);
                                        ImGui.TextWrapped(entry.Summary);
                                    }
                                    ImGui.TreePop();
                                }

                                ImGui.PopID();
                            }
                            ImGui.EndTable();
                        }
                        ImGui.EndChild();
                        ImGui.EndTabItem();
                    }

                    var visibleOverrides = report.Overrides.Where(matchesSearch).ToArray();
                    if (ImGui.BeginTabItem($"All translations ({visibleOverrides.Length})###overrides tab"))
                    {
                        ImGui.BeginChild("##overrides scroll", Vector2.Zero);
                        if (visibleOverrides.Length == 0)
                        {
                            ImGui.TextDisabled("No translations match the current filter.");
                        }
                        else if (ImGui.BeginTable("##overrides table", 6,
                            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY))
                        {
                            ImGui.TableSetupScrollFreeze(0, 1);
                            ImGui.TableSetupColumn("Original / Translated", ImGuiTableColumnFlags.WidthFixed, PreviewBox.X + 8);
                            ImGui.TableSetupColumn("Kind", ImGuiTableColumnFlags.WidthFixed, 105);
                            ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, 80);
                            ImGui.TableSetupColumn("Translation", ImGuiTableColumnFlags.WidthStretch, 0.45f);
                            ImGui.TableSetupColumn("Affected archives", ImGuiTableColumnFlags.WidthStretch, 0.55f);
                            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 68);
                            ImGui.TableHeadersRow();

                            string? deletePath = null;
                            foreach (var entry in visibleOverrides)
                            {
                                var rowHeight = 2 * PreviewBox.Y + 4 + 2 * ImGui.GetStyle().CellPadding.Y;
                                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
                                ImGui.PushID(entry.Key);
                                // The other cells' first line sits level with the middle of the two thumbnails.
                                void middle() => ImGui.SetCursorPosY(ImGui.GetCursorPosY() + PreviewBox.Y + 2 - ImGui.GetFrameHeight() / 2);

                                ImGui.TableSetColumnIndex(0);
                                previewImage(entry.Original, PreviewBox);
                                ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + 4);
                                previewImage(entry.Replaced, PreviewBox);

                                ImGui.TableSetColumnIndex(1);
                                middle();
                                ImGui.AlignTextToFramePadding();
                                ImGui.TextUnformatted(entry.Kind);

                                ImGui.TableSetColumnIndex(2);
                                middle();
                                ImGui.AlignTextToFramePadding();
                                ImGui.TextDisabled($"{entry.Width}x{entry.Height}");

                                ImGui.TableSetColumnIndex(3);
                                middle();
                                ImGui.AlignTextToFramePadding();
                                ImGui.TextWrapped(entry.Summary);

                                ImGui.TableSetColumnIndex(4);
                                middle();
                                if (entry.Matches.Count == 0)
                                {
                                    ImGui.TextColored(new(1, .65f, .3f, 1), "Unmatched");
                                }
                                else
                                {
                                    for (int i = 0; i < entry.Matches.Count; i++)
                                    {
                                        var m = entry.Matches[i];
                                        var btnLabel = m.SlotCount > 1 ? $"{m.RelativePath} ({m.SlotCount})" : m.RelativePath;
                                        // Wrap to the next line when the button would run past the column.
                                        var buttonWidth = ImGui.CalcTextSize(btnLabel).X + 2 * ImGui.GetStyle().FramePadding.X;
                                        if (i > 0)
                                        {
                                            ImGui.SameLine(0, 4);
                                            if (ImGui.GetContentRegionAvail().X < buttonWidth) ImGui.NewLine();
                                        }
                                        ImGui.BeginDisabled(OpenMovie is null);
                                        if (ImGui.SmallButton($"{btnLabel}##open_{i}"))
                                            attempt(() => selectArchivePath(m.FullPath));
                                        ImGui.EndDisabled();
                                    }
                                }

                                ImGui.TableSetColumnIndex(5);
                                middle();
                                if (ImGui.SmallButton("Remove"))
                                    deletePath = entry.FullPath;

                                ImGui.PopID();
                            }
                            ImGui.EndTable();

                            if (deletePath is not null)
                            {
                                attempt(() =>
                                {
                                    if (File.Exists(deletePath)) File.Delete(deletePath);
                                    ReloadTranslationStyles?.Invoke();
                                    _overviewReport = null;
                                    startOverviewScan();
                                });
                            }
                        }
                        ImGui.EndChild();
                        ImGui.EndTabItem();
                    }

                    ImGui.EndTabBar();
                }
            }
        }
        ImGui.End();
        translationMergeModal();
        movieDialogs();
    }

    // Both Translation Studio pages: the overview (home) and an open archive. Commands live here only; the pages show data.
    private float translationMenuBar()
    {
        var height = ImGui.GetFrameHeight();
        if (!ImGui.BeginMainMenuBar()) return height;
        height = ImGui.GetWindowSize().Y;
        bool archiveOpen = _page != Page.Translation && _document is not null;
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("Open archive (.ddp / .nut)...", "Ctrl+O", false, OpenMovie is not null)) openArchive();
            if (archiveOpen && ExportAllTexturesPng is not null
                && ImGui.MenuItem("Export all archive textures as PNG...", "", false, _allPngExportPicker is null))
                attempt(() => _allPngExportPicker = (_application.PickFolderAsync(_lastExportDir), _document!));
            if (archiveOpen && ImGui.MenuItem("Close archive")) ShowTranslationOverview();
            ImGui.Separator();
            if (ImGui.MenuItem("Quit")) requestOpenOrClose(true);
            ImGui.EndMenu();
        }
        translationProjectMenu();
        ImGui.Separator();
        if (archiveOpen)
        {
            if (ImGui.MenuItem("< Overview")) ShowTranslationOverview();
            ImGui.TextDisabled($"/  {_title}");
        }
        else ImGui.TextDisabled($"Overview  ·  {Path.GetFileName(Path.TrimEndingDirectorySeparator(TranslationProjectRoot ?? ""))}");
        if (_notice is not null || ScriptErrors.Count > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(new(1, .45f, .35f, 1), _notice ?? $"{ScriptErrors.Count} script error(s): {ScriptErrors[0].Message}");
        }
        if (_packStatus is not null) ImGui.TextDisabled(_packStatus);
        ImGui.EndMainMenuBar();
        var title = archiveOpen ? $"Waddamburo Translation Studio — {_title}" : "Waddamburo Translation Studio";
        if (_windowTitle != title) { _application.SetWindowTitle(title); _windowTitle = title; }
        return height;
    }
}
