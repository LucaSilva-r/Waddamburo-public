using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;

namespace Waddamburo.Lumen.Runtime;

// Clips made and moved by scripts, host calls, functions and classes, and the clip members scripts read and write.
public sealed partial class LumenPlayer
{
    private static void placeScriptChild(DisplayInstance parent, DisplayInstance child)
    {
        // A swapDepths in the same action already put the new clip there (reward_shop's goods icons).
        if (parent.Children.TryGetValue(child.Depth, out var replaced) && !ReferenceEquals(replaced, child))
            replaced.Removed = true;
        parent.Children[child.Depth] = child;
        for (var holder = parent; holder is { ScriptChildren: false }; holder = holder.Parent)
            holder.ScriptChildren = true;
    }

    private static void scheduleRemoval(Avm1ExecutionContext context, DisplayInstance instance)
    {
        if (instance.Parent is not { } parent)
            return;
        context.SetTransientChild(parent, instance.Depth, null);
        if (instance.Name is { Length: > 0 } name)
            context.SetTransientMember(parent, name, Avm1Value.Undefined);
        context.OnCommit(() =>
        {
            if (parent.Children.TryGetValue(instance.Depth, out var current)
                && ReferenceEquals(current, instance))
            {
                parent.Children.Remove(instance.Depth);
            }
            instance.Removed = true;
        });
    }

    private static DisplayInstance cloneInstance(
        DisplayInstance source,
        DisplayInstance parent,
        string name)
    {
        var clone = new DisplayInstance(source.CharacterId, parent.HierarchyDepth + 1, parent)
        {
            Name = name,
            Depth = source.Depth,
            PlacementId = source.PlacementId,
            FirstFrame = source.FirstFrame,
            Frame = source.Frame,
            Playing = source.Playing,
            Visible = source.Visible,
            BlendMode = source.BlendMode,
            Transform = source.Transform,
            Color = source.Color,
            PreviousTransform = source.PreviousTransform,
            PreviousMultiply = source.PreviousMultiply,
            PreviousVisible = source.PreviousVisible,
            ScriptTransformed = source.ScriptTransformed,
            ScriptColored = source.ScriptColored,
            ClipDepth = source.ClipDepth,
            ScriptPrototype = source.ScriptPrototype,
            ConstructedClass = source.ConstructedClass,
        };
        foreach (var (variableName, value) in source.Variables)
            clone.Variables.Add(variableName, value);
        foreach (var (depth, child) in source.Children)
            clone.Children.Add(depth, cloneInstance(child, clone, child.Name));
        clone.Mark(source.Marks);
        return clone;
    }

    private static void swapDepth(DisplayInstance instance, long destination)
    {
        if (instance.Parent is not { } parent)
            return;
        var source = instance.Depth;
        if (source == destination)
            return;
        parent.Children.Remove(source);
        if (parent.Children.Remove(destination, out var displaced))
        {
            displaced.Depth = source;
            parent.Children[source] = displaced;
        }
        instance.Depth = destination;
        parent.Children[destination] = instance;
        // Flash: a clip moved by script is the script's now, and a rewinding timeline leaves it alone.
        instance.FromTimeline = false;
    }

    /// <summary>Diagnostic: WADDAMBURO_HOST_TRACE=1 prints every movie -> host call with its result.</summary>
    private static readonly bool TraceHostCalls = DiagnosticSwitches.HostTrace;

    private static string describe(LumenHostValue value) => value.Kind switch
    {
        LumenHostValueKind.Boolean => value.AsBoolean() ? "true" : "false",
        LumenHostValueKind.Number => value.AsNumber().ToString(System.Globalization.CultureInfo.InvariantCulture),
        LumenHostValueKind.Text => $"'{value.AsString()}'",
        _ => value.Kind.ToString().ToLowerInvariant(),
    };

