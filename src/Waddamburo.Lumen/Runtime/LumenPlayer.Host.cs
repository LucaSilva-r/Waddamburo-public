using System.Globalization;
using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// What the host asks of a movie: fill slots and overlays, callbacks and script calls, frames and labels, clips
// found by path, their values read and written.
public sealed partial class LumenPlayer
{
    /// <summary>
    /// Maps one authored fill-zero clip name to a host-owned texture surface. "ancestor/name" maps it only
    /// under the clip named ancestor (e.g. one board of several that each carry the same slot names).
    /// </summary>
    public void SetNativeFill(string instanceName, LumenNativeSurfaceKey surface) => setFill(instanceName, surface, shapeColor: false);

    /// <summary>A native fill tinted by the colour its shape is filled with (Nijiiro's movies darken the Don so).</summary>
    public void SetTintedNativeFill(string instanceName, LumenNativeSurfaceKey surface) => setFill(instanceName, surface, shapeColor: true);

    private void setFill(string instanceName, LumenNativeSurfaceKey surface, bool shapeColor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        used(true, "fill", instanceName);
        if (_nativeFills.TryAdd(instanceName, new NativeFillBinding(surface, null, shapeColor)))
            _scopedFills += instanceName.Contains('/') ? 1 : 0;
        else
            _nativeFills[instanceName] = new NativeFillBinding(surface, null, shapeColor);
    }

