using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// Sprites with a "layout" (movie.json; MovieLayout) place their children themselves, as CSS's flex box: after each tick's
// scripts, before anything is drawn, so a script only says what a child shows and the layout says where it goes.
public sealed partial class LumenPlayer
{
    /// <summary>Sprites that lay their children out, by character id (a package's "layout").</summary>
    public IReadOnlyDictionary<uint, MovieLayout>? Layouts { get; init; }

    private void layOut()
    {
        if (Layouts is { Count: > 0 } layouts)
            layOut(_root, layouts);
    }

    // Children first: a container inside another is sized by its own box, which does not depend on its children.
    private void layOut(DisplayInstance instance, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        var children = instance.Children.Values;
        for (var index = 0; index < children.Count; index++)
            if (children[index] is { Removed: false, Children.Count: > 0 } child)
                layOut(child, layouts);
        if (layouts.TryGetValue(instance.CharacterId, out var layout))
            arrange(instance, layout, layouts);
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
            else if (child is { Visible: true, HiddenByHost: false } && contentBox(child, layouts) is { Width: > 0, Height: > 0 } box)
                _laidOut.Add((child, box.Left, box.Top, box.Width, box.Height));
        }
        if (_laidOut.Count == 0)
            return;
        float along = layout.Gap * (_laidOut.Count - 1);
        foreach (var item in _laidOut)
            along += layout.Row ? item.Width : item.Height;
        var (boxAlong, boxAcross) = layout.Row ? (layout.Width, layout.Height) : (layout.Height, layout.Width);
        var cursor = (layout.Row ? layout.X : layout.Y) + (boxAlong - along) * 0.5f * layout.Justify;
        foreach (var (child, left, top, width, height) in _laidOut)
        {
            var (itemAlong, itemAcross) = layout.Row ? (width, height) : (height, width);
            var across = (layout.Row ? layout.Y : layout.X) + (boxAcross - itemAcross) * 0.5f * layout.Align;
            var (x, y) = layout.Row ? (cursor, across) : (across, cursor);
            child.Transform = child.Transform with { X = child.Transform.X + x - left, Y = child.Transform.Y + y - top };
            cursor += itemAlong + layout.Gap;
        }
        if (background is not null)
            stretchBehind(background, layout, layouts);
    }

    // The background over what the others take up (as placed now), grown by the padding: scaled from its own size.
    private void stretchBehind(DisplayInstance background, MovieLayout layout, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (var (child, _, _, _, _) in _laidOut)
            if (contentBox(child, layouts) is { } box)
            {
                (minX, minY) = (MathF.Min(minX, box.Left), MathF.Min(minY, box.Top));
                (maxX, maxY) = (MathF.Max(maxX, box.Left + box.Width), MathF.Max(maxY, box.Top + box.Height));
            }
        var kept = background.Transform;
        background.Transform = LumenMatrix.Identity;
        var natural = contentBox(background, layouts);
        background.Transform = kept;
        if (natural is not { Width: > 0, Height: > 0 } own || minX > maxX)
            return;
        var (left, top, right, bottom) = layout.Padding;
        float x = minX - left, y = minY - top, width = maxX - minX + left + right, height = maxY - minY + top + bottom;
        var (scaleX, scaleY) = (width / own.Width, height / own.Height);
        background.Transform = new LumenMatrix(scaleX, 0, 0, scaleY, x - own.Left * scaleX, y - own.Top * scaleY);
    }

    // What a child takes up in its container's units: a text field its text as laid out, a container its box, anything
    // else what it draws. Null when it shows nothing.
    private (float Left, float Top, float Width, float Height)? contentBox(DisplayInstance child, IReadOnlyDictionary<uint, MovieLayout> layouts)
    {
        resolveDrawing(child);
        if (child.TextDrawing is { } field)
            return textBox(child, field) is { } local ? around(child.Transform, local.Left, local.Top, local.Width, local.Height) : null;
        if (layouts.TryGetValue(child.CharacterId, out var inner))
            return around(child.Transform, inner.X, inner.Y, inner.Width, inner.Height);
        var quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
        appendInstance(child, LumenMatrix.Identity, ColorState.Identity, LumenRenderBlend.Normal, 1, quads);
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (var quad in quads)
        {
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

    // A text field's text as the renderer lays it out in its box (LumenTextSurface.Measure; the whole box without one).
    private (float Left, float Top, float Width, float Height)? textBox(DisplayInstance instance, LmbTextDefinition field)
    {
        if (field.BoundsIndex >= _movie.Bounds.Length)
            return null;
        var html = field.HtmlStringIndex < _movie.Strings.Length ? _movie.Strings[(int)field.HtmlStringIndex].Value : "";
        var own = fieldText(field, html);
        var text = shownText(instance, own);
        if (text is not { Length: > 0 })
            return null;
        var box = _movie.Bounds[(int)field.BoundsIndex];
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
