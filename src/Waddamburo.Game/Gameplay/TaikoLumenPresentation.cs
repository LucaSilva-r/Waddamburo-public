using System.Collections.Immutable;
using Waddamburo.Catalog;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Gameplay;

/// <summary>Authored presentation driven by native judgement; no asset loading or audio.</summary>
public sealed class TaikoLumenPresentation
{
    private PlayableChart _chart;
    private readonly ITaikoJudgementSource _judgement;
    private readonly LumenSceneLayer[] _background;
    private readonly LumenSceneLayer[] _foreground;
    private readonly int _flightsAt; // foreground index the hit flights are drawn at
    private readonly IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer> _notes;
    private readonly IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? _handNotes;
    private readonly IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? _sparkleNotes;
    private readonly IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? _synchroNotes;
    private readonly LumenSceneLayer? _rareNote;
    private readonly LumenSceneLayer? _kadonNote;
    private readonly IReadOnlyDictionary<string, LumenSceneLayer>? _noteTexts; // by onp_moji label
    private readonly IReadOnlyDictionary<string, LumenSceneLayer>? _shortNotes; // a skin whose notes carry their own word: do, ko, ka
    private readonly string[] _noteLabels;
    private readonly LumenSceneLayer _bar;
    private readonly LumenSceneLayer? _branchBar;
    private readonly HashSet<TimeSpan> _checkBars;
    private ChartBranch _shownBranch;
    private readonly LumenSceneLayer _target;
    private readonly LumenPlayer _feedback;
    private readonly LumenPlayer _board;
    private readonly float _hitX;
    private readonly float _hitY;
    private readonly float _hitRadius;
    private readonly LumenMatrix? _laneFrame;

    // Notes go where the lane goes: in its frame, and with its stage edge (LumenStage anchors).
    private LumenSceneLayer inLane(LumenSceneLayer layer) =>
        layer with { Transform = _laneFrame is { } frame ? layer.Transform.Then(frame) : layer.Transform, Anchor = _laneAnchor };
    private Waddamburo.Lumen.Rendering.LumenAnchor _laneAnchor;
    private readonly TaikoGoGoPresentation _gogo;
    private readonly Action<List<LumenSceneLayer>>? _flights; // the hit flights drawn now
    private readonly Func<LumenPlayer, bool> _flies; // a flight movie: placed with the target
    private readonly TaikoLongNotePresentation? _longNotes;

    /// <summary>The note's short word, if that is what it says; a chart may force a word of the other colour, which no note has.</summary>
    internal static string ShortWord(PlayableNoteKind kind, string label) => (kind, label) switch
    {
        (PlayableNoteKind.Don, "do" or "ko") or (PlayableNoteKind.Ka, "ka") => label,
        _ => "",
    };

