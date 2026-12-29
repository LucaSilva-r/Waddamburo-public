using System.Text;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Home;

/// <summary>
/// A row of an <see cref="OverlayPage"/>: its label at x, its value (a {braced} part takes the value colour) at valueX.
/// An option has <paramref name="Step"/> (Enter edits it, then the arrows or rims change it, Enter sets it); a command
/// has <paramref name="Enter"/>; a row with neither is information and isn't selectable.
/// </summary>
/// <remarks><paramref name="Opens"/>: the page <paramref name="Enter"/> opens, for a menu shown all at once by
/// sections (<see cref="OverlayMenu.Flatten"/>); <paramref name="Header"/>: a section's title there.</remarks>
internal sealed record OverlayRow(string Label, float X = 480, Func<string>? Value = null, float ValueX = 690,
    Action<int>? Step = null, Func<bool>? IsDefault = null, Action? Enter = null, bool Gap = false, bool Cyan = false,
    string Hint = "", Func<RenderColor>? Colour = null, Func<OverlayPage>? Opens = null, bool Header = false, Action? Clear = null)
{
    public bool Selectable => Step is not null || Enter is not null;
}

/// <summary>
/// A page of the overlay menu. <paramref name="Defaults"/>: the "[DEFAULT IN GREEN]" header (its options' values
/// are green at their default); <paramref name="Centred"/>: a short list of choices in the middle (a pause menu);
/// <paramref name="DrumTest"/>: the drum is what the page tests, so it doesn't move or pick there (Escape leaves);
/// <paramref name="Back"/>: what Escape (or the back button) does here, else the previous page comes back;
/// <paramref name="Tag"/>: the owner's name for the page; <paramref name="Legend"/>: the controls line at the bottom (off
/// where the screen has its own there, Song Select's name boards under the online lobby); <paramref name="Fixed"/>: the
/// rows stay where they say (a menu's main list, at its left edge), else the page's block of labels and values is
/// centred, the values a few cells after the longest label (as the cabinet lays out its option pages);
/// <paramref name="Body"/>: a centred page's message as coloured lines (the boot's error screen), in place of
/// <paramref name="Message"/>; <paramref name="Footer"/>: coloured lines at the bottom, in place of the legend;
/// <paramref name="Modal"/>: alone over the darkened game (an error the player has to acknowledge).
/// <paramref name="Recenter"/>: centre the current rows again when a page's contents arrive asynchronously.
/// </summary>
internal sealed record OverlayPage(Func<string> Title, Func<OverlayRow[]> Rows, bool Defaults = false, bool Centred = false,
    bool DrumTest = false, Func<string?>? Message = null, Action? Back = null, object? Tag = null, bool Legend = true,
    bool Fixed = false, Func<(string Text, RenderColor Colour)[]>? Body = null,
    Func<(string Text, RenderColor Colour)[]>? Footer = null, bool Modal = false, bool Recenter = false);

/// <summary>
/// The menus' one look and feel, after the arcade cabinet's service menu: plain text (Kosugi Maru) over black on a
/// cabinet, over the frosted game at home. A stack of pages of options, commands and information; arrows and Enter
/// everywhere, and at home the drum too (rims move, the centre picks; editing, the left rim lowers and the right
/// raises), Escape or the back button going up a level. The selected row is red for 0.3 s, then white for 0.3 s
/// (the cabinet's 0.6 s cycle), restarting on each move so a row just reached is red.
/// </summary>
internal sealed class OverlayMenu(SdlApplication application, string fontPath) : IDisposable
{
    public static readonly RenderColor White = new(1, 1, 1, 1), Red = new(0.92f, 0.05f, 0.05f, 1),
        Green = new(0.1f, 0.92f, 0.1f, 1), Yellow = new(0.95f, 0.92f, 0.1f, 1), Cyan = new(0.05f, 0.85f, 0.9f, 1);
    // Stage units (1280x720): the cabinet's 1080p layout at two thirds, larger with the interface size (ui.scale; a
    // phone's small screen gets at least a quarter more): wrapped lines take fewer characters to stay on the screen.
    private static float Zoom => Math.Max(PlatformInfo.IsMobile ? 1.25f : 1, Scale);

