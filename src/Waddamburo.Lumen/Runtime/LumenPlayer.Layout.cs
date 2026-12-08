using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// Sprites with a "layout" (movie.json; MovieLayout) place their children themselves, as CSS's flex box: after each tick's
// scripts, before anything is drawn, so a script only says what a child shows and the layout says where it goes.
public sealed partial class LumenPlayer
{
    /// <summary>Sprites that lay their children out, by character id (a package's "layout").</summary>
    public IReadOnlyDictionary<uint, MovieLayout>? Layouts { get; init; }

    /// <summary>Layers sized by their row or fitted to the stage (a package's "grow", "shrink", "fit"), by sprite and depth.</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), MovieItem>? Items { get; init; }

    /// <summary>Layers shown only while a Wd state says so (a package's "show"), by their sprite and depth.</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), MovieShow>? Shows { get; init; }

    /// <summary>Sprites that jump to a label on a Wd state's change or an event (a package's "on"), by character id.</summary>
    public IReadOnlyDictionary<uint, ImmutableArray<MovieOn>>? Ons { get; init; }

    /// <summary>Layers drawn in a skin colour (a package's "tint"), by their sprite and depth.</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), string>? Tints { get; init; }

    private static readonly IReadOnlyDictionary<uint, MovieLayout> NoLayouts = new Dictionary<uint, MovieLayout>();

    // What movie.json declares instead of scripting it, after each tick's scripts: "show", "on" for a state, "layout".
    private void declared()
    {
        stepTweens();
        // The profiler shows these as the engine's share of the movie's tick.
        var timedWheels = LumenScriptProfiler.Enabled && LumenScriptProfiler.EnterFunction("(engine: wheels)");
        try { stepWheels(); } finally { if (timedWheels) LumenScriptProfiler.Exit(); }
        var timedDeclared = LumenScriptProfiler.Enabled && LumenScriptProfiler.EnterFunction("(engine: show, tint, layout)");
        try { declaredRest(); } finally { if (timedDeclared) LumenScriptProfiler.Exit(); }
    }

    private void declaredRest()
    {
        if (Layouts is not { Count: > 0 } && Shows is not { Count: > 0 } && Ons is not { Count: > 0 } && Tints is not { Count: > 0 })
            return;
        _onClips.RemoveAll(static clip => clip.Removed);
        _jumped = false;
        declared(_root, Layouts ?? NoLayouts);
        // A jump's frame scripts run now, as a script's gotoAndPlay would have them.
        if (_jumped)
            drainActions();
    }

    private bool _jumped;

    // The walk visits only clips that can hold something declared: sprites with a show, tint, "on" or layout of their own
    // (_declaring), those whose timeline places one (_reaching), and clips a script has put children in (their kinds are
    // not on the timeline). A song wheel's ~30 spokes of ~20 parts each were walked every tick, for nothing.
    private HashSet<uint>? _declaring, _reaching;