    public TaikoLumenPresentation(PlayableChart chart, ITaikoJudgementSource judgement,
        IEnumerable<LumenSceneLayer> background, IEnumerable<LumenSceneLayer> foreground,
        IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer> notes,
        LumenSceneLayer bar, LumenSceneLayer target, LumenPlayer feedback, LumenPlayer board,
        Action<List<LumenSceneLayer>>? flights = null, TaikoLongNotePresentation? longNotes = null, int? flightsAt = null,
        IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? handNotes = null,
        IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? synchroNotes = null,
        LumenSceneLayer? rareNote = null,
        IReadOnlyDictionary<PlayableNoteKind, LumenSceneLayer>? sparkleNotes = null,
        LumenSceneLayer? kadonNote = null,
        IReadOnlyDictionary<string, LumenSceneLayer>? noteTexts = null,
        LumenSceneLayer? branchBar = null,
        LumenPlayer? branchBubble = null,
        IReadOnlyDictionary<LumenPlayer, string>? roles = null,
        Func<LumenPlayer, bool>? flies = null, float artScale = 1,
        IReadOnlyDictionary<string, LumenSceneLayer>? shortNotes = null,
        string targetClip = "target")
    {
        _targetClips = [targetClip, "hit_effect", "gogo/#37"];
        _flies = flies ?? (static _ => false);
        _branchBar = branchBar;
        _ = branchBubble; // the game's bubble is jumped by its adapter (BranchChanged)
        _checkBars = [.. chart.Branching?.Checks.Select(static check => check.Start) ?? []];
        _noteTexts = noteTexts;
        _shortNotes = shortNotes;
        _noteLabels = TaikoNoteText.Labels(chart);
        _rareNote = rareNote;
        _kadonNote = kadonNote;
        _roles = roles;
        _handNotes = handNotes;
        _synchroNotes = synchroNotes;
        _sparkleNotes = sparkleNotes;
        _chart = chart;
        _judgement = judgement;
        _background = background.ToArray();
        _foreground = foreground.ToArray();
        _scenePlayers = [.. _background.Concat(_foreground).Select(static layer => layer.Player)];
        _flightsAt = Math.Clamp(flightsAt ?? _foreground.Length, 0, _foreground.Length);
        _notes = notes;
        _bar = bar;
        _target = target;
        _feedback = feedback;
        _board = board;
        _flights = flights;
        _longNotes = longNotes;
        _gogo = new TaikoGoGoPresentation(now => chart.IsGoGoAt(now, judgement.BranchAt(now)), active =>
        {
            GoGoChanged?.Invoke(active);
        });
        // Lanes built again on the same movie (practice retries, replay jumps): the target back in its place first.
        foreach (var clip in _targetClips)
            target.Player.SetInstanceOffset(clip, 0, 0);
        if (!target.Player.TryGetInstanceBounds(targetClip, out var bounds))
            throw new InvalidDataException("Gameplay lane is missing rendered target geometry.");
        (_hitX, _hitY) = target.Transform.Transform(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        _hitRadius = _hitY - target.Transform.Transform(bounds.X + bounds.Width / 2, bounds.Y).Y;
        // A turned or resized lane (a skin's place): the notes, bar lines and their labels travel along it, sized with it,
        // about the hit target; they are worked out on a level lane, then put in its frame.
        var lane = target.Transform;
        _laneAnchor = target.Anchor;
        _laneFrame = lane is { M11: 1, M12: 0, M21: 0, M22: 1 } ? null
            : new LumenMatrix(lane.M11, lane.M12, lane.M21, lane.M22,
                _hitX - (lane.M11 * _hitX + lane.M21 * _hitY), _hitY - (lane.M12 * _hitX + lane.M22 * _hitY));
        _mods = new ChartModValues(chart.Effects.Mods);
        _geometry = new NoteGeometry(chart, _hitX, _hitY, _mods, MathF.Sqrt(lane.M11 * lane.M11 + lane.M12 * lane.M12), artScale);
        _layout = new ChartModValues(chart.Effects.Layout);
        _stage = new StageEffects(_mods, _geometry, targetMoves: !chart.Effects.JudgeMoves.IsEmpty, _layout);
        positionBoardClips();
        StageEffects.Prime(_background.Concat(_foreground));
        var layers = _background.Concat(_foreground).ToArray();
        LumenSceneLayer? withRole(Func<string, bool> wanted) => layers.Find(layer =>
            _roles?.GetValueOrDefault(layer.Player) is { } role && wanted(role));
        if (withRole(static role => role.StartsWith("gage_don_1p_", StringComparison.Ordinal)) is { } gauge
            && withRole(static role => role == "gage_fire_1p") is { } fire)
            StageEffects.SharePivot(gauge, fire);
        // The board's parts that are movies of their own turn and scale with it.
        if (withRole(static role => role == "lane_obi") is { } panel)
            foreach (var part in layers.Where(layer => isBoardPart(_roles?.GetValueOrDefault(layer.Player))))
                StageEffects.SharePivot(panel, part);
        judgement.Judged += onJudged;
    }

    /// <summary>Replaces drawing effects without rebuilding judgement, movie players, or the live attempt.</summary>
    public void ReplaceEffects(ChartEffects effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        var chart = _chart with { Effects = effects };
        var mods = new ChartModValues(effects.Mods);
        var geometry = new NoteGeometry(chart, _hitX, _hitY, mods, _geometry.LaneScale, _geometry.ArtScale) { NoteOffsetX = _geometry.NoteOffsetX };
        _layout = new ChartModValues(effects.Layout);
        var stage = new StageEffects(mods, geometry, targetMoves: !effects.JudgeMoves.IsEmpty, _layout);
        _chart = chart;
        _mods = mods;
        _geometry = geometry;
        _stage = stage;
        positionBoardClips();
        _noteWindows = null;
        _barStreams = null;
        // Removing judge moves must also restore offsets already written into the target movie.
        _moved = default;
        offsetTarget(0, 0);
    }

    /// <summary>The drum was struck (whether or not a note was there).</summary>
    public event Action<TaikoInputAction>? DrumHit;

    public void Hit(TaikoInputAction action) => DrumHit?.Invoke(action);

    public event Action<bool>? GoGoChanged;

    /// <summary>The route the lane shows changed (a branching chart only).</summary>
    public event Action<ChartBranch>? BranchChanged;

    /// <summary>The ドロン option: notes are not drawn, only the text under them.</summary>
    public bool Doron { get; set; }

    public float NoteOffsetX { set => _geometry.NoteOffsetX = value; }

    /// <summary>The centre of the lane's hit target on the 1280x720 stage.</summary>
    /// <remarks>Includes the target's TJA #JPOSSCROLL move as of the last <see cref="Update"/>.</remarks>
    public (float X, float Y) HitPoint => (_hitX + _moved.X, _hitY + _moved.Y);

    // The target's #JPOSSCROLL offset last applied to its clips.
    private (float X, float Y) _moved;

    // Moves lane_hit's target, hit ring and Go-Go fire (not the lane or its flash) and the judgement text with the
    // chart's #JPOSSCROLL, as OpenTaiko moves its judge frame.
    private void moveTarget(TimeSpan time)
    {
        if (_chart.Effects.JudgeMoves.IsEmpty) return;
        // Every tick, not only on a change: a clip the timeline places again (the fire at each Go-Go) comes back unmoved.
        _moved = _geometry.JudgeOffset(time);
        offsetTarget(_moved.X, _moved.Y);
    }

    private void offsetTarget(float x, float y)
    {
        // ponytail: stage pixels to the movie's by the layer's scale alone; the clips' own parents assumed unscaled.
        var (sx, sy) = (x / _target.Transform.M11, y / _target.Transform.M22);
        foreach (var clip in _targetClips)
            _target.Player.SetInstanceOffset(clip, sx, sy);
    }

    // lane_hit's children at the target: its ring, the hit ring and the Go-Go fire, which shares the gogo clip with
    // the lane's Go-Go glow (a shape, character 19) and stays with the lane, as do the branch colour and flash.
    private readonly string[] _targetClips;

    /// <summary>Half the hit target's height on the stage.</summary>
    public float HitRadius => _hitRadius;

    /// <summary>Where the playfield is drawn at <paramref name="time"/> (effects, layout): for parts the host draws on it.</summary>
    public LumenMatrix PlayfieldPlacement(TimeSpan time) => _stage.Matrix("playfield", _geometry.Origin(time), time);

    public void Update(TimeSpan time)
    {
        _longNotes?.Update(time);
        _gogo.Update(time);
        moveTarget(time);
        double turn(string axis) => _mods.Value("don", axis, time) + _layout.Value("don", axis, time);
        DonTurn?.Invoke(turn("yaw"), turn("pitch"), turn("roll"));
        // The lane takes the route a check picked at once (lane_hit plays its normal_kurouto etc. transition),
        // and Don-chan's bubble says which way it went (traced: same tick; the movie stops itself after).
        if (_judgement.Branch != _shownBranch)
        {
            _shownBranch = _judgement.Branch;
            BranchChanged?.Invoke(_shownBranch);
        }
    }

    // characterSlot: background index the character is drawn before (it sits on its backdrop,
    // under the runners, lane, notes and overlays).
    public LumenRenderSnapshot CreateSnapshot(TimeSpan time, float interpolation,
        Func<LumenPlayer, float>? playerInterpolation = null, LumenSceneLayer? character = null,
        int characterSlot = 0)
    {
        var (back, front) = CreateLayers(time, character, characterSlot);
        return new LumenScenePlayer(1280, 720, [.. back, .. front]).CreateRenderSnapshot(interpolation, playerInterpolation);
    }

    /// <summary>Scene bounds for the effects editor; evaluated only while the workspace requests them.</summary>
    public IReadOnlyList<StageEffectElement> EffectElements(TimeSpan time, LumenSceneLayer? character = null, int characterSlot = 0)
    {
        var layers = new List<LumenSceneLayer>(_background);
        if (character is { } don) layers.Insert(Math.Clamp(characterSlot, 0, layers.Count), don);
        layers.AddRange(_foreground);
        var elements = new List<StageEffectElement>();
        foreach (var layer in layers.Concat(_overlays.Values))
        {
            var target = _overlays.FirstOrDefault(pair => pair.Value == layer).Key ?? targetOf(layer, character);
            if (target is null) continue;
            var prepared = prepare(layer, time, target);
            if (_stage.Describe(prepared, target, followsTarget(layer), time) is not { } element) continue;
            var previous = elements.FindIndex(e => e.Target == target);
            if (previous >= 0)
            {
                var old = elements[previous];
                element = element with { Minimum = System.Numerics.Vector2.Min(old.Minimum, element.Minimum),
                    Maximum = System.Numerics.Vector2.Max(old.Maximum, element.Maximum) };
                elements.RemoveAt(previous);
            }
            elements.Add(element);
        }
        // Board children move in their parent's coordinates. Measure the live artwork after its timeline and offsets.
        if (!ours(_board) && layers.Find(l => l.Player == _board) is { } board)
        {
            var parent = place(board, character, time).Transform;
            foreach (var (target, path) in new[] { ("score", "score_plate/score"), ("course", "icon_course") })
            {
                if (!_board.TryGetInstanceBounds(path, out var box)) continue;
                var corners = new[] { parent.Transform(box.X, box.Y), parent.Transform(box.X + box.Width, box.Y),
                    parent.Transform(box.X, box.Y + box.Height), parent.Transform(box.X + box.Width, box.Y + box.Height) };
                var min = new System.Numerics.Vector2(corners.Min(c => c.X), corners.Min(c => c.Y));
                var max = new System.Numerics.Vector2(corners.Max(c => c.X), corners.Max(c => c.Y));
                elements.Add(new(target, min, max, (min + max) / 2, parent));
            }
        }
        return elements;
    }

    /// <summary>
    /// The lane's layers in draw order, split at the notes: backgrounds, lane, bar lines and notes;
    /// then the overlays in front (two lanes are merged back, back, front, front).
    /// </summary>
    // Notes taken off the lane without a judgement (the audio calibration's hit notes).
    private readonly HashSet<int> _removed = [];

    /// <summary>Stops drawing note <paramref name="index"/>, with no judgement shown.</summary>
    public void RemoveNote(int index) => _removed.Add(index);

    // Movies the host draws over the lane that a layout still places (the resume countdown, "timer"), by target.
    private readonly Dictionary<string, LumenSceneLayer> _overlays = new(StringComparer.Ordinal);

    /// <summary>Registers a host-drawn movie as <paramref name="target"/>'s element (the editor can select it).</summary>
    public void SetOverlay(string target, LumenSceneLayer layer) => _overlays[target] = layer;

    /// <summary>Bottom of the lane artwork after the initial playfield and camera transforms.</summary>
    public float? LaneBottom(LumenSceneLayer lane) => _stage.Describe(lane, "playfield", false, TimeSpan.Zero)?.Maximum.Y;

    /// <summary>A host-drawn movie where the effects put <paramref name="target"/> at <paramref name="time"/>.</summary>
    public LumenSceneLayer PlaceOverlay(LumenSceneLayer layer, string target, TimeSpan time) =>
        _stage.IsActive ? _stage.Place(layer, target, false, time) : layer;

    /// <summary>A movie placed as the combo announcement draws nothing now (the layout editor shows it again).</summary>
    public bool GainHidden => _roles?.Any(static pair => pair.Value == "score_add_don_1p"
        && !pair.Key.CreateRenderSnapshot().Quads.Any(static quad => quad.MultiplyColor.Alpha > 0)) == true;

    public bool ComboHidden => (_roles ?? new Dictionary<LumenPlayer, string>()).Any(static pair => StageEffects.TargetOf(pair.Value) == "combo"
        && !pair.Key.CreateRenderSnapshot().Quads.Any(static quad => quad.MultiplyColor.Alpha > 0));

    /// <summary>The camera as the last <see cref="CreateLayers"/> placed the lane (<see cref="StageEffects.Camera"/>).</summary>
    public (LumenMatrix Matrix, float Red, float Green, float Blue)? Camera { get; private set; }

    public (List<LumenSceneLayer> Back, List<LumenSceneLayer> Front) CreateLayers(TimeSpan time,
        LumenSceneLayer? character = null, int characterSlot = 0, bool showBars = true, bool showText = true, bool showFlights = true)
    {
        Camera = _stage.IsActive ? _stage.Camera(time) : null;
        // The lists are this lane's, reused every frame: the caller reads them before the next frame.
        var layers = _backLayers;
        layers.Clear();
        layers.AddRange(_background);
        if (character is { } don)
            layers.Insert(Math.Clamp(characterSlot, 0, layers.Count), don);
        // Each route's bar lines show while that route is played; without bars of their own, one list for all.
        _barStreams ??= _chart.RouteControls.Any(static route => !route.Bars.IsEmpty)
            ? [.. Enum.GetValues<ChartBranch>().Select(route => ((ChartBranch?)route, barTimes(_chart.BarLinesOn(route))))]
            : [(null, barTimes(_chart.BarLines))];
        foreach (var (route, bars) in _barStreams)
            foreach (var (bar, from, until) in bars)
            {
                if (!showBars || !bar.IsVisible || time < from || time > until) continue;
                var at = _judgement.BranchAt(bar.Time);
                if (route is null || route == at)
                    addAt(layers, _branchBar is { } yellow && _checkBars.Contains(bar.Time) ? yellow : _bar, bar.Time, time, at, barLine: true);
            }
        // Notes of every kind in chart order, later ones behind (the game gives each spawned note a
        // deeper depth), so an earlier roll body covers the notes that follow it.
        var notes = _noteLayers;
        notes.Clear();
        if (_longNotes is not null)
        {
            _pointTime = time;
            _longNotes.AddNoteLayers(notes, time, _pointAt ??= (noteTime, controlTime, route) => _geometry.Point(noteTime, _pointTime, controlTime, route),
                _geometry.OnLane(_geometry.Origin(time)), bodies: !Doron, right: _geometry.DrawnRight, showText: showText);
            for (var index = 0; index < notes.Count; index++)
                notes[index] = (notes[index].Start, inLane(notes[index].Layer));
        }
        var hitNotes = _hitNoteLayers;
        var texts = _textLayers;
        texts.Clear();
        var noteWindows = _noteWindows ??= [.. _chart.HitObjects.Select(note => _geometry.Window(note.StartTime, note.Branch, NoteGeometry.ScrollTime(note)))];
        for (var index = _chart.NoteCount - 1; index >= 0; index--)
        {
            if (time < noteWindows[index].From || time > noteWindows[index].Until) continue;
            // A miss is judged at the timing window, but its note keeps scrolling out of view.
            if (_removed.Contains(index) || _judgement.IsJudged(index) && !_judgement.IsMissed(index)) continue;
            hitNotes.Clear();
            var note = _chart.HitObjects[index];
            if (!PlayableChart.IsOn(note.Branch, _judgement.BranchAt(note.StartTime))) continue;
            // Hand notes get their own movie when the scene has one (two players), else the big note's.
            var template = note.IsSparkle && _sparkleNotes.Layer(note.Kind) is { } sparkle ? sparkle
                : note.IsKadon && _kadonNote is { } kadon ? kadon
                : note.IsRare && _rareNote is { } rare ? rare
                : note.IsSynchro && _synchroNotes.Layer(note.Kind) is { } synchro ? synchro
                : note.IsHand && _handNotes.Layer(note.Kind) is { } hand ? hand
                : _shortNotes.Layer(ShortWord(note.Kind, _noteLabels[index])) is { } word ? word
                : _notes[note.Kind];
            var control = NoteGeometry.ScrollTime(note);
            addAt(hitNotes, template, note.StartTime, time, note.Branch, hitNote: true, controlTime: control);
            if (note.IsGiant && hitNotes.Count != 0)
                hitNotes[0] = hitNotes[0] with { Transform = giant(hitNotes[0].Transform) };
            if (hitNotes.Count != 0 && !Doron) notes.Add((_chart.HitObjects[index].StartTime, hitNotes[0]));
            // Traced: each note spawns an onp_moji clone (ドン/カッ label) 82 px below it that scrolls with it.
            if (showText && _noteTexts.Layer(_noteLabels[index]) is { } text)
                addAt(texts, text, note.StartTime, time, note.Branch, TaikoNoteText.Offset, hitNote: true, controlTime: control);
        }
        // Balloons and kusudamas carry their text until their overlay takes over (a balloon waiting on the
        // target keeps it there).
        for (var index = 0; index < _chart.LongNotes.Length; index++)
        {
            var note = _chart.LongNotes[index];
            var held = _longNotes?.IsHeld(index, time) == true;
            if (!PlayableChart.IsOn(note.Branch, _judgement.BranchAt(note.StartTime))) continue;
            if (showText && note.IsBalloon && (time < note.StartTime || held)
                && _noteTexts.Layer(TaikoNoteText.Balloon(note.Kind)) is { } text)
                addAt(texts, text, held ? time : note.StartTime, time, note.Branch, TaikoNoteText.Offset);
        }
        // Later notes first (stable among equal times: chart order, as OrderByDescending kept it).
        _sorted.Clear();
        for (var index = 0; index < notes.Count; index++)
            _sorted.Add((notes[index].Start, index));
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_sorted).Sort(LaterFirst);
        foreach (var (_, index) in _sorted)
            layers.Add(notes[index].Layer);
        layers.AddRange(texts);
        // Foreground in depth order (roll counter and balloon/kusudama overlays included); the hit
        // flights sit at their template's depth.
        var front = _frontLayers;
        front.Clear();
        for (var index = 0; index < _flightsAt; index++)
            front.Add(_foreground[index]);
        if (showFlights && _flights is not null)
            _flights(front);
        // The compact counter sits on the flight arc. Paint it after the flying
        // notes, keeping balloons and the remaining foreground above both.
        if (_compactScore && front.Count > _flightsAt)
        {
            var counter = -1;
            for (var index = 0; index < _flightsAt && counter < 0; index++)
                if (_roles?.GetValueOrDefault(front[index].Player) == "renda_num")
                    counter = index;
            if (counter >= 0)
            {
                var burst = front[counter];
                front.RemoveAt(counter);
                front.Add(burst);
            }
        }
        for (var index = _flightsAt; index < _foreground.Length; index++)
            front.Add(_foreground[index]);
        if (!_stage.IsActive)
            return (layers, front);
        if (_mods.TouchesProperty("depth") || _layout.TouchesProperty("depth"))
            return byDepth(layers, front, character, time);
        for (var index = 0; index < layers.Count; index++)
            layers[index] = place(layers[index], character, time);
        for (var index = 0; index < front.Count; index++)
            front[index] = place(front[index], character, time);
        return (layers, front);
    }