    private Avm1Lookup invokeHost(
        DisplayInstance instance,
        Avm1NativeFunction function,
        IReadOnlyList<Avm1Value> arguments)
    {
        // Math: the numbers straight through (same conversions as the general path below, without its arrays).
        if (!TraceHostCalls && (function.Unary is not null || function.Binary is not null))
        {
            double number(int index) => toHostNumber(toHostValue(arguments[index]));
            var value = function.Unary is { } unary
                ? arguments.Count < 1 ? double.NaN : unary(number(0))
                : arguments.Count < 2 ? double.NaN : function.Binary!(number(0), number(1));
            Avm1ScratchPool.MarkConsumed(arguments);
            return new Avm1Lookup(true, value);
        }
        try
        {
            // One array, wrapped as it is (no builder object); none at all without arguments.
            var converted = ImmutableArray<LumenHostValue>.Empty;
            if (arguments.Count > 0)
            {
                var values = new LumenHostValue[arguments.Count];
                for (var index = 0; index < values.Length; index++)
                    values[index] = toHostValue(arguments[index]);
                converted = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(values);
            }
            var result = function.Callback(new LumenHostCall(converted));
            Avm1ScratchPool.MarkConsumed(arguments); // copied into converted: the popped array can go back
            if (function.Host && LumenEdgeLog.Enabled)
                edge("out", $"{function.Name}({describe(converted)}) -> {describe(result)}");
            if (TraceHostCalls)
                Console.Error.WriteLine($"[host] {function.Name}({string.Join(", ", converted.Select(describe))}) -> {describe(result)}");
            return new Avm1Lookup(true, fromHostValue(result));
        }
        catch (Exception exception)
        {
            // Printed at once too: the movie carries on, so a failed handoff otherwise looks like a hang.
            Console.Error.WriteLine($"Host call '{function.Name}' failed: {exception.GetType().Name}: {exception.Message}");
            reportOnce(
                "LUM_HOST_CALL_FAILED",
                instance.CharacterId,
                instance.Frame,
                $"Host call '{function.Name}' failed with {exception.GetType().Name}: {exception.Message} Undefined was returned.");
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
    }

    private static LumenHostValue toHostValue(Avm1Value value) => value.Kind switch
    {
        Avm1Kind.Null => LumenHostValue.Null,
        Avm1Kind.Undefined => LumenHostValue.Undefined,
        Avm1Kind.Boolean => LumenHostValue.FromBoolean(value.Boolean),
        Avm1Kind.Number => LumenHostValue.FromNumber(value.Number),
        Avm1Kind.String => LumenHostValue.FromString(value.String!),
        _ when value.Object is Avm1Object script => LumenHostValue.FromObject(script.Properties
            .Where(static field => field.Value.Kind is Avm1Kind.Null or Avm1Kind.Boolean or Avm1Kind.Number or Avm1Kind.String)
            .ToDictionary(static field => field.Key, static field => toHostValue(field.Value), StringComparer.Ordinal)),
        _ => LumenHostValue.Undefined,
    };

    private static Avm1Value fromHostValue(LumenHostValue value) => value.Kind switch
    {
        LumenHostValueKind.Undefined => Avm1Value.Undefined,
        LumenHostValueKind.Null => Avm1Value.Null,
        LumenHostValueKind.Boolean => value.AsBoolean(),
        LumenHostValueKind.Number => value.AsNumber(),
        LumenHostValueKind.Text => value.AsString(),
        LumenHostValueKind.Fields => hostFields(value),
        _ => Avm1Value.Undefined,
    };

    private static Avm1Object hostFields(LumenHostValue value)
    {
        var result = new Avm1Object();
        foreach (var field in value.AsObject()) result.Properties[field.Key] = fromHostValue(field.Value);
        return result;
    }

    private Avm1Lookup invokeFunction(
        DisplayInstance timelineTarget,
        Avm1FunctionValue function,
        Avm1Value thisValue,
        IReadOnlyList<Avm1Value> arguments,
        Avm1ExecutionContext? parentContext = null)
    {
        if (!_scriptsEnabled) return default;
        if (function.DefinitionTarget is DisplayInstance definitionTarget)
            timelineTarget = definitionTarget;
        if (_callDepth >= _limits.MaxCallDepth)
        {
            reportOnce(
                "LUM_AVM_CALL_LIMIT",
                timelineTarget.CharacterId,
                timelineTarget.Frame,
                $"AVM call depth limit {_limits.MaxCallDepth} was reached.");
            return default;
        }
        _calls[_callDepth] = function;
        _callDepth++;
        // Profiling: a call from the engine (no tick running) counts to its movie too.
        var timedMovie = LumenScriptProfiler.Enabled && !LumenScriptProfiler.Inside && LumenScriptProfiler.EnterMovie(Name);
        var timed = LumenScriptProfiler.Enabled && LumenScriptProfiler.EnterFunction(functionName(function));
        try
        {
            var startingFrame = timelineTarget.Frame;
            var startingPlaying = timelineTarget.Playing;
            var scope = Avm1LexicalScope.Rent(function.CapturedScope);
            var context = createExecutionContext(
                timelineTarget,
                parentContext,
                scope,
                thisValue,
                timelineTarget);
            var previousContext = _activeContext;
            _activeContext = context;
            Avm1ExecutionStatus status;
            bool playing;
            Avm1Value returnValue;
            try
            {
                status = Avm1Interpreter.TryExecuteFunction(
                    function,
                    _movie.Strings,
                    thisValue,
                    arguments,
                    timelineTarget.Playing,
                    _limits,
                    context,
                    out playing,
                    out returnValue);
            }
            finally
            {
                _activeContext = previousContext;
            }
            // The first call the spent budget refused: the calls under way are what locked (the watchdog names them).
            if (status == Avm1ExecutionStatus.Hung && !LumenScriptWatchdog.Caught)
                LumenScriptWatchdog.Catch(Name, string.Join(" > ", _calls.Take(_callDepth).Select(functionName)));
            if (status != Avm1ExecutionStatus.Success)
            {
                var unsupported = status == Avm1ExecutionStatus.Unsupported
                    ? Avm1Interpreter.DescribeUnsupported(function.Body)
                    : string.Empty;
                reportOnce(
                    "LUM_AVM_FUNCTION_DEFERRED",
                    timelineTarget.CharacterId,
                    timelineTarget.Frame,
                    $"AVM function body requires unsupported semantics or failed with {status}"
                    + (unsupported.Length == 0 ? "." : $": {unsupported}."));
                // It keeps what it did, as its writes already are: the clips it created are placed, its host commands
                // sent (left out, a script holds clips that never reach the stage). Its playback change is not made.
                context.Commit();
                return default;
            }
            if (context.PendingPlayback is { } requestedPlayback)
                timelineTarget.Playing = requestedPlayback;
            else if (timelineTarget.Frame == startingFrame && timelineTarget.Playing == startingPlaying)
                timelineTarget.Playing = playing;
            context.Commit();
            if (context.PendingPlayback is { } nestedPlayback
                && parentContext is not null && ReferenceEquals(parentContext.TimelineTarget, timelineTarget))
                parentContext.PendingPlayback = nestedPlayback;
            // Its writes are in: nothing reaches the call's scope now unless a function defined in it kept it.
            Avm1LexicalScope.Return(scope);
            if (context.Reusable)
                _contextPool.Push(context);
            return new Avm1Lookup(true, returnValue);
        }
        finally
        {
            _callDepth--;
            if (timed) LumenScriptProfiler.Exit();
            if (timedMovie) LumenScriptProfiler.Exit();
        }
    }

    // The functions being called, outermost first (_callDepth of them), for the watchdog's report.
    private Avm1FunctionValue[] _calls => _callChain ??= new Avm1FunctionValue[_limits.MaxCallDepth + 1];
    private Avm1FunctionValue[]? _callChain;

    // "_root" or "_root.list.row3": the clip by its instance names.
    private static string clipPath(DisplayInstance instance)
    {
        var names = new List<string>();
        for (var node = instance; node.Parent is not null; node = node.Parent)
            names.Add(node.Name.Length == 0 ? $"#{node.CharacterId}" : node.Name);
        names.Add("_root");
        names.Reverse();
        return string.Join(".", names);
    }

    private string functionName(Avm1FunctionValue function) =>
        function.ProfileName ??= function.Definition.NameStringIndex is var nameIndex
            && nameIndex < _movie.Strings.Length && _movie.Strings[nameIndex].Value is { Length: > 0 } defined ? defined : "(anonymous)";

    private void registerClass(string exportName, Avm1FunctionValue function)
    {
        _classes[exportName] = function;
        bindClass(_root, exportName, function);
    }

    private void bindClass(DisplayInstance instance, string exportName, Avm1FunctionValue function)
    {
        if (_sprites.TryGetValue(instance.CharacterId, out var timeline)
            && timeline.ExportName == exportName
            && !ReferenceEquals(instance.ConstructedClass, function))
        {
            queueConstruction(instance, function);
        }
        foreach (var child in childrenOf(instance))
            bindClass(child, exportName, function);
    }

    private void constructInstance(DisplayInstance instance, Avm1FunctionValue function)
    {
        instance.ScriptPrototype = function.GetProperty("prototype").Value.Object as Avm1Object;
        markScripted(instance);
        var result = invokeFunction(instance, function, instance, []);
        if (result.Found)
        {
            instance.ConstructedClass = function;
            var onLoad = readMember(instance, "onLoad");
            if (onLoad.Found && onLoad.Value.Object is Avm1FunctionValue onLoadFunction)
                _ = invokeFunction(instance, onLoadFunction, instance, []);
        }
    }

    private bool tryResolveTimelineFrame(DisplayInstance instance, Avm1Value value, out int frame)
    {
        var timeline = _sprites[instance.CharacterId];
        if (value.String is { } label && timeline.Labels.TryGetValue(label, out frame))
            return true;
        var authoredFrame = toNumber(value);
        if (double.IsFinite(authoredFrame)
            && authoredFrame >= 1
            && authoredFrame <= timeline.Frames.Length)
        {
            frame = checked((int)Math.Truncate(authoredFrame)) - 1;
            return true;
        }
        frame = -1;
        return false;
    }

    private void jumpInstance(DisplayInstance instance, int frame, bool play)
    {
        if (instance.Removed)
            return;
        if (instance.Frame != frame)
        {
            instance.Playing = true;
            var outer = _gotoBorn;
            // Only a rewind: on a forward goto song_select's courseStar_ (Startup("course")) and the course boards
            // would run theirs and back-out from the courses then hangs; the game never runs those.
            List<DisplayInstance> born = [];
            _gotoBorn = frame > instance.Frame ? null : born;
            try
            {
                if (frame > instance.Frame)
                {
                    for (var nextFrame = instance.Frame + 1; nextFrame <= frame; nextFrame++)
                        enterFrame(instance, nextFrame, queueActions: nextFrame == frame);
                }
                else
                {
                    rewindTimeline(instance, frame, queueActions: true);
                }
            }
            finally
            {
                _gotoBorn = outer;
            }
            // A clip a rewind creates on a frame it passes through still runs its first frame's script when it
            // survives to the target frame (ai_hit_effect's mc_don_position, placed at frame 0 of mc_don_move: its
            // stop() keeps it from playing on into don_clash after a section win).
            foreach (var child in born)
            {
                var alive = true;
                for (var node = child; node is not null && node != instance; node = node.Parent)
                    alive &= !node.Removed;
                // A class-bound clip is set up by its constructor: song_select's courseStar_ and modeTitle_, re-created
                // when backing out of the courses rewinds main, would rerun Startup("course") and hang the menu.
                // ponytail: class-bound vs plain is the observed split, not a known rule of the game's player.
                if (!alive || child.Frame < 0 || child.ConstructedClass is not null
                    || _pendingConstructions.Exists(pending => pending.Instance == child)
                    || !_sprites.TryGetValue(child.CharacterId, out var childTimeline))
                    continue;
                foreach (var action in childTimeline.Frames[child.Frame].OfKind(LmbCommandKind.DoAction))
                    enqueueAction(child, action);
            }
            snapshotInstances(instance);
        }
        instance.Playing = play;
    }

    private Avm1Lookup readMember(Avm1Value targetValue, string name)
    {
        var target = targetValue.Reference;
        if (target is ClipTransform transform && name == "colorTransform")
            return new Avm1Lookup(true, createColorTransform([
                (double)transform.Instance.Color.Multiply.Red, (double)transform.Instance.Color.Multiply.Green,
                (double)transform.Instance.Color.Multiply.Blue, (double)transform.Instance.Color.Multiply.Alpha,
                (double)transform.Instance.Color.Add.Red * 255, (double)transform.Instance.Color.Add.Green * 255,
                (double)transform.Instance.Color.Add.Blue * 255, (double)transform.Instance.Color.Add.Alpha * 255]));
        if (target is Avm1SuperValue super
            && super.Level?.Prototype is Avm1Object parentPrototype)
        {
            return parentPrototype.GetProperty(name);
        }
        if (target is DisplayInstance instance)
        {
            // Every member read on a clip checks its children first.
            if (instance.ChildNamed(name) is { } child)
                return new Avm1Lookup(true, child);
            if (instance.Variables.TryGetValue(name, out var value))
                return new Avm1Lookup(true, value);
            if (instance.ScriptPrototype?.GetProperty(name) is { Found: true } inherited)
                return inherited;
            // A property this action wrote reads back as written (not as the clip stores it: float, decomposed matrix).
            if (instance.Written is { } written && written.TryGetValue(name, out var mine) && mine.Action == _action)
                return new Avm1Lookup(true, mine.Value);
            return name switch
            {
                // One per clip: scripts read clip.transform each time they tint it.
                "transform" => new Avm1Lookup(true, instance.TransformView ??= new ClipTransform(instance)),
                "_parent" => new Avm1Lookup(instance.Parent is not null, instance.Parent),
                "_root" => new Avm1Lookup(true, rootOf(instance)),
                "_name" => new Avm1Lookup(true, instance.Name),
                "_url" => new Avm1Lookup(true, Archive ?? Name ?? ""),
                "_visible" => new Avm1Lookup(true, instance.Visible),
                "_x" => new Avm1Lookup(true, (double)instance.Transform.X),
                "_y" => new Avm1Lookup(true, (double)instance.Transform.Y),
                "_xscale" => new Avm1Lookup(true, decompose(instance.Transform).ScaleX * 100d),
                "_yscale" => new Avm1Lookup(true, decompose(instance.Transform).ScaleY * 100d),
                "_rotation" => new Avm1Lookup(true, decompose(instance.Transform).Rotation * 180d / Math.PI),
                "_alpha" => new Avm1Lookup(true, instance.Color.Multiply.Alpha * 100d),
                "_shader" => new Avm1Lookup(true, instance.Shader?.Name ?? ""),
                "_xmouse" => mouseCoordinate(instance, x: true),
                "textWidth" => textMeasure(instance, width: true),
                "textHeight" => textMeasure(instance, width: false),
                "_ymouse" => mouseCoordinate(instance, x: false),
                "_currentframe" => new Avm1Lookup(true, (double)instance.Frame + 1),
                "_totalframes" => new Avm1Lookup(true, (double)(_sprites.TryGetValue(instance.CharacterId, out var sprite)
                    ? sprite.Frames.Length : 1)),
                "__proto__" => new Avm1Lookup(instance.ScriptPrototype is not null, instance.ScriptPrototype),
                _ => default,
            };
        }
        if (target is Avm1ArrayObject array)
        {
            if (array.Properties.TryGetValue(name, out var overridden))
                return new Avm1Lookup(true, overridden);
            var indexed = array.GetIndexedProperty(name);
            if (indexed.Found)
                return indexed;
        }
        if (target is string text && name == "length")
            return new Avm1Lookup(true, (double)text.Length);
        if (target is Avm1Object avmObject)
            return name == "__proto__"
                ? new Avm1Lookup(avmObject.Prototype is not null, avmObject.Prototype)
                : avmObject.GetProperty(name);
        if (target is Dictionary<string, Avm1Value> dictionary && dictionary.TryGetValue(name, out var member))
            return new Avm1Lookup(true, member);
        return default;
    }

    private static DisplayInstance rootOf(DisplayInstance instance)
    {
        while (instance.Parent is not null)
            instance = instance.Parent;
        return instance;
    }

    private void writeMember(Avm1Value targetValue, string name, Avm1Value value)
    {
        var target = targetValue.Reference;
        if (target is ClipTransform transform && name == "colorTransform" && value.Object is Avm1Object color)
        {
            float channel(string property, double fallback, double divisor = 1)
            {
                var entry = color.GetProperty(property);
                var number = entry.Found ? toNumber(entry.Value) : fallback;
                return double.IsFinite(number) ? (float)Math.Clamp(number / divisor, -1e6, 1e6) : (float)fallback;
            }
            transform.Instance.ScriptColored = true;
            transform.Instance.Color = new ColorState(
                new(channel("redMultiplier", 1), channel("greenMultiplier", 1), channel("blueMultiplier", 1), channel("alphaMultiplier", 1)),
                new(channel("redOffset", 0, 255), channel("greenOffset", 0, 255), channel("blueOffset", 0, 255), channel("alphaOffset", 0, 255)));
            return;
        }
        if (target is DisplayInstance instance)
        {
            if (name is "_name" or "_visible" or "_x" or "_y" or "_xscale" or "_yscale" or "_rotation" or "_alpha" or "_shader")
                (instance.Written ??= new(StringComparer.Ordinal))[name] = (_action, value);
            switch (name)
            {
                case "_name":
                    instance.Name = toAvmString(value);
                    return;
                case "_visible":
                    instance.Visible = toBoolean(value);
                    return;
                case "_x":
                    if (tryDisplayNumber(value, out var x))
                    {
                        instance.ScriptTransformed = true;
                        instance.Transform = instance.Transform with { X = (float)x };
                    }
                    return;
                case "_y":
                    if (tryDisplayNumber(value, out var y))
                    {
                        instance.ScriptTransformed = true;
                        instance.Transform = instance.Transform with { Y = (float)y };
                    }
                    return;
                case "_width" when textField(instance):
                    // A text field's _width is its box's (as Flash): the text lays out again in it, at its size.
                    if (tryDisplayNumber(value, out var boxWidth) && boxWidth > 0)
                    {
                        instance.BoxWidth = (float)boxWidth;
                        instance.TextKeyText = null;
                    }
                    return;
                case "_xscale":
                    if (tryDisplayNumber(value, out var scaleX))
                    {
                        instance.ScriptTransformed = true;
                        var parts = decompose(instance.Transform);
                        instance.Transform = compose(instance.Transform, scaleX / 100d, parts.ScaleY, parts.Rotation);
                    }
                    return;
                case "_yscale":
                    if (tryDisplayNumber(value, out var scaleY))
                    {
                        instance.ScriptTransformed = true;
                        var parts = decompose(instance.Transform);
                        instance.Transform = compose(instance.Transform, parts.ScaleX, scaleY / 100d, parts.Rotation);
                    }
                    return;
                case "_rotation":
                    if (tryDisplayNumber(value, out var rotation))
                    {
                        instance.ScriptTransformed = true;
                        var parts = decompose(instance.Transform);
                        instance.Transform = compose(instance.Transform, parts.ScaleX, parts.ScaleY, rotation * Math.PI / 180d);
                    }
                    return;
                case "_alpha":
                    if (tryDisplayNumber(value, out var alpha))
                    {
                        instance.ScriptTransformed = true;
                        instance.Color = instance.Color with
                        {
                            Multiply = instance.Color.Multiply with { Alpha = (float)(alpha / 100d) },
                        };
                    }
                    return;
                // On the root: SolidShapes, for a movie whose untextured shapes are meant to be seen.
                case "_solidShapes" when instance == _root:
                    SolidShapes = toBoolean(value);
                    return;
                // A text field drawn in a style of the skin's text.json (none: as authored).
                case "_textStyle":
                    instance.TextStyle = value.Kind is Avm1Kind.Undefined or Avm1Kind.Null ? null
                        : Rendering.LumenTextSurface.SettingsId(new System.Text.Json.Nodes.JsonObject { ["style"] = toAvmString(value) }.ToJsonString());
                    return;
                case "_shader":
                    var shaderName = value.Kind is Avm1Kind.Undefined or Avm1Kind.Null ? "" : toAvmString(value).Trim();
                    if (shaderName != (instance.Shader?.Name ?? ""))
                        instance.Shader = (instance.Shader ?? new Rendering.LumenShader("", default, default)) with { Name = shaderName };
                    return;
                default:
                    writeVariable(instance, name, value);
                    return;
            }
        }
        if (target is Avm1ArrayObject array
            && array.TrySetIndexedProperty(name, value, _limits.MaxStackValues))
        {
            array.Properties.Remove(name);
            return;
        }
        if (target is Avm1Object avmObject)
        {
            if (name == "__proto__" && value.Object is Avm1Object prototype)
                avmObject.Prototype = prototype;
            else
            {
                avmObject.Properties[name] = value;
                if (value.Object is Avm1FunctionValue function)
                    function.OwnerPrototype = avmObject;
            }
            return;
        }
        if (target is Dictionary<string, Avm1Value> dictionary)
            dictionary[name] = value;
    }

    private static bool tryDisplayNumber(Avm1Value value, out double number)
    {
        if (value.IsNullish)
        {
            number = 0;
            return false;
        }
        number = toNumber(value);
        return double.IsFinite(number);
    }

    private static (double ScaleX, double ScaleY, double Rotation) decompose(LumenMatrix matrix) =>
        (Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12),
            Math.Sqrt(matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22),
            Math.Atan2(matrix.M12, matrix.M11));

