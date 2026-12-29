using Waddamburo.Formats.Lmb;

namespace Waddamburo.Lumen.Runtime;

// Running ActionScript: frame actions, the execution context a script sees, callbacks, list and string methods.
public sealed partial class LumenPlayer
{
    private Avm1ExecutionStatus executeAction(
        DisplayInstance instance,
        Avm1CodeBlock code,
        bool captureTimelineTarget = true)
    {
        if (!_scriptsEnabled) return Avm1ExecutionStatus.Success;
        var startingFrame = instance.Frame;
        var startingPlaying = instance.Playing;
        var parentContext = _activeContext;
        var context = createExecutionContext(
            instance,
            parentContext,
            lexicalScope: null,
            instance,
            captureTimelineTarget ? instance : null);
        var previousContext = _activeContext;
        _activeContext = context;
        try
        {
            var status = Avm1Interpreter.TryExecute(
                code,
                _movie.Strings,
                instance.Playing,
                _limits,
                context,
                out var playing);
            if (status == Avm1ExecutionStatus.Success)
            {
                if (context.PendingPlayback is { } requestedPlayback)
                    instance.Playing = requestedPlayback;
                else if (instance.Frame == startingFrame && instance.Playing == startingPlaying)
                    instance.Playing = playing;
            }
            // A failed action keeps what it did (its clips placed, its host commands sent), all but its playback.
            context.Commit();
            if (status == Avm1ExecutionStatus.StackUnderflow)
                reportOnce("LUM_AVM_STACK_UNDERFLOW", instance.CharacterId, instance.Frame,
                    $"AVM stack underflow at action offset 0x{context.InstructionOffset:X}.");
            if (status == Avm1ExecutionStatus.Hung && !LumenScriptWatchdog.Caught)
                LumenScriptWatchdog.Catch(Name, $"a frame script of {clipPath(instance)}"
                    + (_callDepth > 0 ? " > " + string.Join(" > ", _calls.Take(_callDepth).Select(functionName)) : ""));
            return status;
        }
        finally
        {
            _activeContext = previousContext;
        }
    }

    private Avm1ExecutionContext createExecutionContext(
        DisplayInstance instance,
        Avm1ExecutionContext? parentContext,
        Avm1LexicalScope? lexicalScope,
        Avm1Value thisValue,
        object? timelineTarget)
    {
        // An outermost execution is a new action: what scripts wrote to clips' own properties before reads back as stored.
        if (parentContext is null)
            _action++;
        // One object per script call: the callbacks are this player's (IAvm1Host), the call's own state rides on the
        // context (a closure and eleven delegates per call were most of a song select tick's garbage). A function call's
        // comes back to the pool when it ends with nothing holding it (Avm1ExecutionContext.Reusable).
        if (_contextPool.TryPop(out var reused))
        {
            reused.Reuse(instance, thisValue, lexicalScope, timelineTarget, parentContext);
            return reused;
        }
        return new(this, instance, thisValue, lexicalScope, timelineTarget, parentContext);
    }

    private readonly Stack<Avm1ExecutionContext> _contextPool = new();

    // The action now running (outermost executions counted), for DisplayInstance.Written.
    private int _action;

    Avm1Lookup IAvm1Host.ReadVariable(Avm1ExecutionContext context, string name)
    {
        var instance = (DisplayInstance)context.Owner;
        var thisValue = context.ThisValue;
        if (name == "this")
            return new Avm1Lookup(true, thisValue);
        if (name == "_root" || name == "_level0")
            return new Avm1Lookup(true, _root);
        if (name == "_parent")
            return new Avm1Lookup(instance.Parent is not null, instance.Parent);
        if (name == "_global")
            return new Avm1Lookup(true, GlobalsValue);
        var lexical = context.GetLexicalVariable(name);
        if (lexical.Found)
            return lexical;
        var instanceMember = context.GetMember(instance, name);
        return instanceMember.Found
            ? instanceMember
            : context.GetMember(GlobalsValue, name);
    }

    void IAvm1Host.WriteVariable(Avm1ExecutionContext context, string name, Avm1Value value)
    {
        var instance = (DisplayInstance)context.Owner;
        writeVariable(instance, name, value);
    }