    // Elements by depth (a stable sort: the game's order among equals), all in one list: front is left empty. Its own
    // method: its lambdas capture time, and C# would allocate their closure on every CreateLayers call.
    // ponytail: with two lanes, a lane with depths no longer interleaves its front behind the other lane's.
    private (List<LumenSceneLayer> Back, List<LumenSceneLayer> Front) byDepth(List<LumenSceneLayer> layers, List<LumenSceneLayer> front,
        LumenSceneLayer? character, TimeSpan time)
    {
        var all = layers.Concat(front).ToArray();
        var depths = all.Select(layer => targetOf(layer, character) is { } target ? Math.Round(_mods.Value(target, "depth", time) + _layout.Value(target, "depth", time)) : 0).ToArray();
        return ([.. Enumerable.Range(0, all.Length).OrderBy(i => depths[i]).Select(i => place(all[i], character, time))], []);
    }

    private readonly List<LumenSceneLayer> _backLayers = [], _frontLayers = [], _hitNoteLayers = new(1), _textLayers = [];
    private readonly List<(TimeSpan Start, LumenSceneLayer Layer)> _noteLayers = [];
    private readonly List<(TimeSpan Start, int Index)> _sorted = [];
    private Func<TimeSpan, TimeSpan, ChartBranch?, (float X, float Y)>? _pointAt;
    private TimeSpan _pointTime;

