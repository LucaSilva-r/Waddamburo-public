using System.Numerics;
using ImGuiNET;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor;

internal sealed partial class CaptionField
{
    private TextureTextComposition.Box? _captionBox;
    private CompositionText _visibleCaption = new("", false, _ => false);
    private int _selectionFrom, _selectionTo, _captionCursor;
    private Vector4 _selectionColour = new(1, .82f, .2f, 1);
    private string _styleSearch = "";

    private readonly CaptionInput _captionInput = new();

    public bool Typing { get; private set; }
    public (int From, int To) Selection => (_selectionFrom, _selectionTo);

    public void Bind(TextureTextComposition.Box box)
    {
        if (!ReferenceEquals(_captionBox, box))
        {
            _captionBox = box;
            _visibleCaption = new(box.Text, box.RichText, SkinText.Current.Styles.ContainsKey);
            _selectionFrom = _selectionTo = _captionCursor = 0;
        }
    }

    public CompositionText Caption => _visibleCaption;
    public string Text => _visibleCaption.Text;
    public int Cursor => _captionCursor;

    public void Select(int anchor, int cursor)
    {
        anchor = Math.Clamp(anchor, 0, Text.Length);
        cursor = Math.Clamp(cursor, 0, Text.Length);
        _selectionFrom = Math.Min(anchor, cursor);
        _selectionTo = Math.Max(anchor, cursor);
        _captionCursor = cursor;
        _captionInput.Select(Text, anchor, cursor);
    }

