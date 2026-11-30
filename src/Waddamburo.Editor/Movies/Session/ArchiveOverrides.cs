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
    public Func<TextureTextComposition, int, int, nint>? DrawComposition { get; set; }
    public Func<string, string>? ExportTranslation { get; set; }
    private Task<string?>? _packPicker;
    private Task<string>? _packExport;
    private string? _packStatus;
    public string? OverrideFolder { get; set; }
    private TextureTextComposition _composition = new();
    private int _boxIndex, _previewStyleVersion;
    private nint _compositionImage;
    private string? _previewError;
    private bool _compositionChanged, _compositionOpen, _continuingEdit;
    private CompositionHistory _compositionHistory = new(new());
    public string? CaptionFont { get; set; }
    private bool _canvasEditing, _focusCaption;
    private int _dragAnchor;
    private bool _draggingCaption;
    private Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.TextCell[] _cells = [];
    private (string Text, string Settings, int Width, int Height, int Version)? _cellKey;
    private bool _captionTyping, _stylesPanelOpen, _stylesPanelFocused;
    private float _stylesPanelFraction = .45f;
    private readonly CaptionField _captionField = new();
    private int _compositionRevision;
    public Func<string, nint>? OriginalTexture { get; set; }
    private float _originalOpacity = .5f;
    private nint _referenceImage;
    private sealed record BoxGesture(Matrix3x2 Initial, Vector2 Start, Vector2 Size, int Handle);
    private BoxGesture? _boxGesture;
    private int _boxLockedAxis;
    private (Task<string?> File, MovieDocument Movie, string Name)? _overridePicker;

    private void archiveOverrideControls(string name)
    {
        ImGui.SeparatorText("Green texture override");
        ImGui.TextWrapped($"Applies to every matching archive texture. Saved in {OverrideFolder}");
        if (ImGui.Button("Replace artwork...") && _overridePicker is null)
            attempt(() => _overridePicker = (_application.PickFileAsync(false, "PNG or SVG artwork", "png;svg"), _document!, name));
        if (TextureOf?.Invoke(name) is { } texture)
        {
            if (ImGui.Button("Edit text composition..."))
            {
                var existing = ReadComposition?.Invoke(name);
                _composition = existing ?? new();
                if (existing is null) addBox(texture.Width, texture.Height);
                _compositionHistory = new(_composition);
                _captionTyping = false;
                _continuingEdit = false;
                _compositionOpen = true;
                _stylesPanelOpen = _stylesPanelFocused = false;
                _canvasEditing = true;
                _focusCaption = true;
                _draggingCaption = false;
                _boxIndex = 0;
                _boxGesture = null;
                _referenceImage = OriginalTexture?.Invoke(name) ?? 0;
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
        _compositionChanged = true;
    }

    private void compositionDialog(string name, int width, int height)
    {
        ImGui.SetNextWindowSize(ImGui.GetIO().DisplaySize * .97f, ImGuiCond.Appearing);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        bool open = ImGui.BeginPopupModal("Text composition");
        ImGui.PopStyleVar();
        if (!open) { _compositionOpen = false; return; }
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
        ImGui.Separator();
        bool ribbonChanged = false;
        if (_composition.Boxes.Count > 0)
        {
            var box = _composition.Boxes[_boxIndex];
            ImGui.PushID(_compositionRevision);
            ImGui.PushID(_boxIndex);
            _captionField.Bind(box);
            ribbonChanged = _captionField.Toolbar(box,
                (icon, hint, active) => iconButton(icon, hint, active, size: 25, plain: true), _canvasEditing,
                _textStyles is null ? null : current =>
                {
                    if (current is not null && SkinText.Current.Styles.ContainsKey(current)) _textStyle = current;
                    _stylesPanelOpen = true;
                });
            if (ribbonChanged && _canvasEditing && !ImGui.IsAnyItemActive()) _focusCaption = true;
            ribbonChanged |= layoutRibbon(box, width, height);
            ImGui.PopID();
            ImGui.PopID();
            ImGui.Separator();
        }
        ribbonChanged |= boxRibbon(width, height);
        _compositionChanged |= ribbonChanged;
        nextRibbonGroup(330);
        ImGui.BeginGroup();
        if (ImGui.RadioButton("Transform", !_canvasEditing)) _canvasEditing = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("Edit text", _canvasEditing)) { _canvasEditing = true; _focusCaption = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(85);
        ImGui.SliderFloat("Original opacity", ref _originalOpacity, 0, 1);
        ImGui.EndGroup();
        float availableHeight = Math.Max(1, ImGui.GetContentRegionAvail().Y);
        float canvasHeight = _stylesPanelOpen ? Math.Max(1, availableHeight * (1 - _stylesPanelFraction) - 10) : 0;
        ImGui.BeginChild("Canvas", new Vector2(0, canvasHeight), ImGuiChildFlags.Borders);
        compositionCanvas(width, height);
        if (_canvasEditing && _composition.Boxes.Count > 0)
        {
            var box = _composition.Boxes[_boxIndex];
            ImGui.PushID(_compositionRevision);
            ImGui.PushID(_boxIndex);
            _compositionChanged |= _captionField.Keyboard(box, _focusCaption);
            _captionTyping = _captionField.Typing;
            _focusCaption = false;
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

    private void compositionCanvas(int width, int height)
    {
        if (_compositionChanged || _previewStyleVersion != SkinText.Version)
        {
            try
            {
                _compositionImage = DrawComposition?.Invoke(_composition, width, height) ?? 0;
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
        ImGui.InvisibleButton("##texture canvas", size + new Vector2(2 * padding));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, color(.18f, .19f, .21f));
        if (_referenceImage != 0 && _originalOpacity > 0)
            draw.AddImage(_referenceImage, origin, origin + size, Vector2.Zero, Vector2.One, color(1, 1, 1, _originalOpacity));
        if (_compositionImage != 0) draw.AddImage(_compositionImage, origin, origin + size);
        if (_composition.Boxes.Count == 0) return;

        var mouse = ImGui.GetMousePos();
        var cursor = (mouse - origin) / scale;
        Vector2 screen(Vector2 p) => origin + p * scale;
        var selected = _composition.Boxes[_boxIndex];
        Vector2[] corners(TextureTextComposition.Box box) =>
            [box.Transform.Translation, Vector2.Transform(new Vector2(box.Width, 0), box.Transform),
             Vector2.Transform(new Vector2(box.Width, box.Height), box.Transform), Vector2.Transform(new Vector2(0, box.Height), box.Transform)];
        var quad = corners(selected);
        for (var i = 0; i < 4; i++) draw.AddLine(screen(quad[i]), screen(quad[(i + 1) % 4]), Outline);
        var area = selected.ContentArea;
        Vector2 contentScreen(Vector2 point) => screen(Vector2.Transform(point + new Vector2(area.X, area.Y), selected.Transform));
        if (area.Width != selected.Width || area.Height != selected.Height)
            draw.AddQuad(contentScreen(Vector2.Zero), contentScreen(new(area.Width, 0)), contentScreen(new(area.Width, area.Height)),
                contentScreen(new(0, area.Height)), color(.6f, .8f, 1, .75f));
        bool doubleClick = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        bool selectAll = false;
        if ((doubleClick || _canvasEditing) && ImGui.IsItemClicked())
        {
            int hit = _composition.Boxes.FindLastIndex(box =>
            {
                if (!Matrix3x2.Invert(box.Transform, out var inverse)) return false;
                var p = Vector2.Transform(cursor, inverse);
                return p.X >= 0 && p.Y >= 0 && p.X <= box.Width && p.Y <= box.Height;
            });
            if (hit >= 0)
            {
                _boxIndex = hit;
                selected = _composition.Boxes[hit];
                _canvasEditing = true;
                selectAll = doubleClick;
            }
        }
        if (_canvasEditing)
        {
            area = selected.ContentArea;
            _captionField.Bind(selected);
            var settings = selected.Settings.ToJsonString();
            var key = (selected.Text, settings, area.Width, area.Height, SkinText.Version);
            var (look, font) = selected.Typography();
            if (_cellKey != key)
            {
                try
                {
                    _cells = Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer.Cells(
                        font is not null && File.Exists(font) ? font : CaptionFont!, _captionField.Text, look, (uint)area.Width, (uint)area.Height,
                        _captionField.Caption.FontRuns(look, CaptionFont!));
                }
                catch (InvalidOperationException error) { _cells = []; _previewError = error.Message; }
                _cellKey = key;
            }
            if (selectAll)
            {
                _captionField.Select(0, _captionField.Text.Length);
                _draggingCaption = false;
                _focusCaption = true;
            }
            else if (ImGui.IsItemClicked() || ImGui.IsMouseDragging(ImGuiMouseButton.Left) && _draggingCaption)
            {
                if (Matrix3x2.Invert(selected.Transform, out var inverse))
                {
                    int pos = _captionField.Hit(_cells, Vector2.Transform(cursor, inverse) - new Vector2(area.X, area.Y), look.Vertical);
                    if (ImGui.IsItemClicked()) { _dragAnchor = pos; _draggingCaption = true; }
                    _captionField.Select(_dragAnchor, pos);
                    _focusCaption = true;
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
            if (handle < 0)
            {
                var hit = _composition.Boxes.FindLastIndex(box =>
                {
                    if (!Matrix3x2.Invert(box.Transform, out var inverse)) return false;
                    var p = Vector2.Transform(cursor, inverse);
                    return p.X >= 0 && p.Y >= 0 && p.X <= box.Width && p.Y <= box.Height;
                });
                if (hit < 0) return;
                _boxIndex = hit;
                selected = _composition.Boxes[hit];
            }
            _boxLockedAxis = 0;
            _boxGesture = new(selected.Transform, cursor, new(selected.Width, selected.Height), handle);
        }
        if (!ImGui.IsItemActive()) _boxGesture = null;
        if (_boxGesture is not { } gesture || !ImGui.IsMouseDragging(ImGuiMouseButton.Left)) return;
        var io = ImGui.GetIO();
        var op = StageHandles.Operation(3, gesture.Handle);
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

    private bool boxRibbon(int width, int height)
    {
        var boxes = _composition.Boxes;
        bool changed = false;
        string label(int i)
        {
            var box = boxes[i];
            var text = box.RichText ? new CompositionText(box.Text, true, SkinText.Current.Styles.ContainsKey).Text : box.Text;
            return $"Box {i + 1}   {text.Split('\n')[0]}";
        }
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(150);
        if (ImGui.BeginCombo("##text boxes", boxes.Count == 0 ? "No text boxes" : label(_boxIndex)))
        {
            for (int i = 0; i < boxes.Count; i++)
                if (ImGui.Selectable(label(i), i == _boxIndex)) _boxIndex = i;
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Active text box");
        ImGui.SameLine();
        if (ImGui.Button("Add text"))
        {
            addBox(width, height);
            _canvasEditing = _focusCaption = true;
            changed = true;
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(boxes.Count == 0);
        if (ImGui.Button("Remove"))
        {
            boxes.RemoveAt(_boxIndex);
            _boxIndex = Math.Max(0, Math.Min(_boxIndex, boxes.Count - 1));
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

    private void greenTranslationMenuItems()
    {
        if (OverrideFolder is { } overrides && ImGui.MenuItem("Open Green replacement skin folder"))
            attempt(() =>
            {
                var folder = Directory.CreateDirectory(overrides).Parent!;
                if (!Waddamburo.Platform.Sdl.SdlApplication.OpenUrl(new Uri(folder.FullName)))
                    throw new InvalidOperationException($"Could not open {folder.FullName}.");
            });
        if (ExportTranslation is null) return;
        if (ImGui.MenuItem("Export TaikoZucchini translation pack...", "", false, _packPicker is null && _packExport is null))
            _packPicker = _application.PickFileAsync(true, "TaikoZucchini translation pack", "tar");
    }

    private void pollOverrideArtwork()
    {
        try
        {
            if (_packPicker is { IsCompleted: true } picked)
            {
                _packPicker = null;
                if (picked.GetAwaiter().GetResult() is { } path && ExportTranslation is { } export)
                {
                    _packStatus = "Rendering replacements and checking game archives...";
                    _packExport = Task.Run(() => export(Path.HasExtension(path) ? path : path + ".tar"));
                }
            }
            if (_packExport is { IsCompleted: true } done)
            {
                _packExport = null;
                _packStatus = done.GetAwaiter().GetResult();
            }
        }
        catch (Exception error) { _packStatus = $"Translation export failed: {error.Message}"; }
        if (_overridePicker is not { } picker || !picker.File.IsCompleted) return;
        _overridePicker = null;
        attempt(() =>
        {
            if (picker.Movie == _document && picker.File.GetAwaiter().GetResult() is { } path)
            {
                SaveTextureOverride!(picker.Name, File.ReadAllBytes(path));
            }
        });
    }
}
