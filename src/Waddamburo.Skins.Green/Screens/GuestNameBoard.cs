using Waddamburo.Game.Scenes;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

/// <summary>The player_name board calls the game makes for a player (traced call sequence).</summary>
public static class GuestNameBoard
{
    /// <summary>A title's plate as Green's movies have it (0 to 3); Nijiiro's others are the plain one.</summary>
    internal static int Plate(int plate) => plate is >= 0 and <= 3 ? plate : 0;

    /// <summary>
    /// Fills the board for <paramref name="side"/> (2: a card not yet taken by a drum) with the side's
    /// name or <paramref name="name"/>, then shows it (<paramref name="visible"/> false: left for a Fadein).
    /// The title and plate are the side's profile's, or <paramref name="profile"/>'s (a card not yet on a side).
    /// </summary>
    public static void Show(LumenPlayer board, int side, string? name = null, bool visible = true, bool cover = false,
        ScoreProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board.UsesProvider) return; // ours reads player.name
        name ??= TaikoGuest.Name(side);
        call(board, "SetPlayer", number(side));
        call(board, "SetKinotake", number(-1));
        call(board, "SetTitleName", LumenHostValue.FromString(profile is null ? TaikoGuest.Title(side) : profile.Title ?? ""));
        call(board, "SetTitlePanelID", number(Plate(profile is null ? TaikoGuest.TitlePlate(side) : profile.TitlePlate)));
        var rank = side == 2 ? 0 : profile?.DisplayDanRank ?? TaikoGuest.DanRank(side);
        var gold = rank > 0 && (profile?.DanGold ?? TaikoGuest.DanGold(side));
        call(board, "SetDani", number(rank), LumenHostValue.FromBoolean(gold));
        // Cover: greyed, a card given to a drum that has not joined yet (traced session13-card).
        call(board, "SetCover", LumenHostValue.FromBoolean(cover));
        // The board's own glyphs are kana only: the name is host text over its names clip (see NameText).
        call(board, "SetNameSize", number(0));
        call(board, "Apply");
        NameText.ShowBoard(board, "board", name, ranked: rank > 0);
        if (visible)
            call(board, "SetVisible", LumenHostValue.FromBoolean(true));
    }

    private static LumenHostValue number(double value) => LumenHostValue.FromNumber(value);

    private static void call(LumenPlayer player, string name, params LumenHostValue[] arguments)
    {
        if (!player.TryInvokeCallback(name, arguments))
            throw new InvalidDataException($"Name board is missing callback '{name}'.");
    }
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