    // A kept delegate: a comparer object is wrapped in a new Comparison on every Sort.
    private static readonly Comparison<(TimeSpan Start, int Index)> LaterFirst = static (x, y) =>
        y.Start.CompareTo(x.Start) is var byTime and not 0 ? byTime : x.Index.CompareTo(y.Index);

    // The compact board crops the score plate. Move only its animated digits into
    // the empty end of the gauge. Reset the offset on players reused after a layout change.
    private const float ScoreCentre = 408;
    private const float ScoreScale = .85f;
    private bool _compactScore;

    // A gain enters from the right and briefly overshoots its column before the drop.
    // Stop each digit at its own column, including when several gains overlap.
    private static LumenMatrix alignGain(string name, LumenMatrix placement)
    {
        if (name is not ['d', 'i', 'g', 'i', 't', >= '1' and <= '5']) return placement;
        var column = 40 - 20 * (name[5] - '1');
        return placement with { X = Math.Max(column, placement.X) };
    }

    private LumenMatrix gainPlacement()
    {
        // The total's units column is three 20-unit steps from its centre. After
        // the slide the gain's units digit is at -28 + 40 in its own movie.
        // Align those columns once, leaving the slide and staggered fade intact.
        const float units = ScoreCentre + 60 * ScoreScale;
        const float gainUnits = -28 + 40;
        // The final stagger drops each digit into the total (up on the lower lane).
        var lower = _hitY > 360;
        var baseline = _hitY + (lower ? 109 : -81);
        // Keep the resting digits clear of the gauge before the drop.
        var clearance = lower ? 7 : -7;
        var landing = 16 + (lower ? -31 : 32);
        return new LumenMatrix(ScoreScale, 0, 0, ScoreScale,
            units - gainUnits * ScoreScale, baseline + clearance - landing * ScoreScale);
    }

