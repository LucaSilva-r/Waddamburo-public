using System.Text.RegularExpressions;
using Waddamburo.App.Presentation;
using Waddamburo.Features.DonRoom;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Services.Scores;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow;

// TaikOnline's title parts gacha and title builder (Donder Hiroba's: a part, a connector, a part), a ShopBrowser too:
// the gacha's banners (a pull asked once or five times), then a tab for each piece of the title. Choosing a piece wears
// the title at once; the left panel shows Don-chan, the detail the title the piece would make.
internal sealed partial class DonRoomFlow
{
    private const int TitleSection = 4;
    private const int GachaTab = 0, FirstTab = 1, ConnectorTab = 2, SecondTab = 3;

    private Task<GachaState>? _gachaLoading;
    private ShopBrowser? _titles;
    private List<TitlePart> _parts = [];
    // The title worn: part keys (null: none) and the connector's index.
    private (string? First, int Connector, string? Second) _wearing;

    private void startTitles()
    {
        if (_titles is not null || _gachaLoading is not { IsCompletedSuccessfully: true } loaded)
            return;
        var state = loaded.Result;
        _parts = [.. state.Owned];
        _wearing = decompose(state.Title ?? "");
        _titles = new ShopBrowser(
        [
            new ShopTab(T("title.tab.gacha"), [.. state.Banners.Select((banner, index) => new ShopGood("banner", index, banner.Name, state.Price, false))]),
            new ShopTab(T("title.tab.first"), partGoods("first")),
            new ShopTab(T("title.tab.connector"), [.. state.Connectors.Select((text, index) => new ShopGood("connector", index, connectorLabel(text), 0, false, ForSale: false))]),
            new ShopTab(T("title.tab.second"), partGoods("second")),
        ], state.Medals);
    }

    // "None" and the parts owned, in the gacha's order (Id: the part's place in _parts, 1 up).
    private ShopGood[] partGoods(string kind) =>
        [new ShopGood(kind, 0, T("title.none"), 0, false, ForSale: false), .. _parts.Select((part, index) => new ShopGood(kind, index + 1, part.Text, 0, false, ForSale: false))];

    private static string connectorLabel(string text) => text switch { "(なし)" => T("title.none"), "(スペース)" => T("title.space"), _ => text };

    private string? partKey(int id) => id > 0 && id <= _parts.Count ? _parts[id - 1].Key : null;

    private bool worn(ShopGood good) => good.Kind switch
    {
        "first" => partKey(good.Id) == _wearing.First,
        "second" => partKey(good.Id) == _wearing.Second,
        "connector" => good.Id == _wearing.Connector,
        _ => false,
    };

    // The title with this piece in place of the worn one.
    private (string?, int, string?) replaced(ShopGood good) => good.Kind switch
    {
        "first" => (partKey(good.Id), _wearing.Connector, _wearing.Second),
        "second" => (_wearing.First, _wearing.Connector, partKey(good.Id)),
        "connector" => (_wearing.First, good.Id, _wearing.Second),
        _ => _wearing,
    };

    // As TaikOnline composes it (WaddamburoTitleGacha::compose): part + connector + part, trimmed.
    private string compose((string? First, int Connector, string? Second) title)
    {
        var connectors = _gachaLoading is { IsCompletedSuccessfully: true } loaded ? loaded.Result.Connectors : [];
        var middle = title.Connector < connectors.Count ? connectors[title.Connector] switch { "(なし)" => "", "(スペース)" => "\u3000", var other => other } : "";
        string text(string? key) => _parts.FirstOrDefault(part => part.Key == key)?.Text ?? "";
        return Regex.Replace(text(title.First) + middle + text(title.Second), @"^[\s\u3000]+|[\s\u3000]+$", "");
    }

    // The worn title's pieces: TaikOnline keeps only the text, so the first owned part, connector and part that make it
    // (none: a title from elsewhere, nothing marked).
    private (string?, int, string?) decompose(string title)
    {
        if (title.Length == 0)
            return (null, 0, null);
        var connectors = _gachaLoading!.Result.Connectors;
        var byText = _parts.DistinctBy(static part => part.Text).ToDictionary(static part => part.Text, static part => part.Key);
        foreach (var first in _parts.Prepend(null))
        {
            var head = first?.Text ?? "";
            if (!title.StartsWith(head, StringComparison.Ordinal))
                continue;
            for (var connector = 0; connector < connectors.Count; connector++)
            {
                var middle = connectors[connector] switch { "(なし)" => "", "(スペース)" => "\u3000", var other => other };
                if (!title.StartsWith(head + middle, StringComparison.Ordinal))
                    continue;
                var rest = title[(head + middle).Length..];
                var second = rest.Length == 0 ? null : byText.GetValueOrDefault(rest);
                if ((rest.Length == 0 || second is not null) && compose((first?.Key, connector, second)) == title)
                    return (first?.Key, connector, second);
            }
        }
        return (null, 0, null);
    }

