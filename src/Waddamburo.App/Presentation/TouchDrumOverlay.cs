using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Presentation;

/// <summary>
/// Draws <see cref="TouchDrum"/>: the drum face's top half at the bottom of the stage (each half flashing red on
/// don, a blue ring around it on ka), the menus' buttons, and the back and search buttons in the top corners.
/// </summary>
internal static class TouchDrumOverlay
{
    private static readonly bool[] Outlines = [true, false]; // the outline first, then the fill

    private const float StageWidth = 1280, StageHeight = 720;
    private static readonly (byte, byte, byte) Face = (250, 250, 250), Outline = (40, 40, 40), Don = (255, 70, 40), Ka = (60, 190, 255);
    private const double FlashSeconds = 0.15;

    // As phone taiko games draw it: one white drum face (don); everything around it is ka, which flashes a ring on its side.
    public static IEnumerable<RenderQuad> Quads(OverlayPainter painter, ulong[] hits, ulong now)
    {
        if (TouchDrum.Split)
        {
            foreach (var quad in splitQuads(painter, hits, now, editing: false))
                yield return quad;
            yield break;
        }
        var centreX = TouchDrum.CenterX * StageWidth;
        var centreY = TouchDrum.FaceY * StageHeight;
        var face = TouchDrum.FaceRadius * StageHeight;
        var ring = face + 14;
        foreach (var right in (bool[])[false, true])
        {
            var (ka, don) = right ? (3, 2) : (0, 1);
            if (flash(hits[ka], now) is > 0 and var kaFlash)
                yield return tilted(quarter(painter, "flash-ka", right, centreX, centreY, ring, Ka, null, .8f * kaFlash), centreY);
            yield return tilted(quarter(painter, "face", right, centreX, centreY, face, Face, Outline, TouchDrum.Opacity), centreY);
            if (flash(hits[don], now) is > 0 and var donFlash)
                yield return tilted(quarter(painter, "flash-don", right, centreX, centreY, face, Don, Outline, .6f * donFlash), centreY);
        }
    }

    // The tilt: a quarter disc flattened towards its centre's height (the drum seen at an angle), as TouchDrum.Hit reads it.
    // Quads are in stage fractions; centreY in stage pixels.
    private static RenderQuad tilted(RenderQuad quad, float centreY)
    {
        var squash = TouchDrum.Squash;
        if (squash >= 1)
            return quad;
        var centre = centreY / StageHeight;
        float y(float at) => centre - (centre - at) * squash;
        return quad with
        {
            TopLeft = quad.TopLeft with { Y = y(quad.TopLeft.Y) }, TopRight = quad.TopRight with { Y = y(quad.TopRight.Y) },
            BottomRight = quad.BottomRight with { Y = y(quad.BottomRight.Y) }, BottomLeft = quad.BottomLeft with { Y = y(quad.BottomLeft.Y) },
        };
    }

    // The buttons in the Taiko look (Green's art): a black outline, a white inner rim, a gradient fill; a press
    // sinks the button and brightens it. Icons are white lines outlined in black, drawn in a 40-unit box.
    private static readonly (byte, byte, byte) Ink = (26, 26, 26), White = (255, 255, 255), Red = (239, 61, 43),
        Blue = (76, 182, 198), Yellow = (255, 210, 26), Pink = (255, 111, 165), Purple = (164, 111, 214), Cap = (43, 43, 43);
    private const float Drop = 5, Rim = 4;

    private static (byte, byte, byte) lighter((byte R, byte G, byte B) colour, float by) =>
        ((byte)(colour.R + (255 - colour.R) * by), (byte)(colour.G + (255 - colour.G) * by), (byte)(colour.B + (255 - colour.B) * by));