    /// <summary>The interface size (Settings, or the phone's auto size) for these menus: Green's frontend too (its own
    /// movies have no "fit" ui layers, so LumenStage.UiScale grows only its overlay movies).</summary>
    public static float Scale { get; set; } = 1;
    private static float FontSize => 20 * Zoom;
    private static float Half => 10.6f * Zoom;
    private static float RowSpacing => 30 * Zoom;
    private static int Wrap => (int)(100 / Zoom);
    // Vertical layout from the font size (the 1280-stage y at 100%: title 60, defaults 90, rows from 150, hint lines
    // 26 apart over the legend at 690), so a larger interface size spreads it out instead of overlapping.
    private static float LineHeight => FontSize * 1.3f;
    private const float Title = 60, LegendY = 690;
    private static float DefaultsY => Title + FontSize * 1.5f;
    private static float FirstRow => Title + FontSize * 4.5f;
    private float _zoom = 1;
    // The cursor's cycle in ticks (measured on the cabinet: 36 frames at 60 Hz), red for the first half.
    private const int BlinkTicks = 36;

    private readonly Dictionary<int, (RenderTextureId? Texture, GlyphMasks Glyph)> _glyphs = [];
    // Window pixels per stage unit (the 1280x720 stage fitted into the window), across and down; glyphs are rasterized
    // at that size and placed on whole pixels, so text stays sharp at any window size.
    private float _scaleX = 1, _scale = 1;
    // A page stays where it was first centred: values that grow (a percentage, an NG's reason) don't move it.
    private OverlayPage? _placed;
    private float _placedShift, _placedValueX;
    private readonly Stack<(OverlayPage Page, int Selection)> _pages = new();
    private RenderTextureId? _white;
    private int _tick, _movedAt;
    // Held arrows repeat (a volume goes 0-100 by ones): after 24 ticks, every 4.
    private SdlKeyboardKey? _repeatKey;
    private int _repeatTicks;

    public bool IsOpen => _pages.Count != 0;

    /// <summary>Home: over the frosted game, with the drum and Escape; else a cabinet's black screen, arrows and Enter only.</summary>
    public bool Home { get; private set; }

    /// <summary>A move (false: a ka) or a pick (true: a don), as the home menus sound them.</summary>
    public Action<bool>? Sound { get; set; }

    /// <summary>A value is being changed.</summary>
    public bool Editing { get; private set; }

    /// <summary>The page on top, null when closed.</summary>
    public OverlayPage? Page => IsOpen ? _pages.Peek().Page : null;

    /// <summary>The selected row among the page's selectable ones.</summary>
    public int Selection
    {
        get => IsOpen ? _pages.Peek().Selection : 0;
        set
        {
            if (!IsOpen) return;
            var (page, old) = _pages.Pop();
            _pages.Push((page, value));
            if (value != old)
                _movedAt = _tick;
        }
    }

    /// <summary>Pages open (1: the first page).</summary>
    public int Depth => _pages.Count;

    /// <summary>The selected row's place among all the page's rows (-1: none can be selected).</summary>
    public int SelectedRow
    {
        get
        {
            if (Page is not { } page) return -1;
            var rows = page.Rows();
            var selectable = Enumerable.Range(0, rows.Length).Where(index => rows[index].Selectable).ToList();
            return selectable.Count == 0 ? -1 : selectable[Math.Clamp(Selection, 0, selectable.Count - 1)];
        }
    }

    /// <summary>
    /// <paramref name="root"/> all at once (a skin's sidebar layout, as osu!'s settings): each of its rows that opens a
    /// page becomes a section, its title then that page's rows (but its EXIT); the root's other rows follow. Pages its
    /// rows open further still open over it.
    /// </summary>
    public static OverlayPage Flatten(OverlayPage root) => root with
    {
        Rows = () =>
        {
            var rows = new List<OverlayRow>();
            var rest = new List<OverlayRow>();
            foreach (var row in root.Rows())
            {
                if (row.Opens is not { } opens)
                {
                    rest.Add(row);
                    continue;
                }
                var section = opens();
                rows.Add(new OverlayRow(row.Label, Gap: rows.Count > 0, Cyan: true, Header: true));
                rows.AddRange(section.Rows().Where(static inner => !string.Equals(inner.Label, ExitLabel, StringComparison.OrdinalIgnoreCase)));
            }
            rows.AddRange(rest.Select((row, index) => index == 0 ? row with { Gap = true } : row));
            return [.. rows];
        },
        Defaults = true,
        Fixed = false,
    };

    /// <summary>Opens on <paramref name="page"/> (any pages under it go).</summary>
    public void Open(OverlayPage page, bool home)
    {
        _pages.Clear();
        Home = home;
        Push(page);
    }

    public void Push(OverlayPage page)
    {
        _pages.Push((page, 0));
        (Editing, _movedAt) = (false, _tick);
    }

