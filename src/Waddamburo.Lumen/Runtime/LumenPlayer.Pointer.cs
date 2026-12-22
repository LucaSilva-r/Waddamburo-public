using System.Collections.Immutable;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

public enum LumenPointerKind
{
    /// <summary>The pointer is at (X, Y); sent every tick the mouse is over the window, so clips moving under a still
    /// pointer roll over and out.</summary>
    Move,
    Down,
    Up,
    /// <summary>A wheel turn by <see cref="LumenPointerEvent.Wheel"/> notches (up positive).</summary>
    Wheel,
    /// <summary>The pointer is gone (left the window, a finger lifted): whatever it was over rolls out.</summary>
    Leave,
}

/// <summary>A mouse or touch event in the movie's coordinates (a <see cref="LumenScenePlayer"/> maps the stage's).</summary>
public readonly record struct LumenPointerEvent(LumenPointerKind Kind, float X, float Y, float Wheel = 0);

/// <summary>
/// Flash's mouse model (ActionScript 2): a clip with a button handler (onPress, onRelease, onReleaseOutside, onRollOver,
/// onRollOut, onDragOver, onDragOut) takes the pointer for itself and everything in it; the topmost such clip under the
/// pointer gets the events, and clips without handlers do not block it. Mouse.addListener objects hear onMouseDown,
/// onMouseUp, onMouseMove and onMouseWheel(delta, target) whatever is under the pointer. Also _xmouse/_ymouse and
/// hitTest. The host sends events before the tick (<see cref="SendPointer"/>).
/// </summary>
public sealed partial class LumenPlayer
{
    private static readonly string[] ButtonHandlers =
        ["onPress", "onRelease", "onReleaseOutside", "onRollOver", "onRollOut", "onDragOver", "onDragOut"];

    private float _pointerX = float.NaN, _pointerY = float.NaN;
    private DisplayInstance? _hovered, _pressed;
    private bool _pressedOver;
    private readonly MouseObject _mouse = new();

    // Picking: one drawing pass (as the renderer's) records each button clip's quad range.
    private ImmutableArray<LumenRenderQuad>.Builder? _pickBuilder;
    private readonly ImmutableArray<LumenRenderQuad>.Builder _pickQuads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
    private readonly List<(DisplayInstance Owner, int Start, int End)> _pickRanges = [];
    // Whether the last pick found any button clip: a movie without any is not drawn again each tick for hover.
    private bool _hasButtons = true;

    /// <summary>
    /// The pointer is over a button clip (the host shows a hand cursor). A hovered clip the movie has since replaced
    /// still counts: the next pointer event picks its replacement (else the cursor flickers on every redraw).
    /// </summary>
    public bool PointerOverButton => _hovered is not null || _pressed is not null;

    /// <summary>
    /// One pointer event, in movie coordinates. <paramref name="blocked"/>: a movie above took the point, so no clip here
    /// is under it (listeners still hear it). True when a button clip of this movie is under the pointer.
    /// </summary>
    public bool SendPointer(LumenPointerEvent input, bool blocked = false)
    {
        if (!_scriptsEnabled)
            return false;
        // A Move at the same place in a movie with no buttons changes nothing: no drawing pass every tick.
        var moved = input.X != _pointerX || input.Y != _pointerY;
        if (input.Kind == LumenPointerKind.Move && !moved && !_hasButtons && _hovered is null)
            return false;
        if (input.Kind != LumenPointerKind.Leave)
            (_pointerX, _pointerY) = (input.X, input.Y);
        if (_hovered is { Removed: true })
            _hovered = null;
        if (_pressed is { Removed: true })
            _pressed = null;
        var target = blocked || input.Kind == LumenPointerKind.Leave ? null : pick(input.X, input.Y);
        if (_pressed is not null)
        {
            // Held: the pressed clip hears it leave and come back; nothing else rolls over meanwhile.
            if ((target == _pressed) != _pressedOver)
            {
                _pressedOver = !_pressedOver;
                clipEvent(_pressed, _pressedOver ? "onDragOver" : "onDragOut");
            }
        }
        else
            hover(target, quiet: input.Kind == LumenPointerKind.Move && !moved);
        switch (input.Kind)
        {
            case LumenPointerKind.Move when moved:
                listeners("onMouseMove");
                break;
            case LumenPointerKind.Down:
                listeners("onMouseDown");
                if (target is not null)
                {
                    (_pressed, _pressedOver) = (target, true);
                    clipEvent(target, "onPress");
                }
                break;
            case LumenPointerKind.Up:
                listeners("onMouseUp");
                if (_pressed is { } released)
                {
                    _pressed = null;
                    clipEvent(released, _pressedOver ? "onRelease" : "onReleaseOutside");
                    hover(target);
                }
                break;
            case LumenPointerKind.Wheel:
                listeners("onMouseWheel", input.Wheel, target is null ? Avm1Value.Undefined : Avm1Value.Of(target));
                break;
            case LumenPointerKind.Leave:
                listeners("onMouseLeave");
                if (_pressed is not { } cancelled)
                    break;
                // A finger cancelled mid-press (or the window lost the mouse): released away from it.
                _pressed = null;
                clipEvent(cancelled, "onReleaseOutside");
                break;
        }
        return target is not null;
    }