    // A round button size wide at (x, y); icon draws in the 40-unit box through `at` (a point there to canvas units).
    private static RenderQuad round(OverlayPainter painter, string kind, float x, float y, float size, (byte, byte, byte) fill,
        float pressed, Action<VectorCanvas, Func<float, float, (float X, float Y)>, float> icon)
    {
        var step = MathF.Round(pressed * 4) / 4; // a few drawings per button, not one per frame of the press
        return painter.Canvas(("touch-round", kind, size, step), x, y, size + Drop, size + Drop, canvas =>
        {
            // A soft shadow down and right, as under Green's screen titles (a press brightens the button and nudges it down).
            float sink = step * 2, unit = size / 78f;
            canvas.RoundedRect(2, 3, size, size, size / 2, Ink, 0, alpha: .56f, blur: 4);
            // As Green's own round buttons (the gasha and shop discs): a thin black edge, a white ring, and a fill from
            // near white at the top down to the full colour.
            var face = lighter(fill, .2f * step);
            canvas.RoundedRect(0, sink, size, size, size / 2, face, 3 * unit, Ink, lighter(face, .8f));
            canvas.Ring(3 * unit, sink + 3 * unit, size - 6 * unit, size - 6 * unit, (size - 6 * unit) / 2, Rim * unit, White);
            icon(canvas, (px, py) => (size / 2 + (px - 20) * unit, sink + size / 2 + (py - 20) * unit), unit);
        });
    }

    // An icon line: black under, white over.
    private static void line(VectorCanvas canvas, Func<float, float, (float X, float Y)> at, float unit, params (float X, float Y)[] points)
    {
        var mapped = points.Select(point => at(point.X, point.Y)).ToArray();
        canvas.Stroke(mapped, 10 * unit, Ink);
        canvas.Stroke(mapped, 4.5f * unit, White);
    }

    // A filled icon part (a disc or rounded box in the 40-unit box): black grown by `edge`, or white.
    private static void blob(VectorCanvas canvas, Func<float, float, (float X, float Y)> at, float unit, float x, float y, float w, float h,
        float radius, bool outline)
    {
        var edge = outline ? 3 : 0;
        var (left, top) = at(x - edge, y - edge);
        canvas.RoundedRect(left, top, (w + 2 * edge) * unit, (h + 2 * edge) * unit, (radius + edge) * unit, outline ? Ink : White, 0);
    }

    // The corner buttons' size: their touch square less a margin.
    private static float cornerSize => TouchDrum.BackSize * StageHeight - 14;

    /// <summary>The scene's own touch buttons (<see cref="TouchKey"/>): dark keycaps; "&lt;", "&gt;", "^" and "v" are
    /// drawn as arrows, the labels named here (<see cref="ScoresKey"/>, <see cref="CoinKey"/>...) as round buttons, any other label as text.</summary>
    public static IEnumerable<RenderQuad> KeyQuads(OverlayPainter painter, IReadOnlyList<TouchKey> keys, ulong[] hits, ulong now)
    {
        for (var index = 0; index < Math.Min(keys.Count, TouchDrum.MaxKeys); index++)
        {
            var key = keys[index];
            if (key.Label is ScoresKey or ScoresKeyOff or SettingsKey or CoinKey or Card1Key or Card2Key)
            {
                // The corner row keeps 4 px from a key: 3 here make the buttons' 7.
                var (left, pressed) = (key.X * StageWidth + 3, flash(hits[TouchDrum.KeyBase + index], now));
                yield return key.Label switch
                {
                    SettingsKey => backQuad(painter, left, pressed),
                    CoinKey => coinQuad(painter, left, key.Y * StageHeight + 6, pressed),
                    Card1Key or Card2Key => cardQuad(painter, key.Label, left, key.Y * StageHeight + 6, pressed),
                    _ => ScoresQuad(painter, key.Label == ScoresKey, left, 6, pressed),
                };
                continue;
            }
            float w = key.Width * StageWidth, h = key.Height * StageHeight - Drop;
            var step = MathF.Round(flash(hits[TouchDrum.KeyBase + index], now) * 4) / 4;
            yield return painter.Canvas(("touch-key", key.Label, w, h, step), key.X * StageWidth, key.Y * StageHeight, w, h + Drop, canvas =>
            {
                var sink = step * (Drop - 1);
                canvas.RoundedRect(0, Drop, w, h, 16, Ink, 0);
                canvas.RoundedRect(0, sink, w, h, 16, lighter(Cap, .25f * step), 5, Ink);
                canvas.Ring(5, sink + 5, w - 10, h - 10, 11, 3, White);
                float cx = w / 2, cy = sink + h / 2, a = Math.Min(w, h) * .24f;
                switch (key.Label)
                {
                    case "<": canvas.Triangle((cx - a, cy), (cx + a * .8f, cy - a), (cx + a * .8f, cy + a), White); break;
                    case ">": canvas.Triangle((cx + a, cy), (cx - a * .8f, cy - a), (cx - a * .8f, cy + a), White); break;
                    case "^": canvas.Triangle((cx, cy - a), (cx - a, cy + a * .8f), (cx + a, cy + a * .8f), White); break;
                    case "v": canvas.Triangle((cx, cy + a), (cx - a, cy - a * .8f), (cx + a, cy - a * .8f), White); break;
                    default: canvas.Text(key.Label, cx, cy, w * .8f, h * .42f); break;
                }
            });
        }
    }

