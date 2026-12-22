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

    /// <summary>The Katsu Medal shop: earlier editions' goods and the medals the player has.</summary>
    public Task<KatsuShopState> KatsuShopAsync(bool japanese, CancellationToken cancellationToken = default) =>
        get(japanese ? "api/wdb/katsu-shop?lang=ja" : "api/wdb/katsu-shop", ScoreJson.Default.KatsuShopState, cancellationToken);

    /// <summary>Buys a Katsu shop good (its type and id).</summary>
    public Task<ShopAnswer> BuyKatsuAsync(int type, int id, CancellationToken cancellationToken = default) =>
        post("api/wdb/katsu-shop/purchase", new KatsuPurchase(type, id), ScoreJson.Default.KatsuPurchase, cancellationToken);

    /// <summary>The running event: its songs, the puchi sold for its tickets and given for playing.</summary>
    public Task<EventShopState> EventShopAsync(bool japanese, CancellationToken cancellationToken = default) =>
        get(japanese ? "api/wdb/event/shop?lang=ja" : "api/wdb/event/shop", ScoreJson.Default.EventShopState, cancellationToken);

    /// <summary>Buys an event puchi with tickets.</summary>
    public Task<ShopAnswer> BuyEventAsync(int id, CancellationToken cancellationToken = default) =>
        post("api/wdb/event/purchase", new EventPurchase(id), ScoreJson.Default.EventPurchase, cancellationToken);

    /// <summary>The title parts gacha and builder: banners, connectors, the parts the player drew, the title worn.</summary>
    public Task<GachaState> GachaAsync(CancellationToken cancellationToken = default) =>
        get("api/wdb/gacha", ScoreJson.Default.GachaState, cancellationToken);

    /// <summary>Pulls a banner once or five times: the parts drawn, or short (409) with the wallet.</summary>
    public async Task<GachaAnswer> PullAsync(string banner, int count, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync("api/wdb/gacha/pull", new GachaPull(banner, count), ScoreJson.Default.GachaPull,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Conflict))
            response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(ScoreJson.Default.GachaAnswer, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Wears a title built from owned parts (keys; null: that side empty) and a connector (index), on a plate: the title as
    /// the server composed it (empty: none), or null when it refused a part.
    /// </summary>
    public async Task<string?> WearTitleAsync(string? first, int connector, string? second, int plate, CancellationToken cancellationToken = default)
    {
        using var response = await http.PutAsJsonAsync("api/wdb/title", new TitleRequest(first, connector, second, plate), ScoreJson.Default.TitleRequest,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(ScoreJson.Default.GachaAnswer, cancellationToken).ConfigureAwait(false))!.Title ?? "";
    }

    private async Task<T> get<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(type, cancellationToken).ConfigureAwait(false))!;
    }

    // A purchase's answer: ok, owned, short (409) or unknown (404) all come with the wallet.
    private async Task<ShopAnswer> post<T>(string path, T body, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(path, body, type, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.NotFound))
            response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(ScoreJson.Default.ShopAnswer, cancellationToken).ConfigureAwait(false))!;
    }

    internal sealed record SaveRequest(int ActivePreset, List<DonPreset> Presets, DonColors Colors);

    internal sealed record KatsuPurchase(int Type, int Id);

    internal sealed record EventPurchase(int Id);

    internal sealed record GachaPull(string Banner, int Count);

    internal sealed record TitleRequest(string? First, int Connector, string? Second, int TitlePlate);
}

/// <summary>A Katsu shop good: type 1 song, 2 drum sound, 3 kigurumi, 4 body, 5 head, 6 make, 7 puchi; the edition it is from.</summary>
public sealed record KatsuGood(int Type, int Id, string Name, int Price, bool Owned, string Version, string? MusicId = null);

public sealed record KatsuShopState(int Medals, int PerCredit, List<KatsuGood> Goods);

/// <summary>The running event: its name, when it runs (ISO times) and its songs (musicids).</summary>
public sealed record EventInfo(string Key, string Name, string StartsAt, string EndsAt, List<string> MusicIds);

public sealed record EventPuchi(int Id, string Name, int Price, bool Owned);

/// <summary>A puchi given for playing a song (its musicid).</summary>
public sealed record EventPlay(int Id, string Name, string MusicId, bool Owned);

/// <summary>
/// The event's exchange: <paramref name="Played"/> counts the plays that earned tickets, <paramref name="Titles"/> names
/// its songs, both by musicid.
/// </summary>
public sealed record EventShopState(EventInfo Event, int Tickets, List<EventPuchi> Puchi, List<EventPlay> Plays, Dictionary<string, int> Played,
    Dictionary<string, string>? Titles = null);

/// <summary>A purchase's answer: ok, owned, short or unknown, with the wallet after it (medals or tickets).</summary>
public sealed record ShopAnswer(string Result, int? Medals = null, int? Tickets = null);

/// <summary>A title parts gacha: its key, name and how many parts it draws from.</summary>
public sealed record GachaBanner(string Key, string Name, int Parts);

/// <summary>A title part the player drew: its key ("banner:index"), text and banner.</summary>
public sealed record TitlePart(string Key, string Text, string Banner);

/// <summary>
/// The gacha and builder: the medals, a pull's price, the banners, the connectors (index 0 none, 1 a space), the parts
/// owned, the title worn and its plate.
/// </summary>
public sealed record GachaState(int Medals, int Price, List<GachaBanner> Banners, List<string> Connectors, List<TitlePart> Owned,
    string? Title, int TitlePlate);

/// <summary>A part drawn, and whether the player did not have it yet.</summary>
public sealed record GachaDraw(string Key, string Text, bool New);

/// <summary>A pull's (ok or short, with the medals left) or a worn title's answer.</summary>
public sealed record GachaAnswer(string Result, List<GachaDraw>? Drawn = null, int? Medals = null, string? Title = null);
