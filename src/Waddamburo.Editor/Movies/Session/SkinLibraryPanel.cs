using ImGuiNET;

namespace Waddamburo.Editor;

public sealed partial class MovieInspectorSession
{
    public SkinLibrary? Library { get; set; }
    public Action<string>? SwitchSkin { get; set; }
    public bool Template { get; set; }
    private string _newName = "", _newAuthor = "";
    private bool _starter = true;

    private void skinLibraryPanel()
    {
        if (Library is not { } library) return;
        void createDialog(bool starter)
        {
            _newName = ""; _starter = starter;
            ImGui.OpenPopup("Create a skin");
        }
        if (ImGui.Button("New skin…")) createDialog(true);
        ImGui.SameLine();
        if (ImGui.Button("Open skin…")) ImGui.OpenPopup("Open a skin");
        if (Template)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Read-only: Duplicate to edit");
            ImGui.SameLine();
            if (ImGui.Button("Duplicate")) createDialog(Path.GetRelativePath(library.Starter, Skin!.Root) == ".");
        }
        if (ImGui.BeginPopup("Create a skin"))
        {
            ImGui.InputText("Name", ref _newName, 100);
            ImGui.InputText("Author", ref _newAuthor, 100);
            if (ImGui.RadioButton("Starter", _starter)) _starter = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("Drumhead", !_starter)) _starter = false;
            if (ImGui.Button("Create") && !string.IsNullOrWhiteSpace(_newName))
                try { switchTo(library.Create(_newName, _newAuthor, _starter)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { _notice = error.Message; }
            ImGui.EndPopup();
        }
        if (ImGui.BeginPopup("Open a skin"))
        {
            if (ImGui.Selectable("Drumhead (read-only)")) switchTo(library.Bundled);
            if (ImGui.Selectable("Starter (read-only)")) switchTo(library.Starter);
            foreach (var item in library.Skins())
                if (ImGui.Selectable($"{item.Name}  ·  {item.Info?.Author}  ·  {item.Info?.Version}  ·  {(item.Compatible ? "compatible" : "other version")}##{item.Folder}"))
                    switchTo(library.Installed(item.Folder));
            ImGui.EndPopup();
        }
    }

    private void switchTo(string root)
    {
        if (Scenes?.IsDirty == true || _textStyles?.IsDirty == true || _document?.IsDirty == true)
        {
            _notice = "Save your edits before opening another skin.";
            return;
        }
        SwitchSkin?.Invoke(root);
    }
}
