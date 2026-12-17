using Waddamburo.Catalog;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Patching;

namespace Waddamburo.Skins.Green;

public static class GreenLibraryArt
{
    // One patched genre per destination. Slot identities stay fixed when the catalog changes.
    public static Dictionary<int, string> Bind(LumenPlayer movie, SongSelectSession session)
    {
        var styles = new Dictionary<int, string>();
        if (GreenSongSelectRewrite.Script is not { } script) return styles;
        var colours = SongSelectGenrePatch.Colours(SongSelectGenrePatch.MovieNames[0]);
        for (var index = 0; index < session.Catalog.Categories.Length; index++)
        {
            var category = session.Catalog.Categories[index];
            if (category is not { Link: { } source, Art: { } art }) continue;
            var slot = (int)source;
            if ((uint)slot >= colours.Count) continue;
            var path = Path.Combine(Path.GetDirectoryName(script)!, "libraries", source.ToString());
            var image = source == SongSourceKind.Stock ? null : asset(path, "illustration");
            var pattern = asset(path, "pattern");
            if (source != SongSourceKind.Stock && image is null && pattern is null) continue;
            var rgb = source switch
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
            movie.SetColorTransform(colours[slot], new((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1));
            string fill(string part) => SongSelectGenrePatch.Slot(part, slot);
            if (source == SongSourceKind.Stock)
                movie.SetNativeFill(fill("image"), session.GetFolderArt(art, FolderArtPart.Box));
            else if (image is not null)
                movie.SetNativeFill(fill("image"), session.GetImage(image));
            if (pattern is not null)
                movie.SetNativeFill(fill("pattern"), session.GetImage(pattern));
            movie.SetNativeFill(fill("desc"), session.GetFolderDescription(art.Lines, 0));
            movie.SetNativeFill(fill("tate"), session.GetFolderName(category.Name, SongBoardTextureKind.Compact, 0x000000));
            movie.SetNativeFill(fill("yoko"), session.GetFolderName(category.Name, SongBoardTextureKind.Expanded),
                new(-128, -28, 256, 56));
            styles[index] = SongSelectGenrePatch.Label(slot);
        }
        return styles;
    }

    private static string? asset(string directory, string stem) =>
        File.Exists(Path.Combine(directory, stem + ".png")) ? Path.Combine(directory, stem + ".png")
        : File.Exists(Path.Combine(directory, stem + ".svg")) ? Path.Combine(directory, stem + ".svg")
        : null;
}