    private Func<string, LumenMatrix, LumenMatrix> bonusPlacement(LumenSceneLayer layer)
    {
        // Only the five falling digits switch to the score column. The combo
        // announcement and the digits inside it keep their own positions.
        var lower = _hitY > 360;
        var units = lower ? 135 : 155;
        var rest = lower ? 82 : 119;
        var travel = (lower ? 31f : 32f) / 68;
        var gain = gainPlacement().Then(_stage.UnsqueezedLocal(layer));
        return (name, clip) =>
        {
            if (!string.IsNullOrEmpty(name) || clip.X < units - 80 || clip.X > units || clip.Y < 10) return clip;
            var digit = clip with { X = 12 + clip.X - units, Y = 16 + (clip.Y - rest) * travel };
            return digit.Then(gain);
        };
    }

    private float _boardDrop;

    /// <summary>The compact board carries the course icon beside a fixed nameplate, even as the lane moves.</summary>
    public void SetBoardDrop(float drop)
    {
        if (_boardDrop == drop) return;
        _boardDrop = drop;
        if (_compactScore) positionBoardClips();
    }

    // A skin's own movie places its parts itself; the game's (told by a translator) are arranged from here.
    private static bool ours(LumenPlayer movie) => movie is { UsesProvider: true, Translated: false };