    // Hovered without onRollOver yet: it came under a still pointer (a list scrolled by the keys), which is not the
    // player pointing at it. Rolled over once the pointer really moves.
    private bool _hoveredQuietly;

    private void hover(DisplayInstance? target, bool quiet = false)
    {
        if (target == _hovered)
        {
            if (_hoveredQuietly && !quiet && target is not null)
            {
                _hoveredQuietly = false;
                clipEvent(target, "onRollOver");
            }
            return;
        }
        var (left, leftQuietly) = (_hovered, _hoveredQuietly);
        (_hovered, _hoveredQuietly) = (target, quiet && target is not null);
        if (left is not null && !leftQuietly)
            clipEvent(left, "onRollOut");
        if (target is not null && !quiet)
            clipEvent(target, "onRollOver");
    }

    private void clipEvent(DisplayInstance clip, string name)
    {
        if (clip.Removed || readMember(clip, name) is not { Found: true, Value.Object: Avm1FunctionValue handler })
            return;
        invokeFunction(clip, handler, clip, []);
        drainActions();
    }

    private void listeners(string name, params Avm1Value[] arguments)
    {
        if (_mouse.Listeners.Count == 0)
            return;
        foreach (var listener in _mouse.Listeners.ToArray())
            if (listener.GetProperty(name).Value.Object is Avm1FunctionValue handler)
                invokeFunction(_root, handler, listener, arguments, _activeContext);
        drainActions();
    }

    private bool isButton(DisplayInstance instance)
    {
        // enabled = false: a button that ignores the pointer (Flash's MovieClip.enabled).
        if (instance.Variables.TryGetValue("enabled", out var enabled) && enabled.Boxed is false)
            return false;
        foreach (var name in ButtonHandlers)
            if (readMember(instance, name) is { Found: true, Value.Object: Avm1FunctionValue })
                return true;
        return false;
    }

    // Called by appendInstance for every clip drawn while picking.
    private void pickRange(DisplayInstance instance, ImmutableArray<LumenRenderQuad>.Builder quads, int start)
    {
        if (ReferenceEquals(quads, _pickBuilder) && quads.Count > start && isButton(instance))
            _pickRanges.Add((instance, start, quads.Count));
    }

    /// <summary>
    /// The button clip under a movie point: the movie is drawn as it stands and its quads are tested topmost first,
    /// inside the masks drawn over them; a quad counts for the outermost button clip holding it. Transparent quads
    /// (alpha 0) do not count, unlike Flash: skins fade things out rather than remove them.
    /// ponytail: a full drawing pass per pick (per tick while the mouse is over a movie with buttons); cache the
    /// ranges between ticks if it shows up in a profile.
    /// </summary>
    /// <summary>A button of this movie is drawn at the point (one drawing pass): a lane's touch there is the skin's.</summary>
    public bool ButtonAt(float x, float y) => pick(x, y) is not null;

    /// <summary>The movie drew a button at its last pick (true until one ran).</summary>
    public bool HasButtons => _hasButtons;

