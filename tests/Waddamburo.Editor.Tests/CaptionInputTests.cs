using System.Numerics;
using ImGuiNET;

namespace Waddamburo.Editor.Tests;

public sealed class CaptionInputTests
{
    [Fact]
    public void InvalidCallbackOffsetsAreBoundedAtScalarBoundaries()
    {
        Assert.Equal((0, 4, 1), CaptionInput.ToSelection("A🥁日", 999, -1, 3));
    }

    [Fact]
    public void ClickingFormatControlsPreservesTheSelectedPhrase()
    {
        var context = ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = new(800, 600);
        io.Fonts.GetTexDataAsRGBA32(out nint _, out int _, out int _);
        var field = new CaptionField();
        var box = new Waddamburo.Game.Scenes.TextureTextComposition.Box { Text = "Select me" };
        Vector2 boldButton = default, colourButton = default, applyColour = default;
        bool focus = true;
        void frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowSize(new(550, 400));
            ImGui.Begin("Caption toolbar test", ImGuiWindowFlags.NoSavedSettings);
            field.Keyboard(box, focus);
            focus = false;
            field.Toolbar(box, (icon, hint, active) =>
            {
                bool clicked = ImGui.Button(icon, new Vector2(29, 25));
                var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
                if (icon == "bold") boldButton = center;
                if (icon == "baseline") colourButton = center;
                return clicked;
            });
            // Appending to an open ImGui popup resumes its layout after the Apply button.
            if (ImGui.BeginPopup("Selection colour"))
            {
                applyColour = ImGui.GetCursorScreenPos() + new Vector2(20, -ImGui.GetStyle().ItemSpacing.Y - ImGui.GetFrameHeight() / 2);
                ImGui.EndPopup();
            }
            ImGui.End();
            ImGui.Render();
        }
        void click(Vector2 position)
        {
            io.AddMousePosEvent(position.X, position.Y);
            frame();
            io.AddMouseButtonEvent(0, true);
            frame();
            io.AddMouseButtonEvent(0, false);
            frame();
        }
        try
        {
            frame();
            frame();
            frame();
            // The canvas supplies caret offsets in the rendered text's coordinates.
            field.Select(0, 6);
            frame();
            io.AddInputCharactersUTF8("Edit");
            frame();
            Assert.Equal("Edit me", box.Text);
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            io.AddKeyEvent(ImGuiKey.A, true);
            frame();
            io.AddKeyEvent(ImGuiKey.A, false);
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            frame();
            Assert.Equal((0, 7), field.Selection);
            click(boldButton);
            Assert.Equal("[b]Edit me[/b]", box.Text);
            Assert.Equal((0, 7), field.Selection);
            click(colourButton);
            Assert.True(ImGui.IsPopupOpen("Selection colour", ImGuiPopupFlags.AnyPopupId));
            Assert.Equal((0, 7), field.Selection);
            frame();
            click(applyColour);
            Assert.Contains("color=#", box.Text);
            Assert.Equal((0, 7), field.Selection);
            string markup = box.Text;
            field.Select(2, 2);
            click(boldButton);
            Assert.True((bool?)box.Settings["bold"]);
            Assert.Equal(markup, box.Text);

        }
        finally { ImGui.DestroyContext(context); }
    }

    [Fact]
    public void NativeMultilineSelectionTracksEditingAndSelectAll()
    {
        var context = ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = new(640, 480);
        io.Fonts.GetTexDataAsRGBA32(out nint _, out int _, out int _);
        var input = new CaptionInput();
        string caption = "カード";
        Vector2 position = default;
        void frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowSize(new(400, 250));
            ImGui.Begin("Caption input test", ImGuiWindowFlags.NoSavedSettings);
            position = ImGui.GetCursorScreenPos() + new Vector2(6, 6);
            input.Draw(ref caption);
            ImGui.End();
            ImGui.Render();
        }
        try
        {
            frame();
            io.AddMousePosEvent(position.X, position.Y);
            io.AddMouseButtonEvent(0, true);
            frame();
            io.AddMouseButtonEvent(0, false);
            frame();
            io.AddKeyEvent(ImGuiKey.ModCtrl, true);
            io.AddKeyEvent(ImGuiKey.A, true);
            frame();
            Assert.Equal((0, caption.Length), (input.Selection!.Value.From, input.Selection.Value.To));
            io.AddKeyEvent(ImGuiKey.A, false);
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            frame();
            io.AddInputCharactersUTF8("Play");
            frame();
            Assert.Equal("Play", caption);
            Assert.Equal((4, 4, 4), input.Selection);
        }
        finally { ImGui.DestroyContext(context); }
    }
}
