using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Provider;

namespace Waddamburo.Editor;

public sealed class SkinLibrary(string home, string bundled, string starter)
{
    public string Bundled => bundled;
    public string Starter => starter;
    public string Installed(string folder) => Path.Combine(home, "skins", folder);
    public InstalledSkin[] Skins() => InstalledSkins.List(home);
    public bool Template(string root) => new[] { bundled, starter, SkinStage.FindRoot(), Path.Combine(SkinStage.FindRoot(), "..", "skins", "starter") }
        .Any(path => Path.GetRelativePath(path, root) == ".");

    public string Create(string name, string author, bool fromStarter)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a name for your skin.");
        var slug = string.Join("-", new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length == 0) slug = "skin";
        if (OperatingSystem.IsWindows() && new[] { "con","prn","aux","nul","com1","com2","com3","com4","com5","com6","com7","com8","com9","lpt1","lpt2","lpt3","lpt4","lpt5","lpt6","lpt7","lpt8","lpt9" }.Contains(slug))
            slug = "skin-" + slug;
        Directory.CreateDirectory(home);
        var staging = Path.Combine(home, ".new-skin-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyPackage(fromStarter ? starter : bundled, staging);
            if (File.Exists(Path.Combine(starter, "README.md")))
                File.Copy(Path.Combine(starter, "README.md"), Path.Combine(staging, "README.md"), true);
            File.WriteAllText(Path.Combine(staging, "skin.json"), new JsonObject
            {
                ["format"] = 1, ["name"] = name, ["author"] = author.Trim(), ["version"] = "0.1.0", ["contract"] = WdNames.Contract
            }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
            Directory.CreateDirectory(Path.Combine(home, "skins"));
            for (var index = 1; ; index++)
            {
                var destination = Installed(index == 1 ? slug : $"{slug}-{index}");
                try { Directory.Move(staging, destination); return destination; }
                catch (IOException) when (Directory.Exists(destination) || File.Exists(destination)) { }
            }
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    internal static void CopyPackage(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (entry.Name.StartsWith(".git", StringComparison.OrdinalIgnoreCase) || entry.Name == ".editor"
                || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var next = Path.Combine(target, entry.Name);
            if (entry is DirectoryInfo) CopyPackage(entry.FullName, next);
            else File.Copy(entry.FullName, next);
        }
    }
}
