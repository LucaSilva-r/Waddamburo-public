using Waddamburo.Game.SongSelect;
using Waddamburo.Catalog;
using Waddamburo.App.Presentation;
using System.Globalization;
using Waddamburo.Features.DonRoom;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Skins.Green.Art;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow;

// TaikOnline's shops in the same screen: the Katsu Medal shop and the running event's exchange. Each is a ShopBrowser
// (tabs over a grid of goods); the left panel shows the good under the cursor, and a purchase is asked first.
internal sealed partial class DonRoomFlow
{
    private const int KatsuSection = 2, EventSection = 3;

    // Katsu shop types, in tab order: songs, kigurumi, heads, bodies, make, puchi, drum sounds.
    private static readonly (int Type, string Kind, string Label)[] KatsuTabs =
    [
        (1, "song", "shop.tab.songs"), (3, "kigurumi", "don.part.kigurumi"), (5, "head", "don.part.head"), (4, "body", "don.part.body"),
        (6, "make", "don.part.make"), (7, "puchi", "don.part.puchi"), (2, "drum", "shop.tab.drums"),
    ];

    private Task<KatsuShopState>? _katsuLoading;
    private Task<EventShopState>? _eventLoading;
    private ShopBrowser? _katsu, _event;
    private bool _buying;
    // Purchases' answers, applied on the game's thread (Advance).
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _answers = new();

    private bool shopShown => _section is KatsuSection or EventSection or TitleSection;

    private ShopBrowser? _shop => _section switch { KatsuSection => _katsu, EventSection => _event, TitleSection => _titles, _ => null };

    private Task? shopLoading => _section switch { KatsuSection => _katsuLoading, EventSection => _eventLoading, _ => _gachaLoading };

    private DonRoomClient? client() => Online.UpdateGate.Server(Shell.Arcade) is { } server && _player?.Token is { } token
        ? new DonRoomClient(ScoreClient.SharedHttp(server, Shell.Arcade.ServerInsecure, token)) : null;

    private void loadShops()
    {
        (_katsu, _event, _titles, _buying) = (null, null, null, false);
        if (client() is { } shops)
        {
            var japanese = Language == "ja";
            _katsuLoading = Task.Run(() => shops.KatsuShopAsync(japanese));
            _eventLoading = Task.Run(() => shops.EventShopAsync(japanese));
            _gachaLoading = Task.Run(() => shops.GachaAsync());
        }
        else
            (_katsuLoading, _eventLoading, _gachaLoading) = (Task.FromException<KatsuShopState>(new InvalidOperationException("not signed in")),
                Task.FromException<EventShopState>(new InvalidOperationException("not signed in")),
                Task.FromException<GachaState>(new InvalidOperationException("not signed in")));
    }

    // The shops, once TaikOnline answered.
    private void startShops()
    {
        if (_katsu is null && _katsuLoading is { IsCompletedSuccessfully: true } katsu)
            _katsu = new ShopBrowser(KatsuTabs.Select(tab => new ShopTab(T(tab.Label), [.. katsu.Result.Goods.Where(good => good.Type == tab.Type)
                    .Select(good => new ShopGood(tab.Kind, good.Id, good.Name, good.Price, good.Owned, edition(good.Version), Song: good.MusicId))]))
                .Where(static tab => tab.Goods.Count > 0), katsu.Result.Medals);
        if (_event is null && _eventLoading is { IsCompletedSuccessfully: true } loaded)
        {
            var state = loaded.Result;
            string songTitle(string musicId) => state.Titles?.GetValueOrDefault(musicId) ?? musicId;
            _event = new ShopBrowser(new ShopTab[]
            {
                new ShopTab(T("shop.tab.exchange"), [.. state.Puchi.Select(static puchi => new ShopGood("puchi", puchi.Id, puchi.Name, puchi.Price, puchi.Owned))]),
                new ShopTab(T("shop.tab.rewards"), [.. state.Plays.Select(play => new ShopGood("puchi", play.Id, play.Name, 0, play.Owned,
                    T("shop.reward_note", songTitle(play.MusicId)), ForSale: false))]),
                new ShopTab(T("shop.tab.event_songs"), [.. state.Event.MusicIds.Select(id => new ShopGood("song", 0, songTitle(id), 0, false,
                    T("shop.played", state.Played.GetValueOrDefault(id)), ForSale: false, Song: id))]),
            }.Where(static tab => tab.Goods.Count > 0), state.Tickets);
        }
        startTitles();
    }