    private DisplayInstance? pick(float x, float y)
    {
        _pickQuads.Clear();
        _pickRanges.Clear();
        _pickTransforms.Clear();
        _pickBuilder = _pickQuads;
        try
        {
            resetMasks();
            appendInstance(_root, LumenMatrix.Identity, ColorState.Identity, LumenRenderBlend.Normal, 1, _pickQuads);
        }
        finally
        {
            _pickBuilder = null;
        }
        _hasButtons = _pickRanges.Count > 0;
        if (!_hasButtons)
            return null;
        // Forward: which quads the point is on, inside every mask level they are drawn under.
        Span<bool> inMask = stackalloc bool[256];
        var hits = new bool[_pickQuads.Count];
        for (var index = 0; index < _pickQuads.Count; index++)
        {
            var quad = _pickQuads[index];
            switch (quad.MaskOperation)
            {
                case LumenRenderMaskOperation.Push:
                    inMask[quad.MaskDepth] |= contains(quad, x, y);
                    break;
                case LumenRenderMaskOperation.Pop:
                    inMask[quad.MaskDepth - 1] = false;
                    break;
                default:
                    var inside = quad.MultiplyColor.Alpha > 0.004f && contains(quad, x, y);
                    for (var level = 0; inside && level < quad.MaskDepth; level++)
                        inside = inMask[level];
                    hits[index] = inside;
                    break;
            }
        }
        // A button with a hitArea clip (Flash's MovieClip.hitArea) is hit where that clip's shape is, drawn or not,
        // instead of where its own quads are; the hit counts at the button's topmost quad.
        foreach (var (clip, start, end) in _pickRanges)
        {
            if (readMember(clip, "hitArea") is not { Found: true, Value.Object: DisplayInstance area } || area.Removed)
                continue;
            for (var index = start; index < end; index++)
                hits[index] = false;
            hits[end - 1] = shapeContains(area, x, y);
        }
        for (var index = hits.Length - 1; index >= 0; index--)
        {
            if (!hits[index])
                continue;
            // Ranges are recorded children first: the last one holding the quad is the outermost.
            DisplayInstance? owner = null;
            foreach (var (clip, start, end) in _pickRanges)
                if (index >= start && index < end)
                    owner = clip;
            if (owner is not null)
                return owner;
        }
        return null;
    }

    // Each clip's place on the last pick's drawing pass (a hitArea is drawn under its parent's).
    private readonly Dictionary<DisplayInstance, LumenMatrix> _pickTransforms = new(ReferenceEqualityComparer.Instance);

    // Whether a clip's shape holds a movie point, drawn even while hidden or transparent (a hitArea usually is).
    private bool shapeContains(DisplayInstance clip, float x, float y)
    {
        if (clip.Parent is not { } parent || !_pickTransforms.TryGetValue(parent, out var transform))
            return false;
        var visible = clip.Visible;
        clip.Visible = true;
        var quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
        try
        {
            appendInstance(clip, transform, ColorState.Identity, LumenRenderBlend.Normal, 1, quads);
        }
        finally
        {
            clip.Visible = visible;
        }
        foreach (var quad in quads)
            if (quad.MaskOperation == LumenRenderMaskOperation.Draw && contains(quad, x, y))
                return true;
        return false;
    }

