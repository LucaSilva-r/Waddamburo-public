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
    int ScannedArchives,
    IReadOnlyList<string>? SkippedArchives = null);

public sealed record TranslationMergeResult(
    int AddedOverrides,
    int IdenticalOverrides,
    int OverwrittenOverrides,
    int KeptExistingOverrides,
    int AddedStyles,
    int AddedFonts,
    IReadOnlyList<TranslationMergeConflict> Conflicts,
    int AddedTexts = 0)
{
    public IReadOnlyList<string> ConflictKeys => Conflicts.Select(static c => c.Key).ToArray();
}

public enum TranslationConflictKind { Texture, Text, Style, Font, FontFile }

/// <summary>
/// Both projects have a different version of one thing. <see cref="Key"/>: the texture's override path, the style or
/// font name, the font file's path under fonts/, or a text's "lang key#id". Mine/Theirs: file paths (textures, font
/// files), the JSON entries (styles, fonts) or the texts.
/// </summary>
public sealed record TranslationMergeConflict(TranslationConflictKind Kind, string Key, string Mine, string Theirs)
{
    public string Id => $"{Kind}:{Key}";
}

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
        withExtractedIfZip(sourcePath, folder => mergeInternal(folder, targetRoot, static _ => false, dryRun: true));

    public static TranslationMergeResult Merge(string sourcePath, string targetRoot, bool overwriteConflicts) =>
        Merge(sourcePath, targetRoot, _ => overwriteConflicts);

    /// <summary>Merges, asking <paramref name="takeTheirs"/> for each conflict (true: the source's version wins).</summary>
    public static TranslationMergeResult Merge(string sourcePath, string targetRoot, Func<TranslationMergeConflict, bool> takeTheirs) =>
        withExtractedIfZip(sourcePath, folder => mergeInternal(folder, targetRoot, takeTheirs, dryRun: false));

    /// <summary>
    /// Extracts a shared project .zip into a new temporary folder and returns the project root inside it, for a merge
    /// that is previewed and then carried out. The caller deletes <c>Temporary</c>.
    /// </summary>
    public static (string Root, string Temporary) ExtractZip(string zipPath)
    {
        var temp = Directory.CreateTempSubdirectory("waddamburo-merge-");
        try
        {
            ZipFile.ExtractToDirectory(zipPath, temp.FullName);
            return (projectRootIn(temp.FullName), temp.FullName);
        }
        catch
        {
            temp.Delete(true);
            throw;
        }
    }

    // If the zip wrapped everything in a single top-level folder, descend into it.
    private static string projectRootIn(string folder)
    {
        if (!Directory.Exists(Path.Combine(folder, "texture-overrides")) && !File.Exists(Path.Combine(folder, SkinText.FileName))
            && Directory.GetDirectories(folder) is [var only])
            return only;
        return folder;
    }

    /// <summary>Copies a project's overrides, text.json, and fonts into a new folder.</summary>
    public static TranslationMergeResult CopyTo(string sourceRoot, string destinationRoot) =>
        mergeInternal(sourceRoot, destinationRoot, static _ => true, dryRun: false);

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
                var stringsDir = Path.Combine(root, TranslationStrings.Folder);
                if (Directory.Exists(stringsDir))
                    foreach (var file in Directory.EnumerateFiles(stringsDir, "*.json"))
                    {
                        archive.CreateEntryFromFile(file, $"{TranslationStrings.Folder}/{Path.GetFileName(file)}", CompressionLevel.Optimal);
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
            return action(projectRootIn(temp.FullName));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static TranslationMergeResult mergeInternal(string sourceFolder, string targetRoot, Func<TranslationMergeConflict, bool> takeTheirs, bool dryRun)
    {
        var (sourceRoot, sourceOverrides) = ResolveDirectories(sourceFolder);
        var (destRoot, destOverrides) = ResolveDirectories(targetRoot);
        if (string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source and destination project folders are the same.");

        int added = 0, identical = 0, overwritten = 0, kept = 0, addedStyles = 0, addedFonts = 0;
        var conflicts = new List<TranslationMergeConflict>();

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
                        var conflict = new TranslationMergeConflict(TranslationConflictKind.Texture, rel, dest, file);
                        conflicts.Add(conflict);
                        if (takeTheirs(conflict))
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

        // Texts per language: a text only they have is added, one both have differently is a conflict.
        int addedTexts = 0;
        var sourceStrings = Path.Combine(sourceRoot, TranslationStrings.Folder);
        if (Directory.Exists(sourceStrings))
        {
            var theirs = new TranslationStrings(sourceRoot);
            var mine = new TranslationStrings(destRoot);
            foreach (var file in Directory.EnumerateFiles(sourceStrings, "*.json").Order(StringComparer.Ordinal))
            {
                var language = Path.GetFileNameWithoutExtension(file);
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject keys) continue;
                foreach (var (key, boxes) in keys)
                    foreach (var (id, _) in boxes as JsonObject ?? [])
                    {
                        if (theirs.Get(language, key, id) is not { } text) continue;
                        var existing = mine.Get(language, key, id);
                        if (existing == text) continue;
                        if (existing is null)
                        {
                            if (!dryRun) mine.Set(language, key, id, text);
                            addedTexts++;
                            continue;
                        }
                        var conflict = new TranslationMergeConflict(TranslationConflictKind.Text, $"{language} {key}#{id}", existing, text);
                        conflicts.Add(conflict);
                        if (takeTheirs(conflict))
                        {
                            if (!dryRun) mine.Set(language, key, id, text);
                            overwritten++;
                        }
                        else kept++;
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
                void mergeSection(string section, TranslationConflictKind kind, ref int counter)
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
                        else if (!JsonNode.DeepEquals(dstSec[key], value))
                        {
                            var conflict = new TranslationMergeConflict(kind, key, dstSec[key]?.ToJsonString() ?? "null", value.ToJsonString());
                            conflicts.Add(conflict);
                            if (takeTheirs(conflict))
                            {
                                dstSec[key] = value.DeepClone();
                                textChanged = true;
                                overwritten++;
                            }
                            else kept++;
                        }
                    }
                }
                mergeSection("fonts", TranslationConflictKind.Font, ref addedFonts);
                mergeSection("styles", TranslationConflictKind.Style, ref addedStyles);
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
                else if (!File.ReadAllBytes(dest).AsSpan().SequenceEqual(File.ReadAllBytes(fontFile)))
                {
                    var conflict = new TranslationMergeConflict(TranslationConflictKind.FontFile, rel.Replace('\\', '/'), dest, fontFile);
                    conflicts.Add(conflict);
                    if (takeTheirs(conflict))
                    {
                        if (!dryRun) File.Copy(fontFile, dest, overwrite: true);
                        overwritten++;
                    }
                    else kept++;
                }
            }
        }

        conflicts.Sort(static (a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : StringComparer.Ordinal.Compare(a.Key, b.Key));
        return new(added, identical, overwritten, kept, addedStyles, addedFonts, conflicts, addedTexts);
    }
}