    private static string edition(string version) =>
        version.Length == 0 ? "" : T("shop.edition", char.ToUpperInvariant(version[0]) + version[1..]);

    /// <summary>Escape in a shop: a purchase being asked is not made (true: taken).</summary>
    private bool shopBack()
    {
        if (!shopShown || _shop?.Asking is null)
            return false;
        _pendingTap = null;
        _shop.Cancel();
        feedback("cancel");
        return true;
    }

    private void shopTick((string Part, int Index)? pressed, SdlKeyboardSnapshot keys)
    {
        if (_shop is not { } shop || _buying)
            return;
        var columns = _section == TitleSection ? 3 : Columns;
        if (pressed is null && (drum(keys) is not null || keys.IsDown(SdlKeyboardKey.Enter) || keys.IsDown(SdlKeyboardKey.Left)
            || keys.IsDown(SdlKeyboardKey.Right) || keys.IsDown(SdlKeyboardKey.Up) || keys.IsDown(SdlKeyboardKey.Down)))
            _pendingTap = null;
        // A buy button acts at once (no first tap to select): the good under the cursor is asked about, as Enter does.
        if (pressed is ("buy", _))
        {
            if (shop.Asking is not null)
                return;
            feedback("buy");
            _pendingTap = null;
        }
        else if (pressed is { } tap)
        {
            if ((shop.Asking is not null) != (tap.Part == "answer"))
                return;
            feedback(tap.Part, _pendingTap == tap);
            if (_pendingTap != tap)
            {
                _pendingTap = tap;
                if (tap.Part == "item")
                    shop.FocusGood(tap.Index);
                else if (tap.Part == "answer")
                    shop.FocusAnswer(tap.Index);
                else if (tap.Part == "tab")
                    shop.PickTab(tap.Index);
                return;
            }
            _pendingTap = null;
            if (tap.Part == "tab")
            {
                shop.Choose();
                return;
            }
        }
        if (shop == _titles && titleTick(shop, pressed, keys))
            return;
        if (pressed is ("answer", var answer))
            buy(shop, shop.Confirm(answer));
        else if (pressed is ("tab", var tab))
            shop.PickTab(tab);
        else if (pressed is ("item", var item))
            shop.Choose(item);
        else if (pressed is ("buy", _))
            shop.Choose();
        else if (keys.IsDown(SdlKeyboardKey.Enter) || drum(keys) == 0)
        {
            if (shop.Asking is not null)
                buy(shop, shop.Confirm());
            else
                shop.Choose();
        }
        else if ((keys.IsDown(SdlKeyboardKey.Right) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Left) ? 1 : 0) is var dx
            && (keys.IsDown(SdlKeyboardKey.Down) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Up) ? 1 : 0) is var dy && (dx != 0 || dy != 0))
            shop.Move(dx, dy, columns);
        else if (drum(keys) is { } hit)
        {
            if (hit < 0 && !shop.OnTabs && shop.Asking is null && shop.Cursor == 0)
                shop.Move(0, -1, columns);
            else
                shop.Move(hit, 0, columns);
        }
    }

    // A purchase the player said yes to: TaikOnline sells it (or says why not), the wallet follows its answer.
    private void buy(ShopBrowser shop, ShopGood? good)
    {
        if (good is null || client() is not { } shops)
            return;
        _buying = true;
        var katsu = shop == _katsu;
        var type = katsu ? KatsuTabs.First(tab => tab.Kind == good.Kind).Type : 0;
        _ = Task.Run(async () =>
        {
            ShopAnswer? answer = null;
            try
            {
                answer = katsu ? await shops.BuyKatsuAsync(type, good.Id).ConfigureAwait(false) : await shops.BuyEventAsync(good.Id).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
            }
            _answers.Enqueue(() =>
            {
                var wallet = answer?.Medals ?? answer?.Tickets;
                if (answer?.Result == "ok" && wallet is { } left)
                {
                    shop.Bought(good, left);
                    Shell.Sync.Notices.AddLocal(T("shop.bought", good.Name), NoticeSeverity.Info);
                }
                else
                {
                    if (wallet is { } known)
                        shop.SetWallet(known);
                    Shell.Sync.Notices.AddLocal(T(answer?.Result switch
                    {
                        "short" => "shop.short",
                        "owned" => "shop.owned_already",
                        _ => "shop.failed",
                    }), NoticeSeverity.Warning);
                }
                _buying = false;
            });
        });
    }

    // Don-chan's colours when he tries a good on: not in the palette, so his own.
    private static readonly DonColors PlainColours = new(-1, -1, -1);

    // A costume good worn by a plain Don-chan (null: not one).
    private static DonPreset? tryOn(ShopGood? good) => good?.Kind switch
    {
        "kigurumi" => new DonPreset(good.Id, 0, 0, 0, 0),
        "head" => new DonPreset(0, good.Id, 0, 0, 0),
        "body" => new DonPreset(0, 0, good.Id, 0, 0),
        "make" => new DonPreset(0, 0, 0, good.Id, 0),
        "puchi" => new DonPreset(0, 0, 0, 0, good.Id),
        _ => null,
    };

    private string? _previewing;
    private Dictionary<string, (SongDescriptor Song, string Genre)>? _stockSongs;

    private string[] _songInfo = ["", "", "", ""];

    private string[] songInfo(ShopGood? good)
    {
        if (good?.Song is not { } id || _stockSongs is null || !_stockSongs.TryGetValue(id, out var item))
            return ["", "", "", ""];
        string level(TaikoCourse course)
        {
            var stars = item.Song.Charts.FirstOrDefault(chart => chart.Course == course)?.Level;
            return stars is null ? "" : T(course switch
            {
                TaikoCourse.Easy => "shop.course.easy",
                TaikoCourse.Normal => "shop.course.normal",
                TaikoCourse.Hard => "shop.course.hard",
                TaikoCourse.Oni => "shop.course.oni",
                _ => "shop.course.ura",
            }, stars);
        }
        string line(params TaikoCourse[] courses) => string.Join("    ", courses.Select(level).Where(s => s.Length > 0));
        var genre = Language == "ja" ? SongSelectCatalogView.JapaneseGenre(item.Genre) ?? item.Genre : item.Genre;
        return [genre, item.Song.Subtitle ?? item.Song.Artist ?? "",
            line(TaikoCourse.Easy, TaikoCourse.Normal, TaikoCourse.Hard), line(TaikoCourse.Oni, TaikoCourse.Ura)];
    }

    // A song good under the cursor plays its preview, as Song Select's; anything else is quiet.
    private void previewSong(ShopGood? good)
    {
        var song = shopShown ? good?.Song : null;
        if (song == _previewing)
            return;
        _previewing = song;
        _stockSongs ??= Shell.SongCatalog.Categories.SelectMany(static category => category.Songs.Select(entry => (entry.Descriptor, category.Name)))
            .Where(static entry => entry.Descriptor.Key.Source == SongSourceKind.Stock)
            .GroupBy(static entry => entry.Descriptor.Key.StableId, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        _songInfo = songInfo(good);
        if (Shell.Previews is not { } previews)
            return;
        var playing = false;
        if (song is not null && _stockSongs.TryGetValue(song, out var item) && item.Song is { } descriptor && descriptor.AudioAsset is { } audio)
        {
            previews.SetPreview(new SongPreviewRequest(descriptor.Key, audio, descriptor.PreviewStart ?? TimeSpan.Zero));
            playing = true;
        }
        else
            previews.Silence();
        music(!playing);
    }

    // The good under the cursor's picture, for a song or drum sound (null: none); costumes show on Don-chan instead.
    private LumenNativeSurfaceKey? goodArt(ShopGood? good) => good is null ? null : good.Kind switch
    {
        "kigurumi" or "head" or "body" when costumePart(good.Kind) is var part && (part > 0 || good.Id > 0)
            && good.Id < Shell.Art.CostumeCount(part) => CostumeIconTextures.Centred(part, good.Id),
        "make" or "puchi" when good.Id > 0 => DonPartIcons.Key(good.Kind, good.Id),
        _ => null,
    };

    private static int costumePart(string kind) => kind switch { "kigurumi" => 0, "head" => 1, _ => 2 };

    private void publishShop(LumenPlayer movie, string? message)
    {
        var shop = _shop;
        var katsu = _section != EventSection;
        var titles = _section == TitleSection;
        var goods = shop?.Goods ?? [];
        var current = shop?.Current;
        var asking = shop?.Asking;
        var currency = T(katsu ? "shop.medals" : "shop.tickets");
        var walletText = shop is null ? "" : string.Format(CultureInfo.InvariantCulture, "{0} {1}", shop.Wallet, currency);
        string tag(ShopGood good) => good.Owned ? T("shop.owned") : good.ForSale ? $"{good.Price}" : "";
        string state(ShopGood good) => titles && worn(good) ? "worn" : good.Owned ? "owned" : !good.ForSale ? "info" : shop!.Affordable(good) ? "sale" : "dear";
        var action = current is null ? "" : titles && current.Kind != "banner" ? T(worn(current) ? "title.wearing" : "title.wear")
            : titles ? (shop!.Affordable(current) ? T("title.pull_for", current.Price, currency) : T("shop.too_dear"))
            : current.Owned ? T("shop.owned") : !current.ForSale ? "" : shop!.Affordable(current)
            ? T("shop.buy_for", current.Price, currency) : T("shop.too_dear");
        var heading = !katsu && _eventLoading is { IsCompletedSuccessfully: true } loaded ? loaded.Result.Event : null;
        var eventLine = heading is null ? "" : $"{heading.Name}  {day(heading.StartsAt)} - {day(heading.EndsAt, last: true)}";
        (string Key, string Text)[] hints = asking is not null
            ? [("←→", T("don.hint.move")), ("Enter / A", T("don.hint.choose")), ("Esc / B", T("shop.hint.cancel"))]
            : _section == EventSection && current is { ForSale: false } && !shop!.OnTabs
            ? [("↑↓←→", T("don.hint.move")), ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))]
            : [("↑↓←→", T("don.hint.move")), ("Enter / A", T(titles ? "don.hint.choose" : _section == KatsuSection ? "shop.hint.confirm" : "shop.hint.buy")), ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))];
        var pageFocus = _page ?? -1;
        var answerFocus = _pendingTap is ("answer", _);
        var shown = $"{message}|{_section}|{pageFocus}|{answerFocus}|{_wearing}|{shop?.Category}|{shop?.OnTabs}|{shop?.Cursor}|{asking}|{shop?.Wallet}|{_buying}|{goods.Count}|{string.Join('|', goods.Select(state))}";
        if (shown != _shown)
            (_shown, _revision) = (shown, _revision + 1);
        publishCommon(movie, message, hints);
        movie.Publish("don.shop", LumenHostValue.FromBoolean(true));
        if (current?.Kind == "song")
        {
            for (var i = 0; i < _songInfo.Length; i++)
                movie.PublishItem("don.songInfo", i, LumenHostValue.FromString(_songInfo[i]));
        }
        movie.Publish("don.goodKind", LumenHostValue.FromString(current?.Kind ?? ""));
        movie.Publish("don.pageFocus", LumenHostValue.FromNumber(pageFocus));
        movie.Publish("don.medalCount", LumenHostValue.FromString((shop?.Wallet ?? 0).ToString(CultureInfo.InvariantCulture)));
        movie.Publish("don.currency", LumenHostValue.FromString(currency));
        movie.Publish("don.wallet", LumenHostValue.FromString(walletText));
        movie.Publish("don.event", LumenHostValue.FromString(eventLine));
        movie.Publish("don.partCount", LumenHostValue.FromNumber(shop?.Tabs.Count ?? 0));
        for (var index = 0; index < (shop?.Tabs.Count ?? 0); index++)
            movie.PublishItem("don.partName", index, LumenHostValue.FromString(shop!.Tabs[index].Label));
        movie.Publish("don.part", LumenHostValue.FromNumber(shop?.Category ?? 0));
        movie.Publish("don.onTabs", LumenHostValue.FromBoolean(shop?.OnTabs ?? false));
        movie.Publish("don.cursor", LumenHostValue.FromNumber(shop?.Cursor ?? 0));
        movie.Publish("don.itemCount", LumenHostValue.FromNumber(goods.Count));
        for (var index = 0; index < goods.Count; index++)
        {
            movie.PublishItem("don.itemName", index, LumenHostValue.FromString(goods[index].Name));
            movie.PublishItem("don.itemState", index, LumenHostValue.FromString(state(goods[index])));
            movie.PublishItem("don.itemTag", index, LumenHostValue.FromString(tag(goods[index])));
        }
        movie.Publish("don.detailName", LumenHostValue.FromString(current?.Name ?? ""));
        movie.Publish("don.detailNote", LumenHostValue.FromString(titles ? titleNote(current) : current?.Note ?? ""));
        movie.Publish("don.detailAction", LumenHostValue.FromString(_buying ? T("shop.buying") : action));
        movie.Publish("don.detailCanBuy", LumenHostValue.FromBoolean(!_buying && current is not null
            && (titles && current.Kind != "banner" ? !worn(current) : shop!.Affordable(current))));
        movie.Publish("don.answerFocus", LumenHostValue.FromBoolean(answerFocus));
        movie.Publish("don.presetFocus", LumenHostValue.FromNumber(-1));
        movie.Publish("don.asking", LumenHostValue.FromBoolean(asking is not null));
        if (asking is { } pulling && titles)
            publishPull(movie, pulling.Good, pulling.Answer, currency);
        else if (asking is { } question)
        {
            movie.Publish("don.askTitle", LumenHostValue.FromString(T("shop.ask_title")));
            movie.Publish("don.askBody", LumenHostValue.FromString(T("shop.ask_body", question.Good.Name, question.Good.Price, currency)));
            movie.Publish("don.askYes", LumenHostValue.FromString(T("shop.ask_yes")));
            movie.Publish("don.askNo", LumenHostValue.FromString(T("shop.ask_no")));
            movie.Publish("don.askAnswer", LumenHostValue.FromNumber(question.Answer));
        }
    }

    // An event's day in the player's time zone (its end is the start of the day after its last).
    private static string day(string iso, bool last = false) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? (at.ToLocalTime() - (last ? TimeSpan.FromDays(1) : TimeSpan.Zero)).ToString("MMM d", CultureInfo.CurrentCulture) : "";

    // The cards' pictures in a shop: as the left panel's.
    private void fillShopArt(LumenPlayer movie)
    {
        var (first, count) = _window;
        if (_shop is not { } shop || _filled == (first, count, shop.Category, _section))
            return;
        _filled = (first, count, shop.Category, _section);
        var goods = shop.Goods;
        for (var card = 0; card < count; card++)
            if (first + card < goods.Count && goodArt(goods[first + card]) is { } surface)
                movie.SetNativeFill($"c{card}/art", surface);
            else
                movie.RemoveNativeFill($"c{card}/art");
    }
}