    private string titleNote(ShopGood? good)
    {
        if (good is null)
            return "";
        if (good.Kind == "banner")
        {
            var banner = _gachaLoading!.Result.Banners[good.Id];
            return T("title.banner_note", banner.Parts, _parts.Count(part => part.Banner == banner.Key));
        }
        return compose(replaced(good)) is { Length: > 0 } title ? T("title.preview", title) : T("title.preview_none");
    }

    private void publishPull(LumenPlayer movie, ShopGood banner, int answer, string currency)
    {
        movie.Publish("don.askTitle", LumenHostValue.FromString(T("title.ask_title")));
        movie.Publish("don.askBody", LumenHostValue.FromString(banner.Name));
        movie.Publish("don.askYes", LumenHostValue.FromString(T("title.pull", 1, banner.Price, currency)));
        movie.Publish("don.askNo", LumenHostValue.FromString(T("title.pull", 5, banner.Price * 5, currency)));
        movie.Publish("don.askAnswer", LumenHostValue.FromNumber(answer));
    }

    // The title section's own presses (true: taken): a pull's answer (first once, second five times; Escape cancels),
    // a title piece chosen. The rest moves as in a shop.
    private bool titleTick(ShopBrowser shop, (string Part, int Index)? pressed, SdlKeyboardSnapshot keys)
    {
        var confirm = keys.IsDown(SdlKeyboardKey.Enter) || drum(keys) == 0;
        if (shop.Asking is { } asking)
        {
            if (pressed is not ("answer", _) && !confirm)
                return false;
            shop.Cancel();
            pull(shop, asking.Good, (pressed is ("answer", var picked) ? picked : asking.Answer) == 0 ? 1 : 5);
            return true;
        }
        if (pressed is ("item", var item))
            shop.Choose(item); // a banner: asked
        else if (pressed is ("buy", _) || confirm && !shop.OnTabs)
        {
            if (shop.Current is { Kind: "banner" })
                shop.Choose();
        }
        else
            return false;
        if (shop.Current is { Kind: not "banner" } piece && !worn(piece))
            wear(replaced(piece));
        return true;
    }

    private void pull(ShopBrowser shop, ShopGood banner, int count)
    {
        if (client() is not { } server)
            return;
        _buying = true;
        var key = _gachaLoading!.Result.Banners[banner.Id].Key;
        _ = Task.Run(async () =>
        {
            GachaAnswer? answer = null;
            try
            {
                answer = await server.PullAsync(key, count).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
            }
            _answers.Enqueue(() =>
            {
                if (answer?.Medals is { } medals)
                    shop.SetWallet(medals);
                if (answer is { Result: "ok", Drawn: { } drawn })
                {
                    var order = _gachaLoading.Result.Banners.SelectMany(static b => Enumerable.Range(0, b.Parts).Select(i => $"{b.Key}:{i}")).ToList();
                    _parts = [.. _parts.Concat(drawn.Where(draw => draw.New).DistinctBy(static draw => draw.Key).Select(draw => new TitlePart(draw.Key, draw.Text, key)))
                        .OrderBy(part => order.IndexOf(part.Key))];
                    shop.SetGoods(FirstTab, partGoods("first"));
                    shop.SetGoods(SecondTab, partGoods("second"));
                    Shell.Sync.Notices.AddLocal(T("title.drawn", string.Join(", ", drawn.Select(static draw => draw.New ? T("title.new", draw.Text) : draw.Text))),
                        NoticeSeverity.Info);
                }
                else
                    Shell.Sync.Notices.AddLocal(T(answer?.Result == "short" ? "shop.short" : "shop.failed"), NoticeSeverity.Warning);
                _buying = false;
            });
        });
    }

    // Wears a title at once; TaikOnline tells the player's games (the name board) itself.
    private void wear((string? First, int Connector, string? Second) title)
    {
        if (client() is not { } server || _player is null)
            return;
        var (before, plate) = (_wearing, _gachaLoading!.Result.TitlePlate);
        (_wearing, _buying) = (title, true);
        _ = Task.Run(async () =>
        {
            string? worn = null;
            try
            {
                worn = await server.WearTitleAsync(title.First, title.Connector, title.Second, plate).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
            }
            _answers.Enqueue(() =>
            {
                if (worn is not null)
                    _player = _player with { Title = worn };
                else
                {
                    _wearing = before;
                    Shell.Sync.Notices.AddLocal(T("title.failed"), NoticeSeverity.Warning);
                }
                _buying = false;
            });
        });
    }
}
