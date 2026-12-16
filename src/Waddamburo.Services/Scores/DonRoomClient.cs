using System.Net;
using System.Net.Http.Json;

namespace Waddamburo.Services.Scores;

/// <summary>A costume set: an item id per part (Green's ids; kigurumi 0 = none, the head and body are worn).</summary>
public sealed record DonPreset(int Kigurumi, int Head, int Body, int Make, int Puchi);

/// <summary>Don-chan's colours, ids into <see cref="DonRoomState.Palette"/>.</summary>
public sealed record DonColors(int Face, int Body, int Limb);

/// <summary>
/// The costume editor's state (GET api/wdb/don): the three presets and the one worn, the colours, the ids the player
/// may not wear yet by part (kigurumi, head, body, make, puchi), every costume's name by part and id, and the profile
/// picture (null: none).
/// </summary>
public sealed record DonRoomState(int ActivePreset, List<DonPreset> Presets, DonColors Colors, List<string> Palette,
    Dictionary<string, int[]> Locked, bool DanCostumeLocked, Dictionary<string, Dictionary<string, string>> Names,
    DonAvatar? Avatar = null);

/// <summary>
/// A profile picture and what it was made of: any parts, the colours, a motion held at a point (0-1), the face frame
/// (null: the motion's), the turn and tilt in degrees, the puchi moved (model units), sized and its picture (0 or 1). <see cref="Colors"/> null: only the picture is known (made on the
/// website); <see cref="Image"/>: a PNG data URL, sent only.
/// </summary>
public sealed record DonAvatar(string? Url = null, int Kigurumi = 0, int Head = 0, int Body = 0, int Make = 0, int Puchi = 0,
    DonColors? Colors = null, string? Motion = null, double Position = 0, int? Expression = null, double Yaw = 0, double Pitch = 0,
    string? Image = null, double PuchiX = 0, double PuchiY = 0, double PuchiScale = 1, int PuchiFrame = 0);

/// <summary>The home account's Don-chan room on TaikOnline (WaddamburoDonController).</summary>
public sealed class DonRoomClient(HttpClient http)
{
    /// <summary>The costume editor's state; names in Japanese when <paramref name="japanese"/>.</summary>
    public async Task<DonRoomState> GetAsync(bool japanese, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync(japanese ? "api/wdb/don?lang=ja" : "api/wdb/don", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(ScoreJson.Default.DonRoomState, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Saves the presets, the one worn and the colours: false when the server refused an item (locked).</summary>
    public async Task<bool> SaveAsync(int activePreset, IReadOnlyList<DonPreset> presets, DonColors colors, CancellationToken cancellationToken = default)
    {
        using var response = await http.PutAsJsonAsync("api/wdb/don", new SaveRequest(activePreset, [.. presets], colors),
            ScoreJson.Default.SaveRequest, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>Saves a profile picture (<see cref="DonAvatar.Image"/>, a PNG data URL) and what it was made of.</summary>
    public async Task<bool> SaveAvatarAsync(DonAvatar avatar, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync("api/wdb/don/avatar", avatar, ScoreJson.Default.DonAvatar, cancellationToken).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    internal sealed record SaveRequest(int ActivePreset, List<DonPreset> Presets, DonColors Colors);
}
