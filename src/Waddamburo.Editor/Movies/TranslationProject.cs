using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waddamburo.Game.Scenes;

namespace Waddamburo.Editor;

public sealed record TranslationArchiveMatch(string RelativePath, string FullPath, bool IsNut, int SlotCount);

public sealed record TranslationOverrideEntry(
    string Key,
    string FullPath,
    int Width,
    int Height,
    string Kind,
    string Summary,
    IReadOnlyList<TranslationArchiveMatch> Matches,
    TranslationPreview? Original = null,
    TranslationPreview? Replaced = null);

/// <summary>RGBA8 pixels of a texture, for the overview's before/after thumbnails.</summary>
public sealed record TranslationPreview(int Width, int Height, byte[] Rgba);

public sealed record TranslationArchiveSummary(
    string RelativePath,
    string FullPath,
    bool IsNut,
    int TranslatedSlots,
    int TotalTextures,
    IReadOnlyList<string> OverrideKeys);

public sealed record TranslationOverviewReport(
    string ProjectRoot,
    IReadOnlyList<TranslationOverrideEntry> Overrides,
    IReadOnlyList<TranslationArchiveSummary> Archives,
    int TotalAffectedSlots,
    int UnmatchedOverrides,
    int ScannedArchives);

public sealed record TranslationMergeResult(
    int AddedOverrides,
    int IdenticalOverrides,
    int OverwrittenOverrides,
    int KeptExistingOverrides,
    int AddedStyles,
    int AddedFonts,
    IReadOnlyList<string> ConflictKeys);

