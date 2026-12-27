using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// Small deterministic display-list core. It currently applies ordinary-frame
/// placement/removal records, restores F105 seek snapshots, and builds interpolated
/// render snapshots, and executes the bounded AVM subset used by initialized
/// timelines.
/// </summary>
public sealed partial class LumenPlayer : IAvm1Host
{
    private const float TranslationCutThreshold = 200f;
    private const float ColorCutThreshold = 0.3f;
    /// <summary>A clip placed by a timeline at depth d sits at this plus d (script-made clips use depths of their own).</summary>
    public const long TimelineDepthBase = -16384;

    private readonly LmbMovieDefinition _movie;
    private readonly LumenRuntimeLimits _limits;
    private readonly Dictionary<uint, LmbShapeDefinition> _shapes;
    private readonly Dictionary<uint, SpriteTimeline> _sprites;
    private readonly Dictionary<uint, LmbTextDefinition> _texts;
    private readonly List<LumenRuntimeDiagnostic> _diagnostics = [];
    // Reported diagnostics by (code, character, frame, detail): a tuple, so the per-frame check builds no string.
    private readonly HashSet<(string Code, uint Character, int Frame, string Detail)> _diagnosticKeys = [];
    private readonly List<PendingFrameAction> _pendingActions = [];
    private readonly List<(DisplayInstance Instance, Avm1FunctionValue Class)> _pendingConstructions = [];
    private int _frameDepth;
    private int _actionDepth;
    private bool _constructing;
    // Clips a goto creates on the frames it passes through (their scripts are not queued there).
    private List<DisplayInstance>? _gotoBorn;
    private readonly Dictionary<string, Avm1Value> _globals = new(StringComparer.Ordinal);
    // The globals table as a script sees it (_global), made once.
    private Avm1Value GlobalsValue => Avm1Value.Wrap(_globals);
    private readonly Dictionary<string, Avm1FunctionValue> _classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CallbackRegistration> _callbacks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativeFillBinding> _nativeFills = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string[] Path, (LumenNativeSurfaceKey Surface, LumenNativeSurfacePlacement Box, bool Replace) Overlay)> _overlays =
        new(StringComparer.Ordinal);
    private readonly Avm1Object _externalInterface = new();
    private readonly DisplayInstance _root;
    private LumenInputSnapshot _inputSnapshot = LumenInputSnapshot.Empty;
    private long _nextActionSequence;
    private int _callDepth;
    private Avm1ExecutionContext? _activeContext;

    private readonly bool _scriptsEnabled;

    public LumenPlayer(
        LmbMovieDefinition movie,
        float stageWidth,
        float stageHeight,
        uint? rootCharacterId = null,
        LumenRuntimeLimits? limits = null,
        ILumenHostBinding? hostBinding = null,
        Func<string, LumenLoadedMovie?>? movieLoader = null,
        bool scriptsEnabled = true,
        Action<LumenPlayer>? beforeFirstFrame = null)
    {
        ArgumentNullException.ThrowIfNull(movie);
        MovieLoader = movieLoader;
        _scriptsEnabled = scriptsEnabled;
        if (!float.IsFinite(stageWidth) || stageWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageWidth));
        if (!float.IsFinite(stageHeight) || stageHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageHeight));

        _movie = movie;
        _limits = limits ?? LumenRuntimeLimits.Default;
        StageWidth = stageWidth;
        StageHeight = stageHeight;
        _shapes = movie.Shapes.ToDictionary(shape => shape.CharacterId);
        _texts = movie.Texts.ToDictionary(text => text.CharacterId);
        _sprites = compiled(movie);
        var rootId = rootCharacterId ?? movie.Properties?.RootCharacterId
            ?? throw new ArgumentException("The movie has no candidate root sprite; provide a root character ID.", nameof(rootCharacterId));
        if (!_sprites.ContainsKey(rootId))
            throw new ArgumentException($"Root character {rootId} is not a defined sprite.", nameof(rootCharacterId));

        _root = new DisplayInstance(rootId, hierarchyDepth: 0, parent: null) { Name = "_level0" };
        _globals["_global"] = GlobalsValue;
        _globals["_root"] = Avm1Value.Of(_root);
        _globals["Object"] = createBuiltinConstructor();
        _globals["MovieClip"] = createBuiltinConstructor();
        _globals["Array"] = createBuiltinConstructor();
        _globals["MovieClipLoader"] = Avm1Value.Of(new MovieClipLoaderConstructor());
        _globals["Date"] = Avm1Value.Of(new DateConstructor());
        installKeyObject();
        installMathObject();
        installExternalInterface();
        _globals["parseInt"] = new Avm1NativeFunction("parseInt", call =>
        {
            var text = call.Arguments.Length > 0 && call.Arguments[0].Kind == LumenHostValueKind.Text
                ? call.Arguments[0].AsString().Trim() : call.Arguments.Length > 0 && call.Arguments[0].Kind == LumenHostValueKind.Number
                    ? ((long)call.Arguments[0].AsNumber()).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
            var radix = call.Arguments.Length > 1 && call.Arguments[1].Kind == LumenHostValueKind.Number ? (int)call.Arguments[1].AsNumber() : 10;
            // ponytail: radix 10 and 16 only (leading digits, optional sign), NaN otherwise.
            var sign = text.StartsWith('-') ? -1 : 1;
            text = text.TrimStart('-', '+');
            if (radix == 16 || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                radix = 16;
                if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
            }
            var digits = new string(text.TakeWhile(c => radix == 16 ? Uri.IsHexDigit(c) : char.IsAsciiDigit(c)).ToArray());
            return LumenHostValue.FromNumber(digits.Length == 0 || radix is not (10 or 16) ? double.NaN
                : sign * (double)Convert.ToInt64(digits, radix));
        });
        // The conversion functions (String(3) is "3"), as Flash's ToString, ToNumber and ToBoolean.
        static LumenHostValue first(LumenHostCall call) => call.Arguments.Length > 0 ? call.Arguments[0] : LumenHostValue.Undefined;
        _globals["String"] = new Avm1NativeFunction("String", call => LumenHostValue.FromString(first(call) switch
        {
            { Kind: LumenHostValueKind.Text } text => text.AsString(),
            { Kind: LumenHostValueKind.Number } number => Avm1Interpreter.numberText(number.AsNumber()),
            { Kind: LumenHostValueKind.Boolean } flag => flag.AsBoolean() ? "true" : "false",
            { Kind: LumenHostValueKind.Null } => "null",
            { Kind: LumenHostValueKind.Undefined } => "undefined",
            _ => "[object Object]",
        }));
        static double number(LumenHostValue value) => value switch
        {
            { Kind: LumenHostValueKind.Number } number => number.AsNumber(),
            { Kind: LumenHostValueKind.Boolean } flag => flag.AsBoolean() ? 1 : 0,
            { Kind: LumenHostValueKind.Null } => 0,
            { Kind: LumenHostValueKind.Text } text => text.AsString().Trim() is var trimmed && trimmed.Length == 0 ? 0
                : double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN,
            _ => double.NaN,
        };
        _globals["Number"] = new Avm1NativeFunction("Number", call => LumenHostValue.FromNumber(number(first(call))));
        _globals["Boolean"] = new Avm1NativeFunction("Boolean", call => LumenHostValue.FromBoolean(first(call) switch
        {
            { Kind: LumenHostValueKind.Number } number => number.AsNumber() is var value && value != 0 && !double.IsNaN(value),
            { Kind: LumenHostValueKind.Boolean } flag => flag.AsBoolean(),
            { Kind: LumenHostValueKind.Text } text => text.AsString().Length > 0,
            { Kind: LumenHostValueKind.Undefined or LumenHostValueKind.Null } => false,
            _ => true,
        }));
        _globals["isNaN"] = new Avm1NativeFunction("isNaN", call =>
            LumenHostValue.FromBoolean(double.IsNaN(number(first(call)))));
        _globals["Wd"] = createProvider();
        // A movie whose scripts name the provider is one of ours from the start, before its first frame has run (the
        // engine may drive a fresh note movie in the same tick). None of the game's 701 movies has the string.
        UsesProvider = movie.Strings.Any(static text => text.Value == "Wd");
        hostBinding?.Install(new LumenHostContext(_globals, _externalInterface, findNumericVariableName));
        // What the engine already knows (Publish) is there when the first frame's scripts read it.
        beforeFirstFrame?.Invoke(this);
        bootstrapPackageClasses();
        enterFrame(_root, 0, queueActions: true);
        drainActions();
        declared();
    }

    public float StageWidth { get; }

    /// <summary>
    /// Resolves MovieClipLoader.loadClip URLs (as authored, e.g. "../indicator/time_counter.lm") to a
    /// player whose textures the host placed at <see cref="LumenLoadedMovie.TextureOffset"/> in this
    /// player's texture namespace. Null (the default): loadClip is reported and ignored. Only the
    /// movies' standalone developer branch (no Lumen object) loads movies this way.
    /// </summary>
    /// <summary>Base texture index added to this movie's own shapes (0 for scene-offset layers).</summary>
    public uint BaseTextureOffset { get; init; }

    public Func<string, LumenLoadedMovie?>? MovieLoader { get; set; }

    /// <summary>Authored host notifications. No browser, process, or network action is performed.</summary>
    public event Action<string, string>? HostCommand;

    public float StageHeight { get; }

    public int CurrentFrame => _root.Frame;

    public int FrameCount => _sprites[_root.CharacterId].Frames.Length;

    public bool IsPlaying => _root.Playing;

    public ImmutableDictionary<string, int> Labels => _sprites[_root.CharacterId].Labels;

    public ImmutableArray<LumenRuntimeDiagnostic> Diagnostics => [.. _diagnostics];

    public ImmutableArray<string> CallbackNames => [.. _callbacks.Keys.Order(StringComparer.Ordinal)];

    /// <summary>Whether the movie registered this callback (no list built, unlike <see cref="CallbackNames"/>).</summary>
    public bool HasCallback(string name) => _callbacks.ContainsKey(name);

    /// <summary>Whether the movie registered any callback yet.</summary>
    public bool HasCallbacks => _callbacks.Count > 0;

    public ImmutableArray<LumenCallbackDescriptor> Callbacks =>
        [.. _callbacks
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new LumenCallbackDescriptor(
                pair.Key,
                [.. pair.Value.Function.Definition.Parameters.Select(parameter =>
                    parameter.NameStringIndex < _movie.Strings.Length
                        ? _movie.Strings[parameter.NameStringIndex].Value
                        : $"arg{parameter.Register ?? 0}")]))];

    private void bootstrapPackageClasses()
    {
        foreach (var sprite in _movie.Sprites)
        {
            var timeline = _sprites[sprite.CharacterId];
            if (timeline.ExportName?.StartsWith("__Packages.", StringComparison.Ordinal) != true)
                continue;
            if (timeline.Frames.IsEmpty)
                continue;
            var package = new DisplayInstance(timeline.CharacterId, hierarchyDepth: 0, parent: null)
            {
                Name = timeline.ExportName!,
                Frame = 0,
                Playing = false,
            };
            foreach (var action in timeline.Frames[0].OfKind(LmbCommandKind.DoAction))
            {
                if (action.ActionIndex < (uint)_movie.Actions.Length)
                {
                    _ = executeAction(
                        package,
                        _movie.Actions[checked((int)action.ActionIndex)].Code,
                        captureTimelineTarget: false);
                    foreach (var (name, value) in package.Variables)
                        _globals[name] = value;
                    package.Variables.Clear();
                }
            }
        }
    }

    private string? findNumericVariableName(string prefix, double value)
    {
        if (_activeContext is null)
            return null;
        foreach (var name in _movie.Strings
                     .Select(static value => value.Value)
                     .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                     .Distinct(StringComparer.Ordinal)
                     .Order(StringComparer.Ordinal))
        {
            var candidate = _activeContext.GetVariable(name);
            if (candidate.Found && candidate.Value.TryGetNumber(out var number) && number == value)
                return name;
        }
        return null;
    }

    private sealed class DisplayInstance(uint characterId, int hierarchyDepth, DisplayInstance? parent) : IAvm1Identity
    {
        public int AvmId { get; } = Avm1Ids.Next();

        public static implicit operator Avm1Value(DisplayInstance? value) => value is null ? Avm1Value.Null : Avm1Value.Wrap(value);

        public uint CharacterId { get; } = characterId;

        public int HierarchyDepth { get; } = hierarchyDepth;

        public DisplayInstance? Parent { get; } = parent;

        public long Depth { get; set; }

        public string Name
        {
            get;
            set
            {
                field = value;
                if (Parent is { } parent) parent.Children.Version++;
            }
        } = "";

        public bool ScriptColored { get; set; }

        public LumenLoadedMovie? LoadedMovie { get; set; }
        public long? ClipDepth { get; set; }
        public uint PlacementId { get; set; } = uint.MaxValue;

        public int FirstFrame { get; set; }

        public int Frame { get; set; } = -1;

        public bool Removed
        {
            get;
            set
            {
                field = value;
                if (Parent is { } parent) parent.Children.Version++;
            }
        }

        public bool FromTimeline { get; set; }

        public bool Playing { get; set; } = true;

        public bool Visible
        {
            get;
            set
            {
                if (field != value) Mark(ClipMarks.Moved);
                field = value;
            }
        } = true;
        public bool HiddenByHost { get; set; }
        public float HostRenderScale { get; set; } = 1;

        /// <summary>Its own properties as a script last wrote them, and in which action (LumenPlayer._action).</summary>
        public Dictionary<string, (int Action, Avm1Value Value)>? Written { get; set; }

        /// <summary>What it draws (LumenPlayer.resolveDrawing) and its stage anchor at <see cref="AnchorDepth"/>.</summary>
        public bool DrawingResolved { get; set; }
        public LmbTextDefinition? TextDrawing { get; set; }
        public LmbShapeDefinition? ShapeDrawing { get; set; }
        public (float Left, float Top, float Right, float Bottom)? SliceDrawing { get; set; }

        public ShapeFill? FillDrawing { get; set; }
        public long AnchorDepth { get; set; } = long.MinValue;
        public Rendering.LumenAnchor? Anchor { get; set; }

        /// <summary>Its width rules (a package's grow / shrink / fit) at <see cref="ItemDepth"/>.</summary>
        public long ItemDepth { get; set; } = long.MinValue;
        public Formats.Package.MovieItem? Item { get; set; }

        /// <summary>The x scale its row last gave it and the transform that left it with (undone before measuring again).</summary>
        public float LayoutScaleX { get; set; } = 1;
        public LumenMatrix LayoutApplied { get; set; }

        /// <summary>What a script gets for clip.transform (made on first read).</summary>
        public ClipTransform? TransformView { get; set; }

        /// <summary>A text field's last surface key and the text it was made for.</summary>
        public LumenNativeSurfaceKey TextKey { get; set; }
        public float? TextSize { get; set; }
        public uint? TextFill { get; set; }
        public int? TextStyle { get; set; }
        public int TextKeySettings { get; set; }
        public string? TextKeyText { get; set; }

        /// <summary>A text field's box width set by a script (_width); null: its package's.</summary>
        public float? BoxWidth { get; set; }

        /// <summary>A text field's text as laid out (LumenPlayer.textBox), for the key it was measured with.</summary>
        public LumenNativeSurfaceKey MeasuredKey { get; set; }

        /// <summary>Its sprite's "on" rules' last values seen (LumenPlayer.Declared), by rule.</summary>
        public string?[]? OnSeen { get; set; }
        public (float Left, float Top, float Width, float Height) Measured { get; set; }

        public bool ScriptTransformed { get; set; }

        public Wheel? Wheel { get; set; }     // a container whose children run on a path (LumenPlayer.Wheel.cs)
        public WheelSpot? Spot { get; set; }  // a child's place on its container's path
        public bool ScriptChildren { get; set; } // a script put clips in it or in one of its children (LumenPlayer.Layout.cs)

        public ushort BlendMode { get; set; }

        public Rendering.LumenShader? Shader { get; set; }

        public LumenMatrix Transform
        {
            get;
            set
            {
                if (field != value) Mark(ClipMarks.Moved);
                field = value;
            }
        } = LumenMatrix.Identity;

        public ColorState Color
        {
            get;
            set
            {
                if (field.Multiply != value.Multiply) Mark(ClipMarks.Moved);
                field = value;
            }
        } = ColorState.Identity;

        /// <summary>What holds for it or for a clip below it: a walk made every tick leaves out the branches without its mark.</summary>
        public ClipMarks Marks { get; set; } = ClipMarks.Moved;

        /// <summary>Marks it and every clip that holds it (a marked clip's holders are marked already).</summary>
        public void Mark(ClipMarks marks)
        {
            for (var clip = this; clip is not null && (clip.Marks & marks) != marks; clip = clip.Parent)
                clip.Marks |= marks;
        }

        public LumenMatrix? PreviousTransform { get; set; }

        public LumenRenderColor? PreviousMultiply { get; set; }

        public bool? PreviousVisible { get; set; }

        // A sorted list, not a SortedDictionary: enumerating that allocated a stack and its node array per clip per
        // frame (~45 MiB/s uncapped); a clip has tens of children, so its array insertion costs nothing.
        public ChildList Children => field ??= new(this);

        // The first live child of each name, in depth order: every member read on a clip asks it (a variable read
        // misses it), so it is a map rebuilt only when the children, a name or a removal changed.
        private Dictionary<string, DisplayInstance>? _childNames;
        private int _childNamesVersion = -1;

        public DisplayInstance? ChildNamed(string name)
        {
            if (Children.Count == 0)
                return null;
            if (_childNamesVersion != Children.Version || _childNames is null)
            {
                (_childNames ??= new(StringComparer.Ordinal)).Clear();
                var values = Children.Values;
                for (var index = 0; index < values.Count; index++)
                    if (values[index] is { Removed: false } child)
                        _childNames.TryAdd(child.Name, child);
                _childNamesVersion = Children.Version;
            }
            return _childNames.GetValueOrDefault(name);
        }

        public Dictionary<long, DisplayInstance>? ReusableTimelineChildren { get; set; }

        /// <summary>Its sprite's timeline once asked for (LumenPlayer.timelineOf).</summary>
        public SpriteTimeline? Timeline { get; set; }

        public Dictionary<string, Avm1Value> Variables { get; } = new(StringComparer.Ordinal);

        public Avm1Object? ScriptPrototype { get; set; }

        public Avm1FunctionValue? ConstructedClass { get; set; }
    }

    [Flags]
    private enum ClipMarks : byte
    {
        None = 0,

        /// <summary>Its place, colour or visibility changed since the last snapshot (LumenPlayer.snapshotInstances clears it).</summary>
        Moved = 1,

        /// <summary>A timeline of more than one frame: the others never advance. Never cleared.</summary>
        Animated = 2,

        /// <summary>A class or an onEnterFrame of its own: it may have a handler to run each tick. Never cleared.</summary>
        Scripted = 4,
    }

    private sealed record SpriteTimeline(
        uint CharacterId,
        string? ExportName,
        ImmutableArray<ImmutableArray<LmbTimelineCommand>> Frames,
        ImmutableDictionary<int, ImmutableArray<LmbTimelineCommand>> KeyFrames,
        ImmutableDictionary<string, int> Labels);

    private readonly record struct InterpolatedState(LumenMatrix Transform, ColorState Color);

    private readonly record struct PendingFrameAction(
        DisplayInstance Instance,
        uint ActionIndex,
        long Sequence,
        bool IsInitialization);

    private readonly record struct CallbackRegistration(
        DisplayInstance Instance,
        Avm1Value ThisValue,
        Avm1FunctionValue Function);

    private readonly record struct ColorState(LumenRenderColor Multiply, LumenRenderColor Add)
    {
        public static ColorState Identity { get; } = new(LumenRenderColor.White, LumenRenderColor.Transparent);

        public ColorState Then(ColorState parent) =>
            new(
                multiply(Multiply, parent.Multiply),
                add(multiply(Add, parent.Multiply), parent.Add));

        private static LumenRenderColor multiply(LumenRenderColor left, LumenRenderColor right) =>
            new(
                left.Red * right.Red,
                left.Green * right.Green,
                left.Blue * right.Blue,
                left.Alpha * right.Alpha);

        private static LumenRenderColor add(LumenRenderColor left, LumenRenderColor right) =>
            new(
                left.Red + right.Red,
                left.Green + right.Green,
                left.Blue + right.Blue,
                left.Alpha + right.Alpha);
    }
}

public sealed record LumenCallbackDescriptor(
    string Name,
    ImmutableArray<string> Parameters);

/// <summary>A movie loaded into a clip by MovieClipLoader, with its textures at TextureOffset.</summary>
public sealed record LumenLoadedMovie(LumenPlayer Player, uint TextureOffset);