    private static LumenMatrix compose(
        LumenMatrix current,
        double scaleX,
        double scaleY,
        double rotation) =>
        new(
            (float)(scaleX * Math.Cos(rotation)),
            (float)(scaleX * Math.Sin(rotation)),
            (float)(-scaleY * Math.Sin(rotation)),
            (float)(scaleY * Math.Cos(rotation)),
            current.X,
            current.Y);

    private static Avm1Object createBuiltinConstructor()
    {
        var constructor = new Avm1Object();
        constructor.Properties["prototype"] = new Avm1Object();
        return constructor;
    }

    // While recording, every run draws the same numbers so two runs of a session compare line by line.
    private static readonly Random EdgeRandom = LumenEdgeLog.Enabled ? new Random(1) : Random.Shared;

    // One per clip (DisplayInstance.TransformView), so it is known by identity: the clip's number hashes it.
    private sealed class ClipTransform(DisplayInstance instance) : IAvm1Identity
    {
        public DisplayInstance Instance { get; } = instance;

        public int AvmId => Instance.AvmId;

        public static implicit operator Avm1Value(ClipTransform value) => Avm1Value.Wrap(value);
    }

    private sealed class ColorTransformConstructor
    {
        public static implicit operator Avm1Value(ColorTransformConstructor value) => Avm1Value.Wrap(value);
    }

