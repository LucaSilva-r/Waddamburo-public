using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// The timelines: seeking, advancing each clip a frame, placements, constructors, frame scripts and enterFrame, in
// Flash's order.
public sealed partial class LumenPlayer
{
    private void seekCore(int frame, bool play)
    {
        _pendingActions.Clear();
        _root.Playing = true;
        restoreInstance(_root, frame);
        _root.Playing = play;
        enqueueCurrentFrameActions(_root);
        drainActions();
        snapshotInstances(_root);
    }

    /// <summary>
    /// What is on screen now becomes the interpolation's starting point, as <see cref="Advance(LumenInputSnapshot)"/>
    /// would make it: the next snapshot draws the movie exactly as it is. For clips a script sets every frame
    /// (a roll's width, following its exact place), which must not blend from the last tick's state.
    /// </summary>
    public void HoldStill() => snapshotInstances(_root);

    // Lists reused by advanceSubtree (it runs every tick, and again inside scripts that fast-forward a clip: a pool).
    private readonly Stack<List<DisplayInstance>> _instanceLists = new();

    private void advanceSubtree(DisplayInstance root, bool queueActions)
    {
        var existing = _instanceLists.Count > 0 ? _instanceLists.Pop() : [];
        try
        {
            collectPlayingInstances(root, existing);
            for (var index = 0; index < existing.Count; index++)
            {
                if (!existing[index].Removed)
                    advanceInstance(existing[index], queueActions);
            }
        }
        finally
        {
            existing.Clear();
            _instanceLists.Push(existing);
        }
    }

    public LumenRenderSnapshot CreateRenderSnapshot(float interpolationFraction = 1f)
    {
        if (!float.IsFinite(interpolationFraction) || interpolationFraction < 0 || interpolationFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(interpolationFraction));
        // The builder keeps its capacity between frames: one exact-size array per snapshot, no regrowth.
        _quads.Clear();
        resetMasks();
        appendInstance(
            _root,
            LumenMatrix.Identity,
            ColorState.Identity,
            LumenRenderBlend.Normal,
            interpolationFraction,
            _quads);
        return new LumenRenderSnapshot(StageWidth, StageHeight, _quads.ToImmutable());
    }

    /// <summary>This frame's quads appended to <paramref name="into"/> (a scene's builder): no array of their own.
    /// <paramref name="visibleOnly"/> leaves out fully transparent clips (a frame to draw); picking and measuring want them.</summary>
    public void AppendRenderQuads(float interpolationFraction, ImmutableArray<LumenRenderQuad>.Builder into, bool visibleOnly = false)
    {
        if (!float.IsFinite(interpolationFraction) || interpolationFraction < 0 || interpolationFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(interpolationFraction));
        ArgumentNullException.ThrowIfNull(into);
        resetMasks();
        _visibleOnly = visibleOnly;
        try
        {
            appendInstance(_root, LumenMatrix.Identity, ColorState.Identity, LumenRenderBlend.Normal, interpolationFraction, into);
        }
        finally
        {
            _visibleOnly = false;
        }
    }

    private bool _visibleOnly;

    private readonly ImmutableArray<LumenRenderQuad>.Builder _quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();

    // A movie's compiled timelines, shared by every player of it (they never change).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LmbMovieDefinition, Dictionary<uint, SpriteTimeline>> _compiled = new();

    private static Dictionary<uint, SpriteTimeline> compiled(LmbMovieDefinition movie) => _compiled.GetValue(movie, static movie =>
        movie.Sprites.ToDictionary(static sprite => sprite.CharacterId, sprite => compileTimeline(sprite, movie.Strings)));

    /// <summary>Compiles a movie's timelines now (on any thread), so its first player starts without that work.</summary>
    public static void Compile(LmbMovieDefinition movie) => compiled(movie);