    private static bool isBoardPart(string? role) => role is "taiko" or "combo_number" or "score" or "course" or "option";

    private void positionBoardClips()
    {
        // A board whose score is a movie of its own has none of these clips: its layout moves the movies themselves.
        if (_roles?.GetValueOrDefault(_board) != "lane_obi" || ours(_board) || _roles.Any(static pair => pair.Value == "score")) return;
        var framing = _layout.IsEmpty ? _mods : _layout;
        var crop = -(float)framing.Value("board", "x", TimeSpan.Zero);
        _compactScore = _geometry.LaneExtension > 0 && crop >= 176;
        foreach (var layer in _foreground)
        {
            var role = _roles.GetValueOrDefault(layer.Player);
            if (role == "score_add_don_1p")
                layer.Player.AdjustClipPlacement = _compactScore ? alignGain : null;
            else if (StageEffects.TargetOf(role) == "combo" && !ours(layer.Player))
                layer.Player.AdjustClipPlacement = _compactScore ? bonusPlacement(layer) : null;
        }
        // The seven digits are centred at x=88 on the board. The pocket is centred
        // at x=408 on the stage. Only the board moves left with the drum.
        float offset(string target, string axis) => (float)framing.Value(target, axis, TimeSpan.Zero);
        _board.SetInstanceRenderScale("score_plate/score", _compactScore ? ScoreScale : 1);
        _board.SetInstanceOffset("score_plate/score", (_compactScore ? ScoreCentre - 88 + crop : 0) + offset("score", "x"),
            (_compactScore ? (_hitY > 360 ? 28 : -30) : 0) + offset("score", "y"));

        // The course icon belongs to the cropped board. Follow the nameplate in
        // stage coordinates, undoing the board's translation and height adjustment.
        var lower = _hitY > 360;
        var plateY = (lower ? 399 : 320) + (float)framing.Value("nameplate", "y", TimeSpan.Zero);
        var boardY = _hitY + _boardDrop + (float)framing.Value("board", "y", TimeSpan.Zero);
        var iconX = 244 * (float)framing.Value("nameplate", "scale", TimeSpan.Zero)
            + (float)framing.Value("nameplate", "x", TimeSpan.Zero);
        // The second player's course artwork sits below its parent origin.
        // Scale around the visible centre so both badges stay level with their plates.
        const float badgeScale = 1.22f;
        var iconY = (plateY - boardY) / .75f - 1 - (lower ? 26 * badgeScale : 0);
        _board.SetInstanceRenderScale("icon_course", _compactScore ? badgeScale : 1);
        _board.SetInstanceOffset("icon_course", (_compactScore ? iconX + crop - 102 : 0) + offset("course", "x"),
            (_compactScore ? iconY : 0) + offset("course", "y"));
    }