    private sealed class MovieClipLoaderConstructor
    {
        public static implicit operator Avm1Value(MovieClipLoaderConstructor value) => Avm1Value.Wrap(value);
    }

    private sealed class DateConstructor
    {
        public static implicit operator Avm1Value(DateConstructor value) => Avm1Value.Wrap(value);
    }
    private sealed class MovieClipLoaderObject : Avm1Object
    {
        public List<Avm1Object> Listeners { get; } = [];
    }
    private static readonly string[] ColorTransformProperties =
        ["redMultiplier", "greenMultiplier", "blueMultiplier", "alphaMultiplier",
         "redOffset", "greenOffset", "blueOffset", "alphaOffset"];

    private static Avm1Object createColorTransform(IReadOnlyList<Avm1Value> arguments)
    {
        var value = new Avm1Object(ColorTransformProperties.Length);
        for (var index = 0; index < ColorTransformProperties.Length; index++)
            value.Properties[ColorTransformProperties[index]] = index < arguments.Count
                ? toNumber(arguments[index]) : index < 4 ? 1d : 0d;
        return value;
    }

    /// <summary>
    /// ActionScript 2's Date, the getters only, in local time: new Date() is now, new Date(ms) that many milliseconds
    /// after 1970 (UTC), new Date(year, month[, day, hours, minutes, seconds, ms]) that local time (month 0 to 11).
    /// ponytail: no setters, UTC getters or parse; add them when a movie needs them.
    /// </summary>
    private static Avm1Object createDate(IReadOnlyList<Avm1Value> arguments)
    {
        DateTime time;
        try
        {
            time = arguments.Count switch
            {
                0 => DateTime.Now,
                1 => DateTimeOffset.FromUnixTimeMilliseconds((long)toNumber(arguments[0])).LocalDateTime,
                _ => new DateTime((int)toNumber(arguments[0]), 1, 1, 0, 0, 0, DateTimeKind.Local)
                    .AddMonths((int)toNumber(arguments[1]))
                    .AddDays((arguments.Count > 2 ? toNumber(arguments[2]) : 1) - 1)
                    .AddHours(arguments.Count > 3 ? toNumber(arguments[3]) : 0)
                    .AddMinutes(arguments.Count > 4 ? toNumber(arguments[4]) : 0)
                    .AddSeconds(arguments.Count > 5 ? toNumber(arguments[5]) : 0)
                    .AddMilliseconds(arguments.Count > 6 ? toNumber(arguments[6]) : 0),
            };
        }
        catch (ArgumentException)
        {
            time = DateTime.MinValue; // out of range or not a number: Flash gives an invalid date; ours reads year 1
        }
        var date = new Avm1Object();
        void getter(string name, Func<double> value) => date.Properties[name] = new Avm1NativeFunction(
            $"Date.{name}", _ => LumenHostValue.FromNumber(value()));
        getter("getFullYear", () => time.Year);
        getter("getMonth", () => time.Month - 1);
        getter("getDate", () => time.Day);
        getter("getDay", () => (int)time.DayOfWeek);
        getter("getHours", () => time.Hour);
        getter("getMinutes", () => time.Minute);
        getter("getSeconds", () => time.Second);
        getter("getMilliseconds", () => time.Millisecond);
        getter("getTime", () => new DateTimeOffset(time).ToUnixTimeMilliseconds());
        getter("getTimezoneOffset", () => -TimeZoneInfo.Local.GetUtcOffset(time).TotalMinutes);
        return date;
    }