    /// <summary>Back to the page under this one (none: the menu closes).</summary>
    public void Pop()
    {
        if (IsOpen)
            _pages.Pop();
        (Editing, _movedAt) = (false, _tick);
    }

    public void Close() => _pages.Clear();

    /// <summary>
    /// An error the player has to see: the crash screen's look (the red "an error has occurred", then
    /// <paramref name="message"/>) over the darkened game, until OK (or Escape) takes it away.
    /// </summary>
    public void Alert(string message) => Push(new OverlayPage(static () => Strings.T("service.error.title"),
        () => [new OverlayRow(Strings.T("service.ok"), Enter: Pop)], Centred: true, Modal: true,
        Body: () => [(Strings.T("service.crash.occurred"), Red), (message, White)]));

    /// <summary>
    /// One tick: <paramref name="pulses"/> the keys that went down, <paramref name="held"/> those held; <paramref name="escape"/>
    /// goes back (out of a value, then what the page says, else to the page under it).
    /// </summary>
    public void Tick(SdlKeyboardSnapshot pulses, SdlKeyboardSnapshot held, bool escape, bool readPointer = true)
    {
        _tick++;
        if (Page is not { } page)
            return;
        if (_queuedPress is { } queued)
        {
            _queuedPress = null;
            if (ReferenceEquals(queued.Page, page))
            {
                Activate(queued.Row, queued.Step);
                return;
            }
        }
        if (readPointer && application.PointerInput && pointer(page))
            return;
        SdlKeyboardKey[] arrows = [SdlKeyboardKey.Up, SdlKeyboardKey.Down, SdlKeyboardKey.Left, SdlKeyboardKey.Right];
        if (_repeatKey is { } repeating && held.IsDown(repeating))
            _repeatTicks++;
        else
            (_repeatKey, _repeatTicks) = (arrows.FirstOrDefault(key => pulses.IsDown(key)) is var first && pulses.IsDown(first) ? first : null, 0);
        bool key(SdlKeyboardKey key) => pulses.IsDown(key) || key == _repeatKey && _repeatTicks >= 24 && (_repeatTicks - 24) % 4 == 0;
        // Home: the drum's rims (left: up, right: down) and centre (pick), except on a page that tests the drum.
        var drums = Home && !page.DrumTest;
        bool hit(params int[] pads) => drums && pads.Any(index => pulses.IsDown(SdlInputBindings.Pads[index]));
        bool leftRim = hit(0, 4), rightRim = hit(3, 7),
            centre = hit(1, 2, 5, 6) || pulses.IsDown(SdlKeyboardKey.Enter) || Home && pulses.IsDown(SdlKeyboardKey.Space);
        if (escape)
        {
            if (Editing)
                Editing = false;
            else if (page.Back is { } back)
                back();
            else
                Pop();
            return;
        }
        var rows = page.Rows();
        var selectable = Enumerable.Range(0, rows.Length).Where(index => rows[index].Selectable).ToArray();
        if (selectable.Length == 0)
            return;
        var selection = Math.Clamp(Selection, 0, selectable.Length - 1);
        var row = rows[selectable[selection]];
        if (Editing)
        {
            // The arrows first: outside a song the shell also presses a rim for each.
            var step = key(SdlKeyboardKey.Right) || pulses.IsDown(SdlKeyboardKey.Up) || pulses.IsDown(SdlKeyboardKey.WheelUp) ? 1
                : key(SdlKeyboardKey.Left) || pulses.IsDown(SdlKeyboardKey.Down) || pulses.IsDown(SdlKeyboardKey.WheelDown) ? -1
                : rightRim ? 1 : leftRim ? -1 : 0;
            if (step != 0)
            {
                Sound?.Invoke(false);
                // Every number steps 1 a tap and 10 once an arrow is held about a second; a row of choices takes
                // the sign only.
                row.Step!(_repeatTicks >= 60 ? step * 10 : step);
                _movedAt = _tick;
            }
            if (centre)
            {
                Sound?.Invoke(true);
                Editing = false;
            }
            return;
        }
        // Every section at once (Flatten): left and right jump to the previous and next section's first row.
        var jump = key(SdlKeyboardKey.Left) ? -1 : key(SdlKeyboardKey.Right) ? 1 : 0;
        if (jump != 0 && rows.Any(static row => row.Header))
        {
            var at = selectable[selection];
            var headers = Enumerable.Range(0, rows.Length).Where(index => rows[index].Header).ToArray();
            var current = headers.LastOrDefault(index => index < at, -1);
            var target = jump < 0
                ? headers.LastOrDefault(index => index < current, headers.FirstOrDefault())
                : headers.FirstOrDefault(index => index > at, -1);
            var first = target < 0 ? -1 : Array.FindIndex(selectable, index => index > target);
            if (first >= 0 && first != selection)
            {
                Sound?.Invoke(false);
                Selection = first;
                _movedAt = _tick;
            }
            return;
        }
        var move = key(SdlKeyboardKey.Up) || page.Centred && jump < 0 || leftRim || pulses.IsDown(SdlKeyboardKey.WheelUp) ? -1
            : key(SdlKeyboardKey.Down) || page.Centred && jump > 0 || rightRim || pulses.IsDown(SdlKeyboardKey.WheelDown) ? 1 : 0;
        if (move != 0)
        {
            Sound?.Invoke(false);
            Selection = (selection + move + selectable.Length) % selectable.Length;
            _movedAt = _tick;
            return;
        }
        if (!centre)
            return;
        Sound?.Invoke(true);
        _movedAt = _tick;
        if (row.Step is not null)
            Editing = true;
        else
            row.Enter!();
    }

