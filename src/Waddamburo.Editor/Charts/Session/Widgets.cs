using System.Numerics;
using ImGuiNET;

namespace Waddamburo.Editor;

// PeepoDrumKit's property tables: a name that can be dragged to change its value, and the value beside it.
public sealed partial class ChartEditorSession
{
    private float _ui = 1; // the window's zoom

    private static bool header(string name) => ImGui.CollapsingHeader(name, ImGuiTreeNodeFlags.DefaultOpen);

    private static bool table(string id = "properties")
    {
        if (!ImGui.BeginTable(id, 2, ImGuiTableFlags.BordersInner | ImGuiTableFlags.Resizable)) return false;
        ImGui.TableSetupColumn("name", ImGuiTableColumnFlags.WidthStretch, .5f);
        ImGui.TableSetupColumn("value", ImGuiTableColumnFlags.WidthStretch, .5f);
        return true;
    }

    /// <summary>A row's name; the value's widget, as wide as its column, comes next.</summary>
    private static void row(string name)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(name);
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
    }

    /// <summary>A row whose name is dragged left and right; true: the value changed.</summary>
    private static bool row(string name, ref double value, double speed)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        var at = ImGui.GetCursorPos();
        ImGui.InvisibleButton($"drag {name}", new(Math.Max(1, ImGui.GetContentRegionAvail().X), ImGui.GetFrameHeight()));
        var (changed, active) = (false, ImGui.IsItemActive());
        if (active || ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        if (active && ImGui.GetIO().MouseDelta.X is not 0 and var moved)
        {
            value = Math.Round(value + moved * speed, 6);
            changed = true;
        }
        ImGui.SetCursorPos(at);
        ImGui.AlignTextToFramePadding();
        if (active) ImGui.TextColored(EditorTheme.Accent, name);
        else ImGui.TextUnformatted(name);
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
        return changed;
    }

    /// <summary>A number with small up and down buttons at its right; Ctrl: by the fast step.</summary>
    private static bool spin(string id, ref double value, double step, double fast, string format, string? shown = null)
    {
        var width = ImGui.CalcItemWidth();
        var height = ImGui.GetFrameHeight();
        var buttons = MathF.Floor(height * .55f);
        var before = value;
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(Math.Max(1, width - buttons));
        ImGui.PushID(id);
        var changed = false;
        if (shown is null) changed = ImGui.InputDouble("##value", ref value, 0, 0, format);
        else
        {
            // Not one value: what they are, until one is typed for all.
            var typed = "";
            if (ImGui.InputTextWithHint("##value", shown, ref typed, 32, ImGuiInputTextFlags.CharsScientific) && ChartValues.Number(typed) is { } number) (value, changed) = (number, true);
        }
        ImGui.SameLine(0, 0);
        var at = ImGui.GetCursorScreenPos();
        ImGui.PushItemFlag(ImGuiItemFlags.ButtonRepeat, true);
        for (var index = 0; index < 2; index++)
        {
            var corner = at + new Vector2(0, index * height / 2);
            ImGui.SetCursorScreenPos(corner);
            if (ImGui.InvisibleButton(index == 0 ? "up" : "down", new(buttons, height / 2)))
                (value, changed) = (Math.Round(value + (index == 0 ? 1 : -1) * (ImGui.GetIO().KeyCtrl ? fast : step), 6), true);
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(corner, corner + new Vector2(buttons, height / 2), ImGui.GetColorU32(ImGui.IsItemActive() ? ImGuiCol.FrameBgActive : ImGui.IsItemHovered() ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg));
            var (middle, reach) = (corner + new Vector2(buttons, height / 2) / 2, buttons * .28f);
            var up = index == 0 ? -1 : 1;
            var (left, right, tip) = (middle + new Vector2(-reach, -reach * .5f * up), middle + new Vector2(reach, -reach * .5f * up), middle + new Vector2(0, reach * .6f * up));
            draw.AddTriangleFilled(left, right, tip, ImGui.GetColorU32(ImGuiCol.Text));
        }
        ImGui.PopItemFlag();
        ImGui.PopID();
        ImGui.EndGroup();
        if (changed && !(double.IsFinite(value) && Math.Abs(value) < 1e9)) (value, changed) = (before, false);
        return changed;
    }

    private enum Icon { InsertAtSelected, FromRange }

    private static bool iconButton(Icon icon, string tooltip, bool enabled)
    {
        var size = ImGui.GetFrameHeight();
        ImGui.BeginDisabled(!enabled);
        ImGui.PushID(tooltip);
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.Button("##icon", new(size, size));
        ImGui.PopID();
        ImGui.EndDisabled();
        var (draw, color, unit) = (ImGui.GetWindowDrawList(), ImGui.GetColorU32(ImGuiCol.Text, enabled ? 1 : .4f), size / 16);
        Vector2 p(float x, float y) => at + new Vector2(x, y) * unit;
        if (icon == Icon.FromRange)
        {
            draw.AddRectFilled(p(2.5f, 3), p(4, 13), color);
            draw.AddRectFilled(p(12, 3), p(13.5f, 13), color);
            draw.AddRectFilled(p(5.5f, 6), p(10.5f, 7.2f), color);
            draw.AddRectFilled(p(5.5f, 9), p(10.5f, 10.2f), color);
        }
        else
        {
            draw.AddRect(p(2.5f, 3), p(10.5f, 9), color, 0, 0, unit);
            draw.AddRectFilled(p(8.5f, 9.6f), p(13.5f, 10.8f), color);
            draw.AddRectFilled(p(10.4f, 7.7f), p(11.6f, 12.7f), color);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tooltip);
        return pressed;
    }

    /// <summary>Buttons side by side of which one is on; the one pressed, or null.</summary>
    private static int? choices(string id, int on, params string[] names)
    {
        int? pressed = null;
        ImGui.PushID(id);
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var width = (ImGui.GetContentRegionAvail().X - gap * (names.Length - 1)) / names.Length;
        for (var index = 0; index < names.Length; index++)
        {
            if (index > 0) ImGui.SameLine(0, gap);
            foreach (var color in (ImGuiCol[])[ImGuiCol.Button, ImGuiCol.ButtonHovered, ImGuiCol.ButtonActive])
                ImGui.PushStyleColor(color, ImGui.GetColorU32(index == on && color == ImGuiCol.Button ? ImGuiCol.ButtonActive : color, index == on ? 1 : .5f));
            if (ImGui.Button(names[index], new(width, 0))) pressed = index;
            ImGui.PopStyleColor(3);
        }
        ImGui.PopID();
        return pressed;
    }

    /// <summary>"Add" or "Remove", with the icons beside it.</summary>
    private static bool wideButton(string text, bool enabled, int icons)
    {
        ImGui.BeginDisabled(!enabled);
        var pressed = ImGui.Button(text, new(-1 - icons * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X), 0));
        ImGui.EndDisabled();
        return pressed;
    }

    private static void tooltip(string text)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled | ImGuiHoveredFlags.DelayShort)) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
}