    private void installExternalInterface()
    {
        _externalInterface.Properties["available"] = true;
        _externalInterface.Properties["call"] = new Avm1NativeFunction(
            "ExternalInterface.call",
            _ => LumenHostValue.Undefined);
        var external = new Avm1Object();
        external.Properties["ExternalInterface"] = _externalInterface;
        var flash = new Avm1Object();
        flash.Properties["external"] = external;
        var geometry = new Avm1Object();
        geometry.Properties["ColorTransform"] = new ColorTransformConstructor();
        flash.Properties["geom"] = geometry;
        _globals["flash"] = flash;
    }

    private void installKeyObject()
    {
        var key = new Avm1Object();
        key.Properties["isDown"] = new Avm1NativeFunction(
            "Key.isDown",
            call =>
            {
                if (call.Arguments.IsEmpty || call.Arguments[0].Kind != LumenHostValueKind.Number)
                    return LumenHostValue.FromBoolean(false);
                var code = call.Arguments[0].AsNumber();
                return LumenHostValue.FromBoolean(
                    double.IsFinite(code)
                    && code >= int.MinValue
                    && code <= int.MaxValue
                    && _inputSnapshot.IsDown((int)code));
            });
        _globals["Key"] = key;
        _globals["Mouse"] = _mouse;
    }