    private static bool contains(in LumenRenderQuad quad, float x, float y)
    {
        static float cross(LumenRenderVertex a, LumenRenderVertex b, float x, float y) =>
            (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
        float e1 = cross(quad.TopLeft, quad.TopRight, x, y), e2 = cross(quad.TopRight, quad.BottomRight, x, y),
            e3 = cross(quad.BottomRight, quad.BottomLeft, x, y), e4 = cross(quad.BottomLeft, quad.TopLeft, x, y);
        return e1 >= 0 && e2 >= 0 && e3 >= 0 && e4 >= 0 || e1 <= 0 && e2 <= 0 && e3 <= 0 && e4 <= 0;
    }

    // The clip's own coordinates of the pointer (_xmouse, _ymouse): undefined before the pointer was seen.
    private Avm1Lookup mouseCoordinate(DisplayInstance instance, bool x)
    {
        if (float.IsNaN(_pointerX))
            return new Avm1Lookup(true, Avm1Value.Undefined);
        var (localX, localY) = inverse(drawnTransform(instance), _pointerX, _pointerY);
        return new Avm1Lookup(true, (double)(x ? localX : localY));
    }

    // Where a clip was last drawn for picking (its anchors and fit, its ancestors' too); else its timeline place.
    private LumenMatrix drawnTransform(DisplayInstance instance)
    {
        if (_pickTransforms.TryGetValue(instance, out var drawn))
            return drawn;
        var transform = LumenMatrix.Identity;
        for (var node = instance; node is not null; node = node.Parent)
            transform = transform.Then(node.Transform);
        return transform;
    }

    private static (float X, float Y) inverse(LumenMatrix m, float x, float y)
    {
        var determinant = m.M11 * m.M22 - m.M21 * m.M12;
        if (determinant == 0)
            return (float.NaN, float.NaN);
        float dx = x - m.X, dy = y - m.Y;
        return ((m.M22 * dx - m.M21 * dy) / determinant, (m.M11 * dy - m.M12 * dx) / determinant);
    }

    // clip.hitTest(x, y, shapeFlag) (movie coordinates) or clip.hitTest(other) (bounding boxes overlap).
    private Avm1Lookup hitTest(DisplayInstance clip, IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments.Count == 0)
            return new Avm1Lookup(true, false);
        var quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
        // Where its parent was drawn (anchors, fit): a grown panel is hit where it shows.
        var transform = clip.Parent is { } holder ? drawnTransform(holder) : LumenMatrix.Identity;
        appendInstance(clip, transform, ColorState.Identity, LumenRenderBlend.Normal, 1, quads);
        var drawn = quads.Where(static quad => quad.MaskOperation == LumenRenderMaskOperation.Draw).ToArray();
        if (drawn.Length == 0)
            return new Avm1Lookup(true, false);
        float left = drawn.Min(static q => MathF.Min(MathF.Min(q.TopLeft.X, q.TopRight.X), MathF.Min(q.BottomLeft.X, q.BottomRight.X)));
        float right = drawn.Max(static q => MathF.Max(MathF.Max(q.TopLeft.X, q.TopRight.X), MathF.Max(q.BottomLeft.X, q.BottomRight.X)));
        float top = drawn.Min(static q => MathF.Min(MathF.Min(q.TopLeft.Y, q.TopRight.Y), MathF.Min(q.BottomLeft.Y, q.BottomRight.Y)));
        float bottom = drawn.Max(static q => MathF.Max(MathF.Max(q.TopLeft.Y, q.TopRight.Y), MathF.Max(q.BottomLeft.Y, q.BottomRight.Y)));
        if (arguments[0].Object is DisplayInstance other)
        {
            // The other clip's box against this one's.
            var otherQuads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
            var otherTransform = other.Parent is { } otherHolder ? drawnTransform(otherHolder) : LumenMatrix.Identity;
            appendInstance(other, otherTransform, ColorState.Identity, LumenRenderBlend.Normal, 1, otherQuads);
            var vertices = otherQuads.Where(static quad => quad.MaskOperation == LumenRenderMaskOperation.Draw)
                .SelectMany(static q => new[] { q.TopLeft, q.TopRight, q.BottomRight, q.BottomLeft }).ToArray();
            return new Avm1Lookup(true, vertices.Length != 0 && vertices.Min(static v => v.X) <= right && vertices.Max(static v => v.X) >= left
                && vertices.Min(static v => v.Y) <= bottom && vertices.Max(static v => v.Y) >= top);
        }
        var x = (float)toNumber(arguments[0]);
        var y = arguments.Count > 1 ? (float)toNumber(arguments[1]) : float.NaN;
        var shape = arguments.Count > 2 && arguments[2].Boxed is true;
        return new Avm1Lookup(true, shape
            ? drawn.Any(quad => contains(quad, x, y))
            : x >= left && x <= right && y >= top && y <= bottom);
    }

    // Mouse.addListener / removeListener (show and hide are the host's: the cursor is not the movie's).
    private Avm1Lookup? mouseMethod(Avm1Value target, string name, IReadOnlyList<Avm1Value> arguments)
    {
        if (!ReferenceEquals(target.Object, _mouse))
            return null;
        if (name is "addListener" or "removeListener" && arguments.Count > 0 && arguments[0].Object is Avm1Object listener)
        {
            _mouse.Listeners.Remove(listener);
            if (name == "addListener")
                _mouse.Listeners.Add(listener);
            return new Avm1Lookup(true, true);
        }
        return new Avm1Lookup(true, Avm1Value.Undefined);
    }

    private sealed class MouseObject : Avm1Object
    {
        public List<Avm1Object> Listeners { get; } = [];
    }
}