    /// <summary>The screen keyboard's show/hide button (<see cref="TouchDrum.KeyboardButton"/>): a violet button with keys.</summary>
    public static RenderQuad KeyboardQuad(OverlayPainter painter, ulong[] hits, ulong now)
    {
        var (x, y, width, height) = TouchDrum.KeyboardButton;
        var size = Math.Min(width * StageWidth, height * StageHeight) - 14;
        return round(painter, "keyboard", x * StageWidth + (width * StageWidth - size) / 2, y * StageHeight + 4, size, Purple,
            flash(hits[TouchDrum.Keyboard], now), (canvas, at, unit) =>
            {
                foreach (var outline in Outlines)
                {
                    for (var row = 0; row < 2; row++)
                        for (var column = 0; column < 4; column++)
                            blob(canvas, at, unit, 9 + column * 6.2f, 12 + row * 6.2f, 3.6f, 3.6f, 1, outline);
                    blob(canvas, at, unit, 12, 25, 16, 3.6f, 1.5f, outline);
                }
            });
    }

    /// <summary>Song select's search button (Tab): a yellow button with a magnifier, in the top-right corner.</summary>
    public static RenderQuad SearchQuad(OverlayPainter painter, ulong[] hits, ulong now, float? x = null) =>
        round(painter, "search", x ?? StageWidth - 8 - cornerSize, 6, cornerSize, Yellow, flash(hits[TouchDrum.Search], now), (canvas, at, unit) =>
        {
            var (x, y) = at(17 - 14, 17 - 14);
            canvas.Ring(x, y, 28 * unit, 28 * unit, 14 * unit, 10 * unit, Ink);
            canvas.Stroke([at(24, 24), at(31, 31)], 11 * unit, Ink);
            (x, y) = at(17 - 11.25f, 17 - 11.25f);
            canvas.Ring(x, y, 22.5f * unit, 22.5f * unit, 11.25f * unit, 4.5f * unit, White);
            canvas.Stroke([at(24, 24), at(31, 31)], 5 * unit, White);
        });

    private static readonly (byte, byte, byte) Disabled = (144, 144, 144), Mint = (70, 199, 144);

    /// <summary>A <see cref="TouchKey"/>'s label: the scores button, and greyed while the cursor is on no song.</summary>
    public const string ScoresKey = "scores", ScoresKeyOff = "scores-off";

    /// <summary>A <see cref="TouchKey"/>'s label: the attract's settings button, which looks like the back button (Escape).</summary>
    public const string SettingsKey = "settings";

    /// <summary>A <see cref="TouchKey"/>'s label: a phone's coin and card buttons in arcade mode (a card shows its label).</summary>
    public const string CoinKey = "coin", Card1Key = "1P", Card2Key = "2P";

    // A yen coin.
    private static RenderQuad coinQuad(OverlayPainter painter, float x, float y, float pressed) =>
        round(painter, CoinKey, x, y, cornerSize, Yellow, pressed, (canvas, at, unit) =>
        {
            foreach (var outline in Outlines)
                blob(canvas, at, unit, 3, 3, 34, 34, 17, outline);
            void mark(params (float X, float Y)[] points) => canvas.Stroke([.. points.Select(point => at(point.X, point.Y))], 3.6f * unit, Ink);
            mark((12.5f, 9.5f), (20, 19), (27.5f, 9.5f));
            mark((20, 19), (20, 31));
            mark((13.5f, 20.5f), (26.5f, 20.5f));
            mark((13.5f, 26), (26.5f, 26));
        });

