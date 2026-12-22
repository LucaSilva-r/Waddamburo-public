using Waddamburo.Catalog;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Patching;

namespace Waddamburo.Skins.Green;

public static class GreenLibraryArt
{
    // Fixed patched genre slots: 0..6 are SongSourceKind links, 7..9 are built-in utility folders,
    // and 10..Slots-1 host custom categories (TJA box.def folders, osu! groups, Wii discs).
    private const int SearchSlot = 7, GroupSlot = 8, SortSlot = 9, CustomStart = 10;

    public static Dictionary<int, string> Bind(LumenPlayer movie, SongSelectSession session, bool aiBattle = false)
    {
        var styles = new Dictionary<int, string>();
        if (GreenSongSelectRewrite.Script is not { } script) return styles;
        var movieName = SongSelectGenrePatch.MovieNames[aiBattle ? 2 : session.Catalog.Mode == SongSelectMode.Waiwai ? 1 : 0];
        var colours = SongSelectGenrePatch.Colours(movieName);
        if (colours.Count == 0) return styles;
        var librariesRoot = Path.Combine(Path.GetDirectoryName(script)!, "libraries");
        var nextCustom = CustomStart;

        for (var index = 0; index < session.Catalog.Categories.Length; index++)
        {
            var category = session.Catalog.Categories[index];

            // 1. Library switcher links (Stock, Nijiiro, Tja, OsuLazer, OsuStable, Wii, WiiU)
            if (category is { Link: { } source, Art: { } linkArt })
            {
                var slot = (int)source;
                if ((uint)slot >= colours.Count) continue;
                var dir = Path.Combine(librariesRoot, source.ToString());
                if (!bindBuiltIn(movie, session, colours, slot, libraryRgb(source), dir, category.Name, linkArt.Lines,
                    source == SongSourceKind.Stock ? linkArt : null))
                    continue;
                styles[index] = SongSelectGenrePatch.Label(slot);
                continue;
            }

            // 2. Search results folder
            if (category.Key == SongSelectCatalogView.SearchKey)
            {
                if ((uint)SearchSlot >= colours.Count) continue;
                var dir = Path.Combine(librariesRoot, "Search");
                var lines = category.Art?.Lines ?? category.Description;
                if (bindBuiltIn(movie, session, colours, SearchSlot, 0xFFC828, dir, category.Name, lines))
                    styles[index] = SongSelectGenrePatch.Label(SearchSlot);
                continue;
            }

            // 3. Group and Sort control folders (osu! and Wii libraries)
            if (category.Control is { } control)
            {
                var (slot, folderName, rgb, lines) = control switch
                {
                    SongBrowseControl.Group => (GroupSlot, "Group", 0x4D8EE8u,
                        SongSelectCatalogView.Japanese ? "フォルダの\n分けかたを\nえらべるよ!!" : "Choose how\nsongs are\ngrouped!!"),
                    SongBrowseControl.Sort => (SortSlot, "Sort", 0x2EB89Au,
                        SongSelectCatalogView.Japanese ? "曲のならび\nじゅんを\nえらべるよ!!" : "Choose how\nsongs are\nsorted!!"),
                    _ => (-1, "", 0xFFFFFFu, ""),
                };
                if ((uint)slot >= colours.Count) continue;
                var dir = Path.Combine(librariesRoot, folderName);
                if (bindBuiltIn(movie, session, colours, slot, rgb, dir, category.Name, lines))
                    styles[index] = SongSelectGenrePatch.Label(slot);
                continue;
            }

            // 4. Custom non-stock folders (TJA folders, osu! grouped folders, Wii discs)
            if (category.AuthoredLabel == SongSelectCatalogView.FeatureLabel && category.FeatureArt is null
                // the movie's own event frame: the roll board, and an event the game has no art for (row.art draws its name and songs)
                && category.Key != SongSelectCatalogView.RollKey && category.Key != SongSelectCatalogView.EventKey
                && nextCustom < colours.Count)
            {
                var slot = nextCustom++;
                bindCustom(movie, session, colours, slot, category);
                styles[index] = SongSelectGenrePatch.Label(slot);
            }
        }
        return styles;
    }