    // Where each row was last drawn (1280-stage y, the whole width), for the pointer; a page that scrolls around the
    // selection is not selected by hovering (its rows would move under the pointer).
    // ValueX: where an option's value starts (NaN: none); a press just left of it (its ◀) steps it down.
    private readonly List<(int Row, float Top, float Bottom, float ValueX)> _rowBoxes = [];
    private int _boxesTick = -1000;
    private bool _boxesScroll;
    private int _pressedRow = -1;
    // A press held on a page that scrolls drags it: a row's height dragged moves the selection (which the window follows)
    // by one, and the release presses nothing.
    private float _rowHeight = 30, _dragY;
    private bool _down, _dragged;
    // Where the last Move was: the app repeats a still pointer's Move each tick, which must not select its row again
    // (the keys moved the selection away from it).
    private (float X, float Y) _movedTo = (float.NaN, float.NaN);

    // The pointer over the drawn page (the skin's settings movie calls PointAt and Activate itself): hovering a row
    // selects it, a click on it presses it. True when it pressed one.
    // ponytail: rows found by the 1280-stage y alone; a page Fitted narrower (a 4:3 stage) is a little off.
    private bool pointer(OverlayPage page)
    {
        if (_tick - _boxesTick > 2)
            return false;
        var events = application.PointerEvents;
        for (var each = 0; each < events.Count; each++)
        {
            var input = events[each];
            var still = input.Kind == Waddamburo.Lumen.Runtime.LumenPointerKind.Move && (input.X, input.Y) == _movedTo;
            if (input.Kind == Waddamburo.Lumen.Runtime.LumenPointerKind.Move)
                _movedTo = (input.X, input.Y);
            if (still)
                continue;
            var (row, valueX) = (-1, float.NaN);
            foreach (var (index, top, bottom, at) in _rowBoxes)
                if (input.Y >= top && input.Y < bottom)
                    (row, valueX) = (index, at);
            switch (input.Kind)
            {
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Move when _down && _boxesScroll && !Editing:
                    var steps = (int)((input.Y - _dragY) / _rowHeight);
                    if (steps == 0)
                        break;
                    var count = page.Rows().Count(static each => each.Selectable);
                    var moved = Math.Clamp(Selection - steps, 0, Math.Max(0, count - 1));
                    if (moved != Selection)
                        Sound?.Invoke(false);
                    (Selection, _dragY, _dragged) = (moved, _dragY + steps * _rowHeight, true);
                    break;
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Move when !_down && !_boxesScroll && row >= 0:
                    // A tap (a move, then its press at once): the press picks the row, no rim sound before its don.
                    PointAt(row, sound: each + 1 >= events.Count || events[each + 1].Kind != Waddamburo.Lumen.Runtime.LumenPointerKind.Down);
                    break;
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Down:
                    (_pressedRow, _down, _dragY, _dragged) = (row, true, input.Y, false);
                    break;
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Up:
                    var (pressed, dragged) = (_pressedRow, _dragged);
                    (_pressedRow, _down, _dragged) = (-1, false, false);
                    if (!dragged && row >= 0 && row == pressed && ReferenceEquals(Page, page))
                    {
                        // An option: its ◀ (the gap left of the value) steps down, anywhere else on the row up.
                        Activate(row, !float.IsNaN(valueX) && input.X < valueX && input.X >= valueX - Half * 3 ? -1 : 1);
                        return true;
                    }
                    break;
            }
        }
        return false;
    }