    public void SetNativeFill(
        string instanceName,
        LumenNativeSurfaceKey surface,
        LumenNativeSurfacePlacement placement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        if (!float.IsFinite(placement.X) || !float.IsFinite(placement.Y)
            || !float.IsFinite(placement.Width) || placement.Width <= 0
            || !float.IsFinite(placement.Height) || placement.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(placement));
        }
        used(true, "fill", instanceName);
        _nativeFills[instanceName] = new NativeFillBinding(surface, placement);
    }

    /// <summary>
    /// Diagnostics (F4 in the game window): quads carry <see cref="LumenRenderQuad.Source"/>, what drew
    /// them. Off by default: building the strings every frame is not free.
    /// </summary>
    public static bool Inspect { get; set; }

    /// <summary>This player stands in for a movie that exists nowhere: empty, and it accepts any callback.</summary>
    public bool StandIn { get; init; }

    /// <summary>Clips anchored to a stage edge, by their holder's character id and their depth (a package's "anchor").</summary>
    public IReadOnlyDictionary<(uint Sprite, long Depth), Rendering.LumenAnchor>? ClipAnchors { get; init; }

    /// <summary>9-sliced shapes by character id: insets from each side, in the shape's units (a package's "slice").</summary>
    public IReadOnlyDictionary<uint, (float Left, float Top, float Right, float Bottom)>? ShapeSlices { get; init; }

    /// <summary>
    /// Sliced shapes with a picture under their frame (a board's pattern), by character id: its texture, its own size and
    /// how far in from the shape's sides it lies, in units. Shown at its own size about the shape's middle, never stretched:
    /// one larger than it repeats it, or scales it up evenly.
    /// </summary>
    public IReadOnlyDictionary<uint, ShapeFill>? ShapeFills { get; init; }

    /// <summary>A sliced shape's picture (<see cref="ShapeFills"/>).</summary>
    public readonly record struct ShapeFill(uint Texture, float Width, float Height, float Inset, bool Repeats);

    /// <summary>Where the scene holds this movie (its layer's anchor): its clips' anchors are kept to the stage's edges.</summary>
    public Rendering.LumenAnchor SceneAnchor { get; set; }

    /// <summary>How wide the scene draws this movie (its layer's horizontal scale): its clips' anchors are in stage units.</summary>
    public float SceneScale { get; set; } = 1;

    /// <summary>Optional local placement adjustment after interpolation, leaving timeline state intact.</summary>
    public Func<string, LumenMatrix, LumenMatrix>? AdjustClipPlacement { get; set; }

    /// <summary>Where the scene draws this movie's origin across (its layer's place, before its anchor).</summary>
    public float SceneX { get; set; }

    /// <summary>The archive a scene loaded this movie from; its <see cref="Name"/> there may be only its role.</summary>
    public string? Archive { get; set; }

    /// <summary>The movie this player runs (for <see cref="Inspect"/>).</summary>
    public string? Name
    {
        get;
        set
        {
            field = value;
            flushEdges();
        }
    }

    private long _tick;
    // Crossings made before the host named the movie (its first frame runs in the constructor).
    private List<(long Tick, string Kind, string Text)>? _unnamedEdges;
    private Dictionary<string, string>? _edgeResults;

    private void edge(string kind, string text)
    {
        if (!LumenEdgeLog.Enabled)
            return;
        if (Name is null && _tick == 0)
            (_unnamedEdges ??= []).Add((_tick, kind, text));
        else
            LumenEdgeLog.Write(_tick, Name ?? "movie", kind, text);
    }

    private void flushEdges()
    {
        if (_unnamedEdges is not { } pending)
            return;
        _unnamedEdges = null;
        foreach (var (tick, kind, text) in pending)
            LumenEdgeLog.Write(tick, Name ?? "movie", kind, text);
    }

    // Something the host addresses inside the movie by name: written when its result changes only.
    // (The name is put together here, so nothing is built while recording is off.)
    private T used<T>(T result, string operation, string name, string? member = null)
    {
        if (!LumenEdgeLog.Enabled)
            return result;
        var what = member is null ? $"{operation} {name}" : $"{operation} {name}{member}";
        var text = result switch
        {
            null => "null",
            LumenHostValue value => describe(value),
            DisplayInstance => "clip",
            Avm1Object or Dictionary<string, Avm1Value> => "object",
            _ => Convert.ToString(result, CultureInfo.InvariantCulture) ?? "",
        };
        if (!(_edgeResults ??= new(StringComparer.Ordinal)).TryGetValue(what, out var last) || last != text)
        {
            _edgeResults[what] = text;
            edge("use", $"{what} -> {text}");
        }
        return result;
    }

    private DisplayInstance? hostFind(string path, string what)
    {
        var instance = findInstance(path);
        used(instance is not null, what, path);
        return instance;
    }

    private static string describe(IEnumerable<LumenHostValue> arguments) => string.Join(", ", arguments.Select(describe));

    // "movie: texture 259 — character 694 in 696 'icon' frame 3 < 744 < root".
    private string describe(DisplayInstance instance, string what)
    {
        var chain = new List<string>();
        for (var node = instance; node is not null; node = node.Parent)
            chain.Add(node.Name.Length == 0 ? $"#{node.CharacterId}" : $"#{node.CharacterId} '{node.Name}'");
        return $"{Name ?? "movie"}: {what}, frame {instance.Frame}: {string.Join(" < ", chain)}";
    }

    // Fills set as "ancestor/slot" (see SetNativeFill) apply under that ancestor only, before the plain slot.
    private int _scopedFills;

    private NativeFillBinding? scopedFill(DisplayInstance instance, string slot)
    {
        if (_scopedFills == 0)
            return null;
        // "ancestor/slot" built on the stack and looked up as a span: this runs for every fill quad, every frame.
        var lookup = _nativeFills.GetAlternateLookup<ReadOnlySpan<char>>();
        Span<char> name = stackalloc char[256];
        for (var ancestor = instance.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            var length = ancestor.Name.Length + 1 + slot.Length;
            if (ancestor.Name.Length == 0 || length > name.Length)
                continue;
            ancestor.Name.CopyTo(name);
            name[ancestor.Name.Length] = '/';
            slot.CopyTo(name[(ancestor.Name.Length + 1)..]);
            if (lookup.TryGetValue(name[..length], out var fill))
                return fill;
        }
        return null;
    }

    public bool RemoveNativeFill(string instanceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        var removed = _nativeFills.Remove(instanceName);
        if (removed && instanceName.Contains('/'))
            _scopedFills--;
        return removed;
    }

    public bool TryInvokeCallback(string name, IReadOnlyList<LumenHostValue> arguments) =>
        TryInvokeCallback(name, arguments, out _);

    /// <summary>Calls an exported callback and hands back what it returned (song_select's GetSession).</summary>
    public bool TryInvokeCallback(string name, IReadOnlyList<LumenHostValue> arguments, out LumenHostValue result)
    {
        result = LumenHostValue.Undefined;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(arguments);
        // A stand-in for a movie that does not exist takes every call and answers undefined.
        if (StandIn && !_callbacks.ContainsKey(name))
            return true;
        if (!_callbacks.TryGetValue(name, out var callback))
        {
            if (LumenEdgeLog.Enabled)
                edge("in", $"{name}({describe(arguments)}) -> (no such callback)");
            return false;
        }
        // Every tick for some hosts: a plain loop (the array stays: the callee may keep its arguments).
        var converted = arguments.Count == 0 ? [] : new Avm1Value[arguments.Count];
        for (var index = 0; index < converted.Length; index++)
            converted[index] = fromHostValue(arguments[index]);
        var call = invokeFunction(
            callback.Instance,
            callback.Function,
            callback.ThisValue,
            converted,
            _activeContext);
        if (!call.Found)
            return false;
        result = toHostValue(call.Value);
        if (LumenEdgeLog.Enabled)
            edge("in", $"{name}({describe(arguments)}) -> {describe(result)}");
        drainActions();
        return true;
    }

    /// <summary>
    /// Calls a script method on the object at <paramref name="targetPath"/> (as <see cref="ReadScriptValue"/>
    /// finds it), for authored helpers the movie exports no callback for. False when either is missing.
    /// </summary>
    public bool TryCallScriptMethod(string targetPath, string method, IReadOnlyList<LumenHostValue> arguments)
    {
        ArgumentNullException.ThrowIfNull(targetPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(arguments);
        // A script object, or a clip (a class registered on it gives its methods through its prototype).
        var target = readScriptValue(targetPath);
        var function = target switch
        {
            Avm1Object script => script.GetProperty(method).Value.Object,
            DisplayInstance clip => clip.ScriptPrototype?.GetProperty(method).Value.Object,
            _ => null,
        };
        if (LumenEdgeLog.Enabled)
            edge("call", $"{targetPath}.{method}({describe(arguments)}){(function is Avm1FunctionValue ? "" : " -> (missing)")}");
        if (target is null || function is not Avm1FunctionValue callable)
            return false;
        var invoked = invokeFunction(_root, callable, Avm1Value.Of(target), arguments.Select(fromHostValue).ToArray(), _activeContext).Found;
        if (invoked)
            drainActions();
        return invoked;
    }

    /// <summary>
    /// Wraps a script method of the object at <paramref name="targetPath"/> (set on that object, so a
    /// class prototype wraps every instance's): <paramref name="host"/> gets each call's arguments and a
    /// delegate that runs the original (with the real this) and returns its result. False when the
    /// object or method is missing.
    /// </summary>
    public bool TryWrapScriptMethod(string targetPath, string method,
        Func<LumenHostCall, Func<LumenHostValue>, LumenHostValue> host)
    {
        ArgumentNullException.ThrowIfNull(targetPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(host);
        if (readScriptValue(targetPath) is not Avm1Object target
            || target.GetProperty(method).Value.Object is not Avm1FunctionValue original)
            return used(false, "wrap", targetPath, "." + method);
        used(true, "wrap", targetPath, "." + method);
        target.Properties[method] = new Avm1MethodWrapper((self, arguments) => new Avm1Lookup(true, fromHostValue(host(
            new LumenHostCall([.. arguments.Select(toHostValue)]),
            () => toHostValue(invokeFunction(_root, original, self, arguments, _activeContext).Value)))));
        return true;
    }

    /// <summary>
    /// Calls a script method without arguments on the object at <paramref name="targetPath"/> and returns
    /// its result, or the result's <paramref name="member"/>, when that is a number; null otherwise.
    /// For polling authored state the movie reports to no callback (e.g. Song Select's folder cursor).
    /// </summary>
    public double? CallScriptNumber(string targetPath, string method, string? member = null, params double[] arguments)
    {
        ArgumentNullException.ThrowIfNull(targetPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        var what = LumenEdgeLog.Enabled ? $".{method}({string.Join(", ", arguments)}){(member is null ? "" : "." + member)}" : "";
        if (readScriptValue(targetPath) is not Avm1Object target
            || target.GetProperty(method).Value.Object is not Avm1FunctionValue function)
            return used((double?)null, "call", targetPath, what);
        var result = invokeFunction(_root, function, target, [.. arguments.Select(static argument => (Avm1Value)argument)], _activeContext).Value;
        if (member is not null)
            result = result.Object is Avm1Object returned ? returned.GetProperty(member).Value : Avm1Value.Undefined;
        return used(result.TryGetNumber(out var number) ? number : (double?)null, "call", targetPath, what);
    }

    public void Advance()
        => Advance(LumenInputSnapshot.Empty);

    // TryFastForward already recorded the transforms this tick's interpolation starts from.
    private bool _tickSnapshotTaken;

    public void Advance(LumenInputSnapshot inputSnapshot)
    {
        ArgumentNullException.ThrowIfNull(inputSnapshot);
        if (Resting)
            return;
        if (!LumenScriptProfiler.Enabled)
        {
            advance(inputSnapshot);
            return;
        }
        var timed = LumenScriptProfiler.EnterMovie(Name);
        try { advance(inputSnapshot); }
        finally { if (timed) LumenScriptProfiler.Exit(); }
    }

    private void advance(LumenInputSnapshot inputSnapshot)
    {
        _inputSnapshot = inputSnapshot;
        flushEdges();
        _tick++;
        // A clip run ahead for this tick already recorded where the tick's motion starts.
        if (!_tickSnapshotTaken)
            snapshotInstances(_root);
        _tickSnapshotTaken = false;
        advanceSubtree(_root, queueActions: true);
        drainActions();
        dispatchEnterFrameHandlers();
        drainActions();
        advanceLoadedMovies(inputSnapshot);
        declared();
        if (_tweenCut)
        {
            _tweenCut = false;
            snapshotInstances(_root);
        }
    }

    // Wd.request("tween.cut"): this tick draws as the scripts left it, no tween from the last (a list laid out anew).
    private bool _tweenCut;

    private string? cutTween()
    {
        _tweenCut = true;
        return null;
    }

    /// <summary>The skin shader the whole movie draws with (a clip's <c>_shader</c>, on the root).</summary>
    public void SetShader(string name) => _root.Shader = new(name, default, default);

    // Wd.request("text.draw"): text in one of the skin's styles, in a box centred on a script's clip of that name.
    private string? drawText(LumenHostValue[] arguments)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Text } clip, { Kind: LumenHostValueKind.Text } text, { Kind: LumenHostValueKind.Text } style,
                { Kind: LumenHostValueKind.Number } wide, { Kind: LumenHostValueKind.Number } tall]
            || clip.AsString().Length == 0)
            return "text.draw takes a clip, a text, a style and the box's width and height";
        var (width, height) = ((float)wide.AsNumber(), (float)tall.AsNumber());
        if (width is not (> 0 and < 10000) || height is not (> 0 and < 10000))
            return $"text.draw has no box of {width} x {height}";
        var settings = LumenTextSurface.SettingsId(new System.Text.Json.Nodes.JsonObject { ["style"] = style.AsString() }.ToJsonString());
        var margin = LumenTextSurface.Margin?.Invoke(settings) ?? 0;
        SetNativeFill(clip.AsString(), LumenTextSurface.Key(text.AsString(), width, height, 24, 'l', 0, settings),
            new(-width / 2 - margin, -height / 2 - margin, width + 2 * margin, height + 2 * margin));
        return null;
    }

    private readonly List<DisplayInstance> _loadedClips = [];
    private readonly List<(Avm1Object Listener, DisplayInstance Target)> _pendingLoadInits = [];

    private void advanceLoadedMovies(LumenInputSnapshot inputSnapshot)
    {
        _loadedClips.RemoveAll(static clip => clip.Removed || clip.LoadedMovie is null);
        foreach (var clip in _loadedClips.ToArray())
            clip.LoadedMovie!.Player.Advance(inputSnapshot);
        // Flash calls onLoadInit once the loaded movie's first frame has run.
        var pending = _pendingLoadInits.ToArray();
        _pendingLoadInits.Clear();
        foreach (var (listener, target) in pending)
            if (listener.GetProperty("onLoadInit").Value.Object is Avm1FunctionValue onLoadInit)
                invokeFunction(_root, onLoadInit, listener, [Avm1Value.Of(target)], _activeContext);
        if (pending.Length != 0)
            drainActions();
    }

    /// <summary>A method called on a clip holding a loaded movie: its root function or callback.</summary>
    private static Avm1Lookup callLoadedMovie(LumenPlayer child, string name, IReadOnlyList<Avm1Value> arguments)
    {
        var converted = arguments.Select(toHostValue).ToArray();
        if (child._root.Variables.GetValueOrDefault(name).Object is Avm1FunctionValue function)
        {
            if (LumenEdgeLog.Enabled)
                child.edge("in", $"{name}({describe(converted)}) (root function, from the loading movie)");
            var result = child.invokeFunction(child._root, function, child._root,
                [.. converted.Select(fromHostValue)], child._activeContext);
            child.drainActions();
            return new Avm1Lookup(true, fromHostValue(toHostValue(result.Value)));
        }
        return new Avm1Lookup(child.TryInvokeCallback(name, converted), Avm1Value.Undefined);
    }

    public void Seek(int frame)
    {
        var timeline = _sprites[_root.CharacterId];
        if ((uint)frame >= (uint)timeline.Frames.Length)
            throw new ArgumentOutOfRangeException(nameof(frame));

        seekCore(frame, _root.Playing);
    }

    /// <summary>A new player of the same movie (no host binding or package data): a second copy to play alongside.</summary>
    public LumenPlayer CreateCopy() => new(_movie, StageWidth, StageHeight);

    public void GotoFrame(int frame, bool play)
    {
        if (LumenEdgeLog.Enabled)
            edge("root", $"GotoFrame({frame}, {play})");
        var timeline = _sprites[_root.CharacterId];
        if ((uint)frame >= (uint)timeline.Frames.Length)
            throw new ArgumentOutOfRangeException(nameof(frame));

        if (frame == _root.Frame)
            _root.Playing = play;
        else if (frame > _root.Frame && _root.Frame >= 0 && unchangedUntil(timeline, frame) && still(_root))
        {
            // Nothing placed, moved, removed or run on the way and nothing below that animates or was touched: the
            // seek would rebuild exactly what is there (the note faces, every tick: their loops change every 10 frames).
            _pendingActions.Clear();
            _root.Frame = frame;
            _root.Playing = play;
            snapshotInstances(_root);
        }
        else
            seekCore(frame, play);
    }

    // No command between the root's frame and frame (inclusive) that changes the display or runs a script.
    private bool unchangedUntil(SpriteTimeline timeline, int frame)
    {
        for (var at = _root.Frame + 1; at <= frame; at++)
            foreach (var command in timeline.Frames[at])
                if (command.Kind is LmbCommandKind.PlaceObject or LmbCommandKind.RemoveObject or LmbCommandKind.DoAction)
                    return false;
        return true;
    }

    // Below instance only what its timeline placed, untouched by scripts and the host, with no timeline of its own
    // that plays on or runs a script: a restore would put back the same.
    private bool still(DisplayInstance instance)
    {
        foreach (var child in childrenOf(instance))
        {
            if (child.Removed)
                continue;
            if (!child.FromTimeline || child.ScriptTransformed || child.ScriptColored || child.HiddenByHost)
                return false;
            if (_sprites.TryGetValue(child.CharacterId, out var timeline))
            {
                if (timeline.Frames.Length > 1)
                    return false;
                if (timeline.Frames.Length == 1)
                    foreach (var command in timeline.Frames[0])
                        if (command.Kind == LmbCommandKind.DoAction)
                            return false;
            }
            if (!still(child))
                return false;
        }
        return true;
    }

    public void GotoLabel(string label, bool play)
    {
        if (LumenEdgeLog.Enabled)
            edge("root", $"GotoLabel({label}, {play})");
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var timeline = _sprites[_root.CharacterId];
        if (!timeline.Labels.TryGetValue(label, out var frame))
        {
            // A stand-in (a movie with no free version yet) has no labels: the engine's seeks are no-ops on it.
            if (StandIn)
                return;
            throw new KeyNotFoundException($"Label '{label}' is not defined on root character {_root.CharacterId}.");
        }
        GotoFrame(frame, play);
    }

    public void Play() => _root.Playing = true;

    public void Stop() => _root.Playing = false;

    /// <summary>Keep the movie's exports and scripts for a layer that supplies its own stage.</summary>
    public void ClearStage()
    {
        Stop();
        clearChildren(_root);
    }

    /// <summary>Seeks an explicitly named child path without exposing runtime objects.</summary>
    public bool TryGotoLabel(string instancePath, string label, bool play = true)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        // A stand-in takes every seek, like every call (see TryInvokeCallback).
        if (StandIn)
            return true;
        var instance = findInstance(instancePath);
        if (instance is null || !_sprites.TryGetValue(instance.CharacterId, out var timeline)
            || !timeline.Labels.TryGetValue(label, out var frame))
        {
            if (LumenEdgeLog.Enabled)
                edge("goto", $"{instancePath} '{label}' -> (missing)");
            return false;
        }
        if (LumenEdgeLog.Enabled)
            edge("goto", $"{instancePath} '{label}'{(play ? "" : " stop")}");
        jumpInstance(instance, frame, play);
        drainActions();
        snapshotInstances(instance);
        return true;
    }

    /// <summary>Seeks a named clip to a zero-based frame (a script's gotoAndStop(n) is frame n - 1).</summary>
    public bool TryGotoFrame(string instancePath, int frame, bool play = true)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        var instance = hostFind(instancePath, "frame");
        if (instance is null || !_sprites.TryGetValue(instance.CharacterId, out var timeline)
            || frame < 0 || frame >= timeline.Frames.Length)
            return false;
        jumpInstance(instance, frame, play);
        drainActions();
        snapshotInstances(instance);
        return true;
    }

    /// <summary>Length of a clip timeline. An empty path addresses the root.</summary>
    public int InstanceFrameCount(string path) =>
        findInstance(path) is { } clip && _sprites.TryGetValue(clip.CharacterId, out var timeline) ? timeline.Frames.Length : 0;

    /// <summary>The frame a named clip is on and whether it is playing; null when there is no such clip.</summary>
    public (int Frame, bool Playing)? InstanceFrame(string instancePath)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        return hostFind(instancePath, "frame") is { } instance ? (instance.Frame, instance.Playing) : null;
    }

    /// <summary>
    /// Whether a named clip and its ancestors are present and visible to script and host visibility controls.
    /// Alpha is ignored: a transparent panel can already own input while its fade-in plays.
    /// </summary>
    public bool IsInstanceVisible(string instancePath)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        var instance = findInstance(instancePath);
        if (instance is null) return false;
        for (var current = instance; current is not null; current = current.Parent)
            if (current.Removed || !current.Visible || current.HiddenByHost) return false;
        return true;
    }

    /// <summary>The frame a label names on a named clip's timeline.</summary>
    public bool TryGetLabelFrame(string instancePath, string label, out int frame)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        frame = 0;
        return hostFind(instancePath, "label") is { } instance && _sprites.TryGetValue(instance.CharacterId, out var timeline)
            && timeline.Labels.TryGetValue(label, out frame);
    }

    /// <summary>
    /// Runs a named clip ahead of the rest of the movie, until it is on <paramref name="frame"/>: each
    /// step is a whole frame for the clip and everything in it (timelines, frame scripts, enter-frame
    /// handlers), so its animations stay consistent with each other; a script that stops the clip or moves
    /// its playhead ends it. Call it before <see cref="Advance(LumenInputSnapshot)"/>: the tick then
    /// interpolates from where the clip was shown last, through the frames run here.
    /// False when the clip is missing, stopped, or already there.
    /// </summary>
    public bool TryFastForward(string instancePath, int frame)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        var instance = hostFind(instancePath, "frame");
        if (instance is null || !instance.Playing || !_sprites.TryGetValue(instance.CharacterId, out var timeline)
            || frame <= instance.Frame || frame >= timeline.Frames.Length)
            return false;
        if (!_tickSnapshotTaken)
            snapshotInstances(_root);
        _tickSnapshotTaken = true;
        while (instance.Playing && !instance.Removed && instance.Frame < frame)
        {
            var next = instance.Frame + 1;
            advanceSubtree(instance, queueActions: true);
            drainActions();
            dispatchEnterFrameHandlers(instance);
            drainActions();
            if (instance.Frame != next)
                break;
        }
        return true;
    }

    /// <summary>Sets the alpha of a named clip that a native scene callback controls.</summary>
    public bool TrySetInstanceAlpha(string instancePath, float alpha)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        if (!float.IsFinite(alpha) || alpha is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(alpha));
        var instance = hostFind(instancePath, "alpha");
        if (instance is null)
            return false;
        instance.Color = instance.Color with
        {
            Multiply = instance.Color.Multiply with { Alpha = alpha },
        };
        snapshotInstances(instance);
        return true;
    }

    /// <summary>Sets the colour a named clip is multiplied by, keeping its alpha.</summary>
    public bool SetInstanceTint(string instancePath, float red, float green, float blue)
    {
        if (hostFind(instancePath, "tint") is not { } instance)
            return false;
        instance.Color = instance.Color with { Multiply = new(red, green, blue, instance.Color.Multiply.Alpha) };
        snapshotInstances(instance);
        return true;
    }

    /// <summary>Uniform render scale around a clip's origin, independent of timeline changes. One restores it.</summary>
    public bool SetInstanceRenderScale(string instancePath, float scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        if (!float.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale));
        if (hostFind(instancePath, "scale") is not { } instance) return false;
        instance.HostRenderScale = scale;
        return true;
    }

    // Clips the host has offset (SetInstanceOffset), and by how much: added on top of where their timeline places them.
    // ponytail: entries of clips the timeline removed stay until the host sets their offset back to (0, 0).
    private readonly Dictionary<DisplayInstance, (float X, float Y, float StretchX)> _hostOffsets = [];

    /// <summary>
    /// Moves a named clip by (x, y) in its parent's space on top of its own placement: its timeline keeps animating it
    /// (a clip that scales in still does), moved. (0, 0) puts it back. Absolute, not cumulative.
    /// </summary>
    public bool SetInstanceOffset(string instancePath, float x, float y) => SetInstanceOffset(instancePath, x, y, 1);

    /// <summary>The same, also stretched by <paramref name="stretchX"/> along its own x axis (a roll's body).</summary>
    public bool SetInstanceOffset(string instancePath, float x, float y, float stretchX)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        if (hostFind(instancePath, "offset") is not { } instance)
            return false;
        var old = _hostOffsets.TryGetValue(instance, out var set) ? set : (X: 0f, Y: 0f, StretchX: 1f);
        if (old == (x, y, stretchX))
            return true;
        var ratio = stretchX / old.StretchX;
        instance.Transform = instance.Transform with
        {
            M11 = instance.Transform.M11 * ratio, M12 = instance.Transform.M12 * ratio,
            X = instance.Transform.X + x - old.X, Y = instance.Transform.Y + y - old.Y,
        };
        if (x == 0 && y == 0 && stretchX == 1) _hostOffsets.Remove(instance);
        else _hostOffsets[instance] = (x, y, stretchX);
        return true;
    }

    /// <summary>
    /// Reads a script variable or named clip by dotted path from the root (e.g. "main.isAllEnd"), as the game
    /// polls movie state. Null when any step is missing.
    /// </summary>
    private readonly Dictionary<string, string[]> _scriptPaths = new(StringComparer.Ordinal);

    private static DisplayInstance? childNamed(DisplayInstance instance, string name)
    {
        var children = instance.Children.Values;
        for (var index = 0; index < children.Count; index++)
            if (children[index].Name == name)
                return children[index];
        return null;
    }

    public object? ReadScriptValue(string path) => used(readScriptValue(path), "read", path);

    private object? readScriptValue(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        // Hosts read the same paths every tick: split once.
        if (!_scriptPaths.TryGetValue(path, out var parts))
            _scriptPaths[path] = parts = path.Split('.');
        // "_global.x" starts at the script globals, anything else at the root timeline.
        var global = parts[0] == "_global";
        object? value = global ? _globals.GetValueOrDefault("_global").Object : _root;
        for (var index = global ? 1 : 0; index < parts.Length; index++)
        {
            var part = parts[index];
            value = value switch
            {
                DisplayInstance instance => instance.Variables.TryGetValue(part, out var own) && !own.IsNull ? own.Boxed : childNamed(instance, part),
                Avm1ArrayObject array => array.GetIndexedProperty(part) is { Found: true } element ? element.Value.Boxed : null,
                Avm1Object script => script.Properties.TryGetValue(part, out var property) ? property.Boxed : null,
                Dictionary<string, Avm1Value> globals => globals.TryGetValue(part, out var fromGlobals) ? fromGlobals.Boxed : null,
                _ => null,
            };
            if (value is null) return null;
        }
        return value;
    }

    /// <summary>
    /// Writes a primitive (number, string, bool) to a script variable by dotted path, as
    /// <see cref="ReadScriptValue"/> reads it (array elements by index). False when the parent is missing.
    /// </summary>
    public bool TryWriteScriptValue(string path, object value)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (value is not (double or string or bool))
            throw new ArgumentException("Only numbers, strings and booleans cross into script.", nameof(value));
        var split = path.LastIndexOf('.');
        if (split <= 0)
            return false;
        var name = path[(split + 1)..];
        used(value, "write", path);
        var written = Avm1Value.Of(value);
        switch (readScriptValue(path[..split]))
        {
            case DisplayInstance instance:
                writeVariable(instance, name, written);
                return true;
            case Avm1ArrayObject array:
                return array.TrySetIndexedProperty(name, written, _limits.MaxStackValues);
            case Avm1Object script:
                script.Properties[name] = written;
                return true;
            case Dictionary<string, Avm1Value> globals:
                globals[name] = written;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether an explicitly named child path exists and its timeline is playing.</summary>
    public bool IsInstancePlaying(string instancePath)
    {
        ArgumentNullException.ThrowIfNull(instancePath);
        return hostFind(instancePath, "playing")?.Playing == true;
    }

    /// <summary>Diagnostic dump of the display list (name, character, frame/label, playing, visible).</summary>
    public IEnumerable<string> DescribeDisplayList()
    {
        var lines = new List<string>();
        void visit(DisplayInstance instance, int level)
        {
            var label = _sprites.TryGetValue(instance.CharacterId, out var timeline)
                ? timeline.Labels.Where(pair => pair.Value <= instance.Frame).OrderByDescending(pair => pair.Value)
                    .Select(pair => pair.Key).FirstOrDefault() : null;
            lines.Add($"{new string(' ', 2 * level)}{(instance.Name.Length > 0 ? instance.Name : "-")} ch={instance.CharacterId} "
                + $"frame={instance.Frame}{(label is null ? "" : $"({label})")}{(instance.Playing ? " playing" : "")}"
                + $"{(instance.Visible ? "" : " HIDDEN")} a={instance.Color.Multiply.Alpha:0.##} at=({instance.Transform.X:0},{instance.Transform.Y:0})");
            foreach (var child in childrenOf(instance))
                visit(child, level + 1);
        }
        visit(_root, 0);
        return lines;
    }

    /// <summary>Keeps the whole movie from being drawn (it still runs), e.g. a scene's layer the game has finished with.</summary>
    public bool Hidden
    {
        get => _root.HiddenByHost;
        set => _root.HiddenByHost = value;
    }

    /// <summary>Holds the whole movie where it is: <see cref="Advance()"/> does nothing. For one out of sight with nothing to do.</summary>
    public bool Resting { get; set; }

    /// <summary>Keeps a clip from being drawn whatever its script does with _visible, until asked otherwise.</summary>
    public bool SetInstanceHidden(string instancePath, bool hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instancePath);
        if (hostFind(instancePath, "hidden") is not { } instance)
            return false;
        instance.HiddenByHost = hidden;
        return true;
    }

    /// <summary>Mounts or clears a nested movie player on a named clip slot (for host-driven LoadMovie).</summary>
    public bool SetInstanceLoadedMovie(string instancePath, LumenLoadedMovie? movie)
        => SetInstanceLoadedMovie(instancePath, movie, out _);

    /// <summary>Mounts or clears a nested movie player on a named clip slot and outputs its canonical slash-separated path.</summary>
    public bool SetInstanceLoadedMovie(string instancePath, LumenLoadedMovie? movie, out string canonicalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instancePath);
        if (hostFind(instancePath, "loadedMovie") is not { } instance)
        {
            canonicalPath = "";
            return false;
        }
        instance.LoadedMovie = movie;
        if (movie is not null)
        {
            if (!_loadedClips.Contains(instance))
                _loadedClips.Add(instance);
        }
        else
        {
            _loadedClips.Remove(instance);
        }
        var segments = new List<string>();
        for (var cur = instance; cur is not null && !ReferenceEquals(cur, _root); cur = cur.Parent)
            if (cur.Name.Length > 0)
                segments.Add(cur.Name);
        segments.Reverse();
        canonicalPath = string.Join('/', segments);
        return true;
    }

    // A timeline may replace a labelled clip after the host has populated it. Match its direct child
    // by both names so sibling clips sharing the same text symbol can carry different labels.
    private Dictionary<(string Clip, string Field), (string Text, int? Settings)>? _clipLabels;

    /// <summary>Supplies text for all current and future instances of a field in a named clip.</summary>
    public void SetClipLabel(string clip, string field, string text, int? settings = null) =>
        (_clipLabels ??= [])[(clip, field)] = (text, settings);

    /// <summary>Sets the <c>text</c> variable on a named dynamic text field instance (or its first descendant text field).</summary>
    public bool SetInstanceText(string instancePath, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instancePath);
        ArgumentNullException.ThrowIfNull(text);
        if (hostFind(instancePath, "text") is not { } instance)
            return false;
        var target = findTextTarget(instance);
        if (target is null)
            return false;
        target.Variables["text"] = text;
        return true;
    }

    /// <summary>Overrides a dynamic field's presentation without changing other instances of its symbol.</summary>
    public bool SetInstanceTextStyle(string path, uint? fill = null, uint? border = null, float? size = null)
    {
        if (findInstance(path) is not { } clip || findTextTarget(clip) is not { TextDrawing: { } field } target)
            return false;
        if (size is > 0 && float.IsFinite(size.Value))
            target.TextSize = size;
        if (fill.HasValue || border.HasValue)
        {
            var html = field.HtmlStringIndex < _movie.Strings.Length ? _movie.Strings[(int)field.HtmlStringIndex].Value : "";
            var own = fieldText(field, html);
            var json = LumenTextSurface.Settings(target.TextStyle ?? own.Settings);
            var style = System.Text.Json.Nodes.JsonNode.Parse(json ?? "{}")!.AsObject();
            if (style["layers"] is System.Text.Json.Nodes.JsonArray { Count: > 0 } layers)
            {
                if (fill is { } ink) layers[^1]!["color"] = $"#{ink:x6}";
                if (border is { } outline && layers.Count > 1) layers[0]!["color"] = $"#{outline:x6}";
            }
            else if (fill is { } colour)
                style["color"] = $"#{colour:x6}";
            target.TextStyle = LumenTextSurface.SettingsId(style.ToJsonString());
            target.TextFill = fill ?? target.TextFill;
        }
        target.TextKeyText = null;
        return true;
    }

    /// <summary>Applies an absolute position or scale in the clip's parent space.</summary>
    public void SetInstanceTransform(string path, float x, float y, bool scale)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || findInstance(path) is not { } clip) return;
        clip.ScriptTransformed = true;
        clip.Transform = scale ? compose(clip.Transform, x, y, decompose(clip.Transform).Rotation)
            : clip.Transform with { X = x, Y = y };
        snapshotInstances(clip);
    }

    public void SetInstanceColour(string path, LumenRenderColor multiply, LumenRenderColor? add = null)
    {
        if (findInstance(path) is not { } clip) return;
        clip.ScriptColored = true;
        clip.Color = new ColorState(multiply, add ?? LumenRenderColor.Transparent);
        snapshotInstances(clip);
    }

    private DisplayInstance? findTextTarget(DisplayInstance root)
    {
        resolveDrawing(root);
        if (root.TextDrawing is not null)
            return root;
        foreach (var child in root.Children.Values)
            if (findTextTarget(child) is { } found)
                return found;
        return null;
    }

    /// <summary>
    /// Draws a host surface over every clip named <paramref name="instancePath"/> ("a/b/name" scopes it to
    /// clips under those ancestors),
    /// in that clip's own coordinates: it follows the clip's transform, colour and visibility, like a text
    /// field would. Used for the name boards' names (the board's own glyphs are kana only). Null removes it.
    /// <paramref name="replace"/>: drawn instead of the clip's own content (its children), not over it.
    /// </summary>
    public void SetInstanceOverlay(string instancePath, LumenNativeSurfaceKey? surface, LumenNativeSurfacePlacement box = default,
        bool replace = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instancePath);
        if (surface is { } key)
            _overlays[instancePath] = ([.. instancePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse()], (key, box, replace));
        else
            _overlays.Remove(instancePath);
    }

    // The overlay whose path ends with this clip and its nearest ancestors ("board1p/name_board/names").
    // ponytail: markers carry no rotation, so only the scale's area is kept.
    private static LumenMatrix uniformScale(LumenMatrix transform)
    {
        var scale = MathF.Sqrt(MathF.Abs(transform.M11 * transform.M22 - transform.M12 * transform.M21));
        return transform with { M11 = scale, M12 = 0, M21 = 0, M22 = scale };
    }

    private (LumenNativeSurfaceKey Surface, LumenNativeSurfacePlacement Box, bool Replace)? findOverlay(DisplayInstance instance)
    {
        foreach (var (path, overlay) in _overlays.Values) // paths are split once, clip first: this runs for every named clip drawn
        {
            var node = instance;
            var matched = true;
            foreach (var name in path)
            {
                if (node is null || node.Name != name) { matched = false; break; }
                node = node.Parent;
            }
            if (matched) return overlay;
        }
        return null;
    }

    /// <summary>A named clip's transform to movie coordinates (its own and its parents').</summary>
    public bool TryGetInstanceTransform(string instancePath, out LumenMatrix transform)
    {
        transform = LumenMatrix.Identity;
        if (hostFind(instancePath, "transform") is not { } instance)
            return false;
        for (var node = instance; node is not null; node = node.Parent)
            transform = transform.Then(node.Transform);
        return true;
    }

    /// <summary>Returns the rendered bounds of a named clip in movie coordinates.</summary>
    public bool TryGetInstanceBounds(string instancePath, out LumenNativeSurfacePlacement bounds)
    {
        var instance = hostFind(instancePath, "bounds");
        bounds = default;
        if (instance is null)
            return false;
        var transform = LumenMatrix.Identity;
        for (var parent = instance.Parent; parent is not null; parent = parent.Parent)
            transform = transform.Then(parent.Transform);
        var quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
        appendInstance(instance, transform, ColorState.Identity, LumenRenderBlend.Normal, 1, quads);
        var vertices = quads.Where(q => q.MaskOperation == LumenRenderMaskOperation.Draw)
            .SelectMany(q => new[] { q.TopLeft, q.TopRight, q.BottomLeft, q.BottomRight }).ToArray();
        if (vertices.Length == 0) return false;
        var x = vertices.Min(v => v.X);
        var y = vertices.Min(v => v.Y);
        bounds = new(x, y, vertices.Max(v => v.X) - x, vertices.Max(v => v.Y) - y);
        return true;
    }

    // A clip by its names from the root ("a/b/name"), else the first live clip anywhere whose own and
    // nearest ancestors' names end the path (as SetInstanceOverlay matches clips).
    // Hosts ask by the same few paths every frame: each split once (and no closure or boxed enumerator per step).
    private readonly Dictionary<string, (string[] Names, uint?[] Ids)> _paths = new(StringComparer.Ordinal);

    private DisplayInstance? findInstance(string path)
    {
        if (!_paths.TryGetValue(path, out var split))
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            // "#<id>" names an unnamed child by its character id.
            _paths[path] = split = (parts, [.. parts.Select(static name => name[0] == '#'
                && uint.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (uint?)null)]);
        }
        var (names, ids) = split;
        var instance = _root;
        for (var index = 0; index < names.Length; index++)
        {
            DisplayInstance? next = null;
            foreach (var child in childrenOf(instance))
                if (!child.Removed && (child.Name == names[index]
                    || ids[index] is { } id && child.Name.Length == 0 && child.CharacterId == id))
                {
                    next = child;
                    break;
                }
            if (next is null)
                return findBySuffix(_root, names);
            instance = next;
        }
        return instance;
    }

    /// <summary>The path of the nearest clip called <paramref name="name"/> at any depth below the clip at
    /// <paramref name="path"/>; null when there is none.</summary>
    public string? FindBelow(string path, string name)
    {
        if (findInstance(path) is not { } from)
            return null;
        var level = new Queue<DisplayInstance>([from]);
        while (level.TryDequeue(out var clip))
            foreach (var child in childrenOf(clip))
            {
                if (child.Removed)
                    continue;
                if (child.Name != name)
                {
                    level.Enqueue(child);
                    continue;
                }
                var below = name;
                for (var node = child.Parent; node is not null && node != from; node = node.Parent)
                    below = $"{(node.Name.Length > 0 ? node.Name : $"#{node.CharacterId}")}/{below}";
                return path.Length == 0 ? below : $"{path}/{below}";
            }
        return null;
    }

    private static DisplayInstance? findBySuffix(DisplayInstance instance, string[] names)
    {
        foreach (var child in childrenOf(instance))
        {
            if (child.Removed)
                continue;
            if (child.Name == names[^1])
            {
                var node = child.Parent;
                var matched = true;
                for (var index = names.Length - 2; index >= 0 && matched; index--, node = node?.Parent)
                    matched = node is not null && node.Name == names[index];
                if (matched)
                    return child;
            }
            if (findBySuffix(child, names) is { } found)
                return found;
        }
        return null;
    }

    /// <summary>
    /// A script member of a clip found by name (as <see cref="TryGetInstanceTransform"/> finds it, the path's
    /// end matched anywhere), e.g. a selector's current index. Undefined when either is missing.
    /// </summary>
    /// <summary>Writes a number to a script member of a clip found as <see cref="ReadClipMember"/> finds it. False when the clip is missing.</summary>
    public bool TryWriteClipMember(string clipPath, string member, double value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clipPath);
        used(value, "write", clipPath, LumenEdgeLog.Enabled ? ":" + member : null);
        if (findInstance(clipPath) is not { } instance)
            return false;
        writeVariable(instance, member, value);
        return true;
    }

    public LumenHostValue ReadClipMember(string clipPath, string member)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clipPath);
        return used(findInstance(clipPath)?.Variables.GetValueOrDefault(member) is { } value ? toHostValue(value) : LumenHostValue.Undefined,
            "read", clipPath, LumenEdgeLog.Enabled ? ":" + member : null);
    }
}