    private void findReach()
    {
        _declaring = [.. (Shows?.Keys.Select(static key => key.Sprite) ?? []), .. (Tints?.Keys.Select(static key => key.Sprite) ?? []),
            .. (Ons?.Keys ?? []), .. (Layouts?.Keys ?? [])];
        _reaching = [.. _declaring];
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var sprite in _movie.Sprites)
                if (!_reaching.Contains(sprite.CharacterId)
                    && sprite.Timeline.Any(command => command.Kind == LmbCommandKind.PlaceObject && _reaching.Contains(command.CharacterId)))
                    changed = _reaching.Add(sprite.CharacterId);
        }
    }

    // Children first: a container inside another is sized by its own box, which does not depend on its children.
    private void declared(DisplayInstance instance, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        if (_reaching is null)
            findReach();
        var own = _declaring!.Contains(instance.CharacterId);
        var children = instance.Children.Values;
        for (var index = 0; index < children.Count; index++)
        {
            if (children[index] is not { Removed: false } child)
                continue;
            if (own && Shows is { Count: > 0 } shows && shows.TryGetValue((instance.CharacterId, child.Depth - TimelineDepthBase), out var show))
                child.Visible = shown(show);
            if (own && Tints is { Count: > 0 } tints && tints.TryGetValue((instance.CharacterId, child.Depth - TimelineDepthBase), out var tint)
                && LumenTheme.Find(filled(tint)) is { } rgb)
                child.Color = child.Color with { Multiply = new((rgb >> 16 & 0xff) / 255f, (rgb >> 8 & 0xff) / 255f, (rgb & 0xff) / 255f, child.Color.Multiply.Alpha) };
            // Hidden or transparent: nothing of it is drawn; it is laid out the tick a script (or a show) brings it back.
            if (child.Children.Count > 0 && child.Visible && child.Color.Multiply.Alpha > 0
                && (child.ScriptChildren || _reaching!.Contains(child.CharacterId)))
                declared(child, layouts);
        }
        if (Ons is { Count: > 0 } ons && ons.TryGetValue(instance.CharacterId, out var rules))
            watchStates(instance, rules);
        if (layouts.TryGetValue(instance.CharacterId, out var layout))
            arrange(instance, layout, layouts);
    }

    // A template's {Wd name} (or {name@2}) replaced by the state's value: "course.{play.course}" -> "course.oni".
    private string filled(string template)
    {
        var open = template.IndexOf('{');
        if (open < 0)
            return template;
        var close = template.IndexOf('}', open);
        if (close < 0)
            return template;
        var (name, drum) = splitName(template[(open + 1)..close]);
        var value = Provided(name, drum);
        return filled(template[..open] + (value.Kind == LumenHostValueKind.Undefined ? "" : toAvmString(fromHostValue(value))) + template[(close + 1)..]);
    }

    private bool shown(MovieShow show)
    {
        var value = Provided(show.Name, show.Drum);
        bool on;
        if (show.Values.IsDefaultOrEmpty)
            on = value.Kind switch
            {
                LumenHostValueKind.Undefined => false,
                LumenHostValueKind.Boolean => value.AsBoolean(),
                LumenHostValueKind.Number => value.AsNumber() != 0,
                _ => toAvmString(fromHostValue(value)).Length > 0,
            };
        else
            on = value.Kind != LumenHostValueKind.Undefined && show.Values.Contains(toAvmString(fromHostValue(value)));
        return on != show.Not;
    }

    // Clips whose sprite has "on" rules: events go to them as they come (heard), states are compared after each tick.
    private readonly List<DisplayInstance> _onClips = [];
    private HashSet<string>? _onStateNames;

    private bool watchesState(string name)
    {
        if (Ons is not { Count: > 0 } ons)
            return false;
        if (_onStateNames is null)
        {
            _onStateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rules in ons.Values)
                foreach (var rule in rules)
                    if (WdNames.Find(rule.Name) is { Kind: WdKind.State })
                        _onStateNames.Add(rule.Name);
        }
        return _onStateNames.Contains(name);
    }

    private void watchStates(DisplayInstance clip, ImmutableArray<MovieOn> rules, string? onlyName = null)
    {
        if (clip.OnSeen is null)
        {
            clip.OnSeen = new string?[rules.Length];
            _onClips.Add(clip);
        }
        for (var index = 0; index < rules.Length; index++)
        {
            var rule = rules[index];
            if (onlyName is not null && rule.Name != onlyName)
                continue;
            if (WdNames.Find(rule.Name) is not { Kind: WdKind.State })
                continue;
            var value = Provided(rule.Name, rule.Drum);
            var text = value.Kind == LumenHostValueKind.Undefined ? null : toAvmString(fromHostValue(value));
            if (text == clip.OnSeen[index])
                continue;
            clip.OnSeen[index] = text;
            if (text is not null)
                _jumped |= jumpTo(clip, rule, text);
        }
    }

    // A state changed: clips with "on" rules watching that state jump at once, as a script's listener would.
    private void stateChanged(string name)
    {
        if (_onClips.Count == 0 || !watchesState(name) || Ons is not { } ons)
            return;
        _jumped = false;
        foreach (var clip in _onClips.ToArray())
            if (!clip.Removed && ons.TryGetValue(clip.CharacterId, out var rules))
                watchStates(clip, rules, name);
        if (_jumped)
            drainActions();
    }

    // An event: each watching clip with a rule for it jumps by its first argument.
    private void heard(string name, int drum, LumenHostValue first)
    {
        if (_onClips.Count == 0 || Ons is not { } ons)
            return;
        var text = first.Kind == LumenHostValueKind.Undefined ? "" : toAvmString(fromHostValue(first));
        var jumped = false;
        foreach (var clip in _onClips.ToArray())
            if (!clip.Removed && ons.TryGetValue(clip.CharacterId, out var rules))
                foreach (var rule in rules)
                    if (rule.Name == name && (rule.Drum == drum || rule.Drum == 0 && (drum == 0 || drum == 1 && !_hasOwnDrum)))
                        jumped |= jumpTo(clip, rule, text);
        if (jumped)
            drainActions();
    }

    private bool jumpTo(DisplayInstance clip, MovieOn rule, string value)
    {
        if (!rule.Labels.TryGetValue(value, out var label) && !rule.Labels.TryGetValue("*", out label))
            return false;
        if (!tryResolveTimelineFrame(clip, label, out var frame))
            return false;
        jumpInstance(clip, frame, true);
        return true;
    }

    private readonly List<(DisplayInstance Child, float Left, float Top, float Width, float Height)> _laidOut = [];

    private void arrange(DisplayInstance container, MovieLayout layout, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        _laidOut.Clear();
        DisplayInstance? background = null;
        var children = container.Children.Values;
        for (var index = 0; index < children.Count; index++)
        {
            if (children[index] is not { Removed: false } child)
                continue;
            if (layout.Background is { } name && child.Name == name)
                background ??= child;
            else if (child is { Visible: true, HiddenByHost: false } && natural(child) && contentBox(child, layouts) is { Width: > 0, Height: > 0 } box)
                _laidOut.Add((child, box.Left, box.Top, box.Width, box.Height));
        }
        if (_laidOut.Count == 0)
            return;
        // A row's box may follow the stage; its children shrink or grow to it (flex), the gaps first.
        var (boxX, boxWidth) = layout.Row ? rowBox(container, layout) : (layout.X, layout.Width);
        var gap = layout.Row ? flex(container, boxWidth, layout) : layout.Gap;
        float along = gap * (_laidOut.Count - 1);
        foreach (var item in _laidOut)
            along += layout.Row ? item.Width : item.Height;
        var (boxAlong, boxAcross) = layout.Row ? (boxWidth, layout.Height) : (layout.Height, layout.Width);
        var cursor = (layout.Row ? boxX : layout.Y) + (boxAlong - along) * 0.5f * layout.Justify;
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (var (child, left, top, width, height) in _laidOut)
        {
            var (itemAlong, itemAcross) = layout.Row ? (width, height) : (height, width);
            var across = (layout.Row ? layout.Y : layout.X) + (boxAcross - itemAcross) * 0.5f * layout.Align;
            var (x, y) = layout.Row ? (cursor, across) : (across, cursor);
            child.Transform = child.Transform with { X = child.Transform.X + x - left, Y = child.Transform.Y + y - top };
            minX = MathF.Min(minX, x);
            minY = MathF.Min(minY, y);
            maxX = MathF.Max(maxX, x + width);
            maxY = MathF.Max(maxY, y + height);
            cursor += itemAlong + gap;
        }
        if (background is not null && minX <= maxX)
            stretchBehind(background, layout, layouts, minX, minY, maxX, maxY);
    }

    // A layer's width rules ("grow", "shrink", "fit"), kept on the clip for the depth they were looked up at.
    private MovieItem? itemOf(DisplayInstance instance)
    {
        if (Items is not { Count: > 0 } items)
            return null;
        if (instance.ItemDepth != instance.Depth)
        {
            instance.Item = instance.Parent is { } holder && items.TryGetValue((holder.CharacterId, instance.Depth - TimelineDepthBase), out var item) ? item : null;
            instance.ItemDepth = instance.Depth;
        }
        return instance.Item;
    }

    // Before a row measures a child: the x scale it gave it last time taken back, unless something else (its timeline, a
    // script) has set the child's transform since. Always true (a filter in the measuring loop).
    private static bool natural(DisplayInstance child)
    {
        if (child.LayoutScaleX != 1 && child.Transform == child.LayoutApplied)
            child.Transform = child.Transform with { M11 = child.Transform.M11 / child.LayoutScaleX, M12 = child.Transform.M12 / child.LayoutScaleX };
        child.LayoutScaleX = 1;
        return true;
    }

    // A row's box in its own units: as declared, a side that follows the stage ("stage") moved as far as that edge is
    // from where it is on the 1280 stage, the width kept between minWidth and maxWidth (the following side holds).
    private (float X, float Width) rowBox(DisplayInstance container, MovieLayout layout)
    {
        if (layout.Stage == 0 && layout.MinWidth <= layout.Width && layout.Width <= layout.MaxWidth)
            return (layout.X, layout.Width);
        // The stage's shift for this row: the movie's, and each anchored clip it is in moves it to that clip's edge (as
        // LumenStage.ClipAnchored draws it), so a row inside a clip anchored left is not moved left a second time.
        var scale = SceneScale;
        var movieShift = Rendering.LumenStage.Shift(SceneAnchor);
        var shift = movieShift;
        for (var at = container; at is not null; at = at.Parent)
        {
            scale *= MathF.Sqrt(at.Transform.M11 * at.Transform.M11 + at.Transform.M12 * at.Transform.M12);
            if (anchorOf(at) is { } anchor)
                shift += Rendering.LumenStage.ClipShift(anchor) is { } clipShift ? clipShift - movieShift : 0;
        }
        if (!(scale > 0))
            return (layout.X, layout.Width);
        var left = layout.X + ((layout.Stage & MovieLayout.StageLeft) != 0 ? (-Rendering.LumenStage.Extra - shift) / scale : 0);
        var right = layout.X + layout.Width + ((layout.Stage & MovieLayout.StageRight) != 0 ? (Rendering.LumenStage.Extra - shift) / scale : 0);
        var width = Math.Clamp(right - left, layout.MinWidth, Math.Max(layout.MinWidth, layout.MaxWidth));
        return layout.Stage switch
        {
            MovieLayout.StageRight => (right - width, width),
            MovieLayout.StageLeft => (left, width),
            _ => ((left + right - width) / 2, width),
        };
    }

    // The children of a row narrowed or widened to its box, as flex-shrink and flex-grow: when they don't fit the gaps
    // shrink first (to gapMin), then the children with "shrink" in proportion to it and their width (to their minWidth);
    // when there is room, the children with "grow" take it in proportion (to their maxWidth). Returns the gap to use.
    private float flex(DisplayInstance container, float boxWidth, MovieLayout layout)
    {
        var count = _laidOut.Count;
        float along = layout.Gap * (count - 1);
        foreach (var item in _laidOut)
            along += item.Width;
        var gap = layout.Gap;
        var over = along - boxWidth;
        if (over > 0 && count > 1 && layout.GapMin < gap)
        {
            gap = Math.Max(layout.GapMin, gap - over / (count - 1));
            over -= (layout.Gap - gap) * (count - 1);
        }
        if (Math.Abs(over) < 0.01f || Items is not { Count: > 0 })
            return gap;
        Span<float> widths = stackalloc float[count];
        Span<bool> frozen = stackalloc bool[count];
        for (var index = 0; index < count; index++)
            widths[index] = _laidOut[index].Width;
        // Shared out in rounds: a child that reaches its bound takes no more, the rest goes round again.
        for (var round = 0; round < count && Math.Abs(over) >= 0.01f; round++)
        {
            float total = 0;
            for (var index = 0; index < count; index++)
                if (!frozen[index] && itemOf(_laidOut[index].Child) is { } rule)
                    total += over > 0 ? rule.Shrink * widths[index] : rule.Grow;
            if (!(total > 0))
                break;
            var share = over;
            for (var index = 0; index < count; index++)
            {
                if (frozen[index] || itemOf(_laidOut[index].Child) is not { } rule)
                    continue;
                var wanted = share > 0
                    ? widths[index] - share * rule.Shrink * widths[index] / total
                    : widths[index] - share * rule.Grow / total;
                var bounded = Math.Clamp(wanted, rule.MinWidth, Math.Max(rule.MinWidth, rule.MaxWidth));
                if (bounded != wanted)
                    frozen[index] = true;
                over -= widths[index] - bounded;
                widths[index] = bounded;
            }
        }
        for (var index = 0; index < count; index++)
        {
            var (child, left, top, width, height) = _laidOut[index];
            if (width <= 0 || Math.Abs(widths[index] - width) < 0.01f)
                continue;
            // Narrowed or widened about its own origin: its content's left moves with the scale.
            var factor = widths[index] / width;
            var transform = child.Transform;
            child.Transform = transform with { M11 = transform.M11 * factor, M12 = transform.M12 * factor };
            child.LayoutScaleX = factor;
            child.LayoutApplied = child.Transform;
            _laidOut[index] = (child, transform.X + (left - transform.X) * factor, top, widths[index], height);
        }
        return gap;
    }

    // A clip fitted to the stage ("fit"): its span (in its parent's units) scaled evenly, never above 1 and not below
    // minScale, so it fits between the stage's edges; about the span's middle, then moved in if it still crosses one.
    private LumenMatrix fitted(LumenMatrix transform, LumenMatrix parent, MovieFit fit, float anchoredX = 0, float anchoredY = 0)
    {
        var grown = Math.Max(1, Rendering.LumenStage.UiScale);
        // "shift": out of the way of what grows, by (ui.scale - 1) times it (in the parent's units).
        if ((fit.ShiftX != 0 || fit.ShiftY != 0) && grown > 1)
        {
            var (dx, dy) = (fit.ShiftX * (grown - 1), fit.ShiftY * (grown - 1));
            var (shiftX, shiftY) = (parent.M11 * dx + parent.M21 * dy, parent.M12 * dx + parent.M22 * dy);
            transform = transform with { X = transform.X + shiftX, Y = transform.Y + shiftY };
        }
        var most = fit.Ui ? grown : 1;
        // No span: the interface size about the clip's own origin, or the given point (moved as its anchor moved it).
        if (float.IsNaN(fit.From))
        {
            if (most == 1 || !fit.Ui)
                return transform;
            var (pivotX, pivotY) = float.IsNaN(fit.AboutX) ? (transform.X, transform.Y) : parent.Transform(fit.AboutX, fit.AboutY);
            if (!float.IsNaN(fit.AboutX))
                (pivotX, pivotY) = (pivotX + anchoredX, pivotY + anchoredY);
            return transform.Then(new LumenMatrix(most, 0, 0, most, (1 - most) * pivotX, (1 - most) * pivotY));
        }
        var (from, y) = parent.Transform(fit.From, fit.Y);
        var (to, _) = parent.Transform(fit.To, fit.Y);
        if (to < from)
            (from, to) = (to, from);
        if (!(to > from))
            return transform;
        // The stage's edges in this movie's units (before its scene place moves and scales it).
        var shift = Rendering.LumenStage.Shift(SceneAnchor);
        var scene = SceneScale > 0 ? SceneScale : 1;
        var stageLeft = (-Rendering.LumenStage.Extra - shift - SceneX) / scene;
        var stageRight = (Rendering.LumenStage.BaseWidth + Rendering.LumenStage.Extra - shift - SceneX) / scene;
        var room = fit.Pin switch
        {
            "left" => (stageRight - from) / (to - from),
            "right" => (to - stageLeft) / (to - from),
            _ => (stageRight - stageLeft) / (to - from),
        };
        // A height too: grown no taller than the stage (ponytail: the movie's top is the stage's, as overlays are).
        float top = float.NaN, bottom = float.NaN, stageBottom = Rendering.LumenStage.Height / scene;
        if (!float.IsNaN(fit.Top))
        {
            (_, top) = parent.Transform(fit.From, fit.Top);
            (_, bottom) = parent.Transform(fit.From, fit.Bottom);
            if (bottom > top)
                room = Math.Min(room, fit.Pin is null ? stageBottom / (bottom - top) : (stageBottom - y) / (bottom - y));
        }
        var scale = Math.Clamp(room, Math.Min(fit.MinScale, most), most);
        if (fit.Pin is { } pin)
        {
            // Grown from its pinned end and its top: nothing moves in (the span already fits from there).
            var pivot = pin == "left" ? from : to;
            return scale == 1 ? transform : transform.Then(new LumenMatrix(scale, 0, 0, scale, (1 - scale) * pivot, (1 - scale) * y));
        }
        var middle = (from + to) / 2;
        var (left, right) = (middle - (to - from) * scale / 2, middle + (to - from) * scale / 2);
        var by = right - left > stageRight - stageLeft ? (stageLeft + stageRight) / 2 - middle
            : left < stageLeft ? stageLeft - left : right > stageRight ? stageRight - right : 0;
        // Kept on the stage up and down too (grown about y).
        var byY = 0f;
        if (bottom > top)
        {
            var (high, low) = (y + (top - y) * scale, y + (bottom - y) * scale);
            byY = low - high > stageBottom ? stageBottom / 2 - (high + low) / 2 : high < 0 ? -high : low > stageBottom ? stageBottom - low : 0;
        }
        if (scale == 1 && by == 0 && byY == 0)
            return transform;
        return transform.Then(new LumenMatrix(scale, 0, 0, scale, (1 - scale) * middle + by, (1 - scale) * y + byY));
    }

    // The background over what the others take up (as placed now), grown by the padding: scaled from its own size.
    private void stretchBehind(DisplayInstance background, MovieLayout layout, IReadOnlyDictionary<uint, MovieLayout> layouts,
        float minX, float minY, float maxX, float maxY)
    {
        var kept = background.Transform;
        background.Transform = LumenMatrix.Identity;
        var natural = contentBox(background, layouts);
        background.Transform = kept;
        if (natural is not { Width: > 0, Height: > 0 } own)
            return;
        var (left, top, right, bottom) = layout.Padding;
        float x = minX - left, y = minY - top, width = maxX - minX + left + right, height = maxY - minY + top + bottom;
        var (scaleX, scaleY) = (width / own.Width, height / own.Height);
        background.Transform = new LumenMatrix(scaleX, 0, 0, scaleY, x - own.Left * scaleX, y - own.Top * scaleY);
    }

    private readonly ImmutableArray<LumenRenderQuad>.Builder _layoutQuads = ImmutableArray.CreateBuilder<LumenRenderQuad>();

    // What a child takes up in its container's units: a text field its text as laid out, a container its box, anything
    // else what it draws. Null when it shows nothing.
    private (float Left, float Top, float Width, float Height)? contentBox(DisplayInstance child, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        resolveDrawing(child);
        if (child.TextDrawing is { } field)
            return textBox(child, field) is { } local ? around(child.Transform, local.Left, local.Top, local.Width, local.Height) : null;
        if (layouts.TryGetValue(child.CharacterId, out var inner))
            return around(child.Transform, inner.X, inner.Y, inner.Width, inner.Height);
        _layoutQuads.Clear();
        appendInstance(child, LumenMatrix.Identity, ColorState.Identity, LumenRenderBlend.Normal, 1, _layoutQuads);
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        for (var i = 0; i < _layoutQuads.Count; i++)
        {
            var quad = _layoutQuads[i];
            if (quad.MaskOperation != LumenRenderMaskOperation.Draw)
                continue;
            foreach (var vertex in (ReadOnlySpan<LumenRenderVertex>)[quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft])
            {
                minX = MathF.Min(minX, vertex.X);
                minY = MathF.Min(minY, vertex.Y);
                maxX = MathF.Max(maxX, vertex.X);
                maxY = MathF.Max(maxY, vertex.Y);
            }
        }
        return minX > maxX ? null : (minX, minY, maxX - minX, maxY - minY);
    }

    // TextField.textWidth / textHeight: the laid-out text's size in the field's units (0 empty, undefined: not a field).
    private Avm1Lookup textMeasure(DisplayInstance instance, bool width)
    {
        resolveDrawing(instance);
        if (instance.TextDrawing is not { } field)
            return new Avm1Lookup(false, Avm1Value.Undefined);
        return new Avm1Lookup(true, textBox(instance, field) is { } box ? (double)(width ? box.Width : box.Height) : 0d);
    }

    // A text field's text as the renderer lays it out in its box (LumenTextSurface.Measure; the whole box without one).
    private bool textField(DisplayInstance instance)
    {
        resolveDrawing(instance);
        return instance.TextDrawing is not null;
    }

    private (float Left, float Top, float Width, float Height)? textBox(DisplayInstance instance, LmbTextDefinition field)
    {
        if (field.BoundsIndex >= _movie.Bounds.Length)
            return null;
        var html = field.HtmlStringIndex < _movie.Strings.Length ? _movie.Strings[(int)field.HtmlStringIndex].Value : "";
        var own = fieldText(field, html);
        var text = shownText(instance, own);
        if (text is not { Length: > 0 })
            return null;
        var bounds = _movie.Bounds[(int)field.BoundsIndex];
        var box = fieldBox(instance, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, own.Align);
        var key = LumenTextSurface.Key(text, box.Right - box.Left, box.Bottom - box.Top, field.FontSize, own.Align, own.Colour, own.Settings);
        if (instance.MeasuredKey != key)
        {
            instance.Measured = LumenTextSurface.Measure?.Invoke(key) ?? (0, 0, box.Right - box.Left, box.Bottom - box.Top);
            instance.MeasuredKey = key;
        }
        var measured = instance.Measured;
        return (box.Left + measured.Left, box.Top + measured.Top, measured.Width, measured.Height);
    }

    // A local box through a transform, as the box around its four corners.
    private static (float, float, float, float) around(LumenMatrix transform, float left, float top, float width, float height)
    {
        var a = transform.Transform(left, top);
        var b = transform.Transform(left + width, top);
        var c = transform.Transform(left + width, top + height);
        var d = transform.Transform(left, top + height);
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)), minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        return (minX, minY, MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X)) - minX, MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y)) - minY);
    }
}
