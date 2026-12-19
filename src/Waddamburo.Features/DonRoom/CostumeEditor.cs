using Waddamburo.Services.Scores;

namespace Waddamburo.Features.DonRoom;

/// <summary>What an item is to the player: worn in the set being edited, theirs to wear, or not unlocked yet.</summary>
public enum CostumeItemState { Owned, Worn, Locked }

/// <summary>
/// The Don-chan room's costume editor, with no screen of its own: a row of part tabs over a grid of that part's items,
/// a cursor moved by the arrows (or the pointer), and the worn set changed by choosing an item. The last tab is the
/// colours: a row of Don-chan's three colour slots over the palette. Frontends draw it and save <see cref="Presets"/>,
/// <see cref="ActivePreset"/> and <see cref="Colors"/> when it closes <see cref="Dirty"/>.
/// </summary>
public sealed class CostumeEditor
{
    /// <summary>The parts, in tab order, as TaikOnline names them.</summary>
    public static readonly string[] Parts = ["kigurumi", "head", "body", "make", "puchi"];

    /// <summary>The kigurumi Green dresses by the player's dan rank: worn only with a cleared rank.</summary>
    public const int DanCostume = 36;

    /// <summary>The colours tab, after the parts: its items are the palette's indices.</summary>
    public static readonly int ColoursTab = Parts.Length;

    /// <summary>A picture's pose tab, after the colours: its items are setting rows (<see cref="PoseRows"/>) the frontend keeps.</summary>
    public static readonly int PoseTab = Parts.Length + 1;

    /// <summary>The pose tab's rows: motion, play, frame, face, turn, tilt, puchi across, puchi up, puchi size, puchi picture.</summary>
    public const int PoseRows = 10;

    private readonly DonRoomState _state;
    private readonly int[][] _items;
    private readonly DonPreset[] _presets;

    /// <param name="state">The player's costumes as TaikOnline has them.</param>
    /// <param name="available">The ids this install can draw, by part (the game files' models); none for a part: only 0.</param>
    /// <param name="picture">A profile picture's editor instead: nothing is locked, and a pose tab of settings.</param>
    public CostumeEditor(DonRoomState state, IReadOnlyDictionary<string, int[]> available, bool picture = false)
    {
        _state = state;
        Picture = picture;
        TabCount = Parts.Length + (Picture ? 2 : 1);
        _presets = [.. state.Presets];
        ActivePreset = Math.Clamp(state.ActivePreset, 0, Math.Max(0, _presets.Length - 1));
        Colors = state.Colors;
        // 0 first (no kigurumi, make or puchi; the plain head and body), then every id the files have: the player's own
        // first, then the locked ones, each by id.
        _items = [.. Parts.Select((part, index) => (int[])[0, .. (available.TryGetValue(part, out var ids) ? ids : []).Where(static id => id > 0).Distinct()
                .OrderBy(id => State(index, id) == CostumeItemState.Locked).ThenBy(static id => id)]),
            [.. Enumerable.Range(0, state.Palette.Count)], [.. Enumerable.Range(0, picture ? PoseRows : 0)]];
        Cursor = Math.Max(0, Array.IndexOf(_items[0], Of(Worn, 0)));
    }

    public int ActivePreset { get; private set; }

    /// <summary>A profile picture's editor: nothing locked, a pose tab.</summary>
    public bool Picture { get; }

    /// <summary>Tabs: the parts, the colours, and a picture's pose.</summary>
    public int TabCount { get; }


    /// <summary>Don-chan's colours (ids into the palette), shared by every set.</summary>
    public DonColors Colors { get; private set; }

    /// <summary>On the colours tab: the slot the palette colours (0 face, 1 body, 2 limbs).</summary>
    public int ColourSlot { get; private set; }

    /// <summary>The cursor is on the colours tab's slot row (between the tabs and the palette).</summary>
    public bool OnSlots { get; private set; }

    /// <summary>A colour slot's palette index.</summary>
    public int ColourOf(int slot) => slot switch { 0 => Colors.Face, 1 => Colors.Body, _ => Colors.Limb };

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
    public string Name(int part, int id) => part == ColoursTab ? "" : part == PoseTab ? "" :
        _state.Names.TryGetValue(Parts[part], out var names) && names.TryGetValue(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var name)
            && name.Length > 0 ? name : $"#{id}";