/// <summary>Shareable folder layout and merge/copy helpers for Green translation projects.</summary>
public static class TranslationProject
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Resolves the project root and its texture-overrides folder whether the caller picked the project root
    /// or the nested texture-overrides directory directly.
    /// </summary>
    public static (string ProjectRoot, string OverridesDir) ResolveDirectories(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (Path.GetFileName(full).Equals("texture-overrides", StringComparison.OrdinalIgnoreCase))
            return (Path.GetDirectoryName(full) ?? full, full);
        return (full, Path.Combine(full, "texture-overrides"));
    }

    public static (string Kind, string Summary) DescribeOverride(byte[] bytes, int width, int height)
    {
        if (bytes is not [(byte)'{', ..])
        {
            if (bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..])
                return ("Artwork", $"PNG image ({bytes.Length / 1024.0:0.#} KB)");
            return ("Artwork", $"SVG / image ({bytes.Length / 1024.0:0.#} KB)");
        }
        try
        {
            var composition = TextureTextComposition.Read(JsonNode.Parse(bytes), Math.Max(1, width), Math.Max(1, height));
            bool hasText = composition.Boxes.Any(static b => !b.IsShape && !string.IsNullOrWhiteSpace(b.Text));
            bool hasShapes = composition.Boxes.Any(static b => b.IsShape);
            bool hasBg = composition.Background is { Length: > 0 };
            var kindParts = new List<string>();
            if (hasText) kindParts.Add("Text");
            else if (hasShapes) kindParts.Add("Shapes");
            if (hasBg) kindParts.Add("BG");
            if (composition.KeepOriginal) kindParts.Add("Orig");
            string kind = kindParts.Count > 0 ? string.Join(" + ", kindParts) : "Empty";

            var snippets = new List<string>();
            foreach (var box in composition.Boxes)
            {
                if (box.IsShape || string.IsNullOrWhiteSpace(box.Text)) continue;
                var plain = box.RichText
                    ? new CompositionText(box.Text, true, static _ => false).Text
                    : box.Text;
                var oneLine = string.Join(" ", plain.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
                if (oneLine.Length > 0) snippets.Add(oneLine);
            }
            string summary = snippets.Count > 0
                ? string.Join(" / ", snippets)
                : hasShapes
                    ? $"{composition.Boxes.Count(static b => b.IsShape)} shape(s)"
                    : hasBg
                        ? "Custom background"
                        : "(empty)";
            return (kind, summary);
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or InvalidOperationException)
        {
            return ("Invalid", error.Message);
        }
    }

    public static TranslationMergeResult PreviewMerge(string sourcePath, string targetRoot) =>
        withExtractedIfZip(sourcePath, folder => mergeInternal(folder, targetRoot, overwriteConflicts: false, dryRun: true));

    public static TranslationMergeResult Merge(string sourcePath, string targetRoot, bool overwriteConflicts) =>
        withExtractedIfZip(sourcePath, folder => mergeInternal(folder, targetRoot, overwriteConflicts, dryRun: false));

    /// <summary>Copies a project's overrides, text.json, and fonts into a new folder.</summary>
    public static TranslationMergeResult CopyTo(string sourceRoot, string destinationRoot) =>
        mergeInternal(sourceRoot, destinationRoot, overwriteConflicts: true, dryRun: false);

    /// <summary>Packages a translation project (texture-overrides, text.json, fonts) into a shareable .zip file.</summary>
    public static int ExportZip(string projectRoot, string zipPath)
    {
        var (root, overridesDir) = ResolveDirectories(projectRoot);
        var destination = Path.HasExtension(zipPath) ? zipPath : zipPath + ".zip";
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        int fileCount = 0;
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                if (Directory.Exists(overridesDir))
                {
                    foreach (var file in Directory.EnumerateFiles(overridesDir, "*.override", SearchOption.AllDirectories))
                    {
                        var rel = "texture-overrides/" + Path.GetRelativePath(overridesDir, file).Replace('\\', '/');
                        archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                        fileCount++;
                    }
                }
                var textJson = Path.Combine(root, SkinText.FileName);
                if (File.Exists(textJson))
                {
                    archive.CreateEntryFromFile(textJson, SkinText.FileName, CompressionLevel.Optimal);
                    fileCount++;
                }
                var fontsDir = Path.Combine(root, "fonts");
                if (Directory.Exists(fontsDir))
                {
                    foreach (var file in Directory.EnumerateFiles(fontsDir, "*", SearchOption.AllDirectories))
                    {
                        var rel = "fonts/" + Path.GetRelativePath(fontsDir, file).Replace('\\', '/');
                        archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                        fileCount++;
                    }
                }
            }
            if (fileCount == 0)
                throw new InvalidDataException("There are no translations or styles in this project to share.");
            File.Move(temporary, destination, true);
            return fileCount;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static T withExtractedIfZip<T>(string sourcePath, Func<string, T> action)
    {
        if (!File.Exists(sourcePath) || !sourcePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return action(sourcePath);
        var temp = Directory.CreateTempSubdirectory("waddamburo-merge-");
        try
        {
            ZipFile.ExtractToDirectory(sourcePath, temp.FullName);
            // If the zip wrapped everything in a single top-level folder, descend into it.
            var root = temp.FullName;
            if (!Directory.Exists(Path.Combine(root, "texture-overrides")) && !File.Exists(Path.Combine(root, SkinText.FileName)))
            {
                var subdirs = Directory.GetDirectories(root);
                if (subdirs.Length == 1) root = subdirs[0];
            }
            return action(root);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static TranslationMergeResult mergeInternal(string sourceFolder, string targetRoot, bool overwriteConflicts, bool dryRun)
    {
        var (sourceRoot, sourceOverrides) = ResolveDirectories(sourceFolder);
        var (destRoot, destOverrides) = ResolveDirectories(targetRoot);
        if (string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source and destination project folders are the same.");

        int added = 0, identical = 0, overwritten = 0, kept = 0, addedStyles = 0, addedFonts = 0;
        var conflicts = new List<string>();

        if (Directory.Exists(sourceOverrides))
        {
            foreach (var file in Directory.EnumerateFiles(sourceOverrides, "*.override", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(sourceOverrides, file).Replace('\\', '/');
                var dest = Path.Combine(destOverrides, rel.Replace('/', Path.DirectorySeparatorChar));
                var srcBytes = File.ReadAllBytes(file);
                if (!File.Exists(dest))
                {
                    if (!dryRun)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.WriteAllBytes(dest, srcBytes);
                    }
                    added++;
                }
                else
                {
                    var dstBytes = File.ReadAllBytes(dest);
                    if (srcBytes.AsSpan().SequenceEqual(dstBytes))
                    {
                        identical++;
                    }
                    else
                    {
                        conflicts.Add(rel);
                        if (overwriteConflicts)
                        {
                            if (!dryRun) File.WriteAllBytes(dest, srcBytes);
                            overwritten++;
                        }
                        else
                        {
                            kept++;
                        }
                    }
                }
            }
        }

        // Merge text.json styles and font entries (never clobbering existing entries unless overwriteConflicts).
        var srcTextPath = Path.Combine(sourceRoot, SkinText.FileName);
        if (File.Exists(srcTextPath))
        {
            var dstTextPath = Path.Combine(destRoot, SkinText.FileName);
            var srcNode = JsonNode.Parse(File.ReadAllText(srcTextPath)) as JsonObject;
            if (srcNode is not null)
            {
                var dstNode = File.Exists(dstTextPath)
                    ? JsonNode.Parse(File.ReadAllText(dstTextPath)) as JsonObject ?? new JsonObject { ["format"] = 1 }
                    : new JsonObject { ["format"] = 1 };
                bool textChanged = false;
                void mergeSection(string section, ref int counter)
                {
                    if (srcNode[section] is not JsonObject srcSec) return;
                    if (dstNode[section] is not JsonObject dstSec)
                    {
                        dstSec = new JsonObject();
                        dstNode[section] = dstSec;
                    }
                    foreach (var (key, value) in srcSec)
                    {
                        if (value is null) continue;
                        if (!dstSec.ContainsKey(key))
                        {
                            dstSec[key] = value.DeepClone();
                            counter++;
                            textChanged = true;
                        }
                        else if (overwriteConflicts && !JsonNode.DeepEquals(dstSec[key], value))
                        {
                            dstSec[key] = value.DeepClone();
                            textChanged = true;
                        }
                    }
                }
                mergeSection("fonts", ref addedFonts);
                mergeSection("styles", ref addedStyles);
                if (textChanged && !dryRun)
                {
                    Directory.CreateDirectory(destRoot);
                    File.WriteAllText(dstTextPath, dstNode.ToJsonString(Indented) + "\n");
                }
            }
        }

        // Copy font files from fonts/ if present.
        var srcFontsDir = Path.Combine(sourceRoot, "fonts");
        if (Directory.Exists(srcFontsDir))
        {
            var dstFontsDir = Path.Combine(destRoot, "fonts");
            foreach (var fontFile in Directory.EnumerateFiles(srcFontsDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(srcFontsDir, fontFile);
                var dest = Path.Combine(dstFontsDir, rel);
                if (!File.Exists(dest))
                {
                    if (!dryRun)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(fontFile, dest);
                    }
                }
            }
        }

        conflicts.Sort(StringComparer.Ordinal);
        return new(added, identical, overwritten, kept, addedStyles, addedFonts, conflicts);
    }
}