    // The context has already looked in the transient tables of its call chain.
    Avm1Lookup IAvm1Host.ReadMember(Avm1ExecutionContext context, Avm1Value target, string name) => readMember(target, name);

    void IAvm1Host.WriteMember(Avm1ExecutionContext context, Avm1Value target, string name, Avm1Value value) =>
        writeMember(target, name, value);

    Avm1Lookup IAvm1Host.CallFunction(Avm1ExecutionContext context, string name, IReadOnlyList<Avm1Value> arguments)
    {
        var instance = (DisplayInstance)context.Owner;
        var candidate = context.GetVariable(name);
        if (candidate.Found && candidate.Value.Object is Avm1FunctionValue function)
        {
            function.ProfileName ??= name;
            return invokeFunction(instance, function, instance, arguments, context);
        }
        if (candidate.Found && candidate.Value.Object is Avm1MethodWrapper wrapper)
            return wrapper.Invoke(instance, arguments);
        if (candidate.Found && candidate.Value.Object is Avm1NativeFunction nativeFunction)
            return invokeHost(instance, nativeFunction, arguments);
        if (name == "ASSetPropFlags")
            return new Avm1Lookup(true, Avm1Value.Undefined);
        // Boolean(x) as a conversion function (attract title polls its stream this way).
        if (name == "Boolean")
            return new Avm1Lookup(true, arguments.Count > 0 && toBoolean(arguments[0]));
        reportOnce(
            "LUM_AVM_CALL_UNRESOLVED",
            instance.CharacterId,
            instance.Frame,
            $"AVM function '{name}' is not registered; undefined was returned.");
        return default;
    }