    // A layer where the chart's effects put it: its modchart element (Don-chan, a scene role, or the playfield for
    // everything drawn on the lane) and whether it sits at the target (judgement text, roll counter, balloon, flights:
    // OpenTaiko keeps those where they are relative to the moved target, a flight's landing included).
    private LumenSceneLayer place(LumenSceneLayer layer, LumenSceneLayer? character, TimeSpan time)
    {
        var target = targetOf(layer, character);
        if (target is null) return _stage.Place(extendLane(layer), null, followsTarget(layer), time);
        var prepared = prepare(layer, time, target);
        return _stage.Place(prepared, target, followsTarget(layer), time);
    }

    private LumenSceneLayer prepare(LumenSceneLayer layer, TimeSpan time, string target)
    {
        var role = _compactScore ? _roles?.GetValueOrDefault(layer.Player) : null;
        if (role == "renda_num")
        {
            // Centre the burst over the score, clear of the character and the gain digits.
            var burst = new LumenMatrix(.85f, 0, 0, .85f, ScoreCentre, _hitY > 360 ? 708 : 30);
            return _stage.Place(layer with { Transform = burst }, "gauge", false, time, includeCamera: false);
        }
        if (role == "score_add_don_1p")
        {
            var placement = gainPlacement();
            return _stage.Place(layer with { Transform = placement }, "gauge", false, time, includeCamera: false);
        }
        if (target == "rollcounter")
            return _stage.Place(extendLane(layer), "playfield", false, time, includeCamera: false);
        if (target is "score" or "course") // on the board, then moved from there
            return _stage.Place(layer, "board", false, time, includeCamera: false);
        if (target == "scoregain")
            return _stage.Place(layer, null, false, time, includeCamera: false);
        return extendLane(layer);
    }

