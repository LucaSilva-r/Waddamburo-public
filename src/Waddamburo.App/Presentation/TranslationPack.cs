using System.Buffers.Binary;
using System.Formats.Tar;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;
using SkiaSharp;
using Waddamburo.Editor;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl.Text;
using Waddamburo.Providers.Stock;

namespace Waddamburo.App.Presentation;

internal static class TranslationPack
{
    private sealed record Patch(uint Offset, uint Length, byte[] Digest);
    private sealed record GreenSong(string MusicId, string Genre);

    /// <summary>
    /// Standalone .nut files shipped with Green (from hash/S111_*.md5 manifests when present,
    /// so leftover files from older gen-3 installations are excluded).
    /// </summary>
    internal static IReadOnlyList<(string RelativePath, string FullPath)> ShippedNutFiles(string usrdir, bool nutdataOnly = false)
    {
        var hashDir = Path.Combine(usrdir, "hash");
        var manifests = Directory.Exists(hashDir)
            ? Directory.GetFiles(hashDir, "S111_*.md5").Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(string RelativePath, string FullPath)>();
        void consider(string relative)
        {
            var normalized = relative.Replace('\\', '/');
            if (!normalized.EndsWith(".nut", StringComparison.OrdinalIgnoreCase)) return;
            if (nutdataOnly && !normalized.StartsWith("data/nutdata/", StringComparison.OrdinalIgnoreCase)) return;
            if (!seen.Add(normalized)) return;
            var full = Path.Combine(usrdir, normalized.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full)) result.Add((normalized, full));
        }
        if (manifests.Length > 0)
        {
            foreach (var manifest in manifests)
                foreach (var line in File.ReadLines(manifest))
                {
                    var trimmed = line.Trim();
                    int sep = trimmed.IndexOfAny([' ', '\t']);
                    if (sep <= 0) continue;
                    var rel = trimmed[(sep + 1)..].TrimStart();
                    if (rel.Length > 0) consider(rel);
                }
        }
        else
        {
            var nutRoot = Path.Combine(usrdir, "data", "nutdata");
            if (Directory.Exists(nutRoot))
                foreach (var file in Directory.EnumerateFiles(nutRoot, "*.nut", SearchOption.AllDirectories))
                    consider(Path.GetRelativePath(usrdir, file));
        }
        result.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        return result;
    }

    /// <param name="usrdir">The game's USRDIR, whose archives are scanned.</param>
    /// <param name="projectRoot">The translation project's folder.</param>
    /// <param name="font">Given: each matched translation also gets its original and rendered replacement as previews.</param>
    /// <param name="language">The language previews and summaries are drawn in (null: the fallback).</param>
    public static TranslationOverviewReport ScanOverview(string usrdir, string projectRoot, string? font = null, string? language = null)
    {
        var strings = new TranslationStrings(TranslationProject.ResolveDirectories(projectRoot).ProjectRoot) { Language = language ?? TranslationStrings.DefaultFallback };
        var originals = new Dictionary<string, LumenTextureContent>(StringComparer.Ordinal);
        var skipped = new List<string>(); // archives that could not be read (a texture format not supported)
        var (resolvedRoot, overrideDirectory) = TranslationProject.ResolveDirectories(projectRoot);
        var files = Directory.Exists(overrideDirectory)
            ? Directory.GetFiles(overrideDirectory, "*.override", SearchOption.AllDirectories)
            : [];

        var entries = new Dictionary<string, (string FullPath, int Width, int Height, string Kind, string Summary, List<TranslationArchiveMatch> Matches)>(StringComparer.Ordinal);
        var dimensions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string key = Path.GetRelativePath(overrideDirectory, file).Replace('\\', '/');
            int slash = key.IndexOf('/');
            string size = slash > 0 ? key[..slash] : "";
            int width = 0, height = 0;
            if (size.Split('x') is [var wStr, var hStr] && int.TryParse(wStr, out var w) && int.TryParse(hStr, out var h))
            {
                width = w;
                height = h;
                dimensions.Add(size);
            }
            var raw = File.ReadAllBytes(file);
            var localized = strings.Localize(key, raw);
            var (kind, summary) = TranslationProject.DescribeOverride(localized ?? raw, width, height);
            if (localized is null) summary = $"(no {strings.Language} text) " + summary;
            entries[key] = (file, width, height, kind, summary, []);
        }

        var archiveSummaries = new List<TranslationArchiveSummary>();
        int scannedArchives = 0;
        int totalAffectedSlots = 0;

        void recordArchive(string relativePath, string fullPath, bool isNut, int totalTextures, Dictionary<string, int> keyCounts)
        {
            if (keyCounts.Count == 0) return;
            int archiveSlots = 0;
            foreach (var (key, count) in keyCounts)
            {
                entries[key].Matches.Add(new(relativePath, fullPath, isNut, count));
                archiveSlots += count;
            }
            totalAffectedSlots += archiveSlots;
            var keys = keyCounts.Keys.Order(StringComparer.Ordinal).ToArray();
            archiveSummaries.Add(new(relativePath, fullPath, isNut, archiveSlots, totalTextures, keys));
        }

        if (entries.Count > 0)
        {
            string packedRoot = Path.Combine(usrdir, "data", "lumendata", "packed");
            if (Directory.Exists(packedRoot))
            {
                foreach (string path in Directory.EnumerateFiles(packedRoot, "*.ddp", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(path);
                        if (!bytes.AsSpan().StartsWith("LM_NUT_TYPE1"u8)) continue;
                        scannedArchives++;
                        var index = DdpArchiveIndex.Parse(bytes);
                        int totalTextures = 0;
                        var keyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var entry in index.Textures)
                        {
                            var pack = NutFile.Parse(bytes.AsMemory(checked((int)entry.Offset), checked((int)entry.Length)));
                            totalTextures += pack.Textures.Length;
                            foreach (var texture in pack.Textures)
                            {
                                string size = $"{texture.Width}x{texture.Height}";
                                if (!dimensions.Contains(size)) continue;
                                var source = LumenTextureContent.FromNut(0, texture, false);
                                string key = $"{size}/{LumenMovieContent.Hash(source):x32}.override";
                                if (!entries.ContainsKey(key)) continue;
                                keyCounts[key] = keyCounts.GetValueOrDefault(key) + 1;
                                originals.TryAdd(key, source);
                            }
                        }
                        string relative = Path.GetRelativePath(packedRoot, path).Replace('\\', '/');
                        recordArchive(relative, path, isNut: false, totalTextures, keyCounts);
                    }
                    catch (FormatException error) { skipped.Add($"{Path.GetFileName(path)}: {error.Message}"); }
                }
            }

            foreach (var (relative, path) in ShippedNutFiles(usrdir))
            {
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    if (!bytes.AsSpan().StartsWith("NTP3"u8)) continue;
                    scannedArchives++;
                    var pack = NutFile.Parse(bytes);
                    var keyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var texture in pack.Textures)
                    {
                        string size = $"{texture.Width}x{texture.Height}";
                        if (!dimensions.Contains(size)) continue;
                        var source = LumenTextureContent.FromNut(0, texture, false);
                        string key = $"{size}/{LumenMovieContent.Hash(source):x32}.override";
                        if (!entries.ContainsKey(key)) continue;
                        keyCounts[key] = keyCounts.GetValueOrDefault(key) + 1;
                        originals.TryAdd(key, source);
                    }
                    string label = relative.StartsWith("data/", StringComparison.OrdinalIgnoreCase) ? relative["data/".Length..] : relative;
                    recordArchive(label, path, isNut: true, pack.Textures.Length, keyCounts);
                }
                catch (FormatException error) { skipped.Add($"{relative}: {error.Message}"); }
            }
        }

        // ponytail: every preview rendered on each scan (full size, in memory); render on demand if projects grow large.
        (TranslationPreview?, TranslationPreview?) previews(string key, string file)
        {
            if (font is null || !originals.TryGetValue(key, out var original)) return (null, null);
            TranslationPreview? replaced = null;
            try
            {
                var bytes = strings.Localize(key, File.ReadAllBytes(file));
                if (bytes is null) return (new(original.Width, original.Height, original.Pixels()), null);
                var image = TextureOverrideRenderer.Replacement(bytes, original, font);
                replaced = new(image.Width, image.Height, image.Pixels());
            }
            catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or IOException)
            { }
            return (new(original.Width, original.Height, original.Pixels()), replaced);
        }
        var overrideList = entries
            .Select(kvp => (kvp, preview: previews(kvp.Key, kvp.Value.FullPath)))
            .Select(x => new TranslationOverrideEntry(
                x.kvp.Key,
                x.kvp.Value.FullPath,
                x.kvp.Value.Width,
                x.kvp.Value.Height,
                x.kvp.Value.Kind,
                x.kvp.Value.Summary,
                x.kvp.Value.Matches.OrderBy(static m => m.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray(),
                x.preview.Item1,
                x.preview.Item2))
            .OrderByDescending(static e => e.Matches.Count)
            .ThenBy(static e => e.Matches.Count > 0 ? e.Matches[0].RelativePath : "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(static e => e.Key, StringComparer.Ordinal)
            .ToArray();

        archiveSummaries.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        int unmatched = overrideList.Count(static e => e.Matches.Count == 0);
        foreach (var problem in skipped) Console.Error.WriteLine($"Translation scan skipped {problem}");
        return new(resolvedRoot, overrideList, archiveSummaries, totalAffectedSlots, unmatched, scannedArchives, skipped);
    }

    /// <param name="usrdir">The game's USRDIR, whose archives the replacements match.</param>
    /// <param name="overrideDirectory">The translation project's replacements.</param>
    /// <param name="font">The font the replacements' text is drawn in.</param>
    /// <param name="destination">The pack file written.</param>
    /// <param name="includeSongTitles">The song-title textures go in the pack too.</param>
    /// <param name="language">The language the pack is in: each replacement's text in it, else the fallback's; one
    /// with neither is left out (the original shows).</param>
    public static string Export(string usrdir, string overrideDirectory, string font, string destination, bool includeSongTitles = false,
        string? language = null)
    {
        var strings = new TranslationStrings(Path.GetDirectoryName(Path.GetFullPath(overrideDirectory))!) { Language = language ?? TranslationStrings.DefaultFallback };
        if (!Path.GetExtension(destination).Equals(".tar", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .tar file for the translation pack.");
        string root = Path.Combine(usrdir, "data", "lumendata", "packed");
        var files = Directory.Exists(overrideDirectory)
            ? Directory.GetFiles(overrideDirectory, "*.override", SearchOption.AllDirectories) : [];
        if (files.Length == 0 && !includeSongTitles)
            throw new InvalidDataException("There are no saved texture replacements to export.");
        var replacements = files.Select(file => Path.GetRelativePath(overrideDirectory, file).Replace('\\', '/'))
            .Select(key => (key, bytes: strings.Localize(key, File.ReadAllBytes(Path.Combine(overrideDirectory, key)))))
            .Where(static pair => pair.bytes is not null)
            .ToDictionary(static pair => pair.key, static pair => pair.bytes!);
        var dimensions = replacements.Keys.Select(key => key.Split('/')[0]).ToHashSet();
        var matched = new HashSet<string>();
        var blobs = new HashSet<string>();
        var encoded = new Dictionary<(string, NutPixelFormat, int), (uint Length, byte[] Digest)>();
        var songs = includeSongTitles ? loadGreenSongs(usrdir) : null;
        var metadata = includeSongTitles ? StockCatalogProvider.ReadStockMetadata() : null;
        int archives = 0, slots = 0, titleSlots = 0, version = SkinText.Version;
        var skipped = new List<string>(); // archives that could not be read (a texture format not supported)
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var tar = new TarWriter(output))
            {
                (uint Length, byte[] Digest) storePayload(NutTexture texture, LumenTextureContent image)
                {
                    var payload = EncodePayload(texture, image);
                    byte[] digest = SHA256.HashData(payload);
                    string name = Convert.ToHexStringLower(digest);
                    if (blobs.Add(name)) write(tar, "OVERRIDE/.translations/" + name, payload);
                    return ((uint)payload.Length, digest);
                }
                void checkBlob(string fileName, NutTexture texture, (uint Length, byte[] Digest) blob)
                {
                    if (blob.Length > texture.DataSize || texture.MipCount > 1 && blob.Length != texture.DataSize)
                        throw new InvalidDataException($"Unrecognized mip layout in {fileName}.");
                }
                void writeWdt(string path, byte[] bytes, List<Patch> patches)
                {
                    using var map = new MemoryStream();
                    map.Write("WDT1"u8);
                    word(map, (uint)bytes.Length);
                    map.Write(SHA256.HashData(bytes));
                    var ranges = patches.DistinctBy(p => (p.Offset, p.Length)).OrderBy(p => p.Offset).ToArray();
                    word(map, (uint)ranges.Length);
                    long end = 0;
                    foreach (var patch in ranges)
                    {
                        if (patch.Offset < end) throw new InvalidDataException("Overlapping texture ranges.");
                        word(map, patch.Offset);
                        word(map, patch.Length);
                        map.Write(patch.Digest);
                        end = (long)patch.Offset + patch.Length;
                    }
                    string relative = Path.GetRelativePath(usrdir, path).Replace('\\', '/');
                    write(tar, $"OVERRIDE/{relative}.wdt", map.ToArray());
                    archives++;
                    slots += ranges.Length;
                }

                if (replacements.Count > 0 && Directory.Exists(root))
                {
                    foreach (string path in Directory.EnumerateFiles(root, "*.ddp", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    {
                        try
                        {
                            var bytes = File.ReadAllBytes(path);
                            if (!bytes.AsSpan().StartsWith("LM_NUT_TYPE1"u8)) continue;
                            var index = DdpArchiveIndex.Parse(bytes);
                            List<Patch> patches = [];
                            foreach (var entry in index.Textures.OrderBy(e => e.Offset))
                            {
                                var pack = NutFile.Parse(bytes.AsMemory(checked((int)entry.Offset), checked((int)entry.Length)));
                                foreach (var texture in pack.Textures)
                                {
                                    string size = $"{texture.Width}x{texture.Height}";
                                    if (!dimensions.Contains(size)) continue;
                                    var source = LumenTextureContent.FromNut(0, texture, false);
                                    string key = $"{size}/{LumenMovieContent.Hash(source):x32}.override";
                                    if (!replacements.TryGetValue(key, out var replacement)) continue;
                                    matched.Add(key);
                                    var encoding = (key, texture.Format, (int)texture.MipCount);
                                    if (!encoded.TryGetValue(encoding, out var blob))
                                    {
                                        var image = TextureOverrideRenderer.Replacement(replacement, source, font);
                                        blob = storePayload(texture, image);
                                        encoded.Add(encoding, blob);
                                    }
                                    checkBlob(Path.GetFileName(path), texture, blob);
                                    patches.Add(new(checked((uint)(entry.Offset + texture.DataOffset)), blob.Length, blob.Digest));
                                }
                            }
                            if (patches.Count > 0) writeWdt(path, bytes, patches);
                        }
                        catch (FormatException error) { skipped.Add($"{Path.GetFileName(path)}: {error.Message}"); }
                    }
                }

                // Standalone .nut files shipped with Green (manual overrides + optional batch English song titles).
                foreach (var (relative, path) in ShippedNutFiles(usrdir))
                {
                    try
                    {
                        var titleKind = includeSongTitles ? songTitleKind(relative) : null;
                        if (replacements.Count == 0 && titleKind is null) continue;
                        var bytes = File.ReadAllBytes(path);
                        if (!bytes.AsSpan().StartsWith("NTP3"u8)) continue;
                        var pack = NutFile.Parse(bytes);
                        List<Patch> patches = [];
                        foreach (var texture in pack.Textures)
                        {
                            bool handled = false;
                            string size = $"{texture.Width}x{texture.Height}";
                            if (dimensions.Contains(size))
                            {
                                var source = LumenTextureContent.FromNut(0, texture, false);
                                string key = $"{size}/{LumenMovieContent.Hash(source):x32}.override";
                                if (replacements.TryGetValue(key, out var replacement))
                                {
                                    matched.Add(key);
                                    var encoding = (key, texture.Format, (int)texture.MipCount);
                                    if (!encoded.TryGetValue(encoding, out var blob))
                                    {
                                        var image = TextureOverrideRenderer.Replacement(replacement, source, font);
                                        blob = storePayload(texture, image);
                                        encoded.Add(encoding, blob);
                                    }
                                    checkBlob(Path.GetFileName(path), texture, blob);
                                    patches.Add(new(checked((uint)texture.DataOffset), blob.Length, blob.Digest));
                                    handled = true;
                                }
                            }
                            if (!handled && titleKind is { } kind && texture.GlobalId is { } uniqueId
                                && songs is not null && metadata is not null
                                && songs.TryGetValue(uniqueId, out var song)
                                && metadata.TryGetValue(song.MusicId, out var info)
                                && !string.IsNullOrWhiteSpace(info.EnglishTitle))
                            {
                                uint outlineRgb = kind.UseGenreOutline ? genreOutlineRgb(song.Genre) : 0U;
                                string? subtitle = kind.IncludeSubtitle ? info.EnglishSubtitle : null;
                                var rendered = renderSongTitle(font, info.EnglishTitle, subtitle, kind.Profile, outlineRgb, texture.Width, texture.Height);
                                var blob = storePayload(texture, rendered);
                                checkBlob(Path.GetFileName(path), texture, blob);
                                patches.Add(new(checked((uint)texture.DataOffset), blob.Length, blob.Digest));
                                titleSlots++;
                            }
                        }
                        if (patches.Count > 0) writeWdt(path, bytes, patches);
                    }
                    catch (FormatException error) { skipped.Add($"{relative}: {error.Message}"); }
                }
            }
            if (slots == 0) throw new InvalidDataException("No matching original textures were found in the selected game data.");
            if (version != SkinText.Version) throw new InvalidOperationException("The skin styles changed during export. Export again.");
            File.Move(temporary, destination, true);
            string titleSummary = titleSlots > 0 ? $" (including {titleSlots} song title slots)" : "";
            return $"Exported {blobs.Count} payloads for {slots} texture slots{titleSummary} in {archives} files ({strings.Language}). Unmatched overrides: {replacements.Count - matched.Count}.{(skipped.Count > 0 ? $" Skipped {skipped.Count} unreadable archive(s): {string.Join("; ", skipped)}." : "")}{(files.Length > replacements.Count ? $" Left Japanese (no {strings.Language} or {strings.Fallback} text): {files.Length - replacements.Count}." : "")}";
        }
        finally { File.Delete(temporary); }
    }

    private static (SongTitleTextProfile Profile, bool UseGenreOutline, bool IncludeSubtitle)? songTitleKind(string relative)
    {
        if (relative.Contains("/songname_vshort/", StringComparison.OrdinalIgnoreCase))
            return (SongTitleTextProfile.Compact, true, false);
        if (relative.Contains("/songname_vlong/", StringComparison.OrdinalIgnoreCase))
            return (SongTitleTextProfile.Expanded, false, true);
        if (relative.Contains("/songname_hlong/", StringComparison.OrdinalIgnoreCase))
            return (SongTitleTextProfile.Transition, false, true);
        if (relative.Contains("/songname_hshort/", StringComparison.OrdinalIgnoreCase))
            return (SongTitleTextProfile.GameplayTitle, false, false);
        return null;
    }

    private static uint genreOutlineRgb(string genre) => genre switch
    {
        "Pop" or "J-POP" => 0x015059U,
        "アニメ" => 0x9e4309U,
        "童謡" => 0xbb015dU,
        "バラエティ" => 0x374702U,
        "クラシック" => 0x734f02U,
        "ゲームミュージック" => 0x4b1a70U,
        "ナムコオリジナル" => 0xa22302U,
        "ボーカロイド" => 0x596585U,
        _ => 0x141428U,
    };

    private static Dictionary<uint, GreenSong> loadGreenSongs(string usrdir)
    {
        var result = new Dictionary<uint, GreenSong>();
        string preferred = Path.Combine(usrdir, "data", "config", "S11100-1", "musicinfo.xml");
        string? path = File.Exists(preferred) ? preferred : null;
        if (path is null)
        {
            string configDir = Path.Combine(usrdir, "data", "config");
            if (Directory.Exists(configDir))
                path = Directory.EnumerateFiles(configDir, "musicinfo.xml", SearchOption.AllDirectories).FirstOrDefault();
        }
        if (path is null) return result;
        var doc = XDocument.Load(path);
        foreach (var data in doc.Descendants("Data"))
        {
            if (!uint.TryParse(data.Element("uniqueid")?.Value, out var uniqueId)) continue;
            string? musicId = data.Element("musicid")?.Value?.Trim();
            if (string.IsNullOrEmpty(musicId)) continue;
            string genre = data.Element("genrename")?.Value?.Trim() ?? "";
            result[uniqueId] = new GreenSong(musicId, genre);
        }
        return result;
    }

    private static LumenTextureContent renderSongTitle(string fontPath, string title, string? subtitle,
        SongTitleTextProfile profile, uint outlineRgb, int targetWidth, int targetHeight)
    {
        var large = NativeVerticalTextRasterizer.RenderSongTitle(fontPath, title, subtitle, profile, outlineRgb, 2U, squash: true);
        int width = (int)(large.Width / 2), height = (int)(large.Height / 2);
        var pixels = new byte[width * height * 4];
        var source = large.Pixels;
        int stride = (int)large.Width * 4;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float alpha = 0, red = 0, green = 0, blue = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int i = (y * 2 + dy) * stride + (x * 2 + dx) * 4;
                        float a = source[i + 3];
                        alpha += a;
                        red += source[i] * a;
                        green += source[i + 1] * a;
                        blue += source[i + 2] * a;
                    }
                int o = (y * width + x) * 4;
                if (alpha > 0)
                {
                    pixels[o] = (byte)Math.Round(red / alpha);
                    pixels[o + 1] = (byte)Math.Round(green / alpha);
                    pixels[o + 2] = (byte)Math.Round(blue / alpha);
                    pixels[o + 3] = (byte)Math.Round(alpha / 4f);
                }
            }
        // Transition titles rasterize at 720x103 while Green's songname_hlong NUTs are 720x104: pad 1 transparent row cleanly.
        if (width == targetWidth && height < targetHeight)
        {
            var padded = new byte[targetWidth * targetHeight * 4];
            Buffer.BlockCopy(pixels, 0, padded, 0, pixels.Length);
            return new LumenTextureContent(0, targetWidth, targetHeight, ImmutableCollectionsMarshal.AsImmutableArray(padded));
        }
        return new LumenTextureContent(0, width, height, ImmutableCollectionsMarshal.AsImmutableArray(pixels));
    }

    private static void word(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void write(TarWriter tar, string path, byte[] data)
    {
        using var stream = new MemoryStream(data, false);
        tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = stream });
    }

    internal static byte[] EncodePayload(NutTexture texture, LumenTextureContent image)
    {
        using var original = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = image.Pixels();
        Marshal.Copy(pixels, 0, original.GetPixels(), pixels.Length);
        using var stream = new MemoryStream();
        for (int level = 0; level < texture.MipCount; level++)
        {
            int width = Math.Max(1, texture.Width >> level), height = Math.Max(1, texture.Height >> level);
            if (width == image.Width && height == image.Height)
                stream.Write(NutTextureEncoder.Encode(pixels, width, height, texture.Format));
            else
            {
                using var resized = original.Resize(original.Info.WithSize(width, height), new SKSamplingOptions(SKFilterMode.Linear))
                    ?? throw new InvalidDataException("Could not resize the replacement to the original texture.");
                stream.Write(NutTextureEncoder.Encode(resized.Bytes, width, height, texture.Format));
            }
        }
        return stream.ToArray();
    }
}
