using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green;

/// <summary>Resolve the festival scenery and the shared parts' shop art from the local entry, song selection and shop movies. Other releases can use the skin's SVGs.</summary>
public sealed class LobbyArtwork
{
    private volatile EntrySelection? _motion;

    public void InstallMotion(Waddamburo.Lumen.Runtime.LumenPlayer player) => _motion?.Install(player);

    public Func<string, int, LumenTextureContent?>? ForPackage(string root, string archive, string movie)
    {
        if (!(archive == "online/packeddata.ddp" && movie is "lobby/lobby.lm" or "don/don.lm")
            && archive != "indicator/packeddata.ddp")
            return null;

        Lazy<DdpMovieView> source(string scene) => new(() => DdpArchive.Open(
            File.ReadAllBytes(Path.Combine(root, scene, "packeddata.ddp"))).OpenMovie($"{scene}/{scene}.lm"));
        var rewards = source("reward_shop");
        var entry = source("entry");
        var songs = source("song_select");
        var dani = source("dani_select");
        var info = source("entry_info");
        return (file, index) =>
        {
            // A shared part's file keeps its "parts:" prefix (MovieParts).
            if (file.StartsWith("parts:", StringComparison.Ordinal))
                file = file["parts:".Length..];
            var (scene, slot, width, height) = file switch
            {
                "textures/prev.svg" => (entry, 301, 66, 66),
                "textures/flash.svg" => (entry, 305, 224, 412),
                "textures/standLeft.svg" => (entry, 366, 320, 256),
                "textures/standRight.svg" => (entry, 367, 320, 256),
                "textures/dusk.svg" => (entry, 368, 16, 640),
                "textures/leftStall.svg" => (entry, 372, 512, 640),
                "textures/rightStall.svg" => (entry, 373, 512, 640),
                "textures/players.svg" => (entry, 375, 1280, 152),
                "textures/lanterns.svg" => (entry, 374, 640, 256),
                "textures/tent.svg" => (entry, 369, 320, 160),
                "textures/crowd.svg" => (entry, 371, 512, 96),
                "textures/market.svg" => (entry, 370, 1280, 128),
                "textures/blue.svg" => (songs, 772, 640, 720),
                "textures/orange.svg" => (songs, 778, 640, 720),
                "textures/green.svg" => (songs, 775, 640, 720),
                "textures/purple.svg" => (songs, 777, 640, 720),
                "textures/pink.svg" => (songs, 774, 640, 720),
                "textures/i_bolt.svg" => (songs, 507, 192, 360),
                "textures/i_home.svg" => (songs, 532, 192, 360),
                "textures/i_find.svg" => (songs, 534, 192, 360),
                "textures/i_key.svg" => (songs, 515, 192, 360),
                "textures/i_wdb.svg" => (songs, 523, 192, 360),
                // Find a room's rows: dani select's bevelled bars (decline, challenge).
                "textures/barYellow.svg" => (dani, 19, 304, 72),
                "textures/barRed.svg" => (dani, 18, 304, 72),
                // A room: its code on dani select's light dan plaque, song select's split VS badge.
                "textures/plankLight.svg" => (dani, 133, 312, 120),
                "textures/vsBadge.svg" => (songs, 181, 104, 104),
                // Questions: dani select's question box; long texts: the entry's information board (first play, shop).
                "textures/qBox.svg" => (dani, 15, 768, 240),
                "textures/infoBox.svg" => (info, 0, 1280, 480),
                "textures/shopboard.svg" => (rewards, 0, 300, 140),
                "textures/medal0.svg" => (rewards, 74, 50, 60),
                "textures/medal1.svg" => (rewards, 75, 50, 60),
                "textures/medal2.svg" => (rewards, 76, 50, 60),
                "textures/medal3.svg" => (rewards, 77, 50, 60),
                "textures/medal4.svg" => (rewards, 78, 50, 60),
                "textures/medal5.svg" => (rewards, 79, 50, 60),
                "textures/medal6.svg" => (rewards, 80, 50, 60),
                "textures/medal7.svg" => (rewards, 81, 50, 60),
                "textures/medal8.svg" => (rewards, 82, 50, 60),
                "textures/medal9.svg" => (rewards, 83, 50, 60),
                "textures/shopgold.svg" => (rewards, 24, 100, 100),
                "textures/shopsilver.svg" => (rewards, 42, 100, 100),
                "textures/shopcursor.svg" => (rewards, 11, 100, 100),
                "textures/shopcoin.svg" => (rewards, 45, 60, 60),
                "textures/shopdisc.svg" => (rewards, 88, 100, 100),
                "textures/shopsound.svg" => (rewards, 89, 100, 100),
                "textures/shopmint.svg" => (rewards, 34, 100, 100),
                "textures/shopsun.svg" => (rewards, 112, 1280, 720),
                _ => (entry, -1, 0, 0)
            };
            if (slot < 0)
                return null;
            try
            {
                if (file == "textures/flash.svg")
                    _motion = EntrySelection.Read(entry.Value);
                var textures = scene.Value.Textures;
                if (slot < textures.Length && NutFile.Parse(textures[slot].Data).Textures is [var art]
                    && art.Width == width && art.Height == height)
                    return LumenTextureContent.FromNut(index, art, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException or InvalidDataException)
            {
                // Optional scenery. The package still has its own art.
            }
            return null;
        };
    }
}
