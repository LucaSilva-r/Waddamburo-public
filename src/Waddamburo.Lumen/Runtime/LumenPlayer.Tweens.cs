namespace Waddamburo.Lumen.Runtime;

// Tweens a script starts on a clip instead of counting frames itself: clip.tween({_x: 360, _alpha: 0}, 24, "out",
// onDone) moves each property from where it is to its target over that many ticks (ease: "linear", "in", "out",
// "inOut"; cubic), then calls onDone. A new tween of a property replaces the one under way; clip.stopTweens() stops
// them all. Stepped once a tick after the scripts (LumenPlayer.declared), as a script writing the property would.
public sealed partial class LumenPlayer
{
    private sealed class Tween
    {
        public required DisplayInstance Clip;
        public required string Property;
        public required double From, To;
        public required int Frames;
        public required string Ease;
        public int Done;
        public Avm1FunctionValue? OnDone;
    }

    private static readonly HashSet<string> Tweenable = new(StringComparer.Ordinal)
        { "_x", "_y", "_xscale", "_yscale", "_rotation", "_alpha", "_width", "_height" };

    private readonly List<Tween> _tweens = [];

    private Avm1Value tween(DisplayInstance clip, IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments.Count < 2 || arguments[0].Object is not Avm1Object targets || !arguments[1].TryGetNumber(out var frames))
            return false;
        var ease = arguments.Count > 2 && arguments[2].String is { } named ? named : "linear";
        var onDone = arguments.Count > 3 ? arguments[3].Object as Avm1FunctionValue : null;
        Tween? last = null;
        foreach (var (property, value) in targets.Properties)
        {
            if (!Tweenable.Contains(property) || !value.TryGetNumber(out var to) || !double.IsFinite(to))
                continue;
            _tweens.RemoveAll(each => ReferenceEquals(each.Clip, clip) && each.Property == property);
            var from = toNumber(readMember(clip, property).Value);
            _tweens.Add(last = new Tween
            {
                Clip = clip, Property = property, From = double.IsFinite(from) ? from : to, To = to,
                Frames = Math.Max(1, (int)Math.Round(frames)), Ease = ease,
            });
        }
        // One call back for the whole tween: on its last property.
        if (last is not null)
            last.OnDone = onDone;
        return last is not null;
    }

    private Avm1Value stopTweens(DisplayInstance clip)
    {
        _tweens.RemoveAll(each => ReferenceEquals(each.Clip, clip));
        return Avm1Value.Undefined;
    }

    private void stepTweens()
    {
        if (_tweens.Count == 0)
            return;
        List<Tween>? finished = null;
        foreach (var each in _tweens.ToArray())
        {
            if (each.Clip.Removed)
            {
                _tweens.Remove(each);
                continue;
            }
            each.Done++;
            var t = Math.Min(1.0, (double)each.Done / each.Frames);
            var eased = each.Ease switch
            {
                "in" => t * t * t,
                "out" => 1 - Math.Pow(1 - t, 3),
                "inOut" => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2,
                _ => t,
            };
            writeMember(each.Clip, each.Property, each.From + (each.To - each.From) * eased);
            if (t >= 1)
            {
                _tweens.Remove(each);
                (finished ??= []).Add(each);
            }
        }
        if (finished is null)
            return;
        foreach (var each in finished)
            if (each.OnDone is { } onDone)
                invokeFunction(_root, onDone, each.Clip, [], _activeContext);
        drainActions();
    }
}
