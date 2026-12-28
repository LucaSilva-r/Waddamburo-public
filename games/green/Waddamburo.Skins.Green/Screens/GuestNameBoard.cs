using Waddamburo.Game.Scenes;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

/// <summary>Tells one of the game's name boards its player (games/green/skin/player_name/translate.as makes the movie's calls).</summary>
public static class GuestNameBoard
{
    /// <summary>
    /// Fills the board for <paramref name="side"/> (2: a card not yet taken by a drum) with the side's
    /// name or <paramref name="name"/>, then shows it (<paramref name="visible"/> false: left for a Fadein).
    /// The title and plate are the side's profile's, or <paramref name="profile"/>'s (a card not yet on a side).
    /// </summary>
    public static void Show(LumenPlayer board, int side, string? name = null, bool visible = true, bool cover = false,
        ScoreProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board.UsesProvider && !board.Translated) return; // ours reads player.name
        name ??= TaikoGuest.Name(side);
        var title = profile is null ? TaikoGuest.Title(side) : profile.Title;
        var rank = side == 2 ? 0 : profile?.DisplayDanRank ?? TaikoGuest.DanRank(side);
        board.Publish("player.side", LumenHostValue.FromNumber(side));
        board.Publish("player.name", LumenHostValue.FromString(name));
        board.Publish("player.title", string.IsNullOrEmpty(title) ? LumenHostValue.Undefined : LumenHostValue.FromString(title));
        board.Publish("player.titlePlate", LumenHostValue.FromNumber(profile is null ? TaikoGuest.TitlePlate(side) : profile.TitlePlate));
        board.Publish("player.dan", rank > 0 ? LumenHostValue.FromNumber(rank) : LumenHostValue.Undefined);
        board.Publish("player.danGold", LumenHostValue.FromBoolean(rank > 0 && (profile?.DanGold ?? TaikoGuest.DanGold(side))));
        Tell(board, cover ? "wait" : visible ? "show" : "set");
        // The board's own glyphs are kana only: the name is host text over its names clip (see NameText).
        NameText.ShowBoard(board, "board", name, ranked: rank > 0);
    }

    /// <summary>How the board shows (name.board).</summary>
    public static void Tell(LumenPlayer board, string how) => board.Emit("name.board", LumenHostValue.FromString(how));
}

/// <summary>
/// A drum sound's (音色) name or icon on Song Select's tone board: the game's own art, resolved by the host
/// (ToneArt). Tone 0 (the plain drum) has no icon.
/// </summary>
public static class ToneSurfaces
{
    public const string Prefix = "tone-art:";

    public static LumenNativeSurfaceKey Name(int tone) => new($"{Prefix}name:{tone}");

    public static LumenNativeSurfaceKey? Icon(int tone) => tone <= 0 ? null : new($"{Prefix}icon:{tone}");

    public static bool TryParse(LumenNativeSurfaceKey key, out bool icon, out int tone)
    {
        (icon, tone) = (false, 0);
        if (!key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var rest = key.Value[Prefix.Length..];
        icon = rest.StartsWith("icon:", StringComparison.Ordinal);
        return int.TryParse(rest[(rest.IndexOf(':', StringComparison.Ordinal) + 1)..], out tone);
    }
}