    public bool Keyboard(TextureTextComposition.Box box, bool focus, bool suppressSelectionSync = false)
    {
        Bind(box);
        bool changed = false;
        string visible = _visibleCaption.Text;
        if (focus) ImGui.SetKeyboardFocusHere();
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.TextSelectedBg, Vector4.Zero);
        var edited = _captionInput.Draw(ref visible, new Vector2(1, 1));
        ImGui.PopStyleColor(3);
        Typing = ImGui.IsItemActive();
        // ImGui can collapse the selection on the frame a click outside ends editing.
        // Preserve the last active range for controls and popups in the parent window.
        if (!suppressSelectionSync && _captionInput.Selection is { } selection && (Typing || edited)
            && !(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsItemHovered()))
            (_selectionFrom, _selectionTo, _captionCursor) = selection;
        if (edited)
        {
            _visibleCaption.Edit(visible, Math.Clamp(_captionCursor, 0, visible.Length));
            box.Text = box.RichText ? _visibleCaption.Encode() : visible;
            changed = true;
        }
        return changed;
    }

    public bool Toolbar(TextureTextComposition.Box box, Func<string, string, bool, bool> button, bool editText = true,
        Action<string?>? manageStyles = null, Action<Action<uint>>? pickColor = null)
    {
        Bind(box);
        bool changed = false;
        bool selected = editText && _selectionTo > _selectionFrom && _selectionTo <= Text.Length;
        var basis = box.Typography().Style;
        var tags = selected ? Caption.TagsAt(_selectionFrom) : [];
        bool bold = (bool?)box.Settings["bold"] == true;
        bool italic = (bool?)box.Settings["italic"] == true;
        var look = CompositionText.ResolveLook(tags, basis, bold, italic);
        void format(string? tag)
        {
            if (selected)
            {
                Caption.Format(_selectionFrom, _selectionTo, tag);
                box.RichText = true;
                box.Text = Caption.Encode();
                Select(_captionCursor == _selectionFrom ? _selectionTo : _selectionFrom, _captionCursor);
            }
            else if (tag is null)
            {
                if (box.Settings["style"] is { } oldStyle && SkinText.Current.Styles.TryGetValue((string)oldStyle!, out var inherited))
                    foreach (var key in new[] { "align", "valign", "fit", "spacing", "lineHeight", "vertical", "minSize", "maxLines", "collapse" })
                        if (!box.Settings.ContainsKey(key) && inherited[key] is { } value) box.Settings[key] = value.DeepClone();
                foreach (var key in new[] { "appearanceStyle", "appearance", "font", "size", "bold", "italic", "color", "layers", "slant", "style" })
                    box.Settings.Remove(key);
            }
            else
            {
                var parts = tag.Split('=', 2);
                switch (parts[0])
                {
                    case "b": case "i":
                        string key = tag == "b" ? "bold" : "italic";
                        box.Settings[key] = !((bool?)box.Settings[key] ?? false);
                        break;
                    case "look":
                        box.UseAppearance(parts[1]);
                        break;
                    case "size":
                        box.Settings["size"] = float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    default: box.Settings[parts[0]] = parts[1]; break;
                }
            }
            changed = true;
        }
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(130);
        if (ImGui.BeginCombo("##font", look.Font))
        {
            foreach (var font in SkinText.Current.Fonts.Keys.Prepend(SkinText.GameFont))
                if (ImGui.Selectable(font, font == look.Font)) format("font=" + font);
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Font");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(65);
        float size = look.Size;
        if (ImGui.DragFloat("##size", ref size, .2f, 1, 512, "%.1f", ImGuiSliderFlags.AlwaysClamp))
            format("size=" + size.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        ImGui.SetItemTooltip("Font size");
        if (button("bold", "Bold", (bold || tags.Contains("b")) && !tags.Contains("normalweight"))) format(selected && bold ? "normalweight" : "b");
        ImGui.SameLine();
        if (button("italic", "Italic", (italic || tags.Contains("i")) && !tags.Contains("upright"))) format(selected && italic ? "upright" : "i");
        ImGui.SameLine();
        if (button("baseline", "Text colour", false))
        {
            var rgba = look.Layers[^1].Top;
            _selectionColour = new Vector4(rgba >> 24, (rgba >> 16) & 255, (rgba >> 8) & 255, rgba & 255) / 255;
            ImGui.OpenPopup("Selection colour");
        }
        if (ImGui.BeginPopup("Selection colour"))
        {
            ImGui.ColorPicker4("##colour", ref _selectionColour, ImGuiColorEditFlags.AlphaBar);
            if (ImGui.Button("Apply colour"))
            {
                format("color=" + MovieInspectorSession.hex(_selectionColour));
                ImGui.CloseCurrentPopup();
            }
            if (pickColor is not null)
            {
                ImGui.SameLine();
                if (ImGui.Button("Pick from texture"))
                {
                    pickColor(rgba => format("color=" + TextureTextComposition.FormatColor(rgba)));
                    ImGui.CloseCurrentPopup();
                }
            }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (button("remove-formatting", "Clear character formatting", false)) format(null);
        ImGui.TextDisabled(selected ? "Font · selection" : "Font · base style");
        ImGui.EndGroup();
        ImGui.SameLine(0, 22);
        ImGui.BeginGroup();
        string? current = tags.LastOrDefault(t => t.StartsWith("look=", StringComparison.Ordinal))?[5..] ?? (string?)box.Settings["appearanceStyle"] ?? (string?)box.Settings["appearance"];
        var styles = SkinText.Current.Styles;
        int tileCount = Math.Clamp((int)((ImGui.GetContentRegionAvail().X - 205) / 88), 0, 3);
        foreach (var name in styles.Keys.Take(tileCount))
        {
            var origin = ImGui.GetCursorScreenPos();
            var preview = SkinText.Current.Resolve(new System.Text.Json.Nodes.JsonObject { ["style"] = name }.ToJsonString(), 24, 'c', 0xffffff).Style;
            if (ImGui.Button("##style " + name, new Vector2(80, 53))) format("look=" + name);
            var draw = ImGui.GetWindowDrawList();
            draw.PushClipRect(origin + new Vector2(3, 0), origin + new Vector2(77, 53), true);
            var rgba = preview.Layers[^1].Top;
            var colour = ImGui.ColorConvertFloat4ToU32(new Vector4(rgba >> 24, (rgba >> 16) & 255, (rgba >> 8) & 255, rgba & 255) / 255);
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 1.35f, origin + new Vector2(7, 2), colour, "Aa");
            draw.AddText(origin + new Vector2(7, 29), ImGui.GetColorU32(ImGuiCol.Text), name);
            draw.PopClipRect();
            if (current == name) draw.AddRect(origin, origin + new Vector2(80, 53), ImGui.GetColorU32(ImGuiCol.CheckMark));
            ImGui.SetItemTooltip(name);
            ImGui.SameLine();
        }
        ImGui.BeginDisabled(styles.Count == 0);
        if (button("palette", styles.Count == 0 ? "No skin styles" : "All skin styles", false)) ImGui.OpenPopup("Style gallery");
        ImGui.EndDisabled();
        if (ImGui.BeginPopup("Style gallery"))
        {
            if (ImGui.IsWindowAppearing()) { _styleSearch = ""; ImGui.SetKeyboardFocusHere(); }
            ImGui.SetNextItemWidth(260);
            var enter = ImGui.InputTextWithHint("##style search", "Search styles", ref _styleSearch, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            var shown = styles.Keys.Where(name => name.Contains(_styleSearch, StringComparison.OrdinalIgnoreCase)).ToList();
            // At most ~16 rows tall; the rest scrolls.
            var rows = Math.Clamp(shown.Count, 1, 16);
            if (ImGui.BeginChild("##styles", new Vector2(260, rows * ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2)))
            {
                foreach (var name in shown)
                {
                    if (ImGui.Selectable(name, name == current)) { format("look=" + name); ImGui.CloseCurrentPopup(); }
                    if (name == current && ImGui.IsWindowAppearing()) ImGui.SetScrollHereY();
                }
                if (shown.Count == 0) ImGui.TextDisabled("No style matches.");
            }
            ImGui.EndChild();
            // Enter takes the only (or first) match.
            if (enter && shown.Count > 0) { format("look=" + shown[0]); ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        if (tileCount == 0 || styles.Count == 0) ImGui.Dummy(new Vector2(1, 23));
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("Styles");
        ImGui.SameLine();
        ImGui.BeginDisabled(manageStyles is null);
        if (ImGui.SmallButton("Manage styles..."))
            manageStyles?.Invoke(current ?? (string?)box.Settings["style"]);
        ImGui.EndDisabled();
        ImGui.EndGroup();
        return changed;
    }
}
