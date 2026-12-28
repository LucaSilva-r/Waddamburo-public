using Waddamburo.Catalog;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Skins.Green;

/// <summary>
/// The folders Green has no art for, in colours of their own: the libraries, search, Group and Sort (their pictures are
/// in games/green/skin/song_select/libraries) and the player's folders (box.def, osu! groups, Wii discs).
/// </summary>
public static class GreenLibraryArt
{
    /// <summary>How far left of the header's centre a player's folder has its name.</summary>
    private const float HeaderShift = 8;

    public static IReadOnlyDictionary<int, FolderLook>? Looks(SongSelectSession session)
    {
        if (GreenSongSelectRewrite.Script is not { } script)
            return null;
        var libraries = Path.Combine(Path.GetDirectoryName(script)!, "libraries");
        var looks = new Dictionary<int, FolderLook>();
        for (var index = 0; index < session.Catalog.Categories.Length; index++)
        {
            var category = session.Catalog.Categories[index];
            var look = category switch
            {
                { Link: { } source, Art: { } art } => builtIn(session, LibraryRgb(source), Path.Combine(libraries, source.ToString()),
                    category.Name, art.Lines, source == SongSourceKind.Stock ? art : null),
                _ when category.Key == SongSelectCatalogView.SearchKey => builtIn(session, 0xFFC828, Path.Combine(libraries, "Search"),
                    category.Name, category.Art?.Lines ?? category.Description),
                { Control: SongBrowseControl.Group } => builtIn(session, 0x4D8EE8, Path.Combine(libraries, "Group"), category.Name,
                    SongSelectCatalogView.Japanese ? "フォルダの\n分けかたを\nえらべるよ!!" : "Choose how\nsongs are\ngrouped!!"),
                { Control: SongBrowseControl.Sort } => builtIn(session, 0x2EB89A, Path.Combine(libraries, "Sort"), category.Name,
                    SongSelectCatalogView.Japanese ? "曲のならび\nじゅんを\nえらべるよ!!" : "Choose how\nsongs are\nsorted!!"),
                { AuthoredLabel: SongSelectCatalogView.FeatureLabel, FeatureArt: null }
                    // the movie's own event frame: the roll board, and an event the game has no art for (row.art draws its name and songs)
                    when category.Key != SongSelectCatalogView.RollKey && category.Key != SongSelectCatalogView.EventKey => custom(session, category),
                _ => null,
            };
            if (look is not null)
                looks[index] = look;
        }
        return looks;
    }

    private static FolderLook? builtIn(SongSelectSession session, uint rgb, string directory, string title, string? description,
        FolderArt? installedArt = null)
    {
        var image = installedArt is null ? asset(directory, "illustration") : null;
        var pattern = asset(directory, "pattern");
        if (installedArt is null && image is null && pattern is null)
            return null;
        return new(rgb, session.GetFolderName(title, SongBoardTextureKind.Compact), session.GetFolderName(title, SongBoardTextureKind.Expanded),
            Image: installedArt is not null ? session.GetFolderArt(installedArt, FolderArtPart.Box) : picture(session, image),
            Description: text(session, description), Pattern: picture(session, pattern));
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

    private static FolderLook custom(SongSelectSession session, SongSelectCategory category)
    {
        var colour = category.Tint ?? PaletteColour(category.Name);
        var outline = category.Outline ?? ((uint)(colour.R * 2 / 5) << 16 | (uint)(colour.G * 2 / 5) << 8 | (uint)(colour.B * 2 / 5));
        var (spine, header, box) = category.Images;
        return new((uint)colour.R << 16 | (uint)colour.G << 8 | colour.B,
            picture(session, spine) ?? session.GetFolderName(category.Name, SongBoardTextureKind.Compact, outline),
            picture(session, header) ?? session.GetFolderName(category.Name, SongBoardTextureKind.Expanded), header is null ? HeaderShift : 0,
            picture(session, box), text(session, category.Description));
    }

    private static LumenNativeSurfaceKey? picture(SongSelectSession session, string? path) => path is null ? null : session.GetImage(path);

    private static LumenNativeSurfaceKey? text(SongSelectSession session, string? lines) =>
        string.IsNullOrEmpty(lines) ? null : session.GetFolderDescription(lines, 0x000000);

    public static uint LibraryRgb(SongSourceKind source) => source switch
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
