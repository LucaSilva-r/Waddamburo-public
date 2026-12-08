using System.Numerics;
using System.Text.Json.Nodes;
using ImGuiNET;
using Waddamburo.Game.Scenes;
using Waddamburo.Formats.Text;

namespace Waddamburo.Editor;

public sealed partial class MovieInspectorSession
{
    public Action<string, byte[]?>? SaveTextureOverride { get; set; }
    public Func<string, TextureTextComposition?>? ReadComposition { get; set; }
    public Func<string, TextureTextComposition, int, int, nint>? DrawComposition { get; set; }
    public Func<string, bool, string>? ExportTranslation { get; set; }
    public Action<string, string>? ExportTexturePng { get; set; }
    public Func<string, int>? ExportAllTexturesPng { get; set; }
    private Task<string?>? _packPicker;
    private Task<string>? _packExport;
    private string? _packStatus;
    private bool _exportWithSongTitles;
    public string? OverrideFolder { get; set; }
    private TextureTextComposition _composition = new();
    private int _boxIndex, _previewStyleVersion;
    private nint _compositionImage;
    private string? _previewError;
    private bool _compositionChanged, _compositionOpen, _continuingEdit;
    private CompositionHistory _compositionHistory = new(new());
    public string? CaptionFont { get; set; }
    private bool _canvasEditing, _focusCaption, _pendingFocusCaption;
    private int _dragAnchor;
    private bool _draggingCaption;
    private Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.TextCell[] _cells = [];
    private (string Text, bool RichText, string Settings, int Width, int Height, int Version)? _cellKey;
    private bool _captionTyping, _stylesPanelOpen, _stylesPanelFocused;
    private float _stylesPanelFraction = .45f;
    private readonly CaptionField _captionField = new();
    private int _compositionRevision;
    public Func<string, nint>? OriginalTexture { get; set; }
    public Func<string, byte[]?>? OriginalPixels { get; set; }
    private float _originalOpacity = .5f;
    private nint _referenceImage;
    private byte[]? _referencePixels;
    private Action<uint>? _colorPickCallback;
    private string? _colorPickTag;
    private uint? _lastPickedColor;
    private void cancelColorPick() { _colorPickCallback = null; _colorPickTag = null; }
    private void startColorPick(string tag, Action<uint> onPick)
    {
        if (_colorPickTag == tag) cancelColorPick();
        else { _colorPickTag = tag; _colorPickCallback = onPick; }
    }
    private void colorPickButton(string id, string tag, Action<uint> onPick, bool closePopup = false, string label = "Pick")
    {
        bool active = _colorPickTag == tag;
        ImGui.BeginDisabled(_referencePixels is null);
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.25f, .55f, .35f, 1));
        if (ImGui.SmallButton(active ? $"Picking...##{id}" : $"{label}##{id}"))
        {
            startColorPick(tag, onPick);
            if (closePopup && !active) ImGui.CloseCurrentPopup();
        }
        if (active) ImGui.PopStyleColor();
        ImGui.EndDisabled();
        ImGui.SetItemTooltip("Click anywhere on the texture canvas to sample a colour (Right-click or Esc to cancel).");
    }
    private sealed class BoxGesture(Matrix3x2 initial, Vector2 start, Vector2 size, int handle, bool deferCycle)
    {
        public Matrix3x2 Initial { get; } = initial;
        public Vector2 Start { get; } = start;
        public Vector2 Size { get; } = size;
        public int Handle { get; } = handle;
        public bool DeferCycle { get; } = deferCycle;
        public bool Moved;
    }
    private BoxGesture? _boxGesture;
    private int _boxLockedAxis;
    private Vector2? _boxPickPoint;
    private int[] _boxPickCycle = [];
    private int _boxPickIndex;
    private (Task<string?> File, MovieDocument Movie, string Name)? _overridePicker;
    private (Task<string?> File, MovieDocument Movie, string Name)? _pngExportPicker;
    private (Task<string?> Folder, MovieDocument Movie)? _allPngExportPicker;
    private Task<string?>? _backgroundPicker;
    private string? _lastExportDir;

    private void startExportTexturePng(string name)
    {
        if (_pngExportPicker is not null || ExportTexturePng is null || _document is null) return;
        string? start = _lastExportDir is not null ? Path.Combine(_lastExportDir, $"{name}.png") : null;
        attempt(() => _pngExportPicker = (_application.PickFileAsync(true, "PNG image", "png", start), _document, name));
    }

    private void archiveOverrideControls(string name)
    {
        ImGui.SeparatorText("Green texture override");
        ImGui.TextWrapped($"Applies to every matching archive texture. Saved in {OverrideFolder}");
        if (ImGui.Button("Replace artwork...") && _overridePicker is null)
            attempt(() => _overridePicker = (_application.PickFileAsync(false, "PNG or SVG artwork", "png;svg", _lastExportDir), _document!, name));
        if (ExportTexturePng is not null)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(_pngExportPicker is not null);
            if (ImGui.Button("Export PNG...")) startExportTexturePng(name);
            ImGui.EndDisabled();
            ImGui.SetItemTooltip("Export the original archive texture as a PNG so you can clean or edit it externally.");
        }
        if (TextureOf?.Invoke(name) is { } texture)
        {
            if (ImGui.Button("Edit text composition...") || _autoOpenComposition == name)
            {
                _autoOpenComposition = null;
                var existing = ReadComposition?.Invoke(name);
                _composition = existing ?? new();
                if (existing is null || (_composition.Boxes.Count == 0 && _composition.Background is not null))
                    addBox(texture.Width, texture.Height);
                _compositionHistory = new(_composition);
                _captionTyping = false;
                _continuingEdit = false;
                _compositionOpen = true;
                _stylesPanelOpen = _stylesPanelFocused = false;
                _boxIndex = 0;
                _canvasEditing = _composition.Boxes.Count > 0 && !_composition.Boxes[0].IsShape;
                _focusCaption = _canvasEditing;
                _draggingCaption = false;
                _originalOpacity = _composition.Background is not null ? 0f : .5f;
                _backgroundPicker = null;
                cancelColorPick();
                _boxGesture = null;
                _referenceImage = OriginalTexture?.Invoke(name) ?? 0;
                _referencePixels = OriginalPixels?.Invoke(name);
                _compositionChanged = true;
                ImGui.OpenPopup("Text composition");
            }
            compositionDialog(name, texture.Width, texture.Height);
        }
        if (ImGui.Button("Restore original texture"))
            attempt(() => SaveTextureOverride!(name, null));
        if (ImGui.CollapsingHeader("Edit text styles")) textTab();
    }

    private void addBox(int width, int height)
    {
        _boxIndex = _composition.Boxes.Count;
        _composition.Boxes.Add(new() { Text = "Text", Width = width, Height = height, Settings = new JsonObject { ["align"] = "center", ["valign"] = "center" } });
        cancelColorPick();
        _compositionChanged = true;
    }

    private void addShape(TextureTextComposition.BoxKind kind, int width, int height,
        TextureTextComposition.ShapeFillType fillType = TextureTextComposition.ShapeFillType.Solid)
    {
        int w = kind == TextureTextComposition.BoxKind.Ellipse
            ? Math.Clamp(Math.Min(width, height) / 2, 1, Math.Min(width, height))
            : Math.Clamp(width / 2, 1, width);
        int h = kind == TextureTextComposition.BoxKind.Ellipse
            ? w
            : Math.Clamp(height / 3, 1, height);
        var shape = new TextureTextComposition.Box
        {
            Kind = kind,
            Width = w,
            Height = h,
            X = MathF.Round((width - w) / 2f),
            Y = MathF.Round((height - h) / 2f),
            Fill = new() { Type = fillType },
        };
        int insertAt = _composition.Boxes.FindIndex(static b => !b.IsShape);
        if (insertAt < 0) insertAt = _composition.Boxes.Count;
        _composition.Boxes.Insert(insertAt, shape);
        _boxIndex = insertAt;
        _canvasEditing = false;
        cancelColorPick();
        _compositionChanged = true;
    }

    private void compositionDialog(string name, int width, int height)
    {
        ImGui.SetNextWindowSize(ImGui.GetIO().DisplaySize * .97f, ImGuiCond.Appearing);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        bool open = ImGui.BeginPopupModal("Text composition");
        ImGui.PopStyleVar();
        if (!open) { _compositionOpen = false; cancelColorPick(); return; }
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7));
        var io = ImGui.GetIO();
        bool shortcut(ImGuiKey key) => !_stylesPanelFocused && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && io.KeyCtrl && (!io.WantTextInput || _captionTyping) && ImGui.IsKeyPressed(key, false);
        void history(bool redo)
        {
            if (!_compositionHistory.Restore(redo, width, height, ref _composition, ref _boxIndex)) return;
            _compositionRevision++;
            _boxGesture = null;
            _continuingEdit = false;
            cancelColorPick();
            if (_composition.Boxes.Count > 0 && _composition.Boxes[_boxIndex].IsShape) _canvasEditing = false;
            _compositionChanged = true;
        }
        ImGui.BeginDisabled(!_compositionHistory.CanUndo);
        if (ImGui.Button("Undo") || shortcut(ImGuiKey.Z) && !io.KeyShift) history(false);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!_compositionHistory.CanRedo);
        if (ImGui.Button("Redo") || shortcut(ImGuiKey.Y) || shortcut(ImGuiKey.Z) && io.KeyShift) history(true);
        ImGui.EndDisabled();
        ImGui.SameLine();
        int selectionBefore = _boxIndex;
        if (ImGui.Button("Apply") && attempt(() => SaveTextureOverride!(name, _composition.Encode())))
            ImGui.CloseCurrentPopup();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.SameLine(0, 20);
        bool ribbonChanged = false;
        if (_backgroundPicker is { IsCompleted: true } bgPicked)
        {
            _backgroundPicker = null;
            attempt(() =>
            {
                if (bgPicked.GetAwaiter().GetResult() is { } path)
                {
                    _lastExportDir = Path.GetDirectoryName(path);
                    _composition.Background = File.ReadAllBytes(path);
                    _originalOpacity = 0f;
                    ribbonChanged = true;
                }
            });
        }
        if (ImGui.Checkbox("Keep original texture", ref _composition.KeepOriginal))
            ribbonChanged = true;
        ImGui.SetItemTooltip("Keep the original texture underneath so you can cover up or mask out parts and place new text over it.");
        ImGui.SameLine(0, 12);
        ImGui.BeginDisabled(_backgroundPicker is not null);
        if (ImGui.Button(_composition.Background is not null ? "Replace background..." : "Background PNG..."))
            attempt(() => _backgroundPicker = _application.PickFileAsync(false, "PNG or SVG background", "png;svg", _lastExportDir));
        ImGui.EndDisabled();
        ImGui.SetItemTooltip("Place a cleaned PNG or SVG background underneath the text boxes (for example, after removing text in Photoshop).");
        if (_composition.Background is not null)
        {
            ImGui.SameLine(0, 4);
            if (ImGui.Button("Clear bg"))
            {
                _composition.Background = null;
                ribbonChanged = true;
            }
            ImGui.SetItemTooltip("Remove the custom background image.");
        }
        if (ExportTexturePng is not null)
        {
            ImGui.SameLine(0, 12);
            ImGui.BeginDisabled(_pngExportPicker is not null);
            if (ImGui.Button("Export PNG...")) startExportTexturePng(name);
            ImGui.EndDisabled();
            ImGui.SetItemTooltip("Export the original texture as a PNG so you can clean or edit it externally.");
        }
        ImGui.SameLine(0, 16);
        colorPickButton("eyedropper", "topbar:eyedropper", rgba => ImGui.SetClipboardText(TextureTextComposition.FormatColor(rgba)), label: "Eyedropper");
        if (_lastPickedColor is { } lastPicked)
        {
            ImGui.SameLine();
            var c = new Vector4(((lastPicked >> 24) & 0xff) / 255f, ((lastPicked >> 16) & 0xff) / 255f, ((lastPicked >> 8) & 0xff) / 255f, (lastPicked & 0xff) / 255f);
            string pickedHex = TextureTextComposition.FormatColor(lastPicked);
            if (ImGui.ColorButton("##last picked", c, ImGuiColorEditFlags.AlphaPreviewHalf, new Vector2(20, 20)))
                ImGui.SetClipboardText(pickedHex);
            ImGui.SetItemTooltip($"Last picked: {pickedHex} (click to copy)");
            ImGui.SameLine(0, 4);
            ImGui.TextDisabled(pickedHex);
        }
        ImGui.Separator();
        if (_composition.Boxes.Count > 0)
        {
            var box = _composition.Boxes[_boxIndex];
            ImGui.PushID(_compositionRevision);
            ImGui.PushID(_boxIndex);
            if (box.IsShape)
            {
                _canvasEditing = false;
                ribbonChanged |= shapeRibbon(box, width, height);
            }
            else
            {
                _captionField.Bind(box);
                ribbonChanged |= _captionField.Toolbar(box,
                    (icon, hint, active) => iconButton(icon, hint, active, size: 25, plain: true), _canvasEditing,
                    _textStyles is null ? null : current =>
                    {
                        if (current is not null && SkinText.Current.Styles.ContainsKey(current)) _textStyle = current;
                        _stylesPanelOpen = true;
                    },
                    _referencePixels is null ? null : onPick => startColorPick("caption:color", onPick));
                if (ribbonChanged && _canvasEditing && !ImGui.IsAnyItemActive()) _focusCaption = true;
                ribbonChanged |= layoutRibbon(box, width, height);
            }
            ImGui.PopID();
            ImGui.PopID();
            ImGui.Separator();
        }
        ribbonChanged |= boxRibbon(width, height);
        _compositionChanged |= ribbonChanged;
        nextRibbonGroup(330);
        ImGui.BeginGroup();
        bool selectedIsShape = _composition.Boxes.Count > 0 && _composition.Boxes[_boxIndex].IsShape;
        if (ImGui.RadioButton("Transform", !_canvasEditing)) _canvasEditing = false;
        ImGui.SameLine();
        ImGui.BeginDisabled(selectedIsShape || _composition.Boxes.Count == 0);
        if (ImGui.RadioButton("Edit text", _canvasEditing)) { _canvasEditing = true; _focusCaption = true; }
        ImGui.EndDisabled();
        ImGui.SameLine();
        bool originalInOutput = _composition.KeepOriginal && _composition.Background is null;
        ImGui.BeginDisabled(originalInOutput);
        ImGui.SetNextItemWidth(85);
        ImGui.SliderFloat("Original opacity", ref _originalOpacity, 0, 1);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(originalInOutput
                ? "Original texture is kept in the final output."
                : _composition.Background is not null
                    ? "Overlay the original texture on top of your background to check text alignment (not included in final output)."
                    : "Reference opacity of the original texture underneath (not included in final output).");
        ImGui.EndGroup();
        float availableHeight = Math.Max(1, ImGui.GetContentRegionAvail().Y);
        float canvasHeight = _stylesPanelOpen ? Math.Max(1, availableHeight * (1 - _stylesPanelFraction) - 10) : 0;
        ImGui.BeginChild("Canvas", new Vector2(0, canvasHeight), ImGuiChildFlags.Borders);
        compositionCanvas(name, width, height);
        if (_canvasEditing && _composition.Boxes.Count > 0 && !_composition.Boxes[_boxIndex].IsShape)
        {
            var box = _composition.Boxes[_boxIndex];
            ImGui.PushID(_compositionRevision);
            ImGui.PushID(_boxIndex);
            bool focusNow = _focusCaption && !ImGui.IsMouseDown(ImGuiMouseButton.Left);
            if (_pendingFocusCaption && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                focusNow = true;
                _pendingFocusCaption = false;
            }
            _compositionChanged |= _captionField.Keyboard(box, focusNow, suppressSelectionSync: _draggingCaption || _pendingFocusCaption);
            _captionTyping = _captionField.Typing;
            if (focusNow) _focusCaption = false;
            ImGui.PopID();
            ImGui.PopID();
        }
        else _captionTyping = false;
        ImGui.EndChild();
        _stylesPanelFocused = false;
        if (_stylesPanelOpen)
        {
            ImGui.InvisibleButton("Resize global styles panel", new Vector2(Math.Max(1, ImGui.GetContentRegionAvail().X), 6));
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            bool resizing = ImGui.IsItemActive();
            bool hover = ImGui.IsItemHovered();
            ImGui.GetWindowDrawList().AddLine(new(min.X, min.Y + 3), new(max.X, min.Y + 3),
                ImGui.GetColorU32(hover || resizing ? ImGuiCol.SeparatorHovered : ImGuiCol.Separator), 2);
            if (hover || resizing) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNS);
            if (resizing) _stylesPanelFraction = Math.Clamp(_stylesPanelFraction - io.MouseDelta.Y / availableHeight, .22f, .70f);
            ImGui.BeginChild("Global styles panel", Vector2.Zero, ImGuiChildFlags.Borders);
            _stylesPanelFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows);
            if (ImGui.SmallButton("Hide styles")) _stylesPanelOpen = false;
            ImGui.SameLine();
            ImGui.TextUnformatted("Global text styles");
            textTab(showSamples: false);
            ImGui.EndChild();
        }
        if ((ribbonChanged || _compositionChanged) && _compositionHistory.Record(_composition, selectionBefore, _continuingEdit))
            _continuingEdit = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _continuingEdit = false;
        ImGui.PopStyleVar(2);
        ImGui.EndPopup();
    }

    private void compositionCanvas(string name, int width, int height)
    {
        if (_compositionChanged || _previewStyleVersion != SkinText.Version)
        {
            try
            {
                _compositionImage = DrawComposition?.Invoke(name, _composition, width, height) ?? 0;
                _previewError = null;
            }
            catch (InvalidOperationException error)
            {
                _previewError = error.Message;
                _compositionImage = 0;
            }
            _compositionChanged = false;
            _previewStyleVersion = SkinText.Version;
        }
        if (_previewError is not null) ImGui.TextWrapped(_previewError);
        const float padding = 34;
        var origin = ImGui.GetCursorScreenPos() + new Vector2(padding);
        var available = ImGui.GetContentRegionAvail();
        float scale = Math.Max(.001f, Math.Min((available.X - 2 * padding) / width, (available.Y - 12 - 2 * padding) / height));
        var size = new Vector2(width, height) * scale;
        // The whole canvas takes clicks: handles of a box reaching past the texture stay grabbable.
        ImGui.InvisibleButton("##texture canvas", Vector2.Max(size + new Vector2(2 * padding), available - new Vector2(0, 12)));
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(origin, origin + size, true);
        draw.AddRectFilled(origin, origin + size, color(.16f, .17f, .19f));
        const float cell = 10;
        uint lightCell = color(.22f, .23f, .26f);
        for (float y = 0; y < size.Y; y += cell)
        {
            int row = (int)(y / cell);
            for (float x = (row & 1) * cell; x < size.X; x += cell * 2)
                draw.AddRectFilled(origin + new Vector2(x, y), origin + new Vector2(x + cell, y + cell), lightCell);
        }
        draw.PopClipRect();
        if (_composition.Background is null && !_composition.KeepOriginal && _referenceImage != 0 && _originalOpacity > 0)
            draw.AddImage(_referenceImage, origin, origin + size, Vector2.Zero, Vector2.One, color(1, 1, 1, _originalOpacity));
        if (_compositionImage != 0) draw.AddImage(_compositionImage, origin, origin + size);
        if (_composition.Background is not null && _referenceImage != 0 && _originalOpacity > 0)
            draw.AddImage(_referenceImage, origin, origin + size, Vector2.Zero, Vector2.One, color(1, 1, 1, _originalOpacity));

        var mouse = ImGui.GetMousePos();
        var cursor = (mouse - origin) / scale;
        Vector2 screen(Vector2 p) => origin + p * scale;

        if (_colorPickCallback is { } onPick)
        {
            var bannerPos = origin + new Vector2(8, -24);
            const string hint = "Eyedropper: click on the texture to pick a colour (Right-click or Esc to cancel)";
            var textSize = ImGui.CalcTextSize(hint);
            draw.AddRectFilled(bannerPos - new Vector2(6, 3), bannerPos + textSize + new Vector2(6, 3), color(.12f, .25f, .16f, .92f), 4);
            draw.AddText(bannerPos, color(1, 1, 1), hint);
            if (ImGui.IsKeyPressed(ImGuiKey.Escape) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                cancelColorPick();
            else if (ImGui.IsItemHovered() && _referencePixels is { } refPixels && refPixels.Length == width * height * 4)
            {
                int px = Math.Clamp((int)MathF.Floor(cursor.X), 0, width - 1);
                int py = Math.Clamp((int)MathF.Floor(cursor.Y), 0, height - 1);
                int offset = (py * width + px) * 4;
                uint sampled = ((uint)refPixels[offset] << 24) | ((uint)refPixels[offset + 1] << 16)
                    | ((uint)refPixels[offset + 2] << 8) | refPixels[offset + 3];
                string sampledHex = TextureTextComposition.FormatColor(sampled);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                var badge = mouse + new Vector2(16, 16);
                var hexSize = ImGui.CalcTextSize(sampledHex);
                draw.AddRectFilled(badge - new Vector2(4, 4), badge + new Vector2(28 + hexSize.X + 8, 26), color(.1f, .11f, .13f, .94f), 4);
                draw.AddRectFilled(badge, badge + new Vector2(22, 22), color(refPixels[offset] / 255f, refPixels[offset + 1] / 255f, refPixels[offset + 2] / 255f, 1), 3);
                draw.AddRect(badge, badge + new Vector2(22, 22), Outline, 3);
                draw.AddText(badge + new Vector2(28, 3), color(1, 1, 1), sampledHex);
                if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                {
                    _lastPickedColor = sampled;
                    cancelColorPick();
                    onPick(sampled);
                    _compositionChanged = true;
                }
            }
            return;
        }
        if (_composition.Boxes.Count == 0) return;
        var selected = _composition.Boxes[_boxIndex];

        if (selected.Kind == TextureTextComposition.BoxKind.Ellipse)
        {
            const int segments = 48;
            float rx = selected.Width / 2f, ry = selected.Height / 2f;
            Vector2 prev = Vector2.Zero;
            for (int i = 0; i <= segments; i++)
            {
                float a = i * (MathF.Tau / segments);
                var pt = screen(Vector2.Transform(new Vector2(rx + MathF.Cos(a) * rx, ry + MathF.Sin(a) * ry), selected.Transform));
                if (i > 0) draw.AddLine(prev, pt, Outline);
                prev = pt;
            }
        }
        else
        {
            Vector2[] corners(TextureTextComposition.Box box) =>
                [box.Transform.Translation, Vector2.Transform(new Vector2(box.Width, 0), box.Transform),
                 Vector2.Transform(new Vector2(box.Width, box.Height), box.Transform), Vector2.Transform(new Vector2(0, box.Height), box.Transform)];
            var quad = corners(selected);
            for (var i = 0; i < 4; i++) draw.AddLine(screen(quad[i]), screen(quad[(i + 1) % 4]), Outline);
        }
        var area = selected.ContentArea;
        Vector2 contentScreen(Vector2 point) => screen(Vector2.Transform(point + new Vector2(area.X, area.Y), selected.Transform));
        if (!selected.IsShape && (area.Width != selected.Width || area.Height != selected.Height))
            draw.AddQuad(contentScreen(Vector2.Zero), contentScreen(new(area.Width, 0)), contentScreen(new(area.Width, area.Height)),
                contentScreen(new(0, area.Height)), color(.6f, .8f, 1, .75f));

        static bool hitBox(TextureTextComposition.Box box, Vector2 point)
        {
            if (!Matrix3x2.Invert(box.Transform, out var inverse)) return false;
            var p = Vector2.Transform(point, inverse);
            if (box.Kind == TextureTextComposition.BoxKind.Ellipse)
            {
                float rx = box.Width / 2f, ry = box.Height / 2f;
                float nx = (p.X - rx) / rx, ny = (p.Y - ry) / ry;
                return nx * nx + ny * ny <= 1f;
            }
            return p.X >= 0 && p.Y >= 0 && p.X <= box.Width && p.Y <= box.Height;
        }

        int[] boxHits(Vector2 at, bool textOnly = false) =>
            [.. Enumerable.Range(0, _composition.Boxes.Count).Reverse()
                .Where(i => (!textOnly || !_composition.Boxes[i].IsShape) && hitBox(_composition.Boxes[i], at))];

        void pickBox(Vector2 at)
        {
            var found = boxHits(at);
            if (found.Length == 0) return;
            if (_boxPickPoint is { } last && Vector2.Distance(last, at) * scale < 6 && found.SequenceEqual(_boxPickCycle))
                _boxPickIndex = (_boxPickIndex + 1) % found.Length;
            else
                (_boxPickCycle, _boxPickIndex) = (found, 0);
            _boxPickPoint = at;
            _boxIndex = found[_boxPickIndex];
            selected = _composition.Boxes[_boxIndex];
        }

        bool doubleClick = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        bool selectAll = false;
        if (doubleClick && ImGui.IsItemClicked())
        {
            // Double-click on the selected text box (or topmost text box under cursor) enters Edit text + selects all.
            if (!selected.IsShape && hitBox(selected, cursor))
            {
                _canvasEditing = true;
                selectAll = true;
            }
            else if (boxHits(cursor, textOnly: true) is [var hit, ..])
            {
                _boxIndex = hit;
                selected = _composition.Boxes[hit];
                _canvasEditing = true;
                selectAll = true;
            }
        }
        else if (_canvasEditing && ImGui.IsItemClicked())
        {
            // Stay on the currently selected text box when clicking inside it; switch only if clicking outside it onto another text box.
            if (selected.IsShape || !hitBox(selected, cursor))
            {
                if (boxHits(cursor, textOnly: true) is [var hit, ..])
                {
                    _boxIndex = hit;
                    selected = _composition.Boxes[hit];
                }
            }
        }
        if (_canvasEditing && !selected.IsShape)
        {
            area = selected.ContentArea;
            _captionField.Bind(selected);
            var settings = selected.Settings.ToJsonString();
            var key = (selected.Text, selected.RichText, settings, area.Width, area.Height, SkinText.Version);
            var (look, font) = selected.Typography();
            if (_cellKey != key)
            {
                try
                {
                    // Measured as drawn (margin, supersampling): else the line breaks can differ and the selection
                    // lands on other letters than the ones drawn there.
                    _cells = Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.CompositionCells(
                        font is not null && File.Exists(font) ? font : CaptionFont!, _captionField.Text, look, area.Width, area.Height,
                        _captionField.Caption.FontRuns(look, CaptionFont!), selected.LayoutReach(look));
                }
                catch (InvalidOperationException error) { _cells = []; _previewError = error.Message; }
                _cellKey = key;
            }
            if (selectAll)
            {
                _captionField.Select(0, _captionField.Text.Length);
                _draggingCaption = false;
                _pendingFocusCaption = true;
            }
            else if (ImGui.IsItemClicked() || (ImGui.IsMouseDown(ImGuiMouseButton.Left) && _draggingCaption))
            {
                if (Matrix3x2.Invert(selected.Transform, out var inverse))
                {
                    int pos = _captionField.Hit(_cells, Vector2.Transform(cursor, inverse) - new Vector2(area.X, area.Y), look.Vertical);
                    if (ImGui.IsItemClicked()) { _dragAnchor = pos; _draggingCaption = true; }
                    _captionField.Select(_dragAnchor, pos);
                    _pendingFocusCaption = true;
                }
            }
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _draggingCaption = false;
            _captionField.DrawSelection(draw, _cells, contentScreen, look.Vertical, look.Size);
            return;
        }
        var handle = StageHandles.Draw(draw, p => screen(Vector2.Transform(p, selected.Transform)), 3, Vector2.Zero, new(selected.Width, selected.Height), new(.5f), mouse, Text, Outline);
        if (ImGui.IsItemClicked())
        {
            _boxGesture = null;
            bool onSelected = hitBox(selected, cursor);
            if (handle >= 0 || onSelected)
            {
                // Defer click-through until release: pressing selected bounds never switches to an item in front.
                _boxLockedAxis = 0;
                _boxGesture = new(selected.Transform, cursor, new(selected.Width, selected.Height), handle, deferCycle: handle < 0);
            }
            else
            {
                pickBox(cursor);
                if (hitBox(selected, cursor))
                {
                    _boxLockedAxis = 0;
                    _boxGesture = new(selected.Transform, cursor, new(selected.Width, selected.Height), -1, deferCycle: false);
                }
            }
        }
        if (_boxGesture is not { } gesture) return;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (!gesture.Moved && gesture.DeferCycle)
                pickBox(gesture.Start); // plain click on the selection cycles to the overlapping item underneath
            _boxGesture = null;
            return;
        }
        var io = ImGui.GetIO();
        var op = StageHandles.Operation(3, gesture.Handle);
        if (!gesture.Moved && gesture.Handle < 0 && Vector2.Distance(cursor, gesture.Start) * scale <= 3)
            return;
        gesture.Moved = true;
        if (op == 2)
        {
            _compositionChanged |= ResizeTextBox(selected, gesture.Initial, gesture.Size, gesture.Handle,
                cursor - gesture.Start, new(width, height), io.KeyAlt, io.KeyShift);
            return;
        }
        var pivot = Vector2.Transform(gesture.Size / 2, gesture.Initial);
        var delta = MovieTransform.ConstrainMove(cursor - gesture.Start, gesture.Handle, io.KeyShift, ref _boxLockedAxis);
        var change = MovieTransform.Change(op, gesture.Handle, gesture.Start, cursor, delta, pivot, pivot, io.KeyShift);
        var transform = gesture.Initial * change;
        if (Math.Abs(transform.GetDeterminant()) > .00001f && selected.Transform != transform)
        {
            selected.Transform = transform;
            _compositionChanged = true;
        }
    }

    internal static bool ResizeTextBox(TextureTextComposition.Box box, Matrix3x2 initial, Vector2 size, int handle,
        Vector2 drag, Vector2 limit, bool centred, bool proportional)
    {
        if (!Matrix3x2.Invert(initial, out var inverse)) return false;
        var direction = handle switch
        {
            3 => new Vector2(-1, -1), 4 => -Vector2.UnitY, 5 => new Vector2(1, -1), 6 => Vector2.UnitX,
            7 => Vector2.One, 8 => Vector2.UnitY, 9 => new Vector2(-1, 1), 10 => -Vector2.UnitX, _ => Vector2.Zero,
        };
        var delta = Vector2.TransformNormal(drag, inverse) * direction * (centred ? 2 : 1);
        var next = size + delta;
        if (proportional)
        {
            var ratio = delta / size;
            float factor = 1 + (Math.Abs(ratio.X) >= Math.Abs(ratio.Y) ? ratio.X : ratio.Y);
            next = size * Math.Clamp(factor, Math.Max(1 / size.X, 1 / size.Y), Math.Min(limit.X / size.X, limit.Y / size.Y));
        }
        next = Vector2.Clamp(new(MathF.Round(next.X), MathF.Round(next.Y)), Vector2.One, limit);
        var anchor = MovieTransform.ScaleAnchor(handle, Vector2.Zero, Vector2.One, new(.5f), centred);
        var transform = initial;
        transform.Translation += Vector2.TransformNormal((size - next) * anchor, initial);
        if (box.Width == (int)next.X && box.Height == (int)next.Y && box.Transform == transform) return false;
        box.Width = (int)next.X;
        box.Height = (int)next.Y;
        box.Transform = transform;
        return true;
    }

    // Keep a ribbon group together when a narrower window needs a second row.
    private static void nextRibbonGroup(float width, bool divider = false)
    {
        float right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        var end = ImGui.GetItemRectMax();
        if (end.X + 16 + width <= right)
        {
            if (divider)
            {
                float x = end.X + 8;
                ImGui.GetWindowDrawList().AddLine(new(x, ImGui.GetItemRectMin().Y), new(x, end.Y),
                    ImGui.GetColorU32(ImGuiCol.Separator));
            }
            ImGui.SameLine(0, 16);
        }
        else if (divider) ImGui.Separator();
    }

    private bool layoutRibbon(TextureTextComposition.Box box, int width, int height)
    {
        bool changed = false;
        var (style, _) = box.Typography();
        void resetHint(string key, string hint)
        {
            if (box.Settings.ContainsKey(key))
            {
                hint += "\nRight-click to restore the style default.";
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) changed |= box.Settings.Remove(key);
            }
            ImGui.SetItemTooltip(hint);
        }
        void choice(string key, string label, string current, string[] options)
        {
            ImGui.SetNextItemWidth(80);
            if (ImGui.BeginCombo(label, current))
            {
                foreach (string value in options)
                    if (ImGui.Selectable(value, value == current)) { box.Settings[key] = value; changed = true; }
                ImGui.EndCombo();
            }
            resetHint(key, label);
        }
        void number(string key, string label, float value, float min, float max, float speed, string hint)
        {
            ImGui.SetNextItemWidth(60);
            if (ImGui.DragFloat(label, ref value, speed, min, max, "%.2f", ImGuiSliderFlags.AlwaysClamp))
            {
                box.Settings[key] = Math.Round(value, 3);
                changed = true;
            }
            resetHint(key, hint);
        }
        void integer(string label, ref int value, int min, int max)
        {
            ImGui.SetNextItemWidth(55);
            if (ImGui.DragInt(label, ref value, 1, min, max, "%d", ImGuiSliderFlags.AlwaysClamp))
            {
                value = Math.Clamp(value, min, max);
                changed = true;
            }
        }
        nextRibbonGroup(240, divider: true);
        ImGui.BeginGroup();
        void align(string icon, string value, TextAlign alignment)
        {
            var hint = "Align the whole text box " + value;
            if (iconButton(icon, hint, style.Align == alignment, size: 25, plain: true))
            {
                box.Settings["align"] = value;
                changed = true;
            }
            resetHint("align", hint);
        }
        align("align-left", "left", TextAlign.Start);
        ImGui.SameLine();
        align("align-center", "center", TextAlign.Center);
        ImGui.SameLine();
        align("align-right", "right", TextAlign.End);
        ImGui.SameLine();
        bool vertical = style.Vertical;
        if (ImGui.Checkbox("Vertical", ref vertical)) { box.Settings["vertical"] = vertical; changed = true; }
        resetHint("vertical", "Write top to bottom");
        choice("valign", "V-align", style.VerticalAlign switch { TextAlign.Start => "top", TextAlign.End => "bottom", _ => "center" },
            ["top", "center", "bottom"]);
        ImGui.SameLine();
        choice("fit", "Fit", style.Fit.ToString().ToLowerInvariant(), ["shrink", "squeeze", "wrap", "clip", "ellipsis"]);
        ImGui.TextDisabled("Paragraph");
        ImGui.EndGroup();

        nextRibbonGroup(240);
        ImGui.BeginGroup();
        number("spacing", "Spacing", style.LetterSpacing, -64, 64, .1f, "Letter spacing in texture pixels");
        ImGui.SameLine();
        number("lineHeight", "Line height", style.LineHeight, 0, 4, .01f, "Line height multiplier (0 uses the font default)");
        var inherited = box.InheritedSettings();
        float slant = (float)(TextStyleJson.Number(box.Settings["slant"] ?? inherited?["slant"]) ?? 0);
        number("slant", "Slant", slant, -1, 1, .005f, "Base slant");
        ImGui.SameLine();
        if (ImGui.Button("Box style...")) ImGui.OpenPopup("Box appearance");
        ImGui.SetNextWindowSizeConstraints(new Vector2(330, 80), new Vector2(550, Math.Max(100, ImGui.GetIO().DisplaySize.Y * .65f)));
        if (ImGui.BeginPopup("Box appearance"))
        {
            styleSettings("appearance", box.Settings, inherited ?? new JsonObject(),
                (change, _) => { change(); changed = true; }, layersOnly: true);
            ImGui.EndPopup();
        }
        ImGui.TextDisabled("Typography");
        ImGui.EndGroup();

        nextRibbonGroup(230, divider: true);
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(55);
        changed |= ImGui.DragFloat("X", ref box.Transform.M31, .25f, 0, 0, "%.1f");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(55);
        changed |= ImGui.DragFloat("Y", ref box.Transform.M32, .25f, 0, 0, "%.1f");
        ImGui.SameLine();
        if (iconButton("rotate-cw", "Reset rotation and scale", size: 22, plain: true))
        {
            box.Transform = Matrix3x2.CreateTranslation(box.X, box.Y);
            changed = true;
        }
        integer("Width", ref box.Width, 1, width);
        ImGui.SameLine();
        integer("Height", ref box.Height, 1, height);
        ImGui.TextDisabled("Placement");
        ImGui.EndGroup();

        nextRibbonGroup(220);
        ImGui.BeginGroup();
        integer("Left", ref box.Left, 0, box.Width - 1);
        ImGui.SameLine();
        integer("Right", ref box.Right, 0, box.Width - 1);
        integer("Top", ref box.Top, 0, box.Height - 1);
        ImGui.SameLine();
        integer("Bottom", ref box.Bottom, 0, box.Height - 1);
        ImGui.TextDisabled("Padding");
        ImGui.EndGroup();
        return changed;
    }

    private bool shapeRibbon(TextureTextComposition.Box box, int width, int height)
    {
        bool changed = false;
        static Vector4 rgbaToVec4(uint rgba) => new(((rgba >> 24) & 0xff) / 255f, ((rgba >> 16) & 0xff) / 255f, ((rgba >> 8) & 0xff) / 255f, (rgba & 0xff) / 255f);
        static uint vec4ToRgba(Vector4 c) =>
            ((uint)Math.Clamp((int)MathF.Round(c.X * 255), 0, 255) << 24)
            | ((uint)Math.Clamp((int)MathF.Round(c.Y * 255), 0, 255) << 16)
            | ((uint)Math.Clamp((int)MathF.Round(c.Z * 255), 0, 255) << 8)
            | (uint)Math.Clamp((int)MathF.Round(c.W * 255), 0, 255);
        void integer(string label, ref int value, int min, int max)
        {
            ImGui.SetNextItemWidth(55);
            if (ImGui.DragInt(label, ref value, 1, min, max, "%d", ImGuiSliderFlags.AlwaysClamp))
            {
                value = Math.Clamp(value, min, max);
                changed = true;
            }
        }
        void pickButton(string id, int stopIndex)
        {
            colorPickButton(id, $"shape:{stopIndex}", rgba =>
            {
                if (stopIndex < 0) box.Fill.Color = rgba;
                else if (stopIndex < box.Fill.Stops.Count) box.Fill.Stops[stopIndex].Color = rgba;
            });
        }

        // Shape group
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(95);
        string kindName = box.Kind == TextureTextComposition.BoxKind.Ellipse ? "Circle / Ellipse" : "Rectangle";
        if (ImGui.BeginCombo("##shape kind", kindName))
        {
            if (ImGui.Selectable("Rectangle", box.Kind == TextureTextComposition.BoxKind.Rectangle))
            {
                box.Kind = TextureTextComposition.BoxKind.Rectangle;
                changed = true;
            }
            if (ImGui.Selectable("Circle / Ellipse", box.Kind == TextureTextComposition.BoxKind.Ellipse))
            {
                box.Kind = TextureTextComposition.BoxKind.Ellipse;
                changed = true;
            }
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Shape type");
        if (box.Kind == TextureTextComposition.BoxKind.Rectangle)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(55);
            float maxRadius = MathF.Min(box.Width, box.Height) / 2f;
            if (ImGui.DragFloat("Radius", ref box.CornerRadius, .5f, 0, maxRadius, "%.1f", ImGuiSliderFlags.AlwaysClamp))
                changed = true;
            ImGui.SetItemTooltip("Corner rounding in texture pixels");
        }
        ImGui.SetNextItemWidth(55);
        if (ImGui.DragFloat("Blur", ref box.Blur, .2f, 0, 64, "%.1f", ImGuiSliderFlags.AlwaysClamp))
            changed = true;
        ImGui.SetItemTooltip("Soft edge blur in texture pixels");
        ImGui.TextDisabled("Shape");
        ImGui.EndGroup();

        // Fill group
        nextRibbonGroup(360, divider: true);
        ImGui.BeginGroup();
        var fill = box.Fill;
        ImGui.SetNextItemWidth(85);
        string fillName = fill.Type switch
        {
            TextureTextComposition.ShapeFillType.Linear => "Linear",
            TextureTextComposition.ShapeFillType.Radial => "Radial",
            TextureTextComposition.ShapeFillType.Erase => "Erase",
            _ => "Solid",
        };
        if (ImGui.BeginCombo("##fill type", fillName))
        {
            void fillOption(string label, TextureTextComposition.ShapeFillType type)
            {
                if (ImGui.Selectable(label, fill.Type == type))
                {
                    if (type is TextureTextComposition.ShapeFillType.Linear or TextureTextComposition.ShapeFillType.Radial && fill.Stops.Count < 2)
                    {
                        fill.Stops.Clear();
                        fill.Stops.Add(new() { Offset = 0, Color = fill.Color });
                        fill.Stops.Add(new() { Offset = 1, Color = fill.Color });
                    }
                    fill.Type = type;
                    cancelColorPick();
                    changed = true;
                }
            }
            fillOption("Solid", TextureTextComposition.ShapeFillType.Solid);
            fillOption("Linear", TextureTextComposition.ShapeFillType.Linear);
            fillOption("Radial", TextureTextComposition.ShapeFillType.Radial);
            fillOption("Erase", TextureTextComposition.ShapeFillType.Erase);
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Fill type (use Erase to clear original pixels underneath to transparent)");
        if (fill.Type == TextureTextComposition.ShapeFillType.Erase)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Clears pixels underneath to transparent");
        }
        else if (fill.Type == TextureTextComposition.ShapeFillType.Solid)
        {
            ImGui.SameLine();
            var c = rgbaToVec4(fill.Color);
            ImGui.SetNextItemWidth(175);
            if (ImGui.ColorEdit4("##solid color", ref c, ImGuiColorEditFlags.AlphaBar))
            {
                fill.Color = vec4ToRgba(c);
                changed = true;
            }
            ImGui.SameLine();
            pickButton("solid", -1);
        }
        else
        {
            if (fill.Type == TextureTextComposition.ShapeFillType.Linear)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(95);
                if (ImGui.SliderFloat("Angle", ref fill.Angle, -180, 180, "%.0f deg"))
                    changed = true;
                ImGui.SetItemTooltip("0: top to bottom. 90: left to right. Ctrl+click to type.");
            }
            else
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(48);
                if (ImGui.DragFloat("CX", ref fill.CenterX, .01f, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                    changed = true;
                ImGui.SameLine();
                ImGui.SetNextItemWidth(48);
                if (ImGui.DragFloat("CY", ref fill.CenterY, .01f, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                    changed = true;
                ImGui.SameLine();
                ImGui.SetNextItemWidth(48);
                if (ImGui.DragFloat("Rad", ref fill.Radius, .01f, .01f, 2, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                    changed = true;
            }
            if (fill.Stops.Count < 2)
            {
                fill.Stops.Clear();
                fill.Stops.Add(new() { Offset = 0, Color = fill.Color });
                fill.Stops.Add(new() { Offset = 1, Color = fill.Color });
            }
            int removeStop = -1;
            for (int i = 0; i < fill.Stops.Count; i++)
            {
                if (i > 0) ImGui.SameLine(0, 8);
                var stop = fill.Stops[i];
                ImGui.PushID(i);
                var c = rgbaToVec4(stop.Color);
                if (ImGui.ColorEdit4("##stop", ref c, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
                {
                    stop.Color = vec4ToRgba(c);
                    changed = true;
                }
                ImGui.SameLine(0, 3);
                ImGui.SetNextItemWidth(42);
                if (ImGui.DragFloat("##pos", ref stop.Offset, .005f, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp))
                    changed = true;
                ImGui.SetItemTooltip("Stop position (0 to 1)");
                ImGui.SameLine(0, 2);
                pickButton($"stop{i}", i);
                if (fill.Stops.Count > 2)
                {
                    ImGui.SameLine(0, 2);
                    if (ImGui.SmallButton("x")) removeStop = i;
                }
                ImGui.PopID();
            }
            if (removeStop >= 0)
            {
                fill.Stops.RemoveAt(removeStop);
                cancelColorPick();
                changed = true;
            }
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("+ Stop"))
            {
                var a = fill.Stops[^2];
                var b = fill.Stops[^1];
                var midColor = Vector4.Lerp(rgbaToVec4(a.Color), rgbaToVec4(b.Color), .5f);
                fill.Stops.Insert(fill.Stops.Count - 1, new() { Offset = (a.Offset + b.Offset) / 2f, Color = vec4ToRgba(midColor) });
                changed = true;
            }
        }
        ImGui.TextDisabled("Fill");
        ImGui.EndGroup();

        // Placement group
        nextRibbonGroup(230, divider: true);
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(55);
        changed |= ImGui.DragFloat("X", ref box.Transform.M31, .25f, 0, 0, "%.1f");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(55);
        changed |= ImGui.DragFloat("Y", ref box.Transform.M32, .25f, 0, 0, "%.1f");
        ImGui.SameLine();
        if (iconButton("rotate-cw", "Reset rotation and scale", size: 22, plain: true))
        {
            box.Transform = Matrix3x2.CreateTranslation(box.X, box.Y);
            changed = true;
        }
        integer("Width", ref box.Width, 1, width);
        ImGui.SameLine();
        integer("Height", ref box.Height, 1, height);
        ImGui.TextDisabled("Placement");
        ImGui.EndGroup();
        return changed;
    }

    private bool boxRibbon(int width, int height)
    {
        var boxes = _composition.Boxes;
        bool changed = false;
        string label(int i)
        {
            var box = boxes[i];
            if (box.Kind == TextureTextComposition.BoxKind.Rectangle)
                return box.Fill.Type == TextureTextComposition.ShapeFillType.Erase
                    ? $"Box {i + 1}   Mask Rect {box.Width}x{box.Height}"
                    : $"Box {i + 1}   Rect {box.Width}x{box.Height}";
            if (box.Kind == TextureTextComposition.BoxKind.Ellipse)
                return box.Fill.Type == TextureTextComposition.ShapeFillType.Erase
                    ? $"Box {i + 1}   Mask Circle {box.Width}x{box.Height}"
                    : $"Box {i + 1}   Circle {box.Width}x{box.Height}";
            var text = box.RichText ? new CompositionText(box.Text, true, SkinText.Current.Styles.ContainsKey).Text : box.Text;
            return $"Box {i + 1}   {text.Split('\n')[0]}";
        }
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(160);
        if (ImGui.BeginCombo("##text boxes", boxes.Count == 0 ? "No layers" : label(_boxIndex)))
        {
            for (int i = 0; i < boxes.Count; i++)
                if (ImGui.Selectable(label(i), i == _boxIndex))
                {
                    _boxIndex = i;
                    cancelColorPick();
                    if (boxes[i].IsShape) _canvasEditing = false;
                }
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Active layer (back to front)");
        ImGui.SameLine();
        if (ImGui.Button("Add text"))
        {
            addBox(width, height);
            _canvasEditing = _focusCaption = true;
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Add box"))
        {
            addShape(TextureTextComposition.BoxKind.Rectangle, width, height);
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Add circle"))
        {
            addShape(TextureTextComposition.BoxKind.Ellipse, width, height);
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Add mask"))
        {
            addShape(TextureTextComposition.BoxKind.Rectangle, width, height, TextureTextComposition.ShapeFillType.Erase);
            changed = true;
        }
        ImGui.SetItemTooltip("Add an erase mask that clears the original graphic underneath to transparent.");
        ImGui.SameLine();
        ImGui.BeginDisabled(boxes.Count == 0);
        if (ImGui.Button("Remove"))
        {
            boxes.RemoveAt(_boxIndex);
            _boxIndex = Math.Max(0, Math.Min(_boxIndex, boxes.Count - 1));
            cancelColorPick();
            if (boxes.Count > 0 && boxes[_boxIndex].IsShape) _canvasEditing = false;
            changed = true;
        }
        ImGui.EndDisabled();
        void move(string name, int delta)
        {
            int target = _boxIndex + delta;
            ImGui.SameLine();
            ImGui.BeginDisabled(target < 0 || target >= boxes.Count);
            if (ImGui.Button(name))
            {
                (boxes[_boxIndex], boxes[target]) = (boxes[target], boxes[_boxIndex]);
                _boxIndex = target;
                changed = true;
            }
            ImGui.EndDisabled();
        }
        move("Backward", -1);
        move("Forward", 1);
        ImGui.EndGroup();
        return changed;
    }

    private void translationProjectMenu()
    {
        if (TranslationProjectRoot is null && ExportTranslation is null) return;
        if (!ImGui.BeginMenu("Project")) return;
        if (SetTranslationProject is not null && ImGui.MenuItem("Switch project folder...", "", false, _projectFolderPicker is null))
            startPickTranslationProject();
        if (SetTranslationProject is not null && TranslationProjectRoot is not null
            && ImGui.MenuItem("Save copy to folder...", "", false, _copyProjectPicker is null))
            startCopyTranslationProject();
        if (TranslationProjectRoot is { } projectRoot)
        {
            if (ImGui.MenuItem("Show in file manager"))
                attempt(() =>
                {
                    var folder = Directory.CreateDirectory(projectRoot);
                    if (!Waddamburo.Platform.Sdl.SdlApplication.OpenUrl(new Uri(folder.FullName)))
                        throw new InvalidOperationException($"Could not open {folder.FullName}.");
                });
            ImGui.Separator();
            if (ImGui.MenuItem("Share project (.zip)...", "", false, _shareZipPicker is null))
                startShareTranslationZip();
            if (ImGui.MenuItem("Merge from folder...", "", false, _mergeProjectPicker is null))
                startMergeTranslationProject(fromZip: false);
            if (ImGui.MenuItem("Merge from .zip...", "", false, _mergeProjectPicker is null))
                startMergeTranslationProject(fromZip: true);
        }
        if (ExportTranslation is not null)
        {
            ImGui.Separator();
            bool exportIdle = _packPicker is null && _packExport is null;
            var packLanguage = TranslationStrings is { } strings ? $" in {strings.Language}" : "";
            if (ImGui.MenuItem($"Export TaikoZucchini{packLanguage} (.tar)...", "", false, exportIdle))
            {
                _exportWithSongTitles = false;
                _packPicker = _application.PickFileAsync(true, "TaikoZucchini translation pack", "tar");
            }
            if (ImGui.MenuItem($"Export TaikoZucchini{packLanguage} + song titles (.tar)...", "", false, exportIdle))
            {
                _exportWithSongTitles = true;
                _packPicker = _application.PickFileAsync(true, "TaikoZucchini translation pack", "tar");
            }
        }
        ImGui.EndMenu();
    }

    private void pollOverrideArtwork()
    {
        pollTranslationProject();
        try
        {
            if (_packPicker is { IsCompleted: true } picked)
            {
                _packPicker = null;
                if (picked.GetAwaiter().GetResult() is { } path && ExportTranslation is { } export)
                {
                    bool withTitles = _exportWithSongTitles;
                    _packStatus = withTitles
                        ? "Rendering replacements and English song titles..."
                        : "Rendering replacements and checking game archives...";
                    _packExport = Task.Run(() => export(Path.HasExtension(path) ? path : path + ".tar", withTitles));
                }
            }
            if (_packExport is { IsCompleted: true } done)
            {
                _packExport = null;
                _packStatus = done.GetAwaiter().GetResult();
            }
        }
        catch (Exception error) { _packStatus = $"Translation export failed: {error.Message}"; }
        if (_pngExportPicker is { File.IsCompleted: true } pngPicker)
        {
            _pngExportPicker = null;
            attempt(() =>
            {
                if (pngPicker.Movie == _document && pngPicker.File.GetAwaiter().GetResult() is { } path && ExportTexturePng is { } exportPng)
                {
                    _lastExportDir = Path.GetDirectoryName(path);
                    exportPng(pngPicker.Name, path);
                    _packStatus = $"Exported {Path.GetFileName(Path.HasExtension(path) ? path : path + ".png")}";
                }
            });
        }
        if (_allPngExportPicker is { Folder.IsCompleted: true } allPngPicker)
        {
            _allPngExportPicker = null;
            attempt(() =>
            {
                if (allPngPicker.Movie == _document && allPngPicker.Folder.GetAwaiter().GetResult() is { } folder && ExportAllTexturesPng is { } exportAll)
                {
                    _lastExportDir = folder;
                    int count = exportAll(folder);
                    _packStatus = $"Exported {count} textures to {folder}";
                }
            });
        }
        if (_overridePicker is not { } picker || !picker.File.IsCompleted) return;
        _overridePicker = null;
        attempt(() =>
        {
            if (picker.Movie == _document && picker.File.GetAwaiter().GetResult() is { } path)
            {
                _lastExportDir = Path.GetDirectoryName(path);
                SaveTextureOverride!(picker.Name, File.ReadAllBytes(path));
            }
        });
    }
}