    public CostumeItemState State(int part, int id) =>
        part == ColoursTab ? ColourOf(ColourSlot) == id ? CostumeItemState.Worn : CostumeItemState.Owned
        : part == PoseTab ? CostumeItemState.Owned
        : Of(Worn, part) == id ? CostumeItemState.Worn
        : !Picture && id != 0 && (_state.Locked.TryGetValue(Parts[part], out var locked) && locked.Contains(id)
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
        Category = Math.Clamp(part, 0, TabCount - 1);
        OnSlots = false;
        Cursor = Math.Max(0, Array.IndexOf(_items[Category], Category == ColoursTab ? ColourOf(ColourSlot) : Category == PoseTab ? 0 : Of(Worn, Category)));
    }

    /// <summary>Wears another of the sets (the pointer, or a key): the parts and the cursor follow it.</summary>
    public bool PickPreset(int preset)
    {
        if (preset == ActivePreset || preset < 0 || preset >= _presets.Length)
            return false;
        ActivePreset = preset;
        Dirty = true;
        if (Category != ColoursTab)
            ShowPart(Category);
        return true;
    }

    /// <summary>The pointer on a colour slot.</summary>
    public void PickSlot(int slot)
    {
        ColourSlot = Math.Clamp(slot, 0, 2);
        ShowPart(ColoursTab);
        OnTabs = false;
        OnSlots = true;
    }

    /// <summary>
    /// The arrows on a grid <paramref name="columns"/> wide: on the tabs left and right change the part and down goes to
    /// the grid; on the grid up from its first row goes back to the tabs. The colours tab has its slot row between.
    /// </summary>
    public void Move(int dx, int dy, int columns)
    {
        if (OnTabs)
        {
            if (dx != 0)
                ShowPart((Category + dx + TabCount) % TabCount);
            else if (dy > 0)
                (OnTabs, OnSlots) = (false, Category == ColoursTab);
            return;
        }
        if (OnSlots)
        {
            if (dx != 0)
                PickSlot((ColourSlot + dx + 3) % 3);
            else if (dy != 0)
                (OnTabs, OnSlots) = (dy < 0, false);
            return;
        }
        var count = _items[Category].Length;
        if (dy < 0 && Cursor < columns)
        {
            (OnTabs, OnSlots) = (Category != ColoursTab, Category == ColoursTab);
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

    /// <summary>The cursor can try a part without changing the saved preset or its ownership.</summary>
    public DonPreset Preview => OnTabs || Category >= ColoursTab || _items[Category].Length == 0
        ? Worn : with(PreviewBase, Category, _items[Category][Cursor]);

    // Whole models hide separate meshes and the regular editor's face paint.
    private DonPreset PreviewBase => Category is 1 or 2 || Category == 3 && !Picture
        ? Worn with { Kigurumi = 0 } : Worn;

    private DonColors recolour(int id) => ColourSlot switch
    {
        0 => Colors with { Face = id },
        1 => Colors with { Body = id },
        _ => Colors with { Limb = id },
    };

    public DonColors PreviewColors => Category == ColoursTab && !OnTabs && !OnSlots && _items[Category].Length > 0
        ? recolour(_items[Category][Cursor]) : Colors;

    /// <summary>Select a grid cell or pose row without applying it.</summary>
    public void FocusItem(int index)
    {
        (OnTabs, OnSlots) = (false, false);
        Cursor = Math.Clamp(index, 0, Math.Max(0, _items[Category].Length - 1));
    }

    /// <summary>
    /// Confirm on the cursor (or the pointer on item <paramref name="index"/>): a tab goes down to its grid; an item is
    /// worn. False when nothing changed (a locked item, one already worn).
    /// </summary>
    public bool Choose(int? index = null)
    {
        if (index is { } picked)
            FocusItem(picked);
        else if (OnTabs || OnSlots)
        {
            (OnTabs, OnSlots) = (false, OnTabs && Category == ColoursTab);
            return false;
        }
        if (_items[Category].Length == 0)
            return false;
        var id = _items[Category][Cursor];
        if (State(Category, id) != CostumeItemState.Owned)
            return false;
        if (Category == PoseTab)
            return false; // the frontend's settings
        if (Category == ColoursTab)
            Colors = recolour(id);
        else
            _presets[ActivePreset] = with(Worn, Category, id);
        Dirty = true;
        return true;
    }
}
