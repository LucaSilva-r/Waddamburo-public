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

    [NativeTextFact]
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

    [NativeTextFact]
    public void ScanOverviewMapsOverridesToAffectedArchivesAndReportsUnmatched()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var font = BundledFonts.Extract(Path.Combine(root.FullName, "fonts")).Title;
            var usrdir = Path.Combine(root.FullName, "USRDIR");
            var projectRoot = Path.Combine(root.FullName, "pt-br-project");
            var nutRel = "data/nutdata/S11100-1/ui/banner.nut";
            var nutPath = Path.Combine(usrdir, nutRel);
            Directory.CreateDirectory(Path.GetDirectoryName(nutPath)!);
            Directory.CreateDirectory(Path.Combine(usrdir, "hash"));

            var nutBytes = buildNtp3(32, 16, 1, NutPixelFormat.Argb);
            File.WriteAllBytes(nutPath, nutBytes);
            File.WriteAllText(Path.Combine(usrdir, "hash", "S111_01.md5"),
                $"00000000000000000000000000000000 {nutRel.Replace('/', '\\')}\r\n");

            var parsed = NutFile.Parse(nutBytes);
            var source = LumenTextureContent.FromNut(0, parsed.Textures[0], false);
            var overrides = TextureOverrideRenderer.Open(projectRoot, font);
            var draft = new Waddamburo.Game.Scenes.TextureTextComposition { KeepOriginal = true };
            draft.Boxes.Add(new() { Width = 32, Height = 16, Text = "Jogar" });
            overrides.Save(source, draft.Encode());

            // Also write an unmatched override with a different hash.
            var unmatchedDir = Path.Combine(projectRoot, "texture-overrides", "16x16");
            Directory.CreateDirectory(unmatchedDir);
            var unmatchedDraft = new Waddamburo.Game.Scenes.TextureTextComposition();
            unmatchedDraft.Boxes.Add(new() { Width = 16, Height = 16, Text = "Sair" });
            File.WriteAllBytes(Path.Combine(unmatchedDir, "00000000000000000000000000000000.override"), unmatchedDraft.Encode());

            var report = TranslationPack.ScanOverview(usrdir, projectRoot);
            Assert.Equal(2, report.Overrides.Count);
            Assert.Single(report.Archives);
            Assert.Equal(1, report.TotalAffectedSlots);
            Assert.Equal(1, report.UnmatchedOverrides);
            Assert.Equal(1, report.ScannedArchives);

            var matched = report.Overrides.Single(static o => o.Matches.Count == 1);
            Assert.Equal("Jogar", matched.Summary);
            Assert.Equal("Text + Orig", matched.Kind);
            Assert.Equal("nutdata/S11100-1/ui/banner.nut", matched.Matches[0].RelativePath);

            var archive = Assert.Single(report.Archives);
            Assert.Equal(1, archive.TranslatedSlots);
            Assert.Equal(1, archive.TotalTextures);
            Assert.Contains(matched.Key, archive.OverrideKeys);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void TranslationProjectMergeHandlesAdditionsConflictsAndStyles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var alice = Path.Combine(root.FullName, "alice");
            var bob = Path.Combine(root.FullName, "bob");
            Directory.CreateDirectory(Path.Combine(alice, "texture-overrides", "32x16"));
            Directory.CreateDirectory(Path.Combine(bob, "texture-overrides", "32x16"));
            Directory.CreateDirectory(Path.Combine(bob, "fonts"));

            var same = """{"Boxes":[{"Text":"Mesmo","Width":32,"Height":16}]}"""u8.ToArray();
            var aliceConflict = """{"Boxes":[{"Text":"Alice","Width":32,"Height":16}]}"""u8.ToArray();
            var bobConflict = """{"Boxes":[{"Text":"Bob","Width":32,"Height":16}]}"""u8.ToArray();
            var bobOnly = """{"Boxes":[{"Text":"Novo","Width":32,"Height":16}]}"""u8.ToArray();

            File.WriteAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "aaaa.override"), same);
            File.WriteAllBytes(Path.Combine(bob, "texture-overrides", "32x16", "aaaa.override"), same);
            File.WriteAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "bbbb.override"), aliceConflict);
            File.WriteAllBytes(Path.Combine(bob, "texture-overrides", "32x16", "bbbb.override"), bobConflict);
            File.WriteAllBytes(Path.Combine(bob, "texture-overrides", "32x16", "cccc.override"), bobOnly);

            File.WriteAllText(Path.Combine(alice, "text.json"), """{"format":1,"fonts":{},"styles":{"title":{"color":"#ffffff"}}}""");
            File.WriteAllText(Path.Combine(bob, "text.json"), """{"format":1,"fonts":{"pt":"fonts/custom.ttf"},"styles":{"title":{"color":"#000000"},"subtitle":{"color":"#ffcc00"}}}""");
            File.WriteAllBytes(Path.Combine(bob, "fonts", "custom.ttf"), [1, 2, 3, 4]);

            var preview = Waddamburo.Editor.TranslationProject.PreviewMerge(bob, alice);
            Assert.Equal(1, preview.AddedOverrides);
            Assert.Equal(1, preview.IdenticalOverrides);
            Assert.Equal(["32x16/bbbb.override", "title"], preview.ConflictKeys);
            Assert.Equal([Waddamburo.Editor.TranslationConflictKind.Texture, Waddamburo.Editor.TranslationConflictKind.Style],
                preview.Conflicts.Select(static c => c.Kind));
            Assert.Equal(1, preview.AddedStyles);
            Assert.Equal(1, preview.AddedFonts);
            Assert.False(File.Exists(Path.Combine(alice, "texture-overrides", "32x16", "cccc.override")));

            // Merge keeping existing on conflicts.
            var keepMine = Waddamburo.Editor.TranslationProject.Merge(bob, alice, overwriteConflicts: false);
            Assert.Equal(1, keepMine.AddedOverrides);
            Assert.Equal(2, keepMine.KeptExistingOverrides);
            Assert.Equal(0, keepMine.OverwrittenOverrides);
            Assert.Equal(bobOnly, File.ReadAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "cccc.override")));
            Assert.Equal(aliceConflict, File.ReadAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "bbbb.override")));
            Assert.True(File.Exists(Path.Combine(alice, "fonts", "custom.ttf")));
            var mergedText = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(alice, "text.json")))!.AsObject();
            Assert.Equal("#ffffff", (string?)mergedText["styles"]!["title"]!["color"]);
            Assert.Equal("#ffcc00", (string?)mergedText["styles"]!["subtitle"]!["color"]);
            Assert.Equal("fonts/custom.ttf", (string?)mergedText["fonts"]!["pt"]);

            // Merge overwriting conflicts.
            var takeTheirs = Waddamburo.Editor.TranslationProject.Merge(bob, alice, overwriteConflicts: true);
            Assert.Equal(2, takeTheirs.OverwrittenOverrides);
            Assert.Equal(bobConflict, File.ReadAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "bbbb.override")));
            mergedText = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(alice, "text.json")))!.AsObject();
            Assert.Equal("#000000", (string?)mergedText["styles"]!["title"]!["color"]);

            // Per-conflict choice: back to Alice's texture, Bob's (now identical) style untouched; a changed font file conflicts.
            File.WriteAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "bbbb.override"), aliceConflict);
            File.WriteAllBytes(Path.Combine(alice, "fonts", "custom.ttf"), [9, 9]);
            var picked = Waddamburo.Editor.TranslationProject.Merge(bob, alice,
                c => c.Kind == Waddamburo.Editor.TranslationConflictKind.FontFile);
            Assert.Equal(["32x16/bbbb.override", "custom.ttf"], picked.ConflictKeys);
            Assert.Equal(aliceConflict, File.ReadAllBytes(Path.Combine(alice, "texture-overrides", "32x16", "bbbb.override")));
            Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(Path.Combine(alice, "fonts", "custom.ttf")));

            // Share project as .zip and merge it into a fresh project folder.
            var zipPath = Path.Combine(root.FullName, "shared.zip");
            int zippedFiles = Waddamburo.Editor.TranslationProject.ExportZip(bob, zipPath);
            Assert.Equal(5, zippedFiles);
            var charlie = Path.Combine(root.FullName, "charlie");
            var fromZip = Waddamburo.Editor.TranslationProject.Merge(zipPath, charlie, overwriteConflicts: false);
            Assert.Equal(3, fromZip.AddedOverrides);
            Assert.Equal(1, fromZip.AddedFonts);
            Assert.True(File.Exists(Path.Combine(charlie, "fonts", "custom.ttf")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void TranslationStringsKeepTextPerLanguageWithFallback()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string key = "32x16/aaaa.override";
            var overrides = Path.Combine(root.FullName, "texture-overrides", "32x16");
            Directory.CreateDirectory(overrides);
            // A replacement from before languages: inline text, no box ids.
            File.WriteAllText(Path.Combine(overrides, "aaaa.override"),
                """{"Boxes":[{"Text":"Hello","Width":32,"Height":16},{"Kind":"rectangle","Width":8,"Height":8}]}""");
            var strings = new Waddamburo.Game.Scenes.TranslationStrings(root.FullName);
            Assert.Equal(1, strings.Migrate());
            Assert.Equal(0, strings.Migrate());
            Assert.Equal("Hello", strings.Get("en", key, "t1"));
            var layout = File.ReadAllBytes(Path.Combine(overrides, "aaaa.override"));
            Assert.DoesNotContain("Hello", System.Text.Encoding.UTF8.GetString(layout));

            // Italian missing: the English text shows; Italian set: it wins.
            static string text(byte[]? bytes) => (string)System.Text.Json.Nodes.JsonNode.Parse(bytes!)!["Boxes"]![0]!["Text"]!;
            Assert.Equal("Hello", text(strings.Localize(key, layout, "it")));
            strings.Set("it", key, "t1", "Ciao");
            Assert.Equal("Ciao", text(new Waddamburo.Game.Scenes.TranslationStrings(root.FullName).Localize(key, layout, "it")));

            // Editing in Italian: text equal to the English stays untranslated; a new box gets its own id.
            strings.Language = "it";
            var composition = Waddamburo.Game.Scenes.TextureTextComposition.Read(System.Text.Json.Nodes.JsonNode.Parse(layout), 32, 16);
            strings.Fill(composition, key);
            composition.Boxes[0].Text = "Hello";
            composition.Boxes.Add(new() { Text = "Nuovo", Width = 32, Height = 16 });
            strings.Store(composition, key);
            Assert.Null(strings.Get("it", key, "t1"));
            Assert.Equal("Nuovo", strings.Get("it", key, "t2"));

            // No text in either language: the original texture stays.
            strings.Set("en", key, "t1", null);
            strings.Set("it", key, "t2", null);
            Assert.Null(strings.Localize(key, composition.Encode(), "de"));

            // Merge: a text only they have is added, a different one conflicts.
            var other = Path.Combine(root.FullName, "other");
            var theirs = new Waddamburo.Game.Scenes.TranslationStrings(other);
            theirs.Set("it", key, "t1", "Salve");
            theirs.Set("de", key, "t1", "Hallo");
            strings.Set("it", key, "t1", "Ciao");
            var preview = Waddamburo.Editor.TranslationProject.PreviewMerge(other, root.FullName);
            Assert.Equal(1, preview.AddedTexts);
            Assert.Equal(["it 32x16/aaaa.override#t1"], preview.ConflictKeys);
            Waddamburo.Editor.TranslationProject.Merge(other, root.FullName, _ => true);
            var merged = new Waddamburo.Game.Scenes.TranslationStrings(root.FullName);
            Assert.Equal("Salve", merged.Get("it", key, "t1"));
            Assert.Equal("Hallo", merged.Get("de", key, "t1"));
        }
        finally { root.Delete(true); }
    }
}
