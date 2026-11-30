using System.Buffers.Binary;
using System.Formats.Tar;
using Waddamburo.App.Cli;
using Waddamburo.App.Presentation;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;

namespace Waddamburo.App.Tests;

public sealed class TranslationPackTests
{
    [Theory]
    [InlineData(NutPixelFormat.Argb, 72)]
    [InlineData(NutPixelFormat.ArgbAlternate, 72)]
    [InlineData(NutPixelFormat.Bc1, 32)]
    [InlineData(NutPixelFormat.Bc3, 64)]
    public void OversizedArtworkUsesOriginalFormatDimensionsAndMipCount(NutPixelFormat format, int expectedLength)
    {
        // 5x3, 2x1, 1x1. Both BC formats need at least one complete block at every level.
        var texture = new NutTexture(0, 0, 0, (uint)expectedLength, 3, format, 5, 3, null, 0, 0, [], new byte[expectedLength]);
        byte[] pixels = new byte[20 * 12 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
            pixels[i + 3] = 255;
        }
        var payload = TranslationPack.EncodePayload(texture, new LumenTextureContent(0, 20, 12, [.. pixels]));
        Assert.Equal(expectedLength, payload.Length);
        int offset = 0;
        for (int level = 0; level < texture.MipCount; level++)
        {
            ushort w = (ushort)Math.Max(1, texture.Width >> level), h = (ushort)Math.Max(1, texture.Height >> level);
            var decoded = NutTextureDecoder.DecodeRgba8(texture with { Width = w, Height = h, Data = payload.AsMemory(offset) });
            for (int i = 0; i < decoded.Length; i += 4)
                Assert.Equal(new byte[] {255, 0, 0, 255}, decoded[i..(i+4)]);
            offset += format switch
            {
                NutPixelFormat.Bc1 => ((w+3)/4)*((h+3)/4)*8,
                NutPixelFormat.Bc3 => ((w+3)/4)*((h+3)/4)*16,
                _ => w*h*4
            };
        }
        Assert.Equal(payload.Length, offset);
    }

    private static byte[] buildNtp3(ushort width, ushort height, uint globalId, NutPixelFormat format = NutPixelFormat.Bc3)
    {
        int dataSize = format == NutPixelFormat.Bc3 ? ((width + 3) / 4) * ((height + 3) / 4) * 16 : width * height * 4;
        const ushort headerSize = 0x50;
        uint totalSize = (uint)(headerSize + dataSize);
        var bytes = new byte[0x10 + totalSize];
        "NTP3"u8.CopyTo(bytes);
        bytes[4] = 1; // version 1
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(6), 1); // texture count
        var tex = bytes.AsSpan(0x10);
        BinaryPrimitives.WriteUInt32BigEndian(tex[0..4], totalSize);
        BinaryPrimitives.WriteUInt32BigEndian(tex[8..12], (uint)dataSize);
        BinaryPrimitives.WriteUInt16BigEndian(tex[0x0C..0x0E], headerSize);
        tex[0x11] = 1; // mip count
        tex[0x13] = (byte)format;
        BinaryPrimitives.WriteUInt16BigEndian(tex[0x14..0x16], width);
        BinaryPrimitives.WriteUInt16BigEndian(tex[0x16..0x18], height);
        "GIDX"u8.CopyTo(tex[(headerSize - 0x10)..]);
        BinaryPrimitives.WriteUInt32BigEndian(tex[(headerSize - 8)..], globalId);
        return bytes;
    }

    [Fact]
    public void ShippedNutManifestFiltersLeftoversAndExportsSongTitles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(Path.Combine(root.FullName, "fonts")).Title;
            var usrdir = Path.Combine(root.FullName, "USRDIR");
            var shippedRel = "data/nutdata/S11100-1/appendable/00/songname_vshort/songname_vshort_00000_00049.nut";
            var leftoverRel = "data/nutdata/S09000-1/appendable/00/songname_vshort/songname_vshort_00000_00049.nut";
            var shippedPath = Path.Combine(usrdir, shippedRel);
            var leftoverPath = Path.Combine(usrdir, leftoverRel);
            Directory.CreateDirectory(Path.GetDirectoryName(shippedPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(leftoverPath)!);
            Directory.CreateDirectory(Path.Combine(usrdir, "hash"));
            Directory.CreateDirectory(Path.Combine(usrdir, "data", "config", "S11100-1"));

            // Pick any musicid from StockMetadata that has an English title.
            var sample = Waddamburo.Providers.Stock.StockCatalogProvider.ReadStockMetadata()
                .First(static kv => !string.IsNullOrWhiteSpace(kv.Value.EnglishTitle));
            File.WriteAllBytes(shippedPath, buildNtp3(56, 400, 42));
            File.WriteAllBytes(leftoverPath, buildNtp3(56, 400, 42));
            File.WriteAllText(Path.Combine(usrdir, "hash", "S111_01.md5"),
                $"00000000000000000000000000000000 {shippedRel.Replace('/', '\\')}\r\n");
            File.WriteAllText(Path.Combine(usrdir, "data", "config", "S11100-1", "musicinfo.xml"),
                $"<Root><MusicInfo><Data><musicid>{sample.Key}</musicid><uniqueid>42</uniqueid><genrename>J-POP</genrename></Data></MusicInfo></Root>");

            var shipped = TranslationPack.ShippedNutFiles(usrdir);
            Assert.Equal([shippedRel], shipped.Select(static s => s.RelativePath));

            var tarPath = Path.Combine(root.FullName, "out.tar");
            var summary = TranslationPack.Export(usrdir, Path.Combine(root.FullName, "overrides"), font, tarPath, includeSongTitles: true);
            Assert.Contains("1 song title slots", summary);

            var entries = new List<string>();
            using (var fs = File.OpenRead(tarPath))
            using (var reader = new TarReader(fs))
                while (reader.GetNextEntry() is { } entry)
                    entries.Add(entry.Name);
            Assert.Contains($"OVERRIDE/{shippedRel}.wdt", entries);
            Assert.DoesNotContain($"OVERRIDE/{leftoverRel}.wdt", entries);
            Assert.Contains(entries, static name => name.StartsWith("OVERRIDE/.translations/", StringComparison.Ordinal));
        }
        finally { root.Delete(true); }
    }
}