    private static SpriteTimeline compileTimeline(
        LmbSpriteDefinition sprite,
        ImmutableArray<LmbString> strings)
    {
        var frameCount = checked((int)sprite.DeclaredFrameCount);
        // A frame's commands follow one another: each run is copied once, at its size (a growing list per frame took 1 KB
        // even for an empty one, a hundred megabytes over a game's movies).
        var frames = new ImmutableArray<LmbTimelineCommand>[frameCount];
        Array.Fill(frames, []);
        int? ordinaryFrame = null;
        int? keyFrame = null;
        var keyFrames = new Dictionary<int, ImmutableArray<LmbTimelineCommand>>();
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < sprite.Timeline.Length; at++)
        {
            switch (sprite.Timeline[at])
            {
                case { Kind: LmbCommandKind.ShowFrame } show when show.Frame < (uint)frameCount:
                    ordinaryFrame = (int)show.Frame;
                    keyFrame = null;
                    break;
                case { Kind: LmbCommandKind.FrameKey } key when key.Frame < (uint)frameCount:
                    ordinaryFrame = null;
                    keyFrame = (int)key.Frame;
                    keyFrames.TryAdd(keyFrame.Value, []);
                    break;
                case { Kind: LmbCommandKind.FrameLabel } label
                    when label.StringIndex < (uint)strings.Length
                        && label.Frame < (uint)frameCount:
                    // A name used twice (dance_b_20: "dance" at 80 and 399, its loop jumping from 399) means the first, as in Flash.
                    labels.TryAdd(strings[checked((int)label.StringIndex)].Value, checked((int)label.Frame));
                    break;
                default:
                    var first = at;
                    while (at + 1 < sprite.Timeline.Length
                        && sprite.Timeline[at + 1].Kind is not (LmbCommandKind.ShowFrame or LmbCommandKind.FrameKey or LmbCommandKind.FrameLabel))
                        at++;
                    var run = sprite.Timeline.AsSpan(first, at + 1 - first);
                    if (ordinaryFrame is int frame)
                        frames[frame] = frames[frame].AddRange(run);
                    else if (keyFrame is int of)
                        keyFrames[of] = keyFrames[of].AddRange(run);
                    break;
            }
        }
        return new SpriteTimeline(
            sprite.CharacterId,
            sprite.ExportStringIndex is uint exportIndex && exportIndex < strings.Length
                ? strings[checked((int)exportIndex)].Value
                : null,
            [.. frames],
            keyFrames.ToImmutableDictionary(),
            labels.ToImmutableDictionary(StringComparer.Ordinal));
    }

    private void restoreInstance(DisplayInstance instance, int targetFrame)
    {
        var timeline = _sprites[instance.CharacterId];
        if ((uint)targetFrame >= (uint)timeline.Frames.Length)
            throw new ArgumentOutOfRangeException(nameof(targetFrame));
        if (timeline.Frames.Length > 1)
            instance.Mark(ClipMarks.Animated);

        var keyFrame = -1;
        foreach (var (frame, _) in timeline.KeyFrames)
            if (frame <= targetFrame && frame > keyFrame)
                keyFrame = frame;
        clearChildren(instance);
        if (keyFrame >= 0)
        {
            instance.Frame = keyFrame;
            applyCommands(instance, timeline.KeyFrames[keyFrame], queueActions: false);
            foreach (var child in childrenOf(instance))
            {
                if (!_sprites.TryGetValue(child.CharacterId, out var childTimeline)
                    || childTimeline.Frames.IsEmpty)
                {
                    continue;
                }
                var age = Math.Max(0, keyFrame - child.FirstFrame);
                restoreInstance(child, age % childTimeline.Frames.Length);
            }
        }
        else
        {
            instance.Frame = -1;
            enterFrame(instance, 0, queueActions: false);
            keyFrame = 0;
        }

        for (var frame = keyFrame + 1; frame <= targetFrame; frame++)
            advanceSubtree(instance, queueActions: false);
    }

    private void advanceInstance(DisplayInstance instance, bool queueActions)
    {
        if (!instance.Playing)
            return;
        var timeline = timelineOf(instance);
        if (timeline.Frames.Length == 0)
            return;
        // Flash: a one-frame timeline has nowhere to go, so playing it neither loops nor re-runs its
        // frame script (cut_in's frame-0 setup would reset its state every tick).
        if (timeline.Frames.Length == 1)
            return;
        var nextFrame = instance.Frame + 1;
        if (nextFrame >= timeline.Frames.Length)
        {
            rewindTimeline(instance, 0, queueActions);
            return;
        }
        enterFrame(instance, nextFrame, queueActions);
    }

    // rewindTimeline's lists, reused: short loops rewind every few ticks.
    private readonly Stack<Dictionary<long, DisplayInstance>> _reusableChildren = new();

    private void rewindTimeline(DisplayInstance instance, int targetFrame, bool queueActions)
    {
        // The timeline's children come out from the end (RemoveAt shifts what follows; nothing does there): a song
        // select scroll rewinds clips with many children every tick.
        var children = instance.Children;
        var reusable = _reusableChildren.TryPop(out var free) ? free : [];
        for (var index = children.Count - 1; index >= 0; index--)
        {
            var child = children.GetValueAtIndex(index);
            if (!child.FromTimeline)
                continue;
            reusable[children.GetKeyAtIndex(index)] = child;
            children.RemoveAt(index);
        }

        instance.ReusableTimelineChildren = reusable;
        instance.Frame = -1;
        try
        {
            for (var frame = 0; frame <= targetFrame; frame++)
                enterFrame(instance, frame, queueActions && frame == targetFrame);
        }
        finally
        {
            foreach (var child in reusable.Values)
                child.Removed = true;
            instance.ReusableTimelineChildren = null;
            reusable.Clear();
            _reusableChildren.Push(reusable);
        }
        foreach (var child in childrenOf(instance))
        {
            child.PreviousTransform = null;
            child.PreviousMultiply = null;
            child.Mark(ClipMarks.Moved);
        }
    }

    private SpriteTimeline timelineOf(DisplayInstance instance) => instance.Timeline ??= _sprites[instance.CharacterId];

    private void enterFrame(DisplayInstance instance, int frame, bool queueActions)
    {
        var timeline = timelineOf(instance);
        if ((uint)frame >= (uint)timeline.Frames.Length)
            return;
        instance.Frame = frame;
        if (timeline.Frames.Length > 1)
            instance.Mark(ClipMarks.Animated);
        _frameDepth++;
        try
        {
            applyCommands(instance, timeline.Frames[frame], queueActions);
        }
        finally
        {
            _frameDepth--;
            drainConstructions();
        }
    }

    // Build the display tree first, then initialize parent state before child constructors read it.
    // Prototypes are available immediately, so a parent's constructor can still find child methods.
    private void queueConstruction(DisplayInstance instance, Avm1FunctionValue function)
    {
        instance.ScriptPrototype = function.GetProperty("prototype").Value.Object as Avm1Object;
        markScripted(instance);
        _pendingConstructions.Add((instance, function));
    }

    private void drainConstructions()
    {
        if (_frameDepth != 0 || _actionDepth != 0 || _constructing) return;
        _constructing = true;
        try
        {
            while (_pendingConstructions.Count > 0)
            {
                var pending = _pendingConstructions.OrderBy(static entry => entry.Instance.HierarchyDepth).ToArray();
                _pendingConstructions.Clear();
                foreach (var (instance, function) in pending)
                    if (!instance.Removed && !ReferenceEquals(instance.ConstructedClass, function))
                        constructInstance(instance, function);
            }
        }
        finally { _constructing = false; }
    }

    private void applyCommands(
        DisplayInstance instance,
        ImmutableArray<LmbTimelineCommand> commands,
        bool queueActions)
    {
        foreach (ref readonly var command in commands.AsSpan())
        {
            switch (command.Kind)
            {
                case LmbCommandKind.PlaceObject:
                    applyPlacement(instance, command, queueActions);
                    break;
                case LmbCommandKind.RemoveObject:
                    // From PackedDepth, the word the file carries: a command made `with { PackedDepth = ... }` (the movie editor's
                    // clears) keeps its template's Depth.
                    var depth = TimelineDepthBase + (int)(command.PackedDepth >> 16);
                    if (instance.Children.TryGetValue(depth, out var removed))
                    {
                        instance.Children.Remove(depth);
                        removed.Removed = true;
                    }
                    break;
                case LmbCommandKind.DoAction when queueActions:
                    enqueueAction(instance, command);
                    break;
            }
        }
    }

    private void enqueueCurrentFrameActions(DisplayInstance instance)
    {
        if (instance.Removed || instance.Frame < 0)
            return;
        var timeline = _sprites[instance.CharacterId];
        foreach (var action in timeline.Frames[instance.Frame])
            if (action.Kind == LmbCommandKind.DoAction)
                enqueueAction(instance, action);
        foreach (var child in childrenOf(instance))
        {
            if (_sprites.ContainsKey(child.CharacterId))
                enqueueCurrentFrameActions(child);
        }
    }

    private void drainActions()
    {
        var processed = 0;
        do
        {
            _actionDepth++;
            try { processed = drainActionBatch(processed); }
            finally
            {
                _actionDepth--;
                drainConstructions();
            }
        }
        // Constructors can seek timelines and enqueue the scripts that export host callbacks.
        // Finish those scripts before returning to the host, sharing the same action budget.
        while (_pendingActions.Count > 0);
    }

    private int drainActionBatch(int processed)
    {
        while (_pendingActions.Count > 0 && processed < _limits.MaxPendingActions)
        {
            var remaining = _limits.MaxPendingActions - processed;
            var batch = _pendingActions.Count == 1 ? [_pendingActions[0]] : _pendingActions
                .OrderBy(action => action.Instance.HierarchyDepth)
                .ThenBy(action => action.Sequence)
                .Take(remaining)
                .ToArray();
            var dropped = _pendingActions.Count - batch.Length;
            _pendingActions.Clear();
            foreach (var pending in batch)
            {
                processed++;
                if (pending.Instance.Removed)
                    continue;
                if (!pending.IsInitialization)
                {
                    // Class initialization records form a block. Construct the registered clips
                    // before the following ordinary frame script starts using their state.
                    _actionDepth--;
                    try { drainConstructions(); }
                    finally { _actionDepth++; }
                }
                if (pending.ActionIndex >= (uint)_movie.Actions.Length)
                {
                    reportOnce(
                        "LUM_ACTION_DEFERRED",
                        pending.Instance.CharacterId,
                        pending.Instance.Frame,
                        $"AVM action {pending.ActionIndex} requires the full interpreter.");
                    continue;
                }

                var status = executeAction(
                    pending.Instance,
                    _movie.Actions[checked((int)pending.ActionIndex)].Code);
                if (status == Avm1ExecutionStatus.Success)
                    continue;
                var limited = status is Avm1ExecutionStatus.InstructionLimit
                    or Avm1ExecutionStatus.StackLimit
                    or Avm1ExecutionStatus.RegisterLimit;
                reportOnce(
                    limited ? "LUM_ACTION_LIMIT" : "LUM_ACTION_DEFERRED",
                    pending.Instance.CharacterId,
                    pending.Instance.Frame,
                    limited
                        ? $"AVM action {pending.ActionIndex} reached the {status} safety limit."
                        : $"AVM action {pending.ActionIndex} requires unsupported semantics or failed with {status}.");
            }
            if (dropped == 0)
                continue;
            reportOnce(
                "LUM_ACTION_QUEUE_LIMIT",
                _root.CharacterId,
                _root.Frame,
                $"Pending AVM action limit {_limits.MaxPendingActions} was reached; {dropped} actions were dropped.");
        }
        if (_pendingActions.Count > 0)
        {
            var dropped = _pendingActions.Count;
            _pendingActions.Clear();
            reportOnce(
                "LUM_ACTION_QUEUE_LIMIT",
                _root.CharacterId,
                _root.Frame,
                $"Pending AVM action limit {_limits.MaxPendingActions} was reached; {dropped} actions were dropped.");
        }
        return processed;
    }

    private List<DisplayInstance>? _enterFrameScratch;

    private void dispatchEnterFrameHandlers(DisplayInstance? subtree = null)
    {
        // One list reused tick after tick (a handler that dispatches again, re-entering, takes a fresh one).
        var instances = _enterFrameScratch ?? [];
        _enterFrameScratch = null;
        instances.Clear();
        try
        {
            dispatchEnterFrameHandlers(subtree, instances);
        }
        finally
        {
            instances.Clear();
            _enterFrameScratch = instances;
        }
    }

    private void dispatchEnterFrameHandlers(DisplayInstance? subtree, List<DisplayInstance> instances)
    {
        collectInstancesPostOrder(subtree ?? _root, instances);
        var newest = Avm1Ids.Last;
        var late = _lateHandlers.Count;
        _dispatching++;
        try { runEnterFrameHandlers(subtree ?? _root, instances, newest, late); }
        finally
        {
            if (--_dispatching == 0)
                _lateHandlers.Clear();
        }
    }

    // Clips given their first handler while handlers run: not collected, but one a full walk would still have come to runs.
    private readonly List<DisplayInstance> _lateHandlers = [];
    private int _dispatching;

    private void markScripted(DisplayInstance instance)
    {
        instance.Mark(ClipMarks.Scripted);
        if (_dispatching > 0)
            _lateHandlers.Add(instance);
    }

    private void writeVariable(DisplayInstance instance, string name, Avm1Value value)
    {
        instance.Variables[name] = value;
        if (name == "onEnterFrame")
            markScripted(instance);
    }

    private static bool holds(DisplayInstance top, DisplayInstance? clip)
    {
        while (clip is not null && !ReferenceEquals(clip, top))
            clip = clip.Parent;
        return clip is not null;
    }

    /// <summary>Whether the enter-frame walk (children before their holder, the last child first) comes to a clip before another.</summary>
    private static bool runsBefore(DisplayInstance clip, DisplayInstance other)
    {
        // Both of one tree (holds): up to the two siblings that hold them.
        var (left, right) = (clip, other);
        while (left.HierarchyDepth > other.HierarchyDepth) left = left.Parent!;
        while (right.HierarchyDepth > clip.HierarchyDepth) right = right.Parent!;
        if (ReferenceEquals(left, right))
            return clip.HierarchyDepth > other.HierarchyDepth;
        while (!ReferenceEquals(left.Parent, right.Parent))
            (left, right) = (left.Parent!, right.Parent!);
        return left.Depth > right.Depth;
    }

    private void runEnterFrameHandlers(DisplayInstance top, List<DisplayInstance> instances, int newest, int late)
    {
        if (instances.Count > _limits.MaxPendingActions)
        {
            reportOnce(
                "LUM_EVENT_QUEUE_LIMIT",
                _root.CharacterId,
                _root.Frame,
                $"Enter-frame candidate count {instances.Count} exceeds the {_limits.MaxPendingActions}-event limit.");
            instances.RemoveRange(_limits.MaxPendingActions, instances.Count - _limits.MaxPendingActions);
        }
        for (var at = 0; at < instances.Count; at++)
        {
            var instance = instances[at];
            if (instance.Removed)
                continue;
            // Its own handler or its class's (as readMember finds them, without the child names, built-in properties and
            // the rest it tries first: every clip asked every tick). ponytail: a child clip named onEnterFrame no longer
            // hides the clip's handler.
            var handler = instance.Variables.TryGetValue("onEnterFrame", out var own) ? own
                : instance.ScriptPrototype?.GetProperty("onEnterFrame") is { Found: true } inherited ? inherited.Value : default;
            if (handler.Object is Avm1FunctionValue function)
            {
                function.ProfileName ??= "onEnterFrame";
                invokeFunction(instance, function, instance, []);
                for (; late < _lateHandlers.Count; late++)
                {
                    var added = _lateHandlers[late];
                    if (added.AvmId > newest || !holds(top, added) || !runsBefore(instance, added) || instances.Contains(added))
                        continue; // made since the walk, outside it, its turn passed, or collected
                    var place = at + 1;
                    while (place < instances.Count && runsBefore(instances[place], added))
                        place++;
                    instances.Insert(place, added);
                }
            }
        }
    }

    private void enqueueAction(DisplayInstance instance, in LmbTimelineCommand action)
    {
        if (_pendingActions.Count >= _limits.MaxPendingActions)
        {
            reportOnce(
                "LUM_ACTION_QUEUE_LIMIT",
                instance.CharacterId,
                instance.Frame,
                $"Pending AVM action limit {_limits.MaxPendingActions} was reached.");
            return;
        }
        _pendingActions.Add(new PendingFrameAction(instance, action.ActionIndex, _nextActionSequence++,
            (action.Unknown & 0x01000000) != 0));
    }
}
