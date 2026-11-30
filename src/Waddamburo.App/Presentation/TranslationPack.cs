using System.Buffers.Binary;
using System.Formats.Tar;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;
using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Presentation;

internal static class TranslationPack
{
    private sealed record Patch(uint Offset, uint Length, byte[] Digest);

    public static string Export(string usrdir, string overrideDirectory, string font, string destination)
    {
        if (!Path.GetExtension(destination).Equals(".tar", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .tar file for the translation pack.");
        string root = Path.Combine(usrdir, "data", "lumendata", "packed");
        var files = Directory.Exists(overrideDirectory)
            ? Directory.GetFiles(overrideDirectory, "*.override", SearchOption.AllDirectories) : [];
        if (files.Length == 0) throw new InvalidDataException("There are no saved texture replacements to export.");
        var replacements = files.ToDictionary(file => Path.GetRelativePath(overrideDirectory, file).Replace('\\', '/'), File.ReadAllBytes);
        var dimensions = replacements.Keys.Select(key => key.Split('/')[0]).ToHashSet();
        var matched = new HashSet<string>();
        var blobs = new HashSet<string>();
        var encoded = new Dictionary<(string, NutPixelFormat, int), (uint Length, byte[] Digest)>();
        int archives = 0, slots = 0, version = SkinText.Version;
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var tar = new TarWriter(output))
            {
                foreach (string path in Directory.EnumerateFiles(root, "*.ddp", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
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
                                var image = GreenOverrideRenderer.Replacement(replacement, source, font);
                                var payload = EncodePayload(texture, image);
                                byte[] digest = SHA256.HashData(payload);
                                string name = Convert.ToHexStringLower(digest);
                                if (blobs.Add(name)) write(tar, "OVERRIDE/.translations/" + name, payload);
                                blob = ((uint)payload.Length, digest);
                                encoded.Add(encoding, blob);
                            }
                            if (blob.Length > texture.DataSize || texture.MipCount > 1 && blob.Length != texture.DataSize)
                                throw new InvalidDataException($"Unrecognized mip layout in {Path.GetFileName(path)}.");
                            patches.Add(new(checked((uint)(entry.Offset + texture.DataOffset)), blob.Length, blob.Digest));
                        }
                    }
                    if (patches.Count == 0) continue;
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
            }
            if (slots == 0) throw new InvalidDataException("No matching original textures were found in the selected game data.");
            if (version != SkinText.Version) throw new InvalidOperationException("The skin styles changed during export. Export again.");
            File.Move(temporary, destination, true);
            return $"Exported {blobs.Count} payloads for {slots} texture slots in {archives} archives. Unmatched replacements: {files.Length - matched.Count}.";
        }
        finally { File.Delete(temporary); }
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
