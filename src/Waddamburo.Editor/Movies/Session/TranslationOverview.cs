using System.Numerics;
using ImGuiNET;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Editor;

public sealed partial class MovieInspectorSession
{
    private static readonly string[] StyleKeys = ["style", "appearanceStyle", "appearance"];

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
    /// <summary>
    /// Renders an override (its key, its bytes) over an original texture in the Studio's language, with the text and
    /// styles of the project at the last argument (over this project's; null: this project's alone). Null result: no
    /// text in this language (the original shows) or it does not render.
    /// </summary>
    public Func<string, byte[], TranslationPreview, string?, TranslationPreview?>? RenderTranslation { get; set; }

    /// <summary>The project's text per language; its <c>Language</c> is the one being edited.</summary>
    public TranslationStrings? TranslationStrings { get; set; }

    /// <summary>Switches the language being edited (and exported).</summary>
    public Action<string>? SetTranslationLanguage { get; set; }

    /// <summary>Starts Waddamburo on the current project and language, to see the translation in the game.</summary>
    public Action? LaunchGame { get; set; }

    /// <summary>Turns the running game's pick mode on: the texture clicked there opens here.</summary>
    public Action? PickInGame { get; set; }

    /// <summary>Whether the game started by <see cref="LaunchGame"/> is still running.</summary>
    public Func<bool>? GameRunning { get; set; }

    private string _newLanguage = "";

    /// <summary>The open archive's texture whose replacement has this key (null: none in this movie).</summary>
    public Func<string, string?>? TextureForKey { get; set; }

    // An Edit click on the overview: the replacement to open in the text composition editor once its archive is open
    // (the document shown when it was clicked: the one to wait past).
    private (string Key, MovieDocument? Before)? _pendingComposition;
    private string? _autoOpenComposition;

    // Textures picked in the game (its inspect mode), from the game's output thread: opened here a frame later.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Archive, string Movie, int Texture)> _reveals = new();
    private (int Texture, MovieDocument? Before)? _pendingTexture;

    /// <summary>Opens an archive's movie and selects one of its textures (by index); safe from any thread.</summary>
    public void Reveal(string archive, string movie, int texture) => _reveals.Enqueue((archive, movie, texture));

    private void pollReveals()
    {
        if (_reveals.TryDequeue(out var reveal))
        {
            if (_document is not null && _page != Page.Translation && _openMoviePath == reveal.Archive && _openArchiveMovie == reveal.Movie)
                selectTextureAt(reveal.Texture);
            else
            {
                _pendingTexture = (reveal.Texture, _document);
                _openMoviePath = reveal.Archive;
                _openArchiveMovie = reveal.Movie;
                requestOpenOrClose(false);
            }
            _application.RaiseWindow();
        }
        if (_pendingTexture is { } pending && _document is not null && !ReferenceEquals(_document, pending.Before))
        {
            _pendingTexture = null;
            selectTextureAt(pending.Texture);
        }
    }

    private void selectTextureAt(int index)
    {
        var names = _document!.Root["textures"]!.AsObject().Select(static entry => entry.Key).ToList();
        if (index < names.Count) selectAsset("textures", names[index]);
        else _notice = $"Texture {index} is one the game made itself (not in the archive).";
    }

    private void editTranslation(TranslationOverrideEntry entry)
    {
        if (entry.Matches.Count == 0 || OpenMovie is null) return;
        _pendingComposition = (entry.Key, _document);
        attempt(() => selectArchivePath(entry.Matches.MaxBy(static m => m.SlotCount)!.FullPath));
    }

    // Called each frame: once the archive is open, select the texture and open its text composition.
    private void pollPendingComposition()
    {
        pollReveals();
        if (_pendingComposition is not { } pending || ReferenceEquals(_document, pending.Before) || _document is null) return;
        _pendingComposition = null;
        if (TextureForKey?.Invoke(pending.Key) is { } name)
        {
            selectAsset("textures", name);
            _autoOpenComposition = name;
        }
        else _notice = "That texture is not in this movie: open the archive's other movie.";
    }

