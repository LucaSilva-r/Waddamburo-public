using Waddamburo.Formats.Package;

namespace Waddamburo.Lumen.Runtime;

// A layer's "wheel" (movie.json, MovieWheel): a list or carousel the engine runs. A script places each child once, when
// its row or the cursor changes (child.wheelTo(s, alpha[, ease]); child.wheelSet(s, alpha, out) jumps there, e.g. a new
// row coming out of the drum), and the engine eases every child there each tick, after the scripts: no per-frame script.
// container.wheel({x, y, radius, spacing, scale, ease, fade, out, focus}) changes the path while running (an intro).
// A child's onFocus(f) hears its nearness to s = 0 change (with "focus"), its onGone() when it has faded out to 0.
public sealed partial class LumenPlayer
{
    /// <summary>Layers whose children move along a path (a package's "wheel"), by their sprite and depth.</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), MovieWheel>? Wheels { get; init; }

    private sealed class Wheel(MovieWheel path)
    {
        public MovieWheel Path = path;
    }

    private sealed class WheelSpot
    {
        public double S, Goal, Alpha, AlphaGoal, Out;
        public double? Ease;
        public double Focus = -1;
        public bool Gone;
    }

    private readonly List<DisplayInstance> _wheels = [];

    private Wheel wheelOf(DisplayInstance container)
    {
        if (container.Wheel is { } wheel)
            return wheel;
        var declared = container.Parent is { } parent && Wheels is { } wheels
            && wheels.TryGetValue((parent.CharacterId, container.Depth - TimelineDepthBase), out var found) ? found : MovieWheel.Default;
        container.Wheel = wheel = new Wheel(declared);
        _wheels.Add(container);
        return wheel;
    }

    private WheelSpot? spotOf(DisplayInstance child)
    {
        if (child.Parent is not { } container)
            return null;
        wheelOf(container);
        return child.Spot ??= new WheelSpot();
    }

    private static double arg(IReadOnlyList<Avm1Value> arguments, int index, double fallback) =>
        index < arguments.Count && arguments[index].TryGetNumber(out var number) && double.IsFinite(number) ? number : fallback;

    // wheelTo(s, alpha[, ease]) / wheelSet(s, alpha[, out]) / wheelAt() / wheel({...}): null when the name is none of them.
    private Avm1Value? wheelCall(DisplayInstance clip, string name, IReadOnlyList<Avm1Value> arguments)
    {
        switch (name)
        {
            case "wheelTo" when spotOf(clip) is { } spot:
                spot.Goal = arg(arguments, 0, spot.Goal);
                spot.AlphaGoal = arg(arguments, 1, spot.AlphaGoal);
                spot.Ease = arguments.Count > 2 ? arg(arguments, 2, 0.8) : null;
                spot.Gone = false;
                return Avm1Value.Undefined;
            case "wheelSet" when spotOf(clip) is { } spot:
                spot.S = spot.Goal = arg(arguments, 0, spot.S);
                spot.Alpha = spot.AlphaGoal = arg(arguments, 1, spot.Alpha);
                spot.Out = arg(arguments, 2, 0);
                spot.Gone = false;
                spot.Focus = -1;
                return Avm1Value.Undefined;
            case "wheelAt":
                return clip.Spot is { } at ? at.S : 0d;
            case "wheel":
                var wheel = wheelOf(clip);
                if (arguments.Count > 0 && arguments[0].Object is Avm1Object set)
                {
                    float get(string key, float fallback) =>
                        set.GetProperty(key) is { Found: true } found && found.Value.TryGetNumber(out var number) && double.IsFinite(number)
                            ? (float)number : fallback;
                    var path = wheel.Path;
                    wheel.Path = path with
                    {
                        CenterX = get("x", path.CenterX), CenterY = get("y", path.CenterY), Radius = get("radius", path.Radius),
                        Spacing = Math.Max(1, get("spacing", path.Spacing)), Scale = get("scale", path.Scale),
                        Ease = get("ease", path.Ease), Fade = get("fade", path.Fade), Out = get("out", path.Out),
                        Focus = get("focus", path.Focus),
                    };
                }
                return Avm1Value.Undefined;
            default:
                return null;
        }
    }

    // After the scripts, each tick: every placed child eased toward its place and put on its path.
    private void stepWheels()
    {
        if (_wheels.Count == 0)
            return;
        _wheels.RemoveAll(static container => container.Removed);
        List<(DisplayInstance Clip, string Handler, double Value)>? told = null;
        foreach (var container in _wheels)
        {
            var path = container.Wheel!.Path;
            var children = container.Children.Values;
            for (var index = 0; index < children.Count; index++)
            {
                if (children[index] is not { Removed: false, Spot: { } spot } child)
                    continue;
                var ease = spot.Ease ?? path.Ease;
                spot.S = spot.Goal + (spot.S - spot.Goal) * ease;
                if (Math.Abs(spot.S - spot.Goal) < 0.01) spot.S = spot.Goal;
                spot.Alpha = spot.AlphaGoal + (spot.Alpha - spot.AlphaGoal) * path.Fade;
                if (Math.Abs(spot.Alpha - spot.AlphaGoal) < 0.002) spot.Alpha = spot.AlphaGoal;
                spot.Out *= path.Out;
                if (Math.Abs(spot.Out) < 0.01) spot.Out = 0;
                double x, y, rotation = 0;
                if (path.Arc)
                {
                    var angle = spot.S / path.Spacing;
                    var radius = path.Radius + spot.Out;
                    (x, y) = (path.CenterX + radius * Math.Cos(angle), path.CenterY + radius * Math.Sin(angle));
                    if (path.Rotate) rotation = angle;
                }
                else
                {
                    // Along the direction; out is to its left (a column's rows: out moves them left of the line).
                    x = path.CenterX + path.DirectionX * spot.S + path.DirectionY * spot.Out;
                    y = path.CenterY + path.DirectionY * spot.S - path.DirectionX * spot.Out;
                }
                child.ScriptTransformed = true;
                child.Transform = compose(child.Transform, path.Scale, path.Scale, rotation) with { X = (float)x, Y = (float)y };
                child.Color = child.Color with { Multiply = child.Color.Multiply with { Alpha = (float)spot.Alpha } };
                if (path.Focus > 0)
                {
                    var focus = Math.Max(0, 1 - Math.Abs(spot.S) / path.Focus);
                    if (focus != spot.Focus)
                    {
                        spot.Focus = focus;
                        (told ??= []).Add((child, "onFocus", focus));
                    }
                }
                if (!spot.Gone && spot.AlphaGoal == 0 && spot.Alpha < 0.02)
                {
                    spot.Gone = true;
                    child.Visible = false;
                    (told ??= []).Add((child, "onGone", 0));
                }
            }
        }
        if (told is null)
            return;
        foreach (var (clip, handler, value) in told)
            if (!clip.Removed && readMember(clip, handler) is { Found: true, Value.Object: Avm1FunctionValue function })
            {
                function.ProfileName ??= handler;
                invokeFunction(clip, function, clip, handler == "onFocus" ? [value] : []);
            }
        drainActions();
    }
}