    private Avm1Lookup addCallback(Avm1ExecutionContext context, DisplayInstance instance, IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments.Count >= 3
            && arguments[0].String is { } callbackName
            && arguments[2].Object is Avm1FunctionValue callbackFunction)
        {
            var thisObject = arguments[1];
            context.OnCommit(() =>
            {
                _callbacks[callbackName] = new CallbackRegistration(instance, thisObject, callbackFunction);
                if (LumenEdgeLog.Enabled)
                    edge("export", $"{callbackName}({string.Join(", ", Callbacks.First(each => each.Name == callbackName).Parameters)})");
            });
            return new Avm1Lookup(true, true);
        }
        return new Avm1Lookup(true, false);
    }

    // Array.pop, shift, join and reverse.
    private static Avm1Lookup listMethod(Avm1ExecutionContext context, Avm1ArrayObject listArray, string name, IReadOnlyList<Avm1Value> arguments)
    {
        var lengthLookup = context.GetMember(listArray, "length");
        var length = lengthLookup.Found ? toNumber(lengthLookup.Value) : 0;
        var count = double.IsFinite(length) && length > 0 ? (int)length : 0;
        string key(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (name == "join")
        {
            var separator = arguments.Count > 0 && !arguments[0].IsUndefined ? toAvmString(arguments[0]) : ",";
            return new Avm1Lookup(true, string.Join(separator, Enumerable.Range(0, count).Select(index =>
                context.GetMember(listArray, key(index)) is { Found: true, Value.IsNullish: false } item
                    ? toAvmString(item.Value) : "")));
        }
        // In place, and the array itself (reward_shop's reward list).
        if (name == "reverse")
        {
            var items = Enumerable.Range(0, count).Select(index => context.GetMember(listArray, key(index)).Value).ToList();
            for (var index = 0; index < count; index++)
                context.SetMember(listArray, key(index), items[count - 1 - index]);
            return new Avm1Lookup(true, listArray);
        }
        if (count == 0)
            return new Avm1Lookup(true, Avm1Value.Undefined);
        Avm1Value removed;
        if (name == "pop")
            removed = context.GetMember(listArray, key(count - 1)).Value;
        else
        {
            removed = context.GetMember(listArray, key(0)).Value;
            for (var index = 1; index < count; index++)
                context.SetMember(listArray, key(index - 1), context.GetMember(listArray, key(index)).Value);
        }
        context.SetMember(listArray, "length", (double)(count - 1));
        return new Avm1Lookup(true, removed);
    }

    // Flash 8's String methods (AS2 semantics: a negative start counts from the end where Flash does, NaN is 0).
    private Avm1Value stringMethod(string text, string name, IReadOnlyList<Avm1Value> arguments)
    {
        bool given(int index) => arguments.Count > index && !arguments[index].IsNullish;
        int number(int index, int otherwise)
        {
            if (!given(index)) return otherwise;
            var value = toNumber(arguments[index]);
            return double.IsNaN(value) ? 0 : (int)Math.Clamp(Math.Truncate(value), int.MinValue / 2, int.MaxValue / 2);
        }
        int fromEnd(int value) => value < 0 ? Math.Max(0, text.Length + value) : Math.Min(value, text.Length);
        switch (name)
        {
            case "split":
            {
                var limit = Math.Clamp(number(1, _limits.MaxStackValues), 0, _limits.MaxStackValues);
                if (limit == 0) return new Avm1ArrayObject([]);
                if (!given(0)) return new Avm1ArrayObject([text]);
                var separator = toAvmString(arguments[0]);
                var parts = new List<Avm1Value>();
                if (separator.Length == 0)
                {
                    for (var i = 0; i < Math.Min(text.Length, limit); i++)
                        parts.Add(text[i].ToString());
                }
                else
                {
                    var start = 0;
                    while (parts.Count < limit)
                    {
                        var end = text.IndexOf(separator, start, StringComparison.Ordinal);
                        if (end < 0)
                        {
                            parts.Add(text[start..]);
                            break;
                        }
                        parts.Add(text[start..end]);
                        start = end + separator.Length;
                    }
                }
                return new Avm1ArrayObject(parts);
            }
            case "substr":
            {
                var start = fromEnd(number(0, 0));
                var length = Math.Clamp(number(1, text.Length - start), 0, text.Length - start);
                return text.Substring(start, length);
            }
            case "substring":
            {
                var (from, to) = (Math.Clamp(number(0, 0), 0, text.Length), Math.Clamp(number(1, text.Length), 0, text.Length));
                return from <= to ? text[from..to] : text[to..from];
            }
            case "slice":
            {
                var (from, to) = (fromEnd(number(0, 0)), fromEnd(number(1, text.Length)));
                return from < to ? text[from..to] : string.Empty;
            }
            case "indexOf":
            {
                var wanted = toAvmString(given(0) ? arguments[0] : Avm1Value.Undefined);
                var from = Math.Clamp(number(1, 0), 0, text.Length);
                return (double)text.IndexOf(wanted, from, StringComparison.Ordinal);
            }
            case "lastIndexOf":
            {
                var wanted = toAvmString(given(0) ? arguments[0] : Avm1Value.Undefined);
                var from = Math.Clamp(number(1, text.Length), 0, text.Length);
                var limit = Math.Min(text.Length, from + wanted.Length);
                return (double)text[..limit].LastIndexOf(wanted, StringComparison.Ordinal);
            }
            case "toUpperCase":
                return text.ToUpperInvariant();
            default:
                return text.ToLowerInvariant();
        }
    }

    Avm1Lookup IAvm1Host.CallMethod(Avm1ExecutionContext context, Avm1Value target, string name, IReadOnlyList<Avm1Value> arguments, int instructionOffset)
    {
        var instance = (DisplayInstance)context.Owner;
        // A plain object's method (Math.cos, Wd.get, a script's own objects): none of the special cases below is about
        // one (they are clips, arrays, strings, the mouse, loaders, super, ExternalInterface, Object.registerClass).
        if (target.Object is { } plain && plain.GetType() == typeof(Avm1Object) && name.Length != 0
            && !ReferenceEquals(plain, _externalInterface) && name != "registerClass")
        {
            var method = context.GetMember(target, name);
            if (method.Found && method.Value.Object is Avm1NativeFunction plainNative)
                return invokeHost(instance, plainNative, arguments);
            if (method.Found && method.Value.Object is Avm1FunctionValue plainFunction)
            {
                plainFunction.ProfileName ??= name;
                return invokeFunction(instance, plainFunction, target, arguments, context);
            }
            if (method.Found && method.Value.Object is Avm1MethodWrapper plainWrapper)
                return plainWrapper.Invoke(target, arguments);
        }
        // A wheel's clips (LumenPlayer.Wheel.cs): asked for every spoke on every step of a scrolling list.
        if (target.Object is DisplayInstance wheeled && name.StartsWith("wheel", StringComparison.Ordinal)
            && wheelCall(wheeled, name, arguments) is { } wheelResult)
            return new Avm1Lookup(true, wheelResult);
        // Branches whose lambdas would capture this method's parameters live in methods of their own: a captured
        // parameter makes C# allocate the closure on every call, and this runs for every script call.
        if (ReferenceEquals(target.Object, _externalInterface) && name == "addCallback")
            return addCallback(context, instance, arguments);
        if (mouseMethod(target, name, arguments) is { } mouseCall)
            return mouseCall;
        if (target.Object is DisplayInstance hitClip && name == "hitTest")
            return hitTest(hitClip, arguments);
        if (name == "toString" && target.Kind is not Avm1Kind.Object)
            return new Avm1Lookup(true, toAvmString(target));
        if (target.String is { } text && name == "charAt")
        {
            var index = arguments.Count > 0 ? (int)toNumber(arguments[0]) : 0;
            return new Avm1Lookup(
                true,
                (uint)index < (uint)text.Length ? text[index].ToString() : string.Empty);
        }
        if (target.String is { } stringTarget && name is "split" or "substr" or "substring" or "slice" or "indexOf" or "lastIndexOf" or "toUpperCase" or "toLowerCase")
            return new Avm1Lookup(true, stringMethod(stringTarget, name, arguments));
        if (target.String is { } codeText && name == "charCodeAt")
        {
            var index = arguments.Count > 0 ? (int)toNumber(arguments[0]) : 0;
            return new Avm1Lookup(
                true,
                (uint)index < (uint)codeText.Length ? (double)codeText[index] : double.NaN);
        }
        if (target.Object is Avm1ArrayObject array && name == "push")
        {
            var lengthLookup = context.GetMember(array, "length");
            var length = lengthLookup.Found ? toNumber(lengthLookup.Value) : 0;
            if (!double.IsFinite(length)
                || length < 0
                || length != Math.Truncate(length)
                || length > _limits.MaxStackValues - arguments.Count)
            {
                return new Avm1Lookup(true, double.NaN);
            }

            var start = (int)length;
            for (var index = 0; index < arguments.Count; index++)
                context.SetMember(array, (start + index).ToString(System.Globalization.CultureInfo.InvariantCulture), arguments[index]);
            var newLength = (double)(start + arguments.Count);
            context.SetMember(array, "length", newLength);
            return new Avm1Lookup(true, newLength);
        }
        if (target.Object is Avm1ArrayObject listArray && name is "pop" or "shift" or "join" or "reverse")
            return listMethod(context, listArray, name, arguments);
        if (target.Object is MovieClipLoaderObject loader && name == "addListener"
            && arguments.Count > 0 && arguments[0].Object is Avm1Object listener)
        {
            loader.Listeners.Add(listener);
            return new Avm1Lookup(true, true);
        }
        if (target.Object is MovieClipLoaderObject clipLoader && name == "loadClip" && arguments.Count >= 2
            && arguments[0].String is { } url && arguments[1].Object is DisplayInstance loadTarget)
        {
            if (LumenEdgeLog.Enabled)
                edge("load", url);
            if (MovieLoader?.Invoke(url) is not { } loaded)
            {
                reportOnce("LUM_AVM_LOADCLIP_UNRESOLVED", instance.CharacterId, instance.Frame,
                    $"MovieClipLoader.loadClip could not resolve '{url}'.");
                return new Avm1Lookup(true, false);
            }
            loadTarget.LoadedMovie = loaded;
            _loadedClips.Add(loadTarget);
            foreach (var each in clipLoader.Listeners)
                _pendingLoadInits.Add((each, loadTarget));
            return new Avm1Lookup(true, true);
        }
        if (target.Object is DisplayInstance { LoadedMovie: { } loadedMovie } && name.Length != 0
            && context.GetMember(target, name).Value.Object is not (Avm1FunctionValue or Avm1NativeFunction or Avm1MethodWrapper))
        {
            var forwarded = callLoadedMovie(loadedMovie.Player, name, arguments);
            if (forwarded.Found)
                return forwarded;
        }
        if (target.Object is DisplayInstance depthTarget && name == "getNextHighestDepth")
        {
            var nextDepth = context.GetNextHighestDepth(depthTarget, depthTarget.Children.Keys);
            return new Avm1Lookup(true, (double)nextDepth);
        }
        if (target.Object is DisplayInstance depthInstance && name == "getDepth")
            return new Avm1Lookup(true, (double)depthInstance.Depth);
        // Unlike Flash, any child (a shape too): a script can reach a clip's unnamed parts.
        if (target.Object is DisplayInstance depthParent && name == "getInstanceAtDepth"
            && arguments.Count > 0 && tryAvmDepth(arguments[0], out var lookupDepth))
            return new Avm1Lookup(true, depthParent.Children.TryGetValue(lookupDepth, out var atDepth) && !atDepth.Removed
                ? atDepth : Avm1Value.Undefined);
        if (target.Object is DisplayInstance swapInstance
            && name == "swapDepths"
            && arguments.Count > 0)
        {
            var destination = arguments[0].Object is DisplayInstance other
                ? other.Depth
                : tryAvmDepth(arguments[0], out var numericDepth)
                    ? numericDepth
                    : long.MinValue;
            if (destination != long.MinValue)
                swapDepth(swapInstance, destination);
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        // ponytail: a clip and its mask are siblings, the mask just under it: a timeline mask set by the script. Clips between
        // the two are clipped as well; a mask elsewhere on the stage needs its own transform when a movie asks for one.
        if (target.Object is DisplayInstance maskedInstance && name == "setMask" && arguments.Count > 0)
        {
            if (arguments[0].Object is DisplayInstance mask && mask.Parent == maskedInstance.Parent && mask.Depth < maskedInstance.Depth)
                mask.ClipDepth = maskedInstance.Depth;
            else
                reportOnce("LUM_AVM_MASK_UNSUPPORTED", instance.CharacterId, instance.Frame,
                    "MovieClip.setMask takes a sibling below the clip.");
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        if (target.Object is DisplayInstance removeInstance && name == "removeMovieClip")
        {
            scheduleRemoval(context, removeInstance);
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        if (target.Object is DisplayInstance emptyParent
            && name == "createEmptyMovieClip"
            && arguments.Count >= 2
            && arguments[0].String is { } emptyName
            && tryAvmDepth(arguments[1], out var emptyDepth))
        {
            var empty = new DisplayInstance(uint.MaxValue, emptyParent.HierarchyDepth + 1, emptyParent)
            {
                Name = emptyName,
                Depth = emptyDepth,
            };
            context.SetTransientMember(emptyParent, emptyName, empty);
            context.SetTransientChild(emptyParent, emptyDepth, empty);
            var emptyAt = emptyParent; // a block local: capturing the pattern variable allocated the closure on every call
            context.OnCommit(() => placeScriptChild(emptyAt, empty));
            return new Avm1Lookup(true, empty);
        }
        if (target.Object is DisplayInstance attachTarget
            && name == "attachMovie"
            && arguments.Count >= 3
            && arguments[0].String is { } linkageName
            && arguments[1].String is { } instanceName
            && tryAvmDepth(arguments[2], out var attachDepth))
        {
            var linkage = linkageName;
            var exported = _movie.Sprites
                .Select(sprite => _sprites[sprite.CharacterId])
                .FirstOrDefault(timeline => timeline.ExportName == linkage);
            if (exported is null)
            {
                reportOnce(
                    "LUM_AVM_ATTACH_EXPORT_NOT_FOUND",
                    instance.CharacterId,
                    instance.Frame,
                    $"MovieClip.attachMovie could not resolve exported symbol '{linkageName}'.");
                return new Avm1Lookup(true, Avm1Value.Undefined);
            }

            var attached = new DisplayInstance(
                exported.CharacterId,
                attachTarget.HierarchyDepth + 1,
                attachTarget)
            {
                Name = instanceName,
                Depth = attachDepth,
            };
            if (arguments.Count >= 4 && arguments[3].Object is Avm1Object initialValues)
            {
                foreach (var (propertyName, propertyValue) in initialValues.Properties)
                    writeMember(attached, propertyName, propertyValue);
            }
            enterFrame(attached, 0, queueActions: true);
            if (_classes.TryGetValue(linkageName, out var attachedClass))
                constructInstance(attached, attachedClass);
            context.SetTransientMember(attachTarget, instanceName, attached);
            context.SetTransientChild(attachTarget, attachDepth, attached);
            var attachAt = attachTarget;
            context.OnCommit(() => placeScriptChild(attachAt, attached));
            return new Avm1Lookup(true, attached);
        }
        // A copy of the clip beside it (same parent): its symbol at its first frame, its colour, blend and class
        // (reward_shop's reward sliders). Unlike Flash, the copy starts at the parent's origin, not at the original's
        // place: Green's sliders sit there (the template is authored at y -90, then SetAndStart moves the copy up 90;
        // with Flash's copied transform they end a row too high, under the title; checked against Green in
        // TaikoRecomp, session-rewards-7).
        if (target.Object is DisplayInstance original
            && name == "duplicateMovieClip"
            && original.Parent is { } duplicateParent
            && arguments.Count >= 2
            && arguments[0].String is { } duplicateName
            && tryAvmDepth(arguments[1], out var duplicateDepth))
        {
            var duplicate = new DisplayInstance(original.CharacterId, original.HierarchyDepth, duplicateParent)
            {
                Name = duplicateName,
                Depth = duplicateDepth,
                Color = original.Color,
                BlendMode = original.BlendMode,
                Visible = original.Visible,
                ScriptTransformed = true,
            };
            if (arguments.Count >= 3 && arguments[2].Object is Avm1Object duplicateValues)
            {
                foreach (var (propertyName, propertyValue) in duplicateValues.Properties)
                    writeMember(duplicate, propertyName, propertyValue);
            }
            enterFrame(duplicate, 0, queueActions: true);
            if (original.ConstructedClass is { } duplicateClass)
                constructInstance(duplicate, duplicateClass);
            context.SetTransientMember(duplicateParent, duplicateName, duplicate);
            context.SetTransientChild(duplicateParent, duplicateDepth, duplicate);
            var duplicateAt = duplicateParent;
            context.OnCommit(() => placeScriptChild(duplicateAt, duplicate));
            return new Avm1Lookup(true, duplicate);
        }
        // clip.tween({_x: 360, _alpha: 0}, frames, "out", onDone) / clip.stopTweens() (LumenPlayer.Tweens.cs).
        if (target.Object is DisplayInstance tweened && name is "tween" or "stopTweens")
            return new Avm1Lookup(true, name == "tween" ? tween(tweened, arguments) : stopTweens(tweened));
        if (target.Object is DisplayInstance shaded && name == "setShaderParam")
        {
            if (arguments.Count >= 2 && tryDisplayNumber(arguments[0], out var slotNum))
            {
                var slot = (int)slotNum;
                var x = tryDisplayNumber(arguments[1], out var vx) ? (float)vx : 0f;
                var y = arguments.Count > 2 && tryDisplayNumber(arguments[2], out var vy) ? (float)vy : 0f;
                var z = arguments.Count > 3 && tryDisplayNumber(arguments[3], out var vz) ? (float)vz : 0f;
                var w = arguments.Count > 4 && tryDisplayNumber(arguments[4], out var vw) ? (float)vw : 0f;
                var vec = new System.Numerics.Vector4(x, y, z, w);
                var current = shaded.Shader ?? new Rendering.LumenShader("", default, default);
                // Scripts set the same values every frame: a new object only when one changes.
                if (slot == 0 && current.Param0 != vec) shaded.Shader = current with { Param0 = vec };
                else if (slot == 1 && current.Param1 != vec) shaded.Shader = current with { Param1 = vec };
            }
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        if (target.Object is DisplayInstance targetInstance && name is "play" or "stop")
        {
            if (ReferenceEquals(targetInstance, instance))
                context.PendingPlayback = name == "play";
            targetInstance.Playing = name == "play";
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        // One frame on or back, and stop there; at either end it only stops (Flash).
        if (target.Object is DisplayInstance steppedClip && name is "nextFrame" or "prevFrame")
        {
            if (ReferenceEquals(steppedClip, instance))
                context.PendingPlayback = false;
            if (_sprites.TryGetValue(steppedClip.CharacterId, out var steps))
                jumpInstance(steppedClip, Math.Clamp(steppedClip.Frame + (name == "nextFrame" ? 1 : -1), 0, steps.Frames.Length - 1), play: false);
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        if (target.Object is DisplayInstance jumpTarget
            && name is "gotoAndPlay" or "gotoAndStop"
            && arguments.Count > 0)
        {
            if (tryResolveTimelineFrame(jumpTarget, arguments[0], out var targetFrame))
            {
                if (ReferenceEquals(jumpTarget, instance))
                    context.PendingPlayback = name == "gotoAndPlay";
                jumpInstance(jumpTarget, targetFrame, name == "gotoAndPlay");
            }
            // Some movies jump to a missing label every frame: the message (every label, sorted) only the first time.
            else if (!_diagnosticKeys.Contains(("LUM_AVM_GOTO_INVALID", instance.CharacterId, instance.Frame, jumpTarget.Name)))
                reportOnce(
                    "LUM_AVM_GOTO_INVALID",
                    instance.CharacterId,
                    instance.Frame,
                    $"Movie clip method '{name}' on character {jumpTarget.CharacterId} "
                    + $"instance '{jumpTarget.Name}' could not resolve target '{toAvmString(arguments[0])}'; "
                    + $"available labels: {string.Join(", ", _sprites[jumpTarget.CharacterId].Labels.Keys.Order(StringComparer.Ordinal))}.",
                    jumpTarget.Name, format: false);
            return new Avm1Lookup(true, Avm1Value.Undefined);
        }
        if (name.Length == 0 && target.Object is Avm1Object)
            return new Avm1Lookup(true, Avm1Value.Undefined);
        if (name == "registerClass"
            && ReferenceEquals(target.Object, _globals["Object"].Object)
            && arguments.Count >= 2
            && arguments[0].String is { } exportName
            && arguments[1].Object is Avm1FunctionValue registeredClass)
        {
            var (classExport, classFunction) = (exportName, registeredClass);
            context.OnCommit(() => registerClass(classExport, classFunction));
            return new Avm1Lookup(true, true);
        }
        var receiver = target.Object is Avm1SuperValue super ? super.ThisValue : target;
        var candidate = name.Length == 0
            ? target.Object is Avm1SuperValue superTarget
                ? superTarget.Level?.GetProperty("__constructor__") ?? default
                : new Avm1Lookup(target.Object is Avm1FunctionValue, target)
            : context.GetMember(target, name);
        if (candidate.Found && candidate.Value.Object is Avm1FunctionValue function)
        {
            if (name.Length > 0) function.ProfileName ??= name;
            return invokeFunction(instance, function, receiver, arguments, context);
        }
        if (candidate.Found && candidate.Value.Object is Avm1MethodWrapper wrapper)
            return wrapper.Invoke(receiver, arguments);
        if (candidate.Found && candidate.Value.Object is Avm1NativeFunction nativeFunction)
            return invokeHost(instance, nativeFunction, arguments);
        if (target.Object is Avm1SuperValue && name.Length == 0)
            return new Avm1Lookup(true, Avm1Value.Undefined);
        reportOnce(
            "LUM_AVM_METHOD_UNRESOLVED",
            instance.CharacterId,
            instance.Frame,
            $"AVM method '{name}' at action offset 0x{instructionOffset:X} is not registered on {describeAvmType(target)}; undefined was returned.");
        return default;
    }

    Avm1Lookup IAvm1Host.ConstructObject(Avm1ExecutionContext context, string name, IReadOnlyList<Avm1Value> arguments)
    {
        var instance = (DisplayInstance)context.Owner;
        var candidate = context.GetVariable(name);
        Avm1Object value;
        if (name == "Array")
        {
            if (arguments.Count == 1
                && toNumber(arguments[0]) is var requestedLength
                && double.IsFinite(requestedLength)
                && requestedLength >= 0
                && requestedLength == Math.Truncate(requestedLength)
                && requestedLength <= _limits.MaxStackValues)
            {
                value = new Avm1ArrayObject(new Avm1Value[(int)requestedLength]); // all undefined
            }
            else
                value = new Avm1ArrayObject(arguments);
        }
        else if (candidate.Value.Object is MovieClipLoaderConstructor)
            return new Avm1Lookup(true, new MovieClipLoaderObject());
        else if (candidate.Value.Object is DateConstructor)
            return new Avm1Lookup(true, createDate(arguments));
        else
            value = new Avm1Object();
        value.Properties["__constructor__"] = name;
        value.Properties["__arguments__"] = new Avm1ArrayObject(arguments);
        if (candidate.Found && candidate.Value.Object is Avm1FunctionValue constructor)
        {
            value.Prototype = constructor.GetProperty("prototype").Value.Object as Avm1Object;
            if (!invokeFunction(instance, constructor, value, arguments, context).Found)
                return default;
        }
        return new Avm1Lookup(true, value);
    }

    void IAvm1Host.GotoLabel(Avm1ExecutionContext context, string label)
    {
        var instance = (DisplayInstance)context.Owner;
        var timeline = _sprites[instance.CharacterId];
        if (timeline.Labels.TryGetValue(label, out var frame))
            jumpInstance(instance, frame, context.PendingPlayback ?? instance.Playing);
        else
            reportOnce(
                "LUM_AVM_GOTO_INVALID",
                instance.CharacterId,
                instance.Frame,
                $"Timeline action could not resolve label '{label}'.");
    }

    Avm1Lookup IAvm1Host.CloneSprite(Avm1ExecutionContext context, Avm1Value source, string name, int depth)
    {
        if (source.Object is not DisplayInstance sourceInstance
            || sourceInstance.Parent is not DisplayInstance parent
            || depth < 0)
            return default;
        var clone = cloneInstance(sourceInstance, parent, name);
        clone.Depth = depth;
        context.SetTransientMember(parent, name, clone);
        context.SetTransientChild(parent, depth, clone);
        context.OnCommit(() =>
        {
            var targetDepth = (long)depth;
            if (parent.Children.TryGetValue(targetDepth, out var replaced))
                replaced.Removed = true;
            parent.Children[targetDepth] = clone;
        });
        return new Avm1Lookup(true, clone);
    }

    void IAvm1Host.RemoveSprite(Avm1ExecutionContext context, Avm1Value target)
    {
        if (target.Object is not DisplayInstance targetInstance
            || targetInstance.Parent is null)
            return;
        scheduleRemoval(context, targetInstance);
    }

    void IAvm1Host.GotoFrame(Avm1ExecutionContext context, Avm1Value value, bool play, int bias)
    {
        var instance = (DisplayInstance)context.Owner;
        var target = instance;
        if (value.String is { } pathAndFrame && pathAndFrame.LastIndexOf(':') is var separator && separator >= 0)
        {
            var path = pathAndFrame[..separator];
            target = path.StartsWith('/') ? _root : instance;
            foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                target = part is ".." or "_parent" ? target?.Parent
                    : target?.Children.Values.FirstOrDefault(child => !child.Removed && child.Name == part);
                if (target is null)
                    return;
            }
            value = pathAndFrame[(separator + 1)..];
        }
        if (_sprites.TryGetValue(target.CharacterId, out var targetTimeline)
            && tryResolveTimelineFrame(target, value, out var frame)
            && frame + bias < targetTimeline.Frames.Length)
        {
            if (ReferenceEquals(target, instance))
                context.PendingPlayback = play;
            jumpInstance(target, frame + bias, play);
        }
    }

    void IAvm1Host.HostCommand(Avm1ExecutionContext context, string command, string argument)
    {
        if (LumenEdgeLog.Enabled)
            edge("command", $"{command} {argument}");
        HostCommand?.Invoke(command, argument);
    }

    Avm1Lookup IAvm1Host.ConstructMethod(Avm1ExecutionContext context, Avm1Value target, string name, IReadOnlyList<Avm1Value> arguments)
    {
        var instance = (DisplayInstance)context.Owner;
        var candidate = string.IsNullOrEmpty(name) ? new Avm1Lookup(true, target) : context.GetMember(target, name);
        if (candidate.Value.Object is ColorTransformConstructor)
            return new Avm1Lookup(true, createColorTransform(arguments));
        if (candidate.Value.Object is not Avm1FunctionValue constructor)
        {
            reportOnce("LUM_AVM_CONSTRUCTOR_UNRESOLVED", instance.CharacterId, instance.Frame,
                $"AVM constructor '{name}' is not registered.");
            return default;
        }
        var value = new Avm1Object { Prototype = constructor.GetProperty("prototype").Value.Object as Avm1Object };
        value.Properties["__constructor__"] = constructor;
        return invokeFunction(instance, constructor, value, arguments, context).Found
            ? new Avm1Lookup(true, value) : default;
    }
}