    private bool editButton(TranslationOverrideEntry entry)
    {
        ImGui.BeginDisabled(entry.Matches.Count == 0 || OpenMovie is null);
        bool clicked = ImGui.SmallButton("Edit");
        ImGui.EndDisabled();
        ImGui.SetItemTooltip(entry.Matches.Count == 0 ? "Not found in the game data." : "Open its archive and edit the text composition.");
        if (clicked) editTranslation(entry);
        return clicked;
    }

    // The Text tab: every text box of the project, one row each, edited in the Studio's language.
    private readonly Dictionary<string, string> _stringEdits = new(StringComparer.Ordinal); // "key#id" -> text being typed
    private readonly Dictionary<string, TranslationPreview?> _textPreviews = new(StringComparer.Ordinal); // re-rendered after an edit
    private (TranslationOverviewReport Report, (TranslationOverrideEntry Entry, string[] Ids)[] Rows)? _textRows;
    private bool _missingOnly;

    // One row per replacement with text: its text boxes' ids, in the composition's order.
    private (TranslationOverrideEntry Entry, string[] Ids)[] textRows(TranslationOverviewReport report)
    {
        if (_textRows is { } cached && cached.Report == report) return cached.Rows;
        var rows = new List<(TranslationOverrideEntry, string[])>();
        foreach (var entry in report.Overrides)
        {
            try
            {
                var bytes = File.ReadAllBytes(entry.FullPath);
                if (bytes is not [(byte)'{', ..]) continue;
                var composition = TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(bytes), Math.Max(1, entry.Width), Math.Max(1, entry.Height));
                var ids = composition.Boxes.Where(static b => !b.IsShape && b.Id.Length > 0).Select(static b => b.Id).ToArray();
                if (ids.Length > 0) rows.Add((entry, ids));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException) { }
        }
        _textRows = (report, rows.ToArray());
        return _textRows.Value.Rows;
    }

    private void textTab(TranslationOverviewReport report, TranslationStrings strings, Func<string, bool> matches)
    {
        var rows = textRows(report);
        string language = strings.Language, fallback = strings.Fallback;
        bool translating = language != fallback;
        int total = rows.Sum(static r => r.Ids.Length);
        int done = rows.Sum(r => r.Ids.Count(id => strings.Get(language, r.Entry.Key, id) is not null));
        ImGui.Checkbox("Missing only", ref _missingOnly);
        ImGui.SameLine(0, 16);
        ImGui.TextDisabled($"{done} / {total} texts in {language}" + (translating ? $" (the rest show the {fallback} text)" : ""));
        if (rows.Length == 0)
        {
            ImGui.TextDisabled("No text boxes yet: open an archive and edit a texture's text composition.");
            return;
        }
        if (!ImGui.BeginTable("##text table", translating ? 3 : 2,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn($"Preview ({language})", ImGuiTableColumnFlags.WidthFixed, PreviewBox.X + 8);
        if (translating) ImGui.TableSetupColumn($"{fallback} (fallback)", ImGuiTableColumnFlags.WidthStretch, .8f);
        ImGui.TableSetupColumn(language, ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableHeadersRow();
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        foreach (var (entry, ids) in rows)
        {
            var texts = ids.Select(id => strings.Get(language, entry.Key, id)).ToArray();
            var fallbackTexts = ids.Select(id => strings.Get(fallback, entry.Key, id) ?? "").ToArray();
            if (_missingOnly && texts.All(static t => t is not null)) continue;
            if (!matches(entry.Key) && !texts.Any(t => matches(t ?? "")) && !fallbackTexts.Any(matches)) continue;
            // Each box gets a field two lines tall at least; together they fill the preview's height.
            var fieldHeight = Math.Max(ImGui.GetTextLineHeight() * 2 + ImGui.GetStyle().FramePadding.Y * 2,
                (PreviewBox.Y - spacing * (ids.Length - 1)) / ids.Length);
            ImGui.TableNextRow();
            ImGui.PushID(entry.Key);
            ImGui.TableSetColumnIndex(0);
            previewImage(_textPreviews.TryGetValue(entry.Key, out var edited) ? edited : entry.Replaced, PreviewBox);
            editButton(entry);
            if (translating)
            {
                // Each English text level with its field.
                ImGui.TableSetColumnIndex(1);
                ImGui.PushTextWrapPos(0);
                for (int i = 0; i < ids.Length; i++)
                {
                    var top = ImGui.GetCursorPosY();
                    ImGui.TextDisabled(fallbackTexts[i].Length > 0 ? fallbackTexts[i] : "(none)");
                    // Pad with an item (ImGui asserts on a bare cursor move past the content).
                    var pad = top + fieldHeight + spacing - ImGui.GetCursorPosY();
                    if (pad > spacing) ImGui.Dummy(new(1, pad - spacing));
                }
                ImGui.PopTextWrapPos();
            }
            ImGui.TableSetColumnIndex(translating ? 2 : 1);
            for (int i = 0; i < ids.Length; i++)
            {
                var id = ids[i];
                var editKey = entry.Key + "#" + id;
                ImGui.PushID(id);
                var buffer = _stringEdits.TryGetValue(editKey, out var typing) ? typing : texts[i] ?? "";
                // Enter saves (a caption rarely wants a line break: Ctrl+Enter for one).
                if (ImGui.InputTextMultiline("##text", ref buffer, 4096, new(-1, fieldHeight), ImGuiInputTextFlags.CtrlEnterForNewLine))
                    _stringEdits[editKey] = buffer;
                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    _stringEdits.Remove(editKey);
                    attempt(() =>
                    {
                        var typed = buffer.Trim();
                        strings.Set(language, entry.Key, id, typed.Length == 0 ? null : typed);
                        if (entry.Original is { } original && RenderTranslation is { } render)
                            _textPreviews[entry.Key] = render(entry.Key, File.ReadAllBytes(entry.FullPath), original, null);
                        ReloadTranslationStyles?.Invoke(); // the open archive's textures draw the new text
                    });
                }
                if (texts[i] is null && translating && ImGui.IsItemHovered()) ImGui.SetTooltip($"Not translated: the {fallback} text shows. Type to translate.");
                ImGui.PopID();
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    // The Language menu: switch the language being edited, or start a new one.
    private void languageMenu()
    {
        if (TranslationStrings is not { } strings || SetTranslationLanguage is null) return;
        bool add = false;
        if (ImGui.BeginMenu($"Language: {strings.Language}"))
        {
            foreach (var language in strings.Languages)
                if (ImGui.MenuItem(language + (language == strings.Fallback ? "  (fallback)" : ""), "", language == strings.Language)
                    && language != strings.Language)
                    switchLanguage(language);
            ImGui.Separator();
            add = ImGui.MenuItem("Add language...");
            ImGui.EndMenu();
        }
        if (add) { _newLanguage = ""; ImGui.OpenPopup("Add language"); }
        if (ImGui.BeginPopupModal("Add language", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Language code (as in Waddamburo's language setting, e.g. it, de, pt-br):");
            ImGui.SetNextItemWidth(160);
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            bool enter = ImGui.InputText("##code", ref _newLanguage, 16, ImGuiInputTextFlags.EnterReturnsTrue);
            var code = _newLanguage.Trim().ToLowerInvariant();
            bool valid = code.Length > 0 && code.All(static c => char.IsAsciiLetterLower(c) || c == '-');
            ImGui.BeginDisabled(!valid);
            if (ImGui.Button("Add") || enter && valid) { switchLanguage(code); ImGui.CloseCurrentPopup(); }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void switchLanguage(string language)
    {
        SetTranslationLanguage!(language);
        _stringEdits.Clear();
        _overviewReport = null;
        startOverviewScan();
    }

    // A merge waiting on the user's choices: its source folder (Temporary: an extracted .zip, deleted afterwards).
    private (string SourceFolder, string? Temporary, TranslationMergeResult Preview, MergeRow[] Rows)? _pendingMerge;
    private readonly Dictionary<string, bool> _mergeTheirs = new(StringComparer.Ordinal); // conflict id -> take theirs

    private sealed record MergeRow(TranslationMergeConflict Conflict, string Label, string Detail,
        TranslationPreview? Original, TranslationPreview? Mine, TranslationPreview? Theirs, string MineText, string TheirsText,
        string[] MineStyles, string[] TheirsStyles);

    // The text style names a composition's boxes use (style, appearanceStyle, legacy appearance).
    // ponytail: rich-text style tags inside the text are not read.
    private static string[] stylesUsed(byte[] bytes)
    {
        if (bytes is not [(byte)'{', ..]) return [];
        try
        {
            return (System.Text.Json.Nodes.JsonNode.Parse(bytes)?["Boxes"] as System.Text.Json.Nodes.JsonArray ?? [])
                .Select(box => box?["Settings"] as System.Text.Json.Nodes.JsonObject)
                .SelectMany(settings => StyleKeys
                    .Select(key => settings?[key] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var name) ? name : null))
                .OfType<string>().Distinct().ToArray();
        }
        catch (System.Text.Json.JsonException) { return []; }
    }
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

    private void finishMerge(string sourceFolder, Func<TranslationMergeConflict, bool> takeTheirs)
    {
        if (TranslationProjectRoot is null) return;
        attempt(() =>
        {
            var result = TranslationProject.Merge(sourceFolder, TranslationProjectRoot, takeTheirs);
            TranslationStrings?.Reload();
            TranslationStrings?.Migrate(); // replacements merged from a project made before languages
            ReloadTranslationStyles?.Invoke();
            var parts = new List<string>();
            if (result.AddedOverrides > 0) parts.Add($"{result.AddedOverrides} added");
            if (result.OverwrittenOverrides > 0) parts.Add($"{result.OverwrittenOverrides} overwritten");
            if (result.KeptExistingOverrides > 0) parts.Add($"{result.KeptExistingOverrides} kept existing");
            if (result.IdenticalOverrides > 0) parts.Add($"{result.IdenticalOverrides} identical");
            if (result.AddedStyles > 0) parts.Add($"{result.AddedStyles} styles");
            if (result.AddedFonts > 0) parts.Add($"{result.AddedFonts} fonts");
            if (result.AddedTexts > 0) parts.Add($"{result.AddedTexts} texts");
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
                _textPreviews.Clear();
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
                if (pickedMerge.GetAwaiter().GetResult() is { } picked && TranslationProjectRoot is { } current)
                {
                    var (folder, temporary) = picked.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(picked)
                        ? TranslationProject.ExtractZip(picked) : (picked, null);
                    try
                    {
                        var preview = TranslationProject.PreviewMerge(folder, current);
                        if (preview.Conflicts.Count == 0)
                        {
                            finishMerge(folder, static _ => false);
                            if (temporary is not null) Directory.Delete(temporary, true);
                        }
                        else
                        {
                            _mergeTheirs.Clear();
                            _pendingMerge = (folder, temporary, preview, preview.Conflicts.Select(c => mergeRow(c, folder)).ToArray());
                            _showMergeModal = true;
                        }
                    }
                    catch
                    {
                        if (temporary is not null) Directory.Delete(temporary, true);
                        throw;
                    }
                }
            });
        }
    }

    // What a conflict row shows: textures as original / mine / theirs thumbnails (when the overview found the original
    // in the game data), styles and fonts as their JSON, font files by size.
    // Each side is drawn as its author sees it: mine with this project's text styles, theirs with theirs.
    private MergeRow mergeRow(TranslationMergeConflict conflict, string sourceFolder)
    {
        static string kb(string path) => $"{new FileInfo(path).Length / 1024.0:0.#} KB";
        switch (conflict.Kind)
        {
            case TranslationConflictKind.Texture:
            {
                int width = 0, height = 0;
                if (conflict.Key.Split('/')[0].Split('x') is [var w, var h]) { width = int.TryParse(w, out var parsedWidth) ? parsedWidth : 0; height = int.TryParse(h, out var parsedHeight) ? parsedHeight : 0; }
                var entry = _overviewReport?.Overrides.FirstOrDefault(e => e.Key == conflict.Key);
                byte[] mine = File.ReadAllBytes(conflict.Mine), theirs = File.ReadAllBytes(conflict.Theirs);
                TranslationPreview? theirsPreview = null;
                if (entry?.Original is { } original && RenderTranslation is { } render)
                    try { theirsPreview = render(conflict.Key, theirs, original, sourceFolder); }
                    catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException) { }
                string describe(byte[] bytes) => TranslationProject.DescribeOverride(bytes, width, height).Summary;
                var where = entry is { Matches.Count: > 0 } ? string.Join(", ", entry.Matches.Select(m => m.RelativePath)) : "not found in the game data";
                return new(conflict, $"Texture {width}x{height}", where, entry?.Original, entry?.Replaced, theirsPreview,
                    describe(TranslationStrings?.Localize(conflict.Key, mine) ?? mine),
                    describe(new TranslationStrings(sourceFolder) { Language = TranslationStrings?.Language ?? TranslationStrings.DefaultFallback }.Localize(conflict.Key, theirs) ?? theirs),
                    stylesUsed(mine), stylesUsed(theirs));
            }
            case TranslationConflictKind.Text:
            {
                var (language, where) = conflict.Key.Split(' ', 2) is [var l, var w] ? (l, w) : ("", conflict.Key);
                return new(conflict, $"Text ({language})", where, null, null, null, conflict.Mine, conflict.Theirs, [], []);
            }
            case TranslationConflictKind.FontFile:
                return new(conflict, "Font file", "fonts/" + conflict.Key, null, null, null, kb(conflict.Mine), kb(conflict.Theirs), [], []);
            default:
                return new(conflict, conflict.Kind == TranslationConflictKind.Style ? "Text style" : "Font", conflict.Key, null, null, null,
                    conflict.Mine, conflict.Theirs, [], []);
        }
    }

    private void endMerge()
    {
        if (_pendingMerge?.Temporary is { } temporary)
            try { Directory.Delete(temporary, true); } catch (IOException) { }
        _pendingMerge = null;
        _mergeTheirs.Clear();
        releasePreviews();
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
        var display = ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowSize(new(Math.Min(1000, display.X - 40), Math.Min(680, display.Y - 40)), ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(display / 2, ImGuiCond.Appearing, new(.5f, .5f));
        if (ImGui.BeginPopupModal("Merge translation project", ref open))
        {
            var p = pending.Preview;
            ImGui.TextWrapped($"From: {pending.SourceFolder}");
            ImGui.TextDisabled($"{p.AddedOverrides} new translations, {p.IdenticalOverrides} identical, {p.AddedTexts} new texts, {p.AddedStyles} new styles, {p.AddedFonts} new fonts: these are added as they are.");
            ImGui.Spacing();
            ImGui.TextColored(new(1, .75f, .3f, 1), $"{pending.Rows.Length} conflict{(pending.Rows.Length == 1 ? "" : "s")}: both projects have a different version. Pick the one to keep.");
            if (ImGui.Button("All mine")) foreach (var row in pending.Rows) _mergeTheirs[row.Conflict.Id] = false;
            ImGui.SameLine();
            if (ImGui.Button("All theirs")) foreach (var row in pending.Rows) _mergeTheirs[row.Conflict.Id] = true;

            var box = new Vector2(240, 64);
            if (ImGui.BeginTable("##merge conflicts", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
                | ImGuiTableFlags.Resizable, new(0, -ImGui.GetFrameHeightWithSpacing() - 4)))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Conflict", ImGuiTableColumnFlags.WidthStretch, .6f);
                ImGui.TableSetupColumn("Original", ImGuiTableColumnFlags.WidthFixed, box.X + 8);
                ImGui.TableSetupColumn("Mine (this project)", ImGuiTableColumnFlags.WidthStretch, 1);
                ImGui.TableSetupColumn("Theirs (merging in)", ImGuiTableColumnFlags.WidthStretch, 1);
                ImGui.TableHeadersRow();
                var chosen = ImGui.GetColorU32(new Vector4(.25f, .45f, .3f, .55f));
                foreach (var row in pending.Rows)
                {
                    var id = row.Conflict.Id;
                    bool theirs = _mergeTheirs.GetValueOrDefault(id);
                    bool texture = row.Conflict.Kind == TranslationConflictKind.Texture;
                    ImGui.TableNextRow();
                    ImGui.PushID(id);
                    ImGui.TableSetColumnIndex(0);
                    ImGui.TextUnformatted(row.Label);
                    ImGui.TextDisabled(row.Detail);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(row.Conflict.Key);
                    // The kept texture's look also depends on the text styles it uses: say so when one of those is
                    // being kept from the other side.
                    foreach (var style in theirs ? row.TheirsStyles : row.MineStyles)
                        if (pending.Rows.Any(other => other.Conflict.Kind == TranslationConflictKind.Style && other.Conflict.Key == style)
                            && _mergeTheirs.GetValueOrDefault($"{TranslationConflictKind.Style}:{style}") != theirs)
                        {
                            ImGui.PushTextWrapPos(0);
                            ImGui.TextColored(new(1, .75f, .3f, 1),
                                $"Uses text style \"{style}\", kept from {(theirs ? "mine" : "theirs")}: it will not look like this thumbnail.");
                            ImGui.PopTextWrapPos();
                        }
                    ImGui.TableSetColumnIndex(1);
                    if (texture) previewImage(row.Original, box);
                    void side(bool isTheirs, TranslationPreview? preview, string text)
                    {
                        if (isTheirs == theirs) ImGui.TableSetBgColor(ImGuiTableBgTarget.CellBg, chosen);
                        if (ImGui.RadioButton(isTheirs ? "Theirs" : "Mine", isTheirs == theirs)) _mergeTheirs[id] = isTheirs;
                        if (texture) previewImage(preview, box);
                        ImGui.PushTextWrapPos(0);
                        ImGui.TextDisabled(text);
                        ImGui.PopTextWrapPos();
                    }
                    ImGui.TableSetColumnIndex(2);
                    side(false, row.Mine, row.MineText);
                    ImGui.TableSetColumnIndex(3);
                    side(true, row.Theirs, row.TheirsText);
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            int taking = pending.Rows.Count(r => _mergeTheirs.GetValueOrDefault(r.Conflict.Id));
            if (ImGui.Button($"Merge (keep {pending.Rows.Length - taking} mine, take {taking} theirs)"))
            {
                var choices = new Dictionary<string, bool>(_mergeTheirs);
                ImGui.CloseCurrentPopup();
                finishMerge(pending.SourceFolder, c => choices.GetValueOrDefault(c.Id));
                endMerge();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                ImGui.CloseCurrentPopup();
                endMerge();
            }
            ImGui.EndPopup();
        }
        if (!open) endMerge();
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
                if (report.SkippedArchives is { Count: > 0 } skipped)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(new(1, .65f, .3f, 1), $"· {skipped.Count} could not be read");
                    ImGui.SetItemTooltip(string.Join("\n", skipped));
                }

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
                            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 110);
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
                                previewImage(_textPreviews.TryGetValue(entry.Key, out var edited) ? edited : entry.Replaced, PreviewBox);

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
                                editButton(entry);
                                ImGui.SameLine();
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

                    if (TranslationStrings is { } strings && ImGui.BeginTabItem($"Text ({strings.Language})###text tab"))
                    {
                        textTab(report, strings, text => _overviewSearch.Length == 0 || text.Contains(_overviewSearch, StringComparison.OrdinalIgnoreCase));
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
        languageMenu();
        if (LaunchGame is not null && ImGui.MenuItem("Test in Waddamburo")) attempt(LaunchGame);
        ImGui.SetItemTooltip("Starts the game with this project's textures in the current language (F5).");
        if (PickInGame is not null && ImGui.MenuItem("Pick in game", "", false, GameRunning?.Invoke() == true)) attempt(PickInGame);
        ImGui.SetItemTooltip(GameRunning?.Invoke() == true
            ? "Brings up the game: the texture you click there opens here (the wheel goes through stacked ones).\nF7 or F4 in the game does the same."
            : "Start the game with Test in Waddamburo first.");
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