    // The player's side in its colour: 1P red, 2P blue.
    private static RenderQuad cardQuad(OverlayPainter painter, string label, float x, float y, float pressed) =>
        round(painter, label, x, y, cornerSize, label == Card1Key ? Red : Blue, pressed, (canvas, at, unit) =>
        {
            var (cx, cy) = at(20, 20);
            canvas.Text(label, cx, cy, 50 * unit, 34 * unit);
        });

    /// <summary>Song select's scores button: a violet button with bars.</summary>
    public static RenderQuad ScoresQuad(OverlayPainter painter, bool enabled, float x = 0, float y = 0, float pressed = 0) =>
        round(painter, enabled ? ScoresKey : ScoresKeyOff, x, y, cornerSize, enabled ? Purple : Disabled, pressed,
            (canvas, at, unit) =>
            {
                foreach (var outline in Outlines)
                {
                    blob(canvas, at, unit, 3, 15, 10, 19, 2, outline);
                    blob(canvas, at, unit, 15, 5, 10, 29, 2, outline);
                    blob(canvas, at, unit, 27, 21, 10, 13, 2, outline);
                }
            });

    /// <summary>The favourite button (P): a heart, under the search button; pink while the song under the cursor is a
    /// favourite (<paramref name="marked"/>), dark otherwise.</summary>
    public static RenderQuad FavouriteQuad(OverlayPainter painter, ulong[] hits, ulong now, float? x = null, bool marked = false, bool enabled = true, bool movie = false) =>
        round(painter, !enabled ? "favourite-off" : marked ? "favourite-on" : movie ? "favourite-ready" : "favourite",
            x ?? StageWidth - 8 - cornerSize, x is null ? TouchDrum.SearchSize * StageHeight + 6 : 6,
            cornerSize, !enabled ? Disabled : marked ? Pink : movie ? Mint : Cap,
            flash(hits[TouchDrum.Favourite], now), (canvas, at, unit) =>
            {
                foreach (var outline in Outlines)
                {
                    var grow = outline ? 3.2f : 0;
                    blob(canvas, at, unit, 8, 9.5f, 13, 13, 6.5f, outline);
                    blob(canvas, at, unit, 19, 9.5f, 13, 13, 6.5f, outline);
                    canvas.Triangle(at(8.2f - grow, 18.5f), at(31.8f + grow, 18.5f), at(20, 31 + grow * 1.3f), outline ? Ink : White);
                }
            });

    /// <summary>Course select's button for the charts behind the last board (a hidden Extreme, ura): two arrows passing each other.</summary>
    public static RenderQuad TurnQuad(OverlayPainter painter) =>
        round(painter, "turn", 0, 0, cornerSize, Purple, 0, (canvas, at, unit) =>
        {
            foreach (var outline in Outlines)
            {
                var (width, grow, colour) = outline ? (10.5f, 3.2f, Ink) : (5, 0, White);
                canvas.Stroke([at(9, 14.5f), at(24, 14.5f)], width * unit, colour);
                canvas.Triangle(at(23 - grow / 2, 7 - grow), at(23 - grow / 2, 22 + grow), at(33 + grow * 1.3f, 14.5f), colour);
                canvas.Stroke([at(31, 26.5f), at(16, 26.5f)], width * unit, colour);
                canvas.Triangle(at(17 + grow / 2, 19 - grow), at(17 + grow / 2, 34 + grow), at(7 - grow * 1.3f, 26.5f), colour);
            }
        });

    /// <summary>The notices button (E): a blue button with a bell, beside the back button.</summary>
    public static RenderQuad NoticesQuad(OverlayPainter painter, ulong[] hits, ulong now, float? x = null) =>
        round(painter, "notices", x ?? TouchDrum.BackSize * StageHeight + 6, 6, cornerSize, Blue, flash(hits[TouchDrum.Notices], now), (canvas, at, unit) =>
        {
            foreach (var outline in Outlines)
            {
                blob(canvas, at, unit, 13, 9, 14, 19, 7, outline); // the dome
                blob(canvas, at, unit, 9, 24, 22, 4.5f, 2.25f, outline); // its rim
                blob(canvas, at, unit, 17.5f, 29, 5, 5, 2.5f, outline); // the clapper
            }
        });