    // The target and Go-Go fire share a movie with the lane fill. Extend only the
    // far part of its strips. Notes, bar lines and the drum keep their original size.
    private LumenSceneLayer extendLane(LumenSceneLayer layer)
    {
        if (_geometry.LaneExtension <= 0) return layer;
        // Flights start at the displaced ring but still land on the gauge. Move each
        // sprite as a unit along the longer arc so circles stay round in flight.
        if (_flies(layer.Player))
            return layer with { HorizontalBand = band(500, 1100), PreserveQuadWidth = true };
        if (_roles?.GetValueOrDefault(layer.Player) is not ("lane" or "lane_hit" or "lane_obi")) return layer;
        return layer with { HorizontalBand = band(700, 1200) };

        // In the movie's own units.
        (float, float, float) band(float left, float right)
        {
            var unit = layer.Transform.M11 == 0 ? 1 : layer.Transform.M11;
            return ((left - layer.Transform.X) / unit, (right - layer.Transform.X) / unit, _geometry.LaneExtension / unit);
        }
    }

    private string? targetOf(LumenSceneLayer layer, LumenSceneLayer? character) =>
        character is { } don && layer == don ? "don"
            : _scenePlayers.Contains(layer.Player) ? StageEffects.TargetOf(_roles?.GetValueOrDefault(layer.Player))
            : "playfield";

    private bool followsTarget(LumenSceneLayer layer) => layer.Player == _feedback || _flies(layer.Player)
            || _longNotes?.TargetOverlays.Contains(layer.Player) == true;

    private void addAt(List<LumenSceneLayer> layers, LumenSceneLayer template,
        TimeSpan noteTime, TimeSpan time, ChartBranch? route, float yOffset = 0, bool hitNote = false, bool barLine = false,
        TimeSpan? controlTime = null)
    {
        if (_geometry.Place(noteTime, time, route, yOffset, hitNote, barLine, controlTime) is { } placed)
            layers.Add(inLane(template with { Transform = placed.Transform, Alpha = placed.Alpha }));
    }

    // 太鼓の達人Wii's giant note: the big note's art scaled up, rolling (turned by the distance it travelled over its
    // radius) as it comes. ponytail: sizes eyeballed from Wii footage (giant ≈ 3 small notes wide); tune here.
    private const float GiantScale = 2f, GiantRadius = 95f;

    private LumenMatrix giant(LumenMatrix placed)
    {
        var turn = (placed.X - _geometry.HitX) / GiantRadius;
        var (cos, sin) = (GiantScale * MathF.Cos(turn), GiantScale * MathF.Sin(turn));
        return new LumenMatrix(cos, sin, -sin, cos, 0, 0).Then(placed);
    }

    // When each note and bar is on the lane, so a frame skips the rest of a chart with one comparison each.
    // ponytail: still a pass over every note, a cursor needs care as scroll changes reorder arrivals.
    private (TimeSpan From, TimeSpan Until)[]? _noteWindows;
    private (ChartBranch? Route, (ChartBarLine Bar, TimeSpan From, TimeSpan Until)[] Bars)[]? _barStreams;
    private (ChartBarLine Bar, TimeSpan From, TimeSpan Until)[] barTimes(ImmutableArray<ChartBarLine> bars) =>
        [.. bars.Select(bar => _geometry.BarWindow(bar.Time) is var window ? (bar, window.From, window.Until) : default)];

    /// <summary>
    /// A note this lane shows judged by a hit (not one that passed unhit, nor a big note's second half): the lane's
    /// hit flash and judgement word. From the stream the lane draws, which for an online partner's lane is their
    /// live play (note.judged follows the lane's own count).
    /// </summary>
    public event Action<TaikoNoteJudgement>? Shown;

    private void onJudged(TaikoNoteJudgement result)
    {
        if (result.StrongHitCompleted || result.Placeholder || result.TimedOut)
            return;
        Shown?.Invoke(result);
    }

    // The chart's effects (ChartEffects): note placement, and the scene's movies under modcharts and target moves.
    private ChartModValues _mods;
    private ChartModValues _layout = new([]); // the player's 4:3 layout under the chart's modchart
    private NoteGeometry _geometry;
    private StageEffects _stage;
    private readonly IReadOnlyDictionary<LumenPlayer, string>? _roles;
    private readonly HashSet<LumenPlayer> _scenePlayers;

    /// <summary>Called each <see cref="Update"/> with Don-chan's model turn (yaw, pitch, roll in degrees).</summary>
    public Action<double, double, double>? DonTurn { get; set; }
}
