using ImGuiNET;

namespace Waddamburo.Editor;

/// <summary>Project-authored editor styling using the existing Dear ImGui widgets.</summary>
internal static class EditorTheme
{
    public static void Apply()
    {
        var style = ImGui.GetStyle();
        style.WindowPadding = new(10, 8);
        style.FramePadding = new(7, 4);
        style.ItemSpacing = new(7, 5);
        style.ItemInnerSpacing = new(6, 4);
        style.WindowRounding = 5; style.ChildRounding = 4; style.FrameRounding = 4;
        style.PopupRounding = 6; style.GrabRounding = 4; style.ScrollbarRounding = 8;
        style.WindowBorderSize = 1; style.FrameBorderSize = 0;
        style.ScrollbarSize = 12;
        style.Colors[(int)ImGuiCol.Text] = new(.86f, .87f, .89f, 1);
        style.Colors[(int)ImGuiCol.TextDisabled] = new(.52f, .55f, .59f, 1);
        style.Colors[(int)ImGuiCol.WindowBg] = new(.145f, .155f, .17f, 1);
        style.Colors[(int)ImGuiCol.ChildBg] = new(.12f, .13f, .145f, 1);
        style.Colors[(int)ImGuiCol.PopupBg] = new(.18f, .19f, .21f, .99f);
        style.Colors[(int)ImGuiCol.Border] = new(.25f, .27f, .3f, .7f);
        style.Colors[(int)ImGuiCol.TitleBg] = new(.115f, .125f, .14f, 1);
        style.Colors[(int)ImGuiCol.TitleBgActive] = new(.19f, .22f, .26f, 1);
        style.Colors[(int)ImGuiCol.FrameBg] = new(.23f, .25f, .28f, 1);
        style.Colors[(int)ImGuiCol.FrameBgHovered] = new(.30f, .33f, .37f, 1);
        style.Colors[(int)ImGuiCol.FrameBgActive] = new(.33f, .37f, .42f, 1);
        style.Colors[(int)ImGuiCol.Button] = new(.25f, .28f, .32f, 1);
        style.Colors[(int)ImGuiCol.ButtonHovered] = new(.34f, .39f, .45f, 1);
        style.Colors[(int)ImGuiCol.ButtonActive] = new(.37f, .46f, .56f, 1);
        style.Colors[(int)ImGuiCol.Header] = new(.25f, .33f, .42f, .8f);
        style.Colors[(int)ImGuiCol.HeaderHovered] = new(.31f, .39f, .48f, 1);
        style.Colors[(int)ImGuiCol.HeaderActive] = new(.35f, .44f, .54f, 1);
        style.Colors[(int)ImGuiCol.CheckMark] = new(.65f, .78f, .91f, 1);
        style.Colors[(int)ImGuiCol.SliderGrab] = new(.51f, .64f, .77f, 1);
        style.Colors[(int)ImGuiCol.SliderGrabActive] = new(.7f, .81f, .92f, 1);
        style.Colors[(int)ImGuiCol.Separator] = new(.27f, .29f, .32f, 1);
    }

    /// <summary>The same theme in neutral greys with the timeline cursor's green, for the chart editor.</summary>
    public static void ApplyNeutral()
    {
        Apply();
        var colors = ImGui.GetStyle().Colors;
        for (var index = 0; index < colors.Count; index++)
        {
            var color = colors[index];
            var grey = color.X * .3f + color.Y * .59f + color.Z * .11f;
            colors[index] = new(grey, grey, grey, color.W);
        }
        foreach (var strong in (ImGuiCol[])[ImGuiCol.CheckMark, ImGuiCol.SliderGrab, ImGuiCol.SliderGrabActive, ImGuiCol.TabSelectedOverline,
            ImGuiCol.SeparatorHovered, ImGuiCol.SeparatorActive, ImGuiCol.NavCursor, ImGuiCol.DragDropTarget])
            colors[(int)strong] = Accent;
        colors[(int)ImGuiCol.TextSelectedBg] = Accent with { W = .35f };
        colors[(int)ImGuiCol.MenuBarBg] = colors[(int)ImGuiCol.TitleBg];
        colors[(int)ImGuiCol.ModalWindowDimBg] = new(0, 0, 0, .5f);
        colors[(int)ImGuiCol.Tab] = new(.19f, .19f, .19f, 1);
        colors[(int)ImGuiCol.TabHovered] = new(.33f, .41f, .30f, 1);
        colors[(int)ImGuiCol.TabSelected] = new(.27f, .35f, .24f, 1);
    }

    public static readonly System.Numerics.Vector4 Accent = new(0x85 / 255f, 0xad / 255f, 0x75 / 255f, 1);
}
