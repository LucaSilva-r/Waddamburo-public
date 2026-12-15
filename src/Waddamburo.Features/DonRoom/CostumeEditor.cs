using Waddamburo.Services.Scores;

namespace Waddamburo.Features.DonRoom;

/// <summary>What an item is to the player: worn in the set being edited, theirs to wear, or not unlocked yet.</summary>
public enum CostumeItemState { Owned, Worn, Locked }

/// <summary>
/// The Don-chan room's costume editor, with no screen of its own: a row of part tabs over a grid of that part's items,
/// a cursor moved by the arrows (or the pointer), and the worn set changed by choosing an item. Frontends draw it and
/// save <see cref="Presets"/> when it closes <see cref="Dirty"/>.
/// </summary>
public sealed class CostumeEditor
{
    /// <summary>The parts, in tab order, as TaikOnline names them.</summary>
    public static readonly string[] Parts = ["kigurumi", "head", "body", "make", "puchi"];

    /// <summary>The kigurumi Green dresses by the player's dan rank: worn only with a cleared rank.</summary>
    public const int DanCostume = 36;

    private readonly DonRoomState _state;
    private readonly int[][] _items;
    private readonly DonPreset[] _presets;

    /// <param name="state">The player's costumes as TaikOnline has them.</param>
    /// <param name="available">The ids this install can draw, by part (the game files' models); none for a part: only 0.</param>
    public CostumeEditor(DonRoomState state, IReadOnlyDictionary<string, int[]> available)
    {
        _state = state;
        _presets = [.. state.Presets];
        ActivePreset = Math.Clamp(state.ActivePreset, 0, Math.Max(0, _presets.Length - 1));
        // 0 first (no kigurumi, make or puchi; the plain head and body), then every id the files have.
        _items = [.. Parts.Select(part => (int[])[0, .. (available.TryGetValue(part, out var ids) ? ids : []).Where(static id => id > 0).Distinct().Order()])];
        Cursor = Math.Max(0, Array.IndexOf(_items[0], Of(Worn, 0)));
    }

    public int ActivePreset { get; }

    public IReadOnlyList<DonPreset> Presets => _presets;

    /// <summary>The set being edited (the one worn).</summary>
    public DonPreset Worn => _presets[ActivePreset];

    /// <summary>Something was changed since the editor opened: save it on the way out.</summary>
    public bool Dirty { get; private set; }

    /// <summary>The part shown (an index into <see cref="Parts"/>).</summary>
    public int Category { get; private set; }

    /// <summary>The cursor is on the part tabs (else on the grid, at <see cref="Cursor"/>).</summary>
    public bool OnTabs { get; private set; }

    /// <summary>The item under the cursor, an index into <see cref="Items"/> of <see cref="Category"/>.</summary>
    public int Cursor { get; private set; }

    public IReadOnlyList<int> Items(int part) => _items[part];

    /// <summary>An item's name (TaikOnline's list), or its number when there is none.</summary>
    public string Name(int part, int id) =>
        _state.Names.TryGetValue(Parts[part], out var names) && names.TryGetValue(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var name)
            && name.Length > 0 ? name : $"#{id}";

    public CostumeItemState State(int part, int id) =>
        Of(Worn, part) == id ? CostumeItemState.Worn
        : id != 0 && (_state.Locked.TryGetValue(Parts[part], out var locked) && locked.Contains(id)
            || part == 0 && id == DanCostume && _state.DanCostumeLocked) ? CostumeItemState.Locked
        : CostumeItemState.Owned;

    /// <summary>A set's item for a part.</summary>
    public static int Of(DonPreset preset, int part) => part switch
    {
        0 => preset.Kigurumi,
        1 => preset.Head,
        2 => preset.Body,
        3 => preset.Make,
        _ => preset.Puchi,
    };

    private static DonPreset with(DonPreset preset, int part, int id) => part switch
    {
        0 => preset with { Kigurumi = id },
        1 => preset with { Head = id },
        2 => preset with { Body = id },
        3 => preset with { Make = id },
        _ => preset with { Puchi = id },
    };

    /// <summary>Shows a part's items, the cursor on the one worn.</summary>
    public void ShowPart(int part)
    {
        Category = Math.Clamp(part, 0, Parts.Length - 1);
        Cursor = Math.Max(0, Array.IndexOf(_items[Category], Of(Worn, Category)));
    }

    /// <summary>
    /// The arrows on a grid <paramref name="columns"/> wide: on the tabs left and right change the part and down goes to
    /// the grid; on the grid up from its first row goes back to the tabs.
    /// </summary>
    public void Move(int dx, int dy, int columns)
    {
        if (OnTabs)
        {
            if (dx != 0)
                ShowPart((Category + dx + Parts.Length) % Parts.Length);
            else if (dy > 0)
                OnTabs = false;
            return;
        }
        var count = _items[Category].Length;
        if (dy < 0 && Cursor < columns)
        {
            OnTabs = true;
            return;
        }
        Cursor = Math.Clamp(Cursor + dx + dy * columns, 0, count - 1);
    }

    /// <summary>The pointer on a part tab.</summary>
    public void PickPart(int part)
    {
        ShowPart(part);
        OnTabs = true;
    }

    /// <summary>
    /// Confirm on the cursor (or the pointer on item <paramref name="index"/>): a tab goes down to its grid; an item is
    /// worn. False when nothing changed (a locked item, one already worn).
    /// </summary>
    public bool Choose(int? index = null)
    {
        if (index is { } picked)
        {
            OnTabs = false;
            Cursor = Math.Clamp(picked, 0, _items[Category].Length - 1);
        }
        else if (OnTabs)
        {
            OnTabs = false;
            return false;
        }
        var id = _items[Category][Cursor];
        if (State(Category, id) != CostumeItemState.Owned)
            return false;
        _presets[ActivePreset] = with(Worn, Category, id);
        Dirty = true;
        return true;
    }
}