    private static bool bindBuiltIn(LumenPlayer movie, SongSelectSession session, IReadOnlyList<uint> colours,
        int slot, uint rgb, string directory, string title, string? description, FolderArt? installedArt = null)
    {
        var image = installedArt is null ? asset(directory, "illustration") : null;
        var pattern = asset(directory, "pattern");
        if (installedArt is null && image is null && pattern is null) return false;
        movie.SetColorTransform(colours[slot], new((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1));
        string fill(string part) => SongSelectGenrePatch.Slot(part, slot);
        if (installedArt is not null) movie.SetNativeFill(fill("image"), session.GetFolderArt(installedArt, FolderArtPart.Box));
        else if (image is not null) movie.SetNativeFill(fill("image"), session.GetImage(image));
        else movie.RemoveNativeFill(fill("image"));
        if (pattern is not null) movie.SetNativeFill(fill("pattern"), session.GetImage(pattern));
        else movie.RemoveNativeFill(fill("pattern"));
        if (!string.IsNullOrEmpty(description)) movie.SetNativeFill(fill("desc"), session.GetFolderDescription(description, 0));
        else movie.RemoveNativeFill(fill("desc"));
        movie.SetNativeFill(fill("tate"), session.GetFolderName(title, SongBoardTextureKind.Compact, 0x000000));
        movie.SetNativeFill(fill("yoko"), session.GetFolderName(title, SongBoardTextureKind.Expanded),
            new(-128, -28, 256, 56));
        return true;
    }

    // Colours for folders that bring none (no box.def colour): picked by name, so a folder keeps its colour.
    private static readonly (byte R, byte G, byte B)[] Palette =
    [
        (60, 170, 240), (130, 210, 60), (255, 102, 171), (170, 110, 255), (255, 150, 30),
        (40, 200, 170), (230, 70, 70), (210, 170, 20), (90, 120, 230), (240, 110, 200),
    ];

    /// <summary>A folder's default colour, stable for its name.</summary>
    public static (byte R, byte G, byte B) PaletteColour(string name)
    {
        var hash = 2166136261u;
        foreach (var character in name)
            hash = (hash ^ character) * 16777619u;
        return Palette[hash % (uint)Palette.Length];
    }

    private static void bindCustom(LumenPlayer movie, SongSelectSession session, IReadOnlyList<uint> colours,
        int slot, SongSelectCategory category)
    {
        var colour = category.Tint ?? PaletteColour(category.Name);
        movie.SetColorTransform(colours[slot], new(colour.R / 255f, colour.G / 255f, colour.B / 255f, 1));
        var outline = category.Outline ?? ((uint)(colour.R * 2 / 5) << 16 | (uint)(colour.G * 2 / 5) << 8 | (uint)(colour.B * 2 / 5));
        string fill(string part) => SongSelectGenrePatch.Slot(part, slot);
        var (spine, header, box) = category.Images;
        movie.SetNativeFill(fill("tate"), spine is not null ? session.GetImage(spine)
            : session.GetFolderName(category.Name, SongBoardTextureKind.Compact, outline));
        movie.SetNativeFill(fill("yoko"), header is not null ? session.GetImage(header)
            : session.GetFolderName(category.Name, SongBoardTextureKind.Expanded),
            new(-128 - (header is null ? 0 : SongSelectGenrePatch.HeaderShift), -28, 256, 56));
        movie.RemoveNativeFill(fill("pattern"));
        if (category.Description is { Length: > 0 } description)
            movie.SetNativeFill(fill("desc"), session.GetFolderDescription(description, 0x000000));
        else
            movie.RemoveNativeFill(fill("desc"));
        if (box is not null)
            movie.SetNativeFill(fill("image"), session.GetImage(box));
        else
            movie.RemoveNativeFill(fill("image"));
    }

    private static uint libraryRgb(SongSourceKind source) => source switch
    {
        SongSourceKind.Stock => 0x37B9EF,
        SongSourceKind.Nijiiro => 0xFF9854,
        SongSourceKind.Tja => 0x86D83B,
        SongSourceKind.OsuLazer => 0x7C4DA0,
        SongSourceKind.OsuStable => 0xF388B6,
        SongSourceKind.Wii => 0xE2F3F2,
        SongSourceKind.WiiU => 0x18C6DB,
        _ => 0xFFFFFF,
    };

    private static string? asset(string directory, string stem) =>
        File.Exists(Path.Combine(directory, stem + ".png")) ? Path.Combine(directory, stem + ".png")
        : File.Exists(Path.Combine(directory, stem + ".svg")) ? Path.Combine(directory, stem + ".svg")
        : null;
}