    // The row's place among the selectable ones (-1: not selectable).
    private static int selectableIndex(OverlayRow[] rows, int row)
    {
        if (row < 0 || row >= rows.Length || !rows[row].Selectable)
            return -1;
        var index = 0;
        for (var each = 0; each < row; each++)
            if (rows[each].Selectable)
                index++;
        return index;
    }

    /// <summary>The pointer is over a row: it is selected (with the rim's sound), unless a row is being edited.</summary>
    public void PointAt(int row, bool sound = true)
    {
        if (Page is not { } page || Editing)
            return;
        var index = selectableIndex(page.Rows(), row);
        if (index < 0 || index == Selection)
            return;
        if (sound)
            Sound?.Invoke(false);
        Selection = index;
    }

    private (OverlayPage Page, int Row, int Step)? _queuedPress;

    /// <summary><see cref="Activate"/> at the menu's next <see cref="Tick"/> (its owner reads what the row did there).</summary>
    public void QueuePress(int row, int step = 1)
    {
        if (Page is { } page)
            _queuedPress = (page, row, step);
    }

    /// <summary>
    /// A click or tap on a row: it is selected and pressed; an option steps by <paramref name="step"/> (0: only selected).
    /// </summary>
    public void Activate(int row, int step = 1)
    {
        if (Page is not { } page)
            return;
        var index = selectableIndex(page.Rows(), row);
        if (index < 0)
            return;
        var target = page.Rows()[row];
        // An arrow clicked on the option being edited keeps it in editing.
        Editing = Editing && index == Selection && target.Step is not null && step != 0;
        if (target.Step is not null && step == 0)
        {
            if (index != Selection)
                Sound?.Invoke(false);
            Selection = index;
            return;
        }
        Selection = index;
        Sound?.Invoke(true);
        _movedAt = _tick;
        if (target.Step is not null)
            target.Step(step);
        else
            target.Enter?.Invoke();
    }

    public RenderFrame Frame() => new(RenderColor.Black, Quads(), 1280d / 720d);