    /// <summary>The back button (Escape): a red button with a left chevron, in the top-left corner.</summary>
    public static RenderQuad BackQuad(OverlayPainter painter, ulong[] hits, ulong now, float? x = null) =>
        backQuad(painter, x ?? 8, flash(hits[TouchDrum.Back], now));

    private static RenderQuad backQuad(OverlayPainter painter, float x, float pressed) =>
        round(painter, "back", x, 6, cornerSize, Red, pressed,
            (canvas, at, unit) => line(canvas, at, unit, (24, 9), (13, 20), (24, 31)));

    /// <summary>The keys' cursor on the back button: the red ring round it, as Green's shared parts draw it.</summary>
    public static RenderQuad BackFocusQuad(OverlayPainter painter, float? x = null) =>
        painter.Canvas(("touch-focus", cornerSize), (x ?? 8) - 6, 0, cornerSize + 12, cornerSize + 12,
            static canvas => canvas.Ring(1, 1, cornerSize + 10, cornerSize + 10, (cornerSize + 10) / 2, 5, (249, 72, 40)));

    /// <summary>The split circles being edited: each with its resize knob, how to use it, and the back button that ends it
    /// (top left, where SdlApplication's editor takes it).</summary>
    public static IEnumerable<RenderQuad> EditorQuads(OverlayPainter painter, ulong[] hits, ulong now, string hint) =>
        [
            painter.Rect(0, 0, StageWidth, StageHeight, new RenderColor(0, 0, 0, .55f)),
            .. splitQuads(painter, hits, now, editing: true),
            painter.Text(hint, StageWidth / 2, 40, 900, 30),
            BackQuad(painter, hits, now),
        ];

    // The split layout: two don circles; a ka flashes a ring around its side's circle.
    private static IEnumerable<RenderQuad> splitQuads(OverlayPainter painter, ulong[] hits, ulong now, bool editing)
    {
        for (var circle = 0; circle < 2; circle++)
        {
            var (x, y, r) = TouchDrum.Dons[circle];
            float centreX = x * StageWidth, centreY = y * StageHeight, face = r * StageHeight, ring = face + 14;
            var (ka, don) = circle == 0 ? (0, 1) : (3, 2);
            if (flash(hits[ka], now) is > 0 and var kaFlash)
                yield return disc(painter, "split-ka", ring, centreX, centreY, Ka, null, .8f * kaFlash);
            yield return disc(painter, "split-face", face, centreX, centreY, Face, Outline, editing ? .8f : TouchDrum.Opacity);
            if (flash(hits[don], now) is > 0 and var donFlash)
                yield return disc(painter, "split-don", face, centreX, centreY, Don, Outline, .6f * donFlash);
            if (editing)
            {
                var knob = TouchDrum.KnobRadius * StageHeight;
                yield return disc(painter, "split-knob", knob, centreX + face, centreY, Ka, Outline, 1);
            }
        }
    }

    private static RenderQuad disc(OverlayPainter painter, string kind, float radius, float centreX, float centreY,
        (byte, byte, byte) colour, (byte, byte, byte)? outline, float alpha) =>
        painter.Canvas(("touch-disc", kind, MathF.Round(radius)), centreX - radius, centreY - radius, radius * 2, radius * 2,
            canvas => canvas.RoundedRect(0, 0, radius * 2, radius * 2, radius, colour, outline is null ? 0 : 3, outline), alpha);

    // One side's quarter disc above the centre (the lower half lies below the stage), outlined or not.
    private static RenderQuad quarter(OverlayPainter painter, string kind, bool right, float centreX, float centreY,
        float radius, (byte, byte, byte) colour, (byte, byte, byte)? outline, float alpha) =>
        painter.Canvas(("touch-drum", kind, right, radius), right ? centreX : centreX - radius, centreY - radius, radius, radius,
            canvas => canvas.RoundedRect(right ? -radius : 0, 0, radius * 2, radius * 2, radius, colour,
                outline is null ? 0 : 3, outline), alpha);

    // 1 just hit, fading to 0 over FlashSeconds.
    private static float flash(ulong hit, ulong now) =>
        hit == 0 ? 0 : (float)Math.Max(0, 1 - (now - hit) / 1e9 / FlashSeconds);
}