    private void installMathObject()
    {
        var math = new Avm1Object();
        math.Properties["random"] = new Avm1NativeFunction(
            "Math.random", _ => LumenHostValue.FromNumber(EdgeRandom.NextDouble()));
        // The ActionScript 2 Math object (round is floor(x + 0.5), as in Flash). Unary/Binary: invokeHost's fast path.
        void unary(string name, Func<double, double> function) => math.Properties[name] = new Avm1NativeFunction(
            $"Math.{name}", call => LumenHostValue.FromNumber(
                call.Arguments.IsEmpty ? double.NaN : function(toHostNumber(call.Arguments[0])))) { Unary = function };
        void binary(string name, Func<double, double, double> function) => math.Properties[name] = new Avm1NativeFunction(
            $"Math.{name}", call => LumenHostValue.FromNumber(call.Arguments.Length < 2
                ? double.NaN : function(toHostNumber(call.Arguments[0]), toHostNumber(call.Arguments[1])))) { Binary = function };
        unary("floor", Math.Floor);
        unary("abs", Math.Abs);
        unary("ceil", Math.Ceiling);
        unary("round", value => Math.Floor(value + 0.5));
        unary("sqrt", Math.Sqrt);
        unary("sin", Math.Sin);
        unary("cos", Math.Cos);
        unary("tan", Math.Tan);
        unary("asin", Math.Asin);
        unary("acos", Math.Acos);
        unary("atan", Math.Atan);
        unary("exp", Math.Exp);
        unary("log", Math.Log);
        binary("atan2", Math.Atan2);
        binary("pow", Math.Pow);
        binary("min", Math.Min);
        binary("max", Math.Max);
        math.Properties["PI"] = Math.PI;
        math.Properties["E"] = Math.E;
        math.Properties["SQRT2"] = Math.Sqrt(2);
        math.Properties["LN2"] = Math.Log(2);
        math.Properties["LN10"] = Math.Log(10);
        _globals["Math"] = math;
    }

