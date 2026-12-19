namespace Waddamburo.Features.DonRoom;

/// <summary>
/// A good in one of TaikOnline's shops: <paramref name="Kind"/> says what it is to the frontend (its picture), with
/// <paramref name="Id"/>; <paramref name="Price"/> in the shop's currency; <paramref name="Note"/> a line under the
/// name (an edition, the song that gives it). Not <paramref name="ForSale"/>: shown only (a reward for playing).
/// <paramref name="Song"/>: a song good's musicid (its preview plays).
/// </summary>
public sealed record ShopGood(string Kind, int Id, string Name, int Price, bool Owned, string Note = "", bool ForSale = true, string? Song = null);

/// <summary>A shop's tab: a label over its goods.</summary>
public sealed record ShopTab(string Label, IReadOnlyList<ShopGood> Goods);

/// <summary>
/// A shop with no screen of its own (Katsu Medals, an event's tickets): a row of tabs over a grid of goods, the cursor
/// moved by the arrows or the pointer, a purchase asked before it is made. Goods not yet owned come first. Frontends
/// draw it, buy what <see cref="Confirm"/> hands them and call <see cref="Bought"/> when the server says so.
/// </summary>
public sealed class ShopBrowser
{
    private readonly ShopTab[] _tabs;

    public ShopBrowser(IEnumerable<ShopTab> tabs, int wallet)
    {
        _tabs = [.. tabs.Select(static tab => tab with { Goods = order(tab.Goods) })];
        Wallet = wallet;
    }

    public IReadOnlyList<ShopTab> Tabs => _tabs;

    /// <summary>The currency the player has.</summary>
    public int Wallet { get; private set; }

    public int Category { get; private set; }

    public int Cursor { get; private set; }

    public bool OnTabs { get; private set; }

    /// <summary>A purchase being asked: the good, and which answer is picked (0 buy, 1 not).</summary>
    public (ShopGood Good, int Answer)? Asking { get; private set; }

    public IReadOnlyList<ShopGood> Goods => _tabs.Length == 0 ? [] : _tabs[Category].Goods;

    /// <summary>The good under the cursor (null on an empty tab).</summary>
    public ShopGood? Current => Cursor < Goods.Count ? Goods[Cursor] : null;

    public bool Affordable(ShopGood good) => good.ForSale && !good.Owned && good.Price <= Wallet;

    public void ShowTab(int tab)
    {
        if (_tabs.Length == 0 || tab == Category)
            return;
        (Category, Cursor) = (Math.Clamp(tab, 0, _tabs.Length - 1), 0);
    }

    /// <summary>The pointer on a tab.</summary>
    public void PickTab(int tab)
    {
        ShowTab(tab);
        OnTabs = true;
    }

    public void Move(int dx, int dy, int columns)
    {
        if (Asking is { } asking)
        {
            if (dx != 0)
                Asking = asking with { Answer = 1 - asking.Answer };
            return;
        }
        if (OnTabs)
        {
            if (dx != 0 && _tabs.Length > 0)
                ShowTab((Category + dx + _tabs.Length) % _tabs.Length);
            else if (dy > 0 && Goods.Count > 0)
                OnTabs = false;
            return;
        }
        if (dy < 0 && Cursor < columns)
        {
            OnTabs = true;
            return;
        }
        Cursor = Math.Clamp(Cursor + dx + dy * columns, 0, Math.Max(0, Goods.Count - 1));
    }

    /// <summary>
    /// Confirm on the cursor (or the pointer on good <paramref name="index"/>): a tab goes down to its goods, a good for
    /// sale asks to buy it. False when nothing happens (owned, not for sale, too dear).
    /// </summary>
    public bool Choose(int? index = null)
    {
        if (Asking is not null)
            return false;
        if (index is { } picked)
            (OnTabs, Cursor) = (false, Math.Clamp(picked, 0, Math.Max(0, Goods.Count - 1)));
        else if (OnTabs)
        {
            OnTabs = Goods.Count == 0;
            return !OnTabs;
        }
        if (Current is not { } good || !Affordable(good))
            return false;
        Asking = (good, 0);
        return true;
    }

    /// <summary>The question's answer (null: the one picked): the good to buy when it is yes; the question closes.</summary>
    public ShopGood? Confirm(int? answer = null)
    {
        if (Asking is not { } asking)
            return null;
        Asking = null;
        return (answer ?? asking.Answer) == 0 ? asking.Good : null;
    }

    /// <summary>A first tap focuses a good or answer. Repeat the tap to act.</summary>
    public void FocusGood(int index)
    {
        if (Asking is null && index >= 0 && index < Goods.Count)
            (OnTabs, Cursor) = (false, index);
    }

    public void FocusAnswer(int answer)
    {
        if (Asking is { } asking && answer is 0 or 1)
            Asking = (asking.Good, answer);
    }

    public void Cancel() => Asking = null;

    /// <summary>The server sold it: owned now, the wallet as the server has it.</summary>
    public void Bought(ShopGood good, int wallet)
    {
        Wallet = wallet;
        for (var tab = 0; tab < _tabs.Length; tab++)
            if (_tabs[tab].Goods is var goods && goods.Any(item => item == good))
                _tabs[tab] = _tabs[tab] with { Goods = [.. goods.Select(item => item == good ? item with { Owned = true } : item)] };
    }

    /// <summary>A tab's goods replaced (the title parts after a pull); the cursor stays where it can.</summary>
    public void SetGoods(int tab, IReadOnlyList<ShopGood> goods)
    {
        _tabs[tab] = _tabs[tab] with { Goods = order(goods) };
        if (tab == Category)
            Cursor = Math.Min(Cursor, Math.Max(0, goods.Count - 1));
    }

    /// <summary>The wallet as the server says (a purchase refused, another game spent).</summary>
    public void SetWallet(int wallet) => Wallet = wallet;

    private static ShopGood[] order(IEnumerable<ShopGood> goods) => [.. goods.OrderBy(static good => good.Owned)];
}