    /// <summary>The page drawn (home: over the game, which the renderer frosts, or a dark veil where it can't).</summary>
    public List<RenderQuad> Quads()
    {
        var quads = new List<RenderQuad>();
        if (Page is not { } page)
            return quads;
        var (pixelWidth, pixelHeight) = application.GetPixelSize();
        var viewport = RenderViewport.AspectFit((uint)Math.Max(pixelWidth, 1), (uint)Math.Max(pixelHeight, 1), 1280d / 720d);
        if (viewport.Height / 720f != _scale || Zoom != _zoom)
            releaseGlyphs(); // the window was resized or the interface size changed: rasterize again at the new size
        _zoom = Zoom;
        (_scaleX, _scale) = (viewport.Width / 1280f, viewport.Height / 720f);
        // Home: the game behind is frosted and darkened a little (an error alone over it, darker, for its message to
        // read); where the renderer can't frost it, a dark veil.
        if (Home || page.Modal)
        {
            _white ??= application.UploadRgba8(1, 1, [255, 255, 255, 255]);
            var dark = !application.BlursBackdrop ? 0.92f : page.Modal ? 0.8f : 0.4f;
            quads.Add(RenderQuad.FromRectangles(_white.Value, new(0, 0, 1, 1), RenderRectangle.Full,
                new RenderColor(0, 0, 0, dark), RenderColor.Transparent));
        }
        var red = (_tick - _movedAt) % BlinkTicks < BlinkTicks / 2;
        _rowBoxes.Clear();
        (_boxesTick, _boxesScroll) = (_tick, false);
        var rows = page.Rows();
        var selectable = Enumerable.Range(0, rows.Length).Where(index => rows[index].Selectable).ToList();
        var selected = selectable.Count == 0 ? -1 : selectable[Math.Clamp(Selection, 0, selectable.Count - 1)];
        if (page.Centred)
        {
            // The message's lines (each wrapped), the title above them, then a window of the choices around the
            // selection (a long list, the public rooms, scrolls with arrows at its ends).
            var lines = page.Body?.Invoke() is { } body
                ? body.SelectMany(line => wrapped(upper(line.Text), Wrap).Select(part => (Text: part, line.Colour))).Take(11).ToList()
                : page.Message?.Invoke() is { } message
                    ? message.Split('\n').SelectMany(line => wrapped(upper(line), Wrap)).Take(5).Select(static part => (Text: part, Colour: White)).ToList()
                    : [];
            var titleY = lines.Count > 2 ? 120 : 200f;
            centred(quads, upper(page.Title()), titleY, White);
            var lineGap = FontSize * 1.4f;
            for (var line = 0; line < lines.Count; line++)
                centred(quads, lines[line].Text, titleY + FontSize * 2.5f + line * lineGap, lines[line].Colour);
            var top = lines.Count == 0 ? 290f : titleY + FontSize * 2.5f + lines.Count * lineGap + FontSize * 2;
            var Gap = FontSize * 2;
            _rowHeight = Gap;
            var visible = Math.Max(1, (int)((LegendY - FontSize * 4.5f - top) / Gap) + 1);
            var first = Math.Clamp(selected - visible / 2, 0, Math.Max(0, rows.Length - visible));
            for (var index = first; index < Math.Min(rows.Length, first + visible); index++)
            {
                centred(quads, upper(rows[index].Label), top + (index - first) * Gap, index == selected && red ? Red : White);
                _rowBoxes.Add((index, top + (index - first) * Gap - Gap * 0.7f, top + (index - first) * Gap + Gap * 0.3f, float.NaN));
            }
            _boxesScroll = rows.Length > visible;
            if (first > 0)
                centred(quads, "▲", top - Gap * 0.6f, White);
            if (first + visible < rows.Length)
                centred(quads, "▼", top + visible * Gap - Gap * 0.4f, White);
        }
        else
        {
            centred(quads, upper(page.Title()), Title, White);
            if (page.Defaults)
            {
                var defaults = upper(Strings.T("service.default_in_green"));
                var x = 640 - (width(defaults) + Half * 2) / 2;
                text(quads, "]", text(quads, defaults, text(quads, "[", x, DefaultsY, White), DefaultsY, Green), DefaultsY, White);
            }
            // A long page (the main menu) closes its rows up to stay above the hint lines and the footer.
            var slots = rows.Length + rows.Skip(1).Count(static row => row.Gap);
            // The hint's two lines sit over the legend; the rows end a ▼ and a little above them.
            var hintY = LegendY - LineHeight * 2.85f;
            var bottom = rows.Any(static row => row.Hint.Length > 0) ? hintY - FontSize * 2.8f : LegendY - FontSize * 4;
            var spacing = Math.Min(RowSpacing, (bottom - FirstRow) / (float)Math.Max(1, slots - 1));
            // Past what the text can close up to (sooner with a phone's larger text), the page scrolls instead, a window
            // of rows around the selection with arrows at its ends (#49).
            var scroll = 0f;
            var scrolling = spacing < FontSize * 1.2f;
            _boxesScroll = scrolling;
            if (scrolling)
                _rowHeight = FontSize * 1.2f;
            if (scrolling)
            {
                spacing = FontSize * 1.2f;
                float at = 0, selectedAt = 0;
                for (var index = 0; index < rows.Length; index++)
                {
                    if (rows[index].Gap && index > 0)
                        at += spacing;
                    if (index == selected)
                        selectedAt = at;
                    at += spacing;
                }
                var window = bottom - FirstRow;
                scroll = Math.Clamp(selectedAt - window / 2, 0, Math.Max(0, at - spacing - window));
                if (scroll > 0)
                    centred(quads, "▲", FirstRow - spacing * 0.8f, White);
                if (scroll < at - spacing - window)
                    centred(quads, "▼", bottom + spacing * 0.9f, White);
            }
            var values = rows.Select(static row => row.Value?.Invoke()).ToArray();
            var (shift, valueX, blockWidth) = page.Fixed ? (0f, (float?)null, float.MaxValue) : block(rows, values);
            if (!page.Fixed && !page.Recenter)
            {
                if (!ReferenceEquals(page, _placed))
                    (_placed, _placedShift, _placedValueX) = (page, shift, float.MinValue);
                // The value column only moves right, when a longer label arrives (a row added later), never the labels.
                if (valueX is { } x)
                    _placedValueX = Math.Max(_placedValueX, x - shift);
                (shift, valueX) = (_placedShift, valueX is null ? null : _placedValueX + _placedShift);
            }
            // A phone's keyboard: the page moves up until the selected row (the field typed in) is clear of it.
            var lifted = false;
            if (PlatformInfo.KeyboardTop is { } keyboard && selected >= 0)
            {
                var place = selected + rows.Take(selected + 1).Skip(1).Count(static row => row.Gap);
                var lift = LiftOver(keyboard * 720, FirstRow - scroll + place * spacing, FirstRow, LineHeight);
                (scroll, lifted) = (scroll + lift, lift > 0);
            }
            var y = FirstRow - scroll;
            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                if (row.Gap && index > 0)
                    y += spacing;
                if ((scrolling || lifted) && (y < FirstRow - 1 || y > bottom + 1))
                {
                    y += spacing;
                    continue;
                }
                var valueAt = float.NaN;
                // EXIT rows are red (blinking white when selected); cyan rows are information or, as GENERAL, the language.
                // ponytail: EXIT known by its label; a row flag if a page names its way out otherwise.
                var exit = string.Equals(row.Label, ExitLabel, StringComparison.OrdinalIgnoreCase);
                var colour = index == selected && (Editing || red) ? (exit ? White : Red) : exit ? Red : row.Cyan ? Cyan : White;
                // A line wider than the block (the sound test's note) is centred on its own.
                if (values[index] is null && !row.Selectable && width(upper(row.Label)) > blockWidth)
                    centred(quads, upper(row.Label), y, colour);
                else
                    text(quads, upper(row.Label), row.X + shift, y, colour);
                if (values[index] is { } value)
                {
                    var accent = row.Colour?.Invoke() ?? (row.Cyan ? Cyan : row.IsDefault is null ? Green : row.IsDefault() ? Green : Yellow);
                    if (index == selected && Editing && !red)
                        accent = Red;
                    var x = valueX ?? row.ValueX;
                    // With a pointer, an option shows ◀ ▶ to press (the keys and drum change it without them).
                    var arrows = application.PointerInput && row.Step is not null;
                    if (arrows)
                    {
                        valueAt = x;
                        text(quads, "◀", x - Half * 2, y, accent);
                    }
                    // A plain information value (a count) is white; a setting's, a row's own colour (a folder left out) or a
                    // {braced} part takes the colour.
                    foreach (var (part, coloured) in segments(upper(value), whole: row.IsDefault is not null || row.Colour is not null))
                        x = text(quads, part, x, y, coloured ? accent : row.Cyan ? Cyan : White);
                    if (arrows)
                        text(quads, "▶", x + Half, y, accent);
                }
                _rowBoxes.Add((index, y - spacing * 0.75f, y + spacing * 0.25f, valueAt));
                y += spacing;
            }
            // The selected row's hint, in up to two lines.
            if (selected >= 0 && rows[selected].Hint is { Length: > 0 } hint)
            {
                var lines = wrapped(upper(hint), Wrap);
                for (var line = 0; line < Math.Min(2, lines.Count); line++)
                    centred(quads, lines[line], hintY + line * LineHeight, White);
            }
        }
        if (page.Footer?.Invoke() is { } footerLines)
            for (var line = 0; line < footerLines.Length; line++)
                centred(quads, footerLines[line].Text, LegendY - (footerLines.Length - 1 - line) * LineHeight * 1.15f, footerLines[line].Colour);
        else if (page.Legend)
            centred(quads, footer(page), LegendY, White); // under the hint's two lines
        return quads;
    }

    /// <summary>How far up a row at <paramref name="row"/> goes to be a line clear of a keyboard from <paramref name="keyboard"/>
    /// down; never past where the rows begin.</summary>
    internal static float LiftOver(float keyboard, float row, float first, float line) =>
        Math.Clamp(row + line - keyboard, 0, Math.Max(0, row - first));

    // The block of a page's rows: the value column three cells after the longest label of a row with a value, and the
    // shift that centres labels and values together (the rows keep their indents from one another).
    private static (float Shift, float? ValueX, float Width) block(OverlayRow[] rows, string?[] values)
    {
        var left = rows.Min(static row => row.X);
        var valued = Enumerable.Range(0, rows.Length).Where(index => values[index] is not null).ToArray();
        float? valueX = valued.Length == 0 ? null : valued.Max(index => rows[index].X + width(upper(rows[index].Label))) + Half * 3;
        var right = rows.Where(static row => row.Selectable).Select(static row => row.X + width(upper(row.Label))).DefaultIfEmpty(left)
            .Concat(valued.Select(index => valueX!.Value + width(upper(values[index]!).Replace("{", "").Replace("}", ""))))
            .Concat(valued.Select(index => rows[index].X + width(upper(rows[index].Label)))).Max();
        var shift = 640 - (left + right) / 2;
        return (shift, valueX + shift, right - left);
    }

    private static string ExitLabel => upper(Strings.T("service.exit"));

    private string footer(OverlayPage page) => upper(Strings.T(!Home
        ? Editing ? "service.legend.cabinet_editing" : "service.legend.cabinet"
        : page.DrumTest ? "service.legend.drum_test"
        : Editing ? "service.legend.home_editing"
        : "service.legend.home"));

    public static string upper(string text) => text.ToUpperInvariant();

    // Lines of at most `cells` half-width cells, broken at the last space (anywhere in Japanese, which has none).
    private static List<string> wrapped(string text, int cells)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var rune in text.EnumerateRunes())
        {
            if (width(line + rune) > cells * Half)
            {
                var space = line.LastIndexOf(' ');
                (var done, line) = space > 0 ? (line[..space], line[(space + 1)..]) : (line, "");
                lines.Add(done);
            }
            line += rune.ToString();
        }
        lines.Add(line);
        return lines;
    }

    // "1 COIN AS {1} CREDIT(S)": the braced part takes the value colour; a value without braces is coloured whole
    // (when it is a setting's).
    private static IEnumerable<(string Text, bool Coloured)> segments(string value, bool whole)
    {
        if (!value.Contains('{'))
        {
            yield return (value, whole);
            yield break;
        }
        var parts = value.Split('{', '}');
        for (var index = 0; index < parts.Length; index++)
            if (parts[index].Length != 0)
                yield return (parts[index], index % 2 == 1);
    }

    private void centred(List<RenderQuad> quads, string value, float baseline, RenderColor colour) =>
        text(quads, value, 640 - width(value) / 2, baseline, colour);

    private static float width(string value) => value.EnumerateRunes().Sum(static rune => wide(rune) ? Half * 2 : Half);

    // Full-width characters (kana, kanji, full-width forms) take two cells.
    private static bool wide(Rune rune) => rune.Value >= 0x1100 && rune.Value is not (>= 0xFF61 and <= 0xFFDC);

    // A fixed-pitch line from its baseline, each glyph centred in its cell (the cabinet's font is monospaced); returns
    // where the line ends.
    private float text(List<RenderQuad> quads, string value, float x, float baseline, RenderColor colour)
    {
        foreach (var rune in value.EnumerateRunes())
        {
            var cell = wide(rune) ? Half * 2 : Half;
            if (!Rune.IsWhiteSpace(rune) && glyph(rune.Value) is ({ } texture, var masks))
            {
                // Nearest sampling keeps each glyph texel aligned with one whole window pixel.
                var left = MathF.Round((x + (cell - masks.Advance / _scale) / 2) * _scaleX) + masks.Left;
                var top = MathF.Round(baseline * _scale) - masks.Top;
                quads.Add(RenderQuad.FromRectangles(texture,
                    new(left / _scaleX / 1280, top / _scale / 720, masks.Width / _scaleX / 1280, masks.Height / _scale / 720),
                    RenderRectangle.Full, colour, RenderColor.Transparent) with { Sampling = RenderSampling.Nearest });
            }
            x += cell;
        }
        return x;
    }

    // Each character rasterized once per window size: white with its coverage as alpha (straight, as the quad shader takes it),
    // tinted when drawn.
    private (RenderTextureId? Texture, GlyphMasks Glyph) glyph(int scalar)
    {
        if (_glyphs.TryGetValue(scalar, out var cached))
            return cached;
        var masks = NativeVerticalTextRasterizer.RenderGlyph(fontPath, scalar, FontSize * _scale, 0);
        RenderTextureId? texture = null;
        if (masks.Width > 0 && masks.Height > 0)
        {
            var pixels = new byte[masks.Fill.Length * 4];
            for (var index = 0; index < masks.Fill.Length; index++)
                (pixels[index * 4], pixels[index * 4 + 1], pixels[index * 4 + 2], pixels[index * 4 + 3]) = (255, 255, 255, masks.Fill[index]);
            // Atlased: a string of separate glyph textures drew one call per character.
            texture = application.UploadRgba8((uint)masks.Width, (uint)masks.Height, pixels, atlas: true);
        }
        return _glyphs[scalar] = (texture, masks);
    }

    private void releaseGlyphs()
    {
        foreach (var (texture, _) in _glyphs.Values)
            if (texture is { } id)
                application.ReleaseTexture(id);
        _glyphs.Clear();
    }

    public void Dispose()
    {
        releaseGlyphs();
        if (_white is { } white)
            application.ReleaseTexture(white);
    }
}