    private static double toHostNumber(LumenHostValue value) => value.Kind switch
    {
        LumenHostValueKind.Null => 0,
        LumenHostValueKind.Boolean => value.AsBoolean() ? 1 : 0,
        LumenHostValueKind.Number => value.AsNumber(),
        LumenHostValueKind.Text => double.TryParse(
            value.AsString(),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var number) ? number : double.NaN,
        _ => double.NaN,
    };

    private static bool toBoolean(Avm1Value value) => value.Kind switch
    {
        Avm1Kind.Undefined or Avm1Kind.Null => false,
        Avm1Kind.Boolean => value.Boolean,
        Avm1Kind.Number => value.Number != 0 && !double.IsNaN(value.Number),
        Avm1Kind.String => value.String!.Length != 0,
        _ => true,
    };

    // The host side's reading of a number: a string parses as is (no trimming, empty is NaN), as before.
    private static double toNumber(Avm1Value value) => value.Kind switch
    {
        Avm1Kind.Null => 0,
        Avm1Kind.Undefined => double.NaN,
        Avm1Kind.Boolean => value.Boolean ? 1 : 0,
        Avm1Kind.Number => value.Number,
        Avm1Kind.String when double.TryParse(value.String, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) => number,
        _ => double.NaN,
    };

    private static bool tryAvmDepth(Avm1Value value, out long depth)
    {
        var number = toNumber(value);
        if (double.IsFinite(number)
            && number >= int.MinValue
            && number <= int.MaxValue
            && number == Math.Truncate(number))
        {
            depth = (long)number;
            return true;
        }
        depth = 0;
        return false;
    }

    private static string toAvmString(Avm1Value value) => Avm1Interpreter.toAvmString(value);

    private static string describeAvmType(Avm1Value value) => value.Boxed switch
    {
        null => "null",
        Avm1Undefined => "undefined",
        DisplayInstance => "a movie clip",
        Avm1SuperValue => "a super object",
        Avm1FunctionValue => "a function",
        Avm1ArrayObject => "an array",
        Avm1Object => "an object",
        Dictionary<string, Avm1Value> => "a global object",
        bool => "a boolean",
        double => "a number",
        string => "a string",
        _ => "an unknown value",
    };
}
