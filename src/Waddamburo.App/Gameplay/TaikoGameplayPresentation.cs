using Waddamburo.Catalog;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Gameplay;

/// <summary>Maps platform input and composition roles to platform-neutral gameplay.</summary>
internal enum GameplaySoundEvent
{
    LongNoteStarted,
    BalloonPopped,
    KusudamaPopped,
    KusudamaFailed,
    /// <summary>Don-chan's combo voice (50, then every 100 to 5000).</summary>
    Combo,
    FailBanner,
    ClearBanner,
    FullComboBanner,
    SongFinished,
    WaiwaiStart,
    RareHit,
    SynchroCutIn,
    SoloCutIn,
    /// <summary>A big note hit (no sound: controllers rumble, #35).</summary>
    BigHit,
    /// <summary>A small don hit (no sound: controllers rumble).</summary>
    DonHit,
    /// <summary>A small ka hit (no sound: controllers rumble).</summary>
    KaHit,
    /// <summary>A don on a roll, balloon or kusudama (no sound: controllers rumble).</summary>
    LongDonHit,
    /// <summary>A ka on a roll (no sound: controllers rumble).</summary>
    LongKaHit,
    /// <summary>A hit on a big roll (no sound: controllers rumble).</summary>
    BigLongHit,
}

/// <summary>
/// One or two players' gameplay lanes. Sound callbacks get the lane in two-player play (the game
/// pans each player's drum and picks per-player cues), null when one player plays alone.
/// </summary>
internal sealed class TaikoGameplayPresentation(IGameplaySkin gameplaySkin, Action<int?, TaikoInputAction>? playHitSound = null,
    Action<int?, GameplaySoundEvent, int>? playEventSound = null, Func<TimeSpan>? drumDebounce = null)
{
    private Lane[] _lanes = [];
    private readonly Dictionary<LumenPlayer, GameplayVisual> _visuals = [];
    private WaiwaiVoltage? _stage;
    private LumenSceneLayer? _sharedTitle;
    private LumenSceneLayer[] _shared = []; // two players: drawn once, over both lanes
    private LumenSceneLayer[] _decorations = []; // the skin's own gameplay layers (scenes.json): over everything
    // What the flow knows and the lanes do not (the song's title, the players' names): kept, and given to the lanes
    // each time they are built.
    private readonly Dictionary<(int? Lane, string Name), LumenHostValue> _provided = [];

    /// <summary>Publishes a provider state (WdNames) to the movies of one lane, or of every lane.</summary>
    /// <summary>What was last published under <paramref name="name"/> (for every lane, or one).</summary>
    public LumenHostValue Provided(string name, int? lane = null) => _provided.GetValueOrDefault((lane, name), LumenHostValue.Undefined);

    /// <summary>A host-drawn slot in one lane's movies (its name board's "avatar").</summary>
    public void Fill(string slot, LumenNativeSurfaceKey surface, int lane)
    {
        if ((uint)lane < (uint)_lanes.Length)
            _lanes[lane].Fill(slot, surface);
    }

    public void Publish(string name, LumenHostValue value, int? lane = null)
    {
        _provided[(lane, name)] = value;
        for (var index = 0; index < _lanes.Length; index++)
            if (lane is null || lane == index)
                _lanes[index].Publish(name, value);
    }

    /// <summary>The song's clear / fail banner shows at its end (off in practice; set before <see cref="Start"/>).</summary>
    /// <remarks>Read each frame; lanes rebuilt (a seek back in a review) start without a banner shown.</remarks>
    public bool EndBanner
    {
        get => _endBanner;
        set { _endBanner = value; foreach (var lane in _lanes) lane.EndBanner = value; }
    }
    private bool _endBanner = true;

    /// <summary>Each lane's play options (set before <see cref="Start"/>; none when missing).</summary>
    public IReadOnlyList<TaikoPlayOptions> Options { get; set; } = [];

    /// <summary>
    /// Online play (set before <see cref="Start"/>): the second lane is the other player's, driven by their hits through this
    /// feed and running its delay behind; the lanes don't share hand notes, so each ends as its player's own game did.
    /// </summary>
    public RemoteLaneFeed? RemoteLane { get; set; }

    /// <summary>Online play: which of the two lanes is the other player's (the drum they'd stand at).</summary>
    public int RemoteLaneIndex { get; set; } = 1;

    public RemoteLaneFeed? Ghost { get; set; }

    /// <summary>Online play: this player's hits go to the other player through it.</summary>
    public HitRelay? Relay { get; set; }

    /// <summary>Whose score the lanes show (the arcade_score setting); all are counted.</summary>
    public ScoreRules Rules { get; set; }

    /// <summary>The dan course being played (null: a normal song): its gauge and requirements panel show.</summary>
    public Waddamburo.Game.Dan.DanCourse? Dan { get; set; }

    /// <summary>A challenge course's name art for dani_enso's fill challenge_lv_mini.</summary>
    public LumenNativeSurfaceKey? DanChallengeArt { get; set; }

    /// <summary>The first lane's numbers for the results screen (null before a song).</summary>
    public TaikoPlayResult? Result => _lanes.Length == 0 ? null : _lanes[0].Result;

    /// <summary>The Waiwai results' numbers (null outside Waiwai).</summary>
    public WaiwaiOutcome? WaiwaiOutcome => _stage?.Outcome;

    /// <summary>Every lane's numbers, in lane order (the second is the right drum's player).</summary>
    public IReadOnlyList<TaikoPlayResult> Results => [.. _lanes.Select(lane => lane.Result)];

    /// <summary>Calls <paramref name="handler"/> with each of a lane's judgements in this play.</summary>
    public void OnJudged(int lane, Action<TaikoNoteJudgement> handler) => _lanes[lane].Judged += handler;

    public void FollowBranch(int lane, int leader) => _lanes[lane].FollowBranch(_lanes[leader]);

    /// <summary>Every lane's drum inputs, in lane order.</summary>
    public IReadOnlyList<TaikoReplay> Replays => [.. _lanes.Select(lane => lane.Replay)];

    /// <summary>
    /// One chart: one player on <paramref name="side"/> (0 left, 1 right playing alone on the same
    /// lane). Two charts: two players, the left drum on the top lane.
    /// </summary>
    /// <remarks><paramref name="reviews"/>: a reviewed play's baked timeline per lane (the lanes then show it, not live input).</remarks>
    public void Start(IReadOnlyList<PlayableChart> charts, LumenGameSceneInstance scene,
        IReadOnlyList<TaikoCourse> courses, int side = 0, WaiwaiComposition? waiwai = null,
        IReadOnlyList<ReviewTimeline>? reviews = null)
    {
        Video = null;
        _laneFill = null;
        _laneBottom = null;
        _visuals.Clear();
        start(charts, scene, courses, side, waiwai, reviews);
        _songEnd = charts.Count == 0 ? TimeSpan.Zero : charts.Max(TaikoResultBanner.Time);
        // Lanes are built one after the other: what each published while being built reaches every movie here.
        var everyone = scene.Player.Layers.Select(static layer => layer.Player).ToArray();
        foreach (var built in _lanes)
        {
            built.Everyone = everyone;
            foreach (var (name, value) in built.Published)
                foreach (var movie in everyone)
                    if (name.IndexOf('#') is var at and >= 0) movie.PublishItem(name[..at], int.Parse(name.AsSpan(at + 1), System.Globalization.CultureInfo.InvariantCulture), value, built.Drum);
                    else movie.Publish(name, value, built.Drum);
        }
        foreach (var ((lane, name), value) in _provided)
            for (var index = 0; index < _lanes.Length; index++)
                if (lane is null || lane == index)
                    _lanes[index].Publish(name, value);
        // Which lane each is (the skins arrange a lane's insides by it): here, so every way into a song tells it (the
        // benchmark and calibration start the lanes without GameplayFlow).
        for (var index = 0; index < _lanes.Length; index++)
        {
            _lanes[index].Publish("play.lane", LumenHostValue.FromNumber(index));
            _lanes[index].Publish("play.lanes", LumenHostValue.FromNumber(_lanes.Length));
        }
        foreach (var movie in everyone) movie.Emit("screen.ready");
    }

    private void start(IReadOnlyList<PlayableChart> charts, LumenGameSceneInstance scene,
        IReadOnlyList<TaikoCourse> courses, int side, WaiwaiComposition? waiwai,
        IReadOnlyList<ReviewTimeline>? reviews)
    {
        var layers = scene.Layers.Select((layer, index) => (layer.Definition, Layer: scene.Player.Layers[index],
            layer.Content)).ToArray();
        foreach (var entry in layers)
        {
            if (role(entry.Definition) == "lane") _laneFill = entry.Layer;
            var visual = GameplayVisuals.ForRole(role(entry.Definition));
            if (visual != GameplayVisual.None)
                _visuals[entry.Layer.Player] = visual;
        }
        _backgrounds = [.. layers.Where(static entry => entry.Definition.HostId == LayerRoles.Background).Select(static entry => entry.Layer)];
        layers = [.. layers.Where(static entry => entry.Definition.HostId != LayerRoles.Background)];
        _stage = null;
        _sharedTitle = null;
        // A skin's decorations (its pause button…) have no traced depth: on top of the rest, whatever the lanes.
        _decorations = [.. layers.Where(static entry => entry.Definition.HostId == "decoration").Select(static entry => entry.Layer)];
        // ponytail: the first chart's (a dan course's first song); per-song lyrics in a dan when someone asks.
        (_lyrics, _drawnAt) = (charts.Count == 0 ? [] : charts[0].Lyrics, TimeSpan.MinValue);
        if (charts.Count == 1)
        {
            _shared = [];
            _lanes = [new Lane(gameplaySkin, charts[0], layers, courses[0], side, lane: 0, players: 1, Rules, null,
                playHitSound, playEventSound, review: reviews?[0], options: Options.ElementAtOrDefault(0), relay: Relay, dan: Dan, danArt: DanChallengeArt, endBanner: EndBanner,
                helpingHand: HelpingHand)];
            return;
        }
        // The kusudama and song title belong to the first lane's layers; both lanes use the kusudama. Online only this
        // player's lane has kusudamas (the other's are balloons), so it's theirs alone.
        var kusudama = new TaikoSharedKusudama(layers.Single(entry => role(entry.Definition) == "action_kusudama").Layer,
            RemoteLane is null && Ghost is null ? 2 : 1);
        _sharedTitle = layers.Any(entry => role(entry.Definition) == "song_info") ? layers.First(entry => role(entry.Definition) == "song_info").Layer : null;
        _shared = [.. layers.Where(entry => GameplaySceneComposition.SharedRoles.Contains(role(entry.Definition)))
            .Select(entry => entry.Layer)];
        // Waiwai: one voltage stage for both players (its movies are the first lane's).
        var stage = waiwai is null ? null : new WaiwaiVoltage(waiwai.Timeline(charts[0]));
        if (stage is not null)
        {
            playEventSound?.Invoke(null, GameplaySoundEvent.WaiwaiStart, 0);
            stage.SectionChanged += (_, section) =>
            {
                if (section >= 0)
                    playEventSound?.Invoke(null, stage.Sections[section].Soloist is null ? GameplaySoundEvent.SynchroCutIn : GameplaySoundEvent.SoloCutIn, 0);
            };
        }
        _stage = stage;
        var aiStage = layers.Any(entry => role(entry.Definition) == "ai_hit_effect") ? layers.First(entry => role(entry.Definition) == "ai_hit_effect").Layer : (LumenSceneLayer?)null;
        _lanes = [.. Enumerable.Range(0, 2).Select(lane => new Lane(gameplaySkin, charts[lane],
            layers.Where(entry => entry.Definition.HostId == (lane == 1
                ? GameplaySceneComposition.PlayerTwoHostId : GameplaySceneComposition.StaticHostId)).ToArray(),
            courses[lane], lane, lane, players: 2, Rules, kusudama,
            // The other player's drum isn't heard: only this player's own drum sounds under their hands (AI-don's
            // neither, user-asked).
            lane == RemoteLaneIndex && RemoteLane is not null || lane == 1 && aiStage is not null ? null : playHitSound,
            playEventSound, stage, reviews?[lane],
            Options.ElementAtOrDefault(lane), EndBanner, remote: lane == RemoteLaneIndex ? RemoteLane : null,
            relay: lane != RemoteLaneIndex ? Relay : null,
            donStage: aiStage, ghostBattle: Ghost is not null))];
        if (stage is not null)
            publishWaiwai(stage);
        // AI battle: AI-don's roll counter shows the player's count (its rolls copy theirs, user-asked).
        if (aiStage is not null)
            _lanes[1].LongNotes.ShownHits = index => _lanes[0].Session.GetLongNoteProgress(index).Hits;
        // Online, each lane has its own notes: nothing links hand notes across the network.
        if (Ghost is not null || RemoteLane is not null || aiStage is not null)
            return;
        var handNotes = new TaikoHandNoteLink();
        for (var lane = 0; lane < 2; lane++)
            handNotes.Add(_lanes[lane].Session, charts[lane].HitObjects);
    }

    // Waiwai's shared state for every movie of both lanes.
    private void publishWaiwai(WaiwaiVoltage stage)
    {
        Publish("play.voltage", LumenHostValue.FromNumber(0));
        Publish("play.voltageNorma", LumenHostValue.FromNumber(WaiwaiVoltage.ClearNorma));
        stage.VoltageChanged += () => Publish("play.voltage", LumenHostValue.FromNumber(stage.Voltage));
        stage.NormaReached += () => Emit("waiwai.normaReached");
        stage.SectionChanged += (_, section) =>
        {
            int? soloist = section >= 0 ? stage.Sections[section].Soloist : null;
            Publish("waiwai.section", section < 0 ? LumenHostValue.Undefined : LumenHostValue.FromString(soloist is null ? "together" : "solo"));
            Publish("waiwai.soloist", soloist is { } drum ? LumenHostValue.FromNumber(drum + 1) : LumenHostValue.Undefined);
            Emit("waiwai.sectionChanged", section < 0 ? LumenHostValue.Undefined : LumenHostValue.FromNumber(soloist + 1 ?? 0));
        };
    }

    /// <summary>Publishes one place of a provider list (WdNames) to the movies of every lane.</summary>
    public void PublishItem(string name, int index, LumenHostValue value)
    {
        foreach (var lane in _lanes)
            lane.PublishItem(name, index, value);
    }

    /// <summary>Tells a provider event (WdNames) to the movies of one lane, or of every lane.</summary>
    public void Emit(string name, params LumenHostValue[] arguments) => Emit(name, null, arguments);

    public void Emit(string name, int? lane, params LumenHostValue[] arguments)
    {
        for (var index = 0; index < _lanes.Length; index++)
            if (lane is null || lane == index)
                _lanes[index].Emit(name, arguments);
    }

    private static string role(SceneLayerDefinition definition) =>
        GameplaySceneComposition.Role(Path.GetFileNameWithoutExtension(definition.MovieId));

    /// <summary>Updates one lane's drawing effects while its practice session carries on.</summary>
    public void ReplaceEffects(int lane, ChartEffects effects)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lane);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lane, _lanes.Length);
        _laneBottom = null;
        _lanes[lane].ReplaceEffects(effects);
    }

    /// <summary>The camera as the lanes were last placed (shared, so the first lane's); null when it is untouched.</summary>
    public (LumenMatrix Matrix, float Red, float Green, float Blue)? Camera => _lanes.Length == 0 ? null : _lanes[0].Camera;

    /// <remarks><paramref name="allLanes"/>: both lanes' elements, the second lane's named *_p2 (a two-player layout).</remarks>
    public IReadOnlyList<StageEffectElement> EffectElements(TimeSpan time, bool allLanes = false) =>
        _lanes.Length == 1 ? _lanes[0].EffectElements(time)
        : !allLanes ? []
        : [.. _lanes.SelectMany((lane, index) => lane.EffectElements(time).Select(element => index == 0 || element.Target == "camera"
            ? element : element with { Target = element.Target + Waddamburo.Catalog.ChartMods.SecondLane }))];

    /// <summary>A balloon/kusudama result is still animating; the song should not end under it.</summary>
    public bool OverlayActive => _lanes.Any(lane => lane.OverlayActive);

    /// <summary>A host-drawn movie the layout places as <paramref name="target"/> (the first lane's).</summary>
    public LumenSceneLayer PlaceOverlay(LumenSceneLayer layer, string target)
    {
        if (_lanes.Length == 0) return layer;
        _lanes[0].Presentation.SetOverlay(target, layer);
        return _lanes[0].Presentation.PlaceOverlay(layer, target, _lanes[0].Session.CurrentTime);
    }

    /// <summary>The layout editor's "Show hidden": parts that only show now and then are kept on screen.</summary>
    public void ShowHiddenElements(bool show)
    {
        foreach (var lane in _lanes) lane.PreviewHidden(show);
    }

    /// <summary>A dan course's requirement can no longer be met: the course ends with the song being played.</summary>
    public bool DanFailed => _lanes.Any(static lane => lane.DanFailed);

    /// <summary>A dan course's whole play.</summary>
    public Waddamburo.Game.Dan.DanProgress DanTotal => _lanes[0].DanTotal;

    /// <summary>Each of a course's songs' own counts; songs not reached have none.</summary>
    public IReadOnlyList<Waddamburo.Game.Dan.DanSongCounts> DanSongs(int songs) => _lanes[0].DanSongs(songs);

    /// <summary>The longest combo in each song.</summary>
    public IReadOnlyList<int> DanSongCombos => _lanes[0].DanSongCombos;

    /// <summary>The play at each finished song's end.</summary>
    public IReadOnlyList<Waddamburo.Game.Dan.DanProgress> DanSongEnds => _lanes[0].DanSongEnds;

    /// <summary>Brings the end banner to <paramref name="time"/>, for a course ending early.</summary>
    public void EndCourseAt(TimeSpan time)
    {
        foreach (var lane in _lanes)
            lane.EndsAt = time;
    }

    public void Stop()
    {
        foreach (var lane in _lanes)
            lane.Stop();
    }

    public double AdvanceAnimations(TimeSpan chartTime, LumenInputSnapshot input)
    {
        foreach (var layer in _backgrounds) layer.Player.Advance(input);
        // Every tick: a loop (the lanes' advance in order, as before), not a LINQ chain.
        var frames = 0d;
        for (var index = 0; index < _lanes.Length; index++)
            frames = index == 0 ? _lanes[index].AdvanceAnimations(chartTime, input) : Math.Max(frames, _lanes[index].AdvanceAnimations(chartTime, input));
        return frames;
    }

    public void ReportDiagnostics()
    {
        foreach (var lane in _lanes)
            lane.ReportDiagnostics();
    }

    /// <summary>Takes a note off every lane with no judgement (the audio calibration's hit notes).</summary>
    public void RemoveNote(int index)
    {
        foreach (var lane in _lanes)
            lane.RemoveNote(index);
    }

    /// <summary>Every lane's target hit ring, with no judgement (the audio calibration's beat flash).</summary>
    public void FlashTarget()
    {
        foreach (var lane in _lanes)
            lane.FlashTarget();
    }

    /// <summary>Before a reviewed play's lanes are rebuilt: their open roll, balloon or kusudama overlays close.</summary>
    public void CloseLongNotes()
    {
        foreach (var lane in _lanes)
            lane.CloseLongNotes();
    }

    /// <summary>After rebuilding a reviewed play's lanes: Don back in his plain pose (a balloon may have left him stretched).</summary>
    public void ResetCharacters()
    {
        foreach (var lane in _lanes)
            lane.ResetCharacter();
    }

    /// <summary>Fresh live lanes start judging at <paramref name="time"/>: the notes before it are passed by (a training attempt).</summary>
    public void StartAt(TimeSpan time)
    {
        foreach (var lane in _lanes)
            lane.Session.SkipTo(time);
    }

    /// <summary>A reviewed play's lanes at <paramref name="time"/>: played on to it, or jumped there (<see cref="Lane.Review"/>).</summary>
    public void Review(TimeSpan time, bool play)
    {
        foreach (var lane in _lanes)
            lane.Review(time, play);
        publishSongProgress(time);
    }

    // song.progress: the song's, one value for every lane (to the longest chart's banner time, as play.progress is to
    // each lane's own), in hundredths like it.
    private TimeSpan _songEnd;

    private void publishSongProgress(TimeSpan time)
    {
        if (_songEnd > TimeSpan.Zero)
            Publish("song.progress", LumenHostValue.FromNumber(Math.Round(Math.Clamp(time / _songEnd, 0, 1), 2)));
    }

    /// <param name="keyboard">The frame's input, its presses with their timestamps.</param>
    /// <param name="chartTime">The chart time the lanes are at now.</param>
    /// <param name="clockSpeed">Chart time per real second (training's speed): a hit's time within the frame is scaled to chart time.</param>
    /// <param name="aiInput">AI battle's generated presses, after the player's inputs have been accepted.</param>
    public void Advance(SdlKeyboardSnapshot keyboard, TimeSpan chartTime, double clockSpeed = 1,
        Func<SdlKeyboardSnapshot, TimeSpan, SdlKeyboardSnapshot>? aiInput = null)
    {
        var debounce = drumDebounce?.Invoke() ?? TimeSpan.Zero;
        for (var index = 0; index < _lanes.Length; index++)
            if (index == RemoteLaneIndex && Ghost is { } ghost)
                _lanes[index].AdvanceGhost(ghost, chartTime);
            else
                _lanes[index].Advance(index == 1 && aiInput is not null ? aiInput(keyboard, chartTime) : keyboard,
                    chartTime, index == 1 && aiInput is not null ? TimeSpan.Zero : debounce, clockSpeed);
        _stage?.Update(chartTime);
        publishSongProgress(chartTime);
    }

    /// <summary>The lone player's play has a helping hand (<see cref="PlayerChartRequest.HelpingHand"/>); set before <see cref="Start"/>.</summary>
    public bool HelpingHand { get; set; }

    public void SongSkip(int hits)
    {
        _lanes[0].Publish("play.skipHits", LumenHostValue.FromNumber(hits));
    }

    /// <summary>A course's judgement windows (osu! charts are judged as Oni).</summary>
    public static TaikoJudgementWindows WindowsFor(PlayableChart chart, TaikoCourse course) =>
        TaikoJudgementWindows.ForCourse(chart.Key.Song.Source.IsOsu() ? TaikoCourse.Oni : course);


    /// <summary>Each lane's latest judged hit, early or late, for the timing glow.</summary>
    public void AddTimingMarks(List<TimingMark> into)
    {
        foreach (var lane in _lanes)
            if (lane.LastTiming is { } mark)
                into.Add(VideoLaneOffset == 0 ? mark : mark with { Placement = mark.Placement with { Y = mark.Placement.Y + VideoLaneOffset } });
    }

    private System.Collections.Immutable.ImmutableArray<ChartLyric> _lyrics = [];
    private TimeSpan _drawnAt = TimeSpan.MinValue;

    /// <summary>The lyrics line at the chart time last drawn (its lines), or null.</summary>
    public string? Lyric
    {
        get
        {
            var at = -1;
            for (var index = 0; index < _lyrics.Length && _lyrics[index].Time <= _drawnAt; index++)
                at = index; // ponytail: a scan per frame; a few hundred lines at most
            return at < 0 || _lyrics[at].Text.Length == 0 ? null : _lyrics[at].Text;
        }
    }

    private readonly LumenQuadBuffer _sceneQuads = new();
    private readonly LumenQuadBuffer _backdropQuads = new();
    private readonly LumenQuadBuffer _overDancerQuads = new();

    /// <summary>The background video to draw this frame (GameplayFlow sets it per frame; null: none).</summary>
    public GameplayVideoLayer? Video { get; set; }

    private LumenSceneLayer[] _backgrounds = [];
    private LumenSceneLayer? _laneFill;
    private float? _laneBottom;

    // Measure once at beat zero so moving notes and animated effects never move the baseline.
    private float laneBottom()
    {
        if (_laneFill is not { } fill) return UnderLaneTop;
        var bottom = _lanes[0].Presentation.LaneBottom(fill);
        return bottom is > 0 and <= 720 ? MathF.Ceiling(bottom.Value) : UnderLaneTop;
    }

    public float VideoLaneOffset => videoLayout().Offset;

    private (float Offset, float Opacity) videoLayout() =>
        VideoLayout(Video, _lanes.Length, Video is { Bottom: true } && _lanes.Length == 1 ? _laneBottom ??= laneBottom() : UnderLaneTop);

    // Keep the field stable before the first frame and through fades. Keyed stage effects and
    // chart-positioned videos have their own composition and leave the field alone.
    internal static (float Offset, float Opacity) VideoLayout(GameplayVideoLayer? video, int lanes, float bottom = UnderLaneTop) =>
        lanes == 1 && video is { CoversStage: true } full
            ? (full.Bottom ? 720 - bottom : 0, full.LaneOpacity)
            : (0, 1);

    // Don is composited separately, including when embedded in a balloon. Keep playable cues at full strength.
    internal const GameplayVisual VideoHud = GameplayVisual.Board | GameplayVisual.Nameplate | GameplayVisual.SongInfo
        | GameplayVisual.Gauge | GameplayVisual.GaugeFire | GameplayVisual.ScorePopups | GameplayVisual.Combo
        | GameplayVisual.RollCount | GameplayVisual.Runners | GameplayVisual.GoGo;

    // 1P's lane band ends here (stage pixels): the under-the-lane video fills the stage below it.
    // ponytail: Green's 1P layout measured on screen; a layout editor move of the lane does not move it.
    private const float UnderLaneTop = 348;

    /// <remarks>Lasts until the next one (its quads are reused).</remarks>
    private (List<LumenSceneLayer> Back, List<LumenSceneLayer> Front)[] _parts = [];
    private readonly List<LumenSceneLayer> _backs = [], _backdrops = [], _frameLayers = [];
    private GameplayVisual _hidden;
    private float _interpolation;
    private Func<LumenPlayer, float>? _beats;
    private Predicate<LumenSceneLayer>? _hiddenLayer;

    private bool visible(LumenSceneLayer layer) => (_visuals.GetValueOrDefault(layer.Player) & _hidden) == 0;

    // The beat clock's interpolation for a lane's beat-driven movies, else the frame's.
    private float beatsOf(LumenPlayer player)
    {
        foreach (var lane in _lanes)
            if (lane.BeatInterpolation(player) is { } beat)
                return beat;
        return _interpolation;
    }

    public LumenRenderSnapshot CreateSnapshot(TimeSpan time, float interpolation, GameplayVisual hidden = GameplayVisual.None)
    {
        _drawnAt = time;
        if (_lanes.Length == 0)
            throw new InvalidOperationException("Gameplay is not prepared.");
        // Both lanes' backs (backdrops, lanes, notes), then their fronts, then the shared overlays:
        // each lane is separate on screen, and the kusudama covers both.
        // Every list here is reused frame to frame, and each layer is a value: a frame allocates nothing.
        var parts = _parts.Length == _lanes.Length ? _parts : _parts = new (List<LumenSceneLayer>, List<LumenSceneLayer>)[_lanes.Length];
        for (var index = 0; index < _lanes.Length; index++)
            parts[index] = _lanes[index].CreateLayers(time, hidden);
        // Keep all players running. Filter after finding the dancer depth so video layering stays intact.
        _hidden = hidden;
        var backs = _backs;
        backs.Clear();
        if (_backgrounds.Length != 0 && Video is not { CoversStage: true })
            backs.AddRange(_backgrounds);
        // Both lanes' scenery first (up to the last backdrop, whoever stands before it): the second lane's roll pictures
        // fly up out of its strip, behind the first lane.
        for (var pass = 0; pass < 2; pass++)
            for (var index = 0; index < _lanes.Length; index++)
            {
                var back = parts[index].Back;
                var scenery = back.Count;
                while (scenery > 0 && !_lanes[index].IsBackdrop(back[scenery - 1])) scenery--;
                for (var at = pass == 0 ? 0 : scenery; at < (pass == 0 ? scenery : back.Count); at++)
                    backs.Add(back[at]);
            }
        // A background video goes over every lane's backdrops (they are drawn first, all of them: two lanes' backdrops
        // and lanes do not overlap) and under everything else.
        var backdrops = _backdrops;
        backdrops.Clear();
        if (Video is not null)
            foreach (var layer in backs)
                if (_backgrounds.Contains(layer) || _lanes.Any(lane => lane.IsBackdrop(layer)))
                    backdrops.Add(layer);
        var frame = _frameLayers;
        frame.Clear();
        foreach (var layer in backs)
            if (backdrops.Count == 0 || !backdrops.Contains(layer))
                frame.Add(layer);
        foreach (var (_, front) in parts)
            frame.AddRange(front);
        var (offset, opacity) = videoLayout();
        _lanes[0].Presentation.SetBoardDrop(Video is { Squeezed: true } ? offset : 0);
        _lanes[0].Publish("play.laneBottom", LumenHostValue.FromBoolean(offset != 0));
        foreach (var lane in _lanes) lane.Publish("play.fullScreenVideo", LumenHostValue.FromBoolean(Video is { CoversStage: true }));
        var uiOpacity = _lanes.Length == 1 && Video is { CoversStage: true } full ? full.UiOpacity : 1;
        if (offset != 0 || opacity != 1 || uiOpacity != 1)
        {
            for (var index = 0; index < frame.Count; index++)
            {
                var layer = frame[index];
                var visual = _visuals.GetValueOrDefault(layer.Player);
                var fixedPosition = visual is GameplayVisual.SongInfo // the end banner lies on the lane: it moves along
                    || (visual == GameplayVisual.Nameplate && (layer.Ui is not null || Video is { Squeezed: true }));
                var dy = fixedPosition ? 0 : offset;
                var alpha = layer.Player == _laneFill?.Player ? opacity : (visual & VideoHud) != 0 ? uiOpacity : 1;
                if (dy != 0 || alpha != 1)
                    frame[index] = layer with
                    {
                        Transform = layer.Transform with { Y = layer.Transform.Y + dy },
                        Alpha = layer.Alpha * alpha,
                    };
            }
        }
        // Both drums share one title. Apply the first lane's layout once, just as in solo play.
        foreach (var layer in _shared)
            frame.Add(_sharedTitle is { } title && layer == title ? PlaceOverlay(layer, "songinfo") : layer);
        frame.AddRange(_decorations);
        if (hidden != GameplayVisual.None)
            frame.RemoveAll(_hiddenLayer ??= layer => !visible(layer));
        _interpolation = interpolation;
        var beats = _beats ??= beatsOf;
        var snapshot = LumenScenePlayer.Render(1280, 720, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(frame),
            interpolation, beats, _sceneQuads);
        if (Video is { } video)
            snapshot = withVideo(snapshot, video, interpolation, beats);
        foreach (var lane in _lanes)
            snapshot = lane.Tint(snapshot, (hidden & GameplayVisual.Character) != 0, uiOpacity);
        return snapshot;
    }

    // The video's lambdas in a method of their own: captured locals allocate their closure on entry, video or not.
    private LumenRenderSnapshot withVideo(LumenRenderSnapshot snapshot, GameplayVideoLayer video, float interpolation,
        Func<LumenPlayer, float> beats)
    {
        var backdrops = _backdrops;
        // A seen-through video (added or keyed: holograms, green screens) takes the dancers' place, at their depth:
        // the backdrops above them (sparkles, the Go-Go splash) stay over it, as on a stage. An opaque one covers all.
        bool dancer(LumenSceneLayer layer) => _lanes.Any(lane => lane.IsDancer(layer));
        var split = video.HidesDancers && backdrops.FindIndex(dancer) is var at and >= 0 ? at : backdrops.Count;
        // ponytail: a video frame still allocates (the filtered lists and the composed snapshot); videos only.
        var under = video.CoversStage ? [] : LumenScenePlayer.Render(1280, 720,
            [.. backdrops[..split].Where(layer => visible(layer) && (!video.HidesDancers || !dancer(layer)))], interpolation, beats, _backdropQuads).Quads;
        var over = LumenScenePlayer.Render(1280, 720,
            [.. backdrops[split..].Where(layer => visible(layer) && !dancer(layer))], interpolation, beats, _overDancerQuads).Quads;
        var videoQuad = VideoQuad(video, LumenStage.Width);
        // Full-screen Fit exposes the black frame clear. Below the lane, cover the scenery behind the bars.
        if (video is { UnderLane: true, Scaling: VideoScaling.Fit, Area: null, HidesDancers: false, Additive: false })
            under = under.Add(VideoQuad(video with { Shown = false, Scaling = VideoScaling.Stretch }, LumenStage.Width));
        return new LumenRenderSnapshot(1280, 720, [.. under, videoQuad, .. over, .. snapshot.Quads]);
    }

    // The variable-width stage is centred on x=640. Green instead squeezes its 1280 units into a 4:3 viewport.
    internal static LumenRenderQuad VideoQuad(GameplayVideoLayer video, float stageWidth)
    {
        var shade = 1 - video.Dim;
        var start = video.UnderLane ? UnderLaneTop : 0;
        var (left, top, width, height) = video.Area ?? ((1280 - stageWidth) / 2, start, stageWidth, 720 - start);
        float u = 0, v = 0;
        // An explicitly authored box always maps the whole frame to that box.
        if (video.Area is null && video.Aspect > 0)
        {
            var aspect = width / height * (video.Squeezed ? .75f : 1);
            if (video.Scaling == VideoScaling.Cover)
            {
                u = Math.Max(0, 1 - aspect / video.Aspect) / 2;
                v = Math.Max(0, 1 - video.Aspect / aspect) / 2;
            }
            else if (video.Scaling == VideoScaling.Fit)
            {
                var fittedWidth = width * Math.Min(1, video.Aspect / aspect);
                var fittedHeight = height * Math.Min(1, aspect / video.Aspect);
                left += (width - fittedWidth) / 2;
                top += (height - fittedHeight) / 2;
                (width, height) = (fittedWidth, fittedHeight);
            }
        }
        float right = left + width, bottom = top + height;
        // No frame yet (an opaque video starting later in the song): the quad is solid black (texture * 0 + opaque black).
        var black = !video.Shown;
        return new LumenRenderQuad(0,
            new LumenRenderVertex(left, top, u, v), new LumenRenderVertex(right, top, 1 - u, v),
            new LumenRenderVertex(right, bottom, 1 - u, 1 - v), new LumenRenderVertex(left, bottom, u, 1 - v),
            // Faded: an opaque or added video to black, a keyed one (seen through by its alpha) to nothing.
            black ? LumenRenderColor.Transparent : video.HidesDancers && !video.Additive
                ? new LumenRenderColor(shade, shade, shade, video.Fade)
                : new LumenRenderColor(shade * video.Fade, shade * video.Fade, shade * video.Fade, 1),
            black ? new LumenRenderColor(0, 0, 0, 1) : LumenRenderColor.Transparent,
            video.Additive && !black ? LumenRenderBlend.Add : LumenRenderBlend.Normal,
            NativeSurface: Waddamburo.App.Presentation.BackgroundVideo.Surface, LumaKey: black ? 0 : video.LumaKey);
    }

    /// <summary>One player's lane: judgement, score, gauge, Don and the lane's movies.</summary>
    private sealed class Lane
    {
        /// <summary>The end banner shows when the song reaches it (read each frame: the editor turns it off mid-song).</summary>
        public bool EndBanner { get; set; }

        private static readonly string[] NoteMovieNames = ["onp_don", "onp_katsu", "onp_do", "onp_ko", "onp_ka", "onp_don_dai",
            "onp_katsu_dai", "onp_tetunagidon_1p", "onp_tetunagikatsu_1p", "onp_synchro_don_1p", "onp_synchro_katsu_1p",
            "onp_synchro_daidon_1p", "onp_synchro_daikatsu_1p", "onp_rare_0_w_00", "onp_kadon"];
        // play.nextNoteKind: each kind's name in camel case ("don", "bigKa"), made once.
        private static readonly string[] NoteKindNames = Enum.GetValues<PlayableNoteKind>().Select(static kind => kind.ToString())
            .Select(static name => char.ToLowerInvariant(name[0]) + name[1..]).ToArray();
        private static readonly string[] NoteTextLabels = ["don", "do", "ko", "katsu", "ka", "don_dai", "katsu_dai",
            "geki_renda", "imo"];
        private readonly TaikoJudgementSession _session;
        // What the presentation reads: the live session, or a reviewed play's baked timeline at its playhead.
        private readonly ITaikoJudgementSource _source;
        private readonly ReviewJudgementSource? _review;
        private readonly Action<ReviewState?> _restore = static _ => { };
        private readonly TaikoLumenPresentation _presentation;
        public TaikoLumenPresentation Presentation => _presentation;
        public TaikoJudgementSession Session => _session;
        private readonly INoteFlights _flights;
        private readonly TaikoLongNotePresentation _longNotes;
        private bool _previewRoll;
        private readonly Action<string, LumenHostValue> _publish;
        private readonly Action<string, int, LumenHostValue> _publishItem;
        private readonly Action<string, LumenHostValue[]> _emit;
        private long _wholeBeat = long.MinValue; // the last beat.passed told

        /// <summary>The index of the last of <paramref name="points"/> (in time order) at or before <paramref name="time"/>; -1 when none.</summary>
        private static int lastAt<T>(System.Collections.Immutable.ImmutableArray<T> points, Func<T, TimeSpan> timeOf, TimeSpan time)
        {
            int low = 0, high = points.Length; // the first after time
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (timeOf(points[middle]) <= time) low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }

        /// <summary>This drum's player number for the provider: 1 the left drum, 2 the right.</summary>
        public int Drum { get; }

        /// <summary>What this lane has published so far.</summary>
        public Dictionary<string, LumenHostValue> Published { get; } = new(StringComparer.Ordinal);

        /// <summary>Every movie on stage, told this drum's values under its player number.</summary>
        public LumenPlayer[] Everyone { get; set; } = [];

        public void Publish(string name, LumenHostValue value) => _publish(name, value);

        public void Emit(string name, LumenHostValue[] arguments) => _emit(name, arguments);

        public void PublishItem(string name, int index, LumenHostValue value) => _publishItem(name, index, value);

        public TaikoLongNotePresentation LongNotes => _longNotes;
        private readonly ILaneCharacter? _character;
        private readonly TaikoAnimationClock _animationClock;
        private readonly LiveLaneSource? _live; // an online partner's lane
        private readonly HitRelay? _relay;

        /// <summary>An online partner's banner waits for their play to catch up, this long at most.</summary>
        private static readonly TimeSpan PartnerGrace = TimeSpan.FromSeconds(3);

        private static TimeSpan shown(TimeSpan time) => time;
        private readonly int _characterSlot;
        private readonly HashSet<LumenPlayer> _backdrops = [];
        public bool IsDancer(LumenSceneLayer layer) => layer.Player == _dancers;

        public bool IsBackdrop(LumenSceneLayer layer) => _backdrops.Contains(layer.Player);
        private readonly int _side;
        private readonly int? _soundLane;
        private readonly LumenSceneLayer[] _beatLayers;
        private readonly LumenPlayer? _dancers;
        private readonly LumenPlayer[] _noteFaces;
        private readonly ILaneMovies _gameMovies;
        private readonly LumenPlayer[] _mine;

        /// <summary>A host-drawn slot (the name board's "avatar") in this lane's own movies.</summary>
        public void Fill(string slot, LumenNativeSurfaceKey surface)
        {
            foreach (var movie in _mine) movie.SetNativeFill(slot, surface);
        }
        private readonly LumenSceneLayer[] _fixedLayers;
        private readonly Action<TimeSpan> _onChartTime; // end-of-song banner check
        private readonly Action<bool> _setMissed = static _ => { }; // a reviewed play's full combo, from its bake
        private readonly Func<TaikoPlayResult> _result;
        private readonly Action<int?, TaikoInputAction>? _playHitSound;
        private bool _stopped;

        public TaikoPlayResult Result => _result();

        /// <summary>A dan course's requirement can no longer be met.</summary>
        public bool DanFailed { get; private set; }

        /// <summary>A dan course's play so far.</summary>
        public Waddamburo.Game.Dan.DanProgress DanTotal { get; private set; }

        /// <summary>The play at each finished song's end.</summary>
        public IReadOnlyList<Waddamburo.Game.Dan.DanProgress> DanSongEnds => _danSongEnds;

        public IReadOnlyList<int> DanSongCombos { get; } = [];

        private readonly List<Waddamburo.Game.Dan.DanProgress> _danSongEnds = [];

        /// <summary>Each song's own counts, the song being played last, for <paramref name="songs"/> songs.</summary>
        public List<Waddamburo.Game.Dan.DanSongCounts> DanSongs(int songs)
        {
            var counts = new List<Waddamburo.Game.Dan.DanSongCounts>();
            var before = default(Waddamburo.Game.Dan.DanProgress);
            for (var index = 0; index < songs; index++)
            {
                var end = index < _danSongEnds.Count ? _danSongEnds[index] : index == _danSongEnds.Count ? DanTotal : before;
                counts.Add(new(end.Goods - before.Goods, end.Oks - before.Oks, end.Bads - before.Bads, end.Rolls - before.Rolls));
                before = end;
            }
            return counts;
        }

        /// <summary>The end banner's time, when a course ends before its last song.</summary>
        public TimeSpan? EndsAt { get; set; }


        public TaikoReplay Replay { get; } = new();

        public TimingMark? LastTiming { get; private set; }

        /// <summary>Each of the lane's judgements (AI battle's AI-don learns the player's timing from them).</summary>
        public event Action<TaikoNoteJudgement>? Judged;

        /// <summary>
        /// <paramref name="lane"/> 0 = the top lane, 1 = the second player's lower lane;
        /// <paramref name="side"/> = the player's drum (keys, name, lane_obi side).
        /// </summary>
        public Lane(IGameplaySkin gameplaySkin, PlayableChart chart,
            IReadOnlyList<(SceneLayerDefinition Definition, LumenSceneLayer Layer, LumenMovieContent Content)> sceneLayers,
            TaikoCourse course, int side, int lane, int players, ScoreRules rules, TaikoSharedKusudama? kusudama,
            Action<int?, TaikoInputAction>? playHitSound,
            Action<int?, GameplaySoundEvent, int>? playEventSound, WaiwaiVoltage? stage = null, ReviewTimeline? review = null,
            TaikoPlayOptions options = default, bool endBanner = true, Waddamburo.Game.Dan.DanCourse? dan = null, LumenNativeSurfaceKey? danArt = null,
            RemoteLaneFeed? remote = null, HitRelay? relay = null, LumenSceneLayer? donStage = null, bool ghostBattle = false,
            bool helpingHand = false)
        {
            _helpingHand = helpingHand;
            _relay = relay;
            _side = side;
            _soundLane = players == 2 ? lane : null;
            _playHitSound = playHitSound;
            void sound(GameplaySoundEvent cue, int combo = 0) => playEventSound?.Invoke(_soundLane, cue, combo);
            // Skin parts are addressed by role ("bg_nomal"), whatever variant the composition picked.
            var layers = sceneLayers.ToDictionary(entry => role(entry.Definition), entry => entry.Layer);
            LumenMovieContent content(string name) => sceneLayers.Single(entry => role(entry.Definition) == name).Content;
            // OpenTaiko's Kadon (TJA G): the big ka's purple copy when the skin has one, a player of its own so its faces
            // and bounce follow the notes'.
            if (chart.HitObjects.Any(static note => note.IsKadon)
                && gameplaySkin.KadonCopy(layers["onp_katsu_dai"], content("onp_katsu_dai")) is { } kadon)
                layers["onp_kadon"] = kadon;
            LumenPlayer? skin(string role) => layers.TryGetValue(role, out var layer) ? layer.Player : null;
            // Waiwai has its own flights, combo bonus, roll art and backdrop in place of the normal ones.
            var flightKey = layers.ContainsKey("onp_kiseki_don_1p") ? "onp_kiseki_don_1p" : "onp_kiseki_w_00_1p";
            var flightTemplate = layers[flightKey];
            var flightContent = content(flightKey);
            // Kadon flights: the flight movie in purple, when the chart has Kadons and the skin has them.
            var kadonFlights = chart.HitObjects.Any(static note => note.IsKadon)
                && gameplaySkin.KadonCopy(flightTemplate, flightContent) is { } firstKadon
                ? [firstKadon, .. Enumerable.Range(1, 3).Select(_ => gameplaySkin.KadonCopy(flightTemplate, flightContent)!.Value)]
                : (LumenSceneLayer[]?)null;
            _flights = gameplaySkin.Flights(Enumerable.Range(0, 16)
                .Select(_ => flightTemplate with { Player = flightContent.CreatePlayer() }), kadonFlights, flightTemplate);
            // osu! charts fill as Oni (TaikoSoulGauge), so they show Oni's clear line.
            var gaugeName = dan is not null ? "gage_don_1p_dani" : (chart.Key.Song.Source.IsOsu() ? TaikoCourse.Oni : course) switch
            {
                TaikoCourse.Easy => "gage_don_1p_easy",
                TaikoCourse.Normal or TaikoCourse.Hard => "gage_don_1p_normal",
                _ => "gage_don_1p_hard",
            };
            // Waiwai has no player gauge: both play on the shared voltage.
            var gaugeMovie = layers.Layer(gaugeName)?.Player;
            // The other courses' gauges: never drawn, so never advanced (three of them were a third of Nijiiro's movie time).
            bool otherGauge(string name) => name.StartsWith("gage_don_1p_", StringComparison.Ordinal) && name != gaugeName;
            var gauge = TaikoSoulGauge.For(chart, course, dan?.ExactGauge == true);
            var score = new TaikoScore(chart, WindowsFor(chart, course).Good, course);
            long shownScore() => score.By(rules);
            var banner = skin("action_result"); // the end-of-song banner; none in Waiwai
            // The skin's movies are driven from what is published (the game's by their adapter; ours read it themselves).
            var gameMovies = gameplaySkin.LaneMovies(layers, gaugeName, () => gauge.FilledSegments, kusudama?.Layer);
            // Waiwai's lanes and AI battle's AI-don lane are shared-voltage lanes on the board.
            gameMovies.SetUpBoard(players == 2, side, stage is not null || donStage is not null && lane == 1, course, dan is not null);
            // The provider (free-movies.md): this drum's numbers under their names, for any movie of the lane
            // that asks (Wd.get, Wd.on). The game's movies never ask and are driven by their callbacks as before.
            // This drum's movies get them as their own. The movies both drums share (song_info) belong to neither; they,
            // and every other movie on stage, get them under the player's number (Everyone, set once all lanes exist).
            Drum = (players == 2 ? lane : side) + 1;
            var mine = _mine = layers.Where(pair => !(players == 2 && GameplaySceneComposition.SharedRoles.Contains(pair.Key)))
                .Select(static pair => pair.Value.Player).ToArray();
            var published = Published;
            void publish(string name, LumenHostValue value)
            {
                if (published.TryGetValue(name, out var before) && before == value)
                    return; // most ticks nothing changed: not worth a walk over the movies
                published[name] = value;
                foreach (var movie in mine) movie.Publish(name, value);
                foreach (var movie in Everyone) movie.Publish(name, value, Drum);
                gameMovies.State(name, value);
            }
            // A place of a list (WdKind.List), kept in Published under "name#index".
            void publishItem(string name, int index, LumenHostValue value)
            {
                var key = $"{name}#{index}";
                if (published.TryGetValue(key, out var before) && before == value)
                    return;
                published[key] = value;
                foreach (var movie in mine) movie.PublishItem(name, index, value);
                foreach (var movie in Everyone) movie.PublishItem(name, index, value, Drum);
            }
            void emit(string name, params ReadOnlySpan<LumenHostValue> arguments)
            {
                foreach (var movie in mine) movie.Emit(name, arguments);
                foreach (var movie in Everyone) movie.EmitFor(Drum, name, arguments);
                gameMovies.Event(name, arguments);
            }
            _emit = (name, arguments) => emit(name, arguments);
            _publishItem = publishItem;
            publish("play.score", LumenHostValue.FromNumber(0));
            publish("play.rankedScore", LumenHostValue.FromNumber(0));
            publish("play.gauge", LumenHostValue.FromNumber(0));
            void updateScore(long award, bool popup = true)
            {
                publish("play.rankedScore", LumenHostValue.FromNumber(score.Shown));
                publish("play.score", LumenHostValue.FromNumber(shownScore()));
                // A miss adds nothing: nothing pops up.
                if (popup && award > 0 && !_hiddenVisuals.HasFlag(GameplayVisual.ScorePopups)) emit("score.added", LumenHostValue.FromNumber(award));
            }
            LumenPlayer[] noteMovies = [.. NoteMovieNames.Where(layers.ContainsKey).Select(name => layers[name].Player)];
            gameMovies.StartNotes(noteMovies);
            // Faces follow the beat every tick only on the movies this chart's notes use: a seek on the others (the
            // synchro notes' glow) rebuilds their clips each time, for nothing on screen.
            bool uses(Func<PlayableHitObject, bool> kind) => chart.HitObjects.Any(kind);
            _noteFaces = [.. NoteMovieNames.Where(layers.ContainsKey).Where(name => name switch
            {
                "onp_synchro_don_1p" or "onp_synchro_katsu_1p" => uses(note => note.IsSynchro || note.IsSparkle),
                "onp_synchro_daidon_1p" or "onp_synchro_daikatsu_1p" => uses(note => note.IsSynchro),
                "onp_tetunagidon_1p" or "onp_tetunagikatsu_1p" => uses(note => note.IsHand),
                "onp_rare_0_w_00" => uses(note => note.IsRare),
                "onp_kadon" => uses(note => note.IsKadon),
                _ => true,
            }).Select(name => layers[name].Player)];
            _gameMovies = gameMovies;
            // osu! charts sit in course slots by star order only: all play with Oni's windows.
            // Online lanes play alone, as each player's own game plays them.
            _session = new TaikoJudgementSession(chart, helpingHand ? WindowsFor(chart, course).Forgiving() : WindowsFor(chart, course),
                partnerHandNotes: players == 2 && !ghostBattle && remote is null && relay is null && donStage is null);
            if (review is null && remote is not null)
            {
                // Online: the lane shows in time with this player's song; its numbers are the shadow's (their own play).
                _live = new LiveLaneSource(chart, _session, remote);
                _source = _live;
            }
            else if (review is null)
                _source = _session;
            else
            {
                _review = new ReviewJudgementSource(review);
                _source = _review;
                // Played on, a review's drum hits sound and animate as they did.
                _review.Hit += hit =>
                {
                    _presentation!.Hit(hit);
                    _playHitSound?.Invoke(_soundLane, hit);
                };
            }
            _longNotes = new TaikoLongNotePresentation(chart, _source, kind =>
            {
                var name = kind switch
                {
                    PlayableLongNoteKind.Roll => "onp_renda",
                    PlayableLongNoteKind.BigRoll => "onp_renda_dai",
                    PlayableLongNoteKind.Kusudama => "onp_kusudama",
                    _ => "onp_fusen",
                };
                return layers[name] with { Player = content(name).CreatePlayer() };
            }, layers["renda_num"], layers["action_fusen_1p"],
                kusudama is null ? layers["action_kusudama"] : null,
                (kind, succeeded) =>
                {
                    var cue = (kind, succeeded) switch
                    {
                        (PlayableLongNoteKind.Balloon, true) => GameplaySoundEvent.BalloonPopped,
                        (PlayableLongNoteKind.Kusudama, true) => GameplaySoundEvent.KusudamaPopped,
                        (PlayableLongNoteKind.Kusudama, false) => GameplaySoundEvent.KusudamaFailed,
                        _ => (GameplaySoundEvent?)null,
                    };
                    if (cue is { } value) sound(value);
                }, _ => sound(GameplaySoundEvent.LongNoteStarted), kusudama,
                // Nijiiro's roll carries its own text: no onp_renda_moji.
                createText: !layers.ContainsKey("onp_renda_moji") ? null : kind =>
                {
                    var name = kind == PlayableLongNoteKind.BigRoll ? "onp_renda_dai_moji" : "onp_renda_moji";
                    return layers[name] with { Player = content(name).CreatePlayer() };
                }, movies: gameMovies);
            // The roll, balloon and kusudama as they go: their counts at once (and again each tick, for the shared
            // kusudama the other drum counts down), their starts and ends as events.
            void publishLongNotes()
            {
                var under = _longNotes.Active;
                publishRoll();
                publish("play.kusudama", under is { Kusudama: true } ball ? LumenHostValue.FromNumber(ball.Count) : LumenHostValue.Undefined);
                publish("play.balloon", under is { Balloon: true, Kusudama: false } balloon ? LumenHostValue.FromNumber(balloon.Count) : LumenHostValue.Undefined);
            }
            _longNotes.Changed += publishLongNotes;
            _longNotes.Started += (kind, hits, goGo) => emit(kind == PlayableLongNoteKind.Kusudama ? "kusudama.started" : "balloon.started",
                LumenHostValue.FromNumber(hits), LumenHostValue.FromBoolean(goGo));
            _longNotes.Ended += (kind, popped) => emit(kind == PlayableLongNoteKind.Kusudama ? "kusudama.ended" : "balloon.ended",
                LumenHostValue.FromBoolean(popped));
            // AI battle: both Dons stand in its hit-effect movie (no don3d of their own).
            _character = donStage is not null && !layers.ContainsKey("don3d")
                ? gameplaySkin.Character(donStage.Value, lane, stage: true, dan is not null, _longNotes.Overlays)
                : layers.TryGetValue("don3d", out var don3d) ? gameplaySkin.Character(don3d, lane, stage: false, dan is not null, _longNotes.Overlays) : null;
            _longNotes.Character = _character;
            if (stage is not null) stage.StateChanged += state => _character?.SetGauge(state);
            _animationClock = new(chart.TimingPoints);
            // Traced (session21): the game steps the dancers, the chibi runners, the fever crowd and
            // the notes by the tempo; the backgrounds (normal and Go-Go), stage, Don-chan's backdrop,
            // rolls' characters and the lane run in real time.
            _beatLayers = [.. layers.Where(pair => pair.Key is "dance" or "fever" or "chibi"
                || NoteMovieNames.Contains(pair.Key)).Select(pair => pair.Value)];
            _dancers = layers.Layer("dance")?.Player;
            // Shared movies are advanced by the first lane only.
            _fixedLayers = [.. layers.Where(pair => !otherGauge(pair.Key)).Select(static pair => pair.Value).Except(_beatLayers)];
            // What the score, combo, gauge and results count: the play itself (an online partner's shadow), not what's shown.
            ITaikoJudgementSource counted = _live is null ? _source : _session;
            counted.LongNoteHit += progress =>
            {
                var previousScore = shownScore();
                if (score.Apply(progress, counted.CurrentTime)) updateScore(shownScore() - previousScore);
                if (!progress.Note.IsBalloon) gameMovies.RollHit();
                sound(progress.Note.Kind == PlayableLongNoteKind.BigRoll ? GameplaySoundEvent.BigLongHit
                    : progress.LastAction is TaikoInputAction.LeftKa or TaikoInputAction.RightKa ? GameplaySoundEvent.LongKaHit
                    : GameplaySoundEvent.LongDonHit);
            };
            gameMovies.HideNameBoard(side);
            // Lanes built again (a seek back in a review or the editors): a banner already shown goes away.
            banner?.GotoFrame(0, play: false);
            var missed = false;
            _setMissed = value => missed = value;
            int great = 0, good = 0, miss = 0, maxCombo = 0;
            // Waiwai: both players share the voltage (clear at its norm).
            _result = () => new TaikoPlayResult(course, score.Value, great, good, miss, maxCombo,
                score.RollHits, stage?.Segments ?? gauge.FilledSegments,
                (stage?.State ?? gauge.State) != TaikoGaugeState.BelowClear) { Options = options, BalloonHits = score.BalloonHits, GreenScore = score.Arcade, NijiiroScore = score.Nijiiro };
            if (dan is not null && danArt is { } challengeArt)
                gameMovies.ShowDanChallenge(challengeArt);
            var danProgress = default(Waddamburo.Game.Dan.DanProgress);
            var danSongEnds = new List<Waddamburo.Game.Dan.DanProgress>();
            _danSongEnds = danSongEnds;
            var songCombos = new int[dan?.Songs.Count ?? 0];
            DanSongCombos = songCombos;
            var songCombo = 0;
            var danPanel = dan is null ? null : new DanExamPanel(dan, publish, publishItem);
            danPanel?.Begin();
            void publishPlay()
            {
                publish("play.rankedScore", LumenHostValue.FromNumber(score.Shown));
                publish("play.score", LumenHostValue.FromNumber(shownScore()));
                publish("play.combo", LumenHostValue.FromNumber(score.Combo));
                publish("play.maxCombo", LumenHostValue.FromNumber(maxCombo));
                publish("play.gauge", LumenHostValue.FromNumber((double)gauge.Value / TaikoSoulGauge.Max));
                publish("play.gaugeCleared", LumenHostValue.FromBoolean(gauge.State != TaikoGaugeState.BelowClear));
                publish("play.gaugeFull", LumenHostValue.FromBoolean(gauge.State == TaikoGaugeState.Full));
                publish("play.good", LumenHostValue.FromNumber(great));
                publish("play.ok", LumenHostValue.FromNumber(good));
                publish("play.bad", LumenHostValue.FromNumber(miss));
                var judged = great + good + miss;
                publish("play.accuracy", LumenHostValue.FromNumber(judged == 0 ? 1 : (great + good * .5) / judged));
            }
            publish("play.gaugeShared", LumenHostValue.FromBoolean(stage is not null || donStage is not null && lane == 1));
            publish("play.kusudamaPlayers", LumenHostValue.FromNumber(kusudama?.Players ?? 1));
            publish("play.course", LumenHostValue.FromString(course.ToString().ToLowerInvariant()));
            publish("play.gaugeClearLine", LumenHostValue.FromNumber((double)gauge.Clear / TaikoSoulGauge.Max));
            _publish = publish;
            publish("player.side", LumenHostValue.FromNumber(side));
            publish("player.speed", LumenHostValue.FromNumber(options.ScrollSpeed));
            publish("player.doron", LumenHostValue.FromBoolean(options.Doron));
            publish("player.abekobe", LumenHostValue.FromBoolean(options.Abekobe));
            publish("player.random", LumenHostValue.FromNumber((int)options.Random));
            publish("player.notePosition", LumenHostValue.FromNumber(options.NotePosition));
            publish("player.shinuchi", LumenHostValue.FromBoolean(options.Shinuchi));
            publishPlay();
            var bannerTime = dan is not null ? TaikoResultBanner.DanTime(chart) : TaikoResultBanner.Time(chart);
            EndBanner = endBanner;
            var bannerShown = false;
            ChartBranch? notesRoute = null; // the route play.notes was counted for
            var notes = chart.NoteCount;
            var measure = int.MinValue; // the last bar told (-1 before the first); none yet: a play seen from mid-song tells no bar
            publish("play.duration", LumenHostValue.FromNumber(chart.Duration.TotalSeconds));
            var songLength = TaikoResultBanner.Time(chart); // asked every frame, the same all song
            _onChartTime = time =>
            {
                publishLongNotes();
                // In hundredths: a bar does not need more, and a movie is not told sixty times a second.
                publish("play.progress", LumenHostValue.FromNumber(
                    Math.Round(Math.Clamp(time / songLength, 0, 1), 2)));
                // Where the song is, for movies that move with it (each told only when it changes).
                // ponytail: the chart's main tempo, scroll and bars; a TJA route with its own (ChartRouteControls) is not followed.
                publish("play.time", LumenHostValue.FromNumber(time.TotalSeconds));
                var tempo = chart.TimingPoints[Math.Max(0, lastAt(chart.TimingPoints, static point => point.Time, time))];
                publish("play.bpm", LumenHostValue.FromNumber(tempo.BeatsPerMinute));
                publish("play.meter", LumenHostValue.FromNumber(tempo.BeatsPerMeasure));
                var scroll = lastAt(chart.ScrollPoints, static point => point.Time, time);
                publish("play.scroll", LumenHostValue.FromNumber(scroll < 0 ? 1 : chart.ScrollPoints[scroll].Multiplier));
                var bar = lastAt(chart.BarLines, static line => line.Time, time);
                if (bar > measure && measure != int.MinValue) emit("measure.passed", LumenHostValue.FromNumber(bar));
                measure = bar;
                publish("play.measure", LumenHostValue.FromNumber(bar));
                publish("play.rollHits", LumenHostValue.FromNumber(score.RollHits));
                // The notes of the route being played (a section not checked yet follows it): recounted when it changes.
                if (chart.Branching is not null && _source.Branch != notesRoute)
                {
                    notesRoute = _source.Branch;
                    notes = chart.HitObjects.Count(note => PlayableChart.IsOn(note.Branch, _source.BranchAt(note.StartTime)));
                }
                publish("play.notes", LumenHostValue.FromNumber(notes));
                publish("play.notesLeft", LumenHostValue.FromNumber(Math.Max(notes - great - good - miss, 0)));
                // The next note on the route after now (rolls and balloons are not notes here).
                var next = lastAt(chart.HitObjects, static note => note.StartTime, time) + 1;
                while (next < chart.HitObjects.Length
                    && !PlayableChart.IsOn(chart.HitObjects[next].Branch, _source.BranchAt(chart.HitObjects[next].StartTime)))
                    next++;
                if (next < chart.HitObjects.Length)
                {
                    var note = chart.HitObjects[next];
                    publish("play.nextNoteSeconds", LumenHostValue.FromNumber((note.StartTime - time).TotalSeconds));
                    publish("play.nextNoteBeats", LumenHostValue.FromNumber(
                        (_animationClock.Position(note.StartTime) - _animationClock.Position(time)) * 89 / 3600));
                    publish("play.nextNoteKind", LumenHostValue.FromString(NoteKindNames[(int)note.Kind]));
                }
                else
                {
                    publish("play.nextNoteSeconds", LumenHostValue.Undefined);
                    publish("play.nextNoteBeats", LumenHostValue.Undefined);
                    publish("play.nextNoteKind", LumenHostValue.Undefined);
                }
                publish("play.balloonHits", LumenHostValue.FromNumber(score.BalloonHits));
                // Balloons and kusudama count as rolls here (user-confirmed on the game; the traced totals fit).
                danProgress = new Waddamburo.Game.Dan.DanProgress(gauge.Value * 100 / TaikoSoulGauge.Max,
                    great, good, miss, maxCombo, score.RollHits + score.BalloonHits, score.Value);
                var danSong = Math.Min(danSongEnds.Count, Math.Max(chart.Segments.Length - 1, 0));
                var danStart = danSong == 0 ? default : danSongEnds[danSong - 1];
                danPanel?.Update(danProgress, danSong, danStart);
                if (danPanel is not null && !chart.Segments.IsEmpty
                    && time >= chart.Segments[danSong].Start + TaikoResultBanner.DanTime(chart.Segments[danSong].Source))
                    danPanel.EndSong(danProgress, danSong, danStart);
                // A song's counts are what has built up once its last note's late window closes (well before the next song's notes).
                while (danSongEnds.Count + 1 < chart.Segments.Length)
                {
                    var current = chart.Segments[danSongEnds.Count];
                    var afterLastNote = current.Start + current.Source.Duration + TimeSpan.FromMilliseconds(200);
                    var afterBanner = current.Start + TaikoResultBanner.DanTime(current.Source);
                    var cutoff = afterBanner > afterLastNote ? afterBanner : afterLastNote;
                    var nextStart = chart.Segments[danSongEnds.Count + 1].Start;
                    if (cutoff > nextStart)
                        cutoff = nextStart;
                    if (time < cutoff)
                        break;
                    danSongEnds.Add(danProgress);
                    songCombo = 0;
                }
                DanTotal = danProgress;
                DanFailed = danPanel?.Failed == true;
                if (EndsAt is { } end)
                    bannerTime = end;
                if (bannerShown || !EndBanner || time < bannerTime) return;
                bannerShown = true;
                var cleared = dan is not null ? Waddamburo.Game.Dan.DanExams.Passes(dan, danProgress, gold: false, danSongEnds)
                    : (stage?.State ?? gauge.State) != TaikoGaugeState.BelowClear;
                if (dan is not null)
                    publish("dan.passed", LumenHostValue.FromString(Waddamburo.Game.Flow.ResultNames.DanPassed(
                        Waddamburo.Game.Dan.DanCourseResult.LevelOf(dan, danProgress, danSongEnds))));
                emit("song.ended", LumenHostValue.FromBoolean(cleared), LumenHostValue.FromBoolean(cleared && !missed));
                // Waiwai has no end banner, and none of its sounds (traced session11-waiwai: the song ends on the results
                // voice alone).
                if (stage is null)
                    sound(!cleared ? GameplaySoundEvent.FailBanner
                        : missed ? GameplaySoundEvent.ClearBanner : GameplaySoundEvent.FullComboBanner,
                        combo: good == 0 ? 1 : 0); // a full combo's variant 1: every note Great (donderful)
                _character?.React(!cleared ? CharacterMoment.Failed : missed ? CharacterMoment.Cleared : CharacterMoment.FullCombo);
            };
            var partnerHands = players == 2 && remote is null && relay is null; // as the session below
            (int Note, long Award)? heldAward = null; // a big hit's first half, shown with its completion
            (float X, float Y) hitPoint = default; // the lane's target (moved by #JPOSSCROLL), once its presentation exists below
            var hitRadius = 0f;
            counted.Judged += judgement =>
            {
                Judged?.Invoke(judgement);
                // Every hit was early or late (the setting picks which are shown); a note that passed
                // unhit has no hit to time.
                if (!judgement.StrongHitCompleted && !judgement.TimedOut && judgement.Offset is { } offset && judgement.Result is { } result)
                {
                    var (x, y) = _presentation?.HitPoint ?? hitPoint;
                    LastTiming = new TimingMark(offset < TimeSpan.Zero, result == TaikoHitResult.Great, x, y, hitRadius,
                        System.Diagnostics.Stopwatch.GetTimestamp(),
                        _presentation?.PlayfieldPlacement(counted.CurrentTime) ?? Waddamburo.Lumen.Runtime.LumenMatrix.Identity);
                }
                stage?.Apply(judgement);
                var previousScore = shownScore();
                if (score.Apply(judgement, counted.CurrentTime))
                {
                    var award = shownScore() - previousScore;
                    // A big hit is one popup with both halves (Green: one Create per hit; two "+1090" read as a big
                    // note scoring single, reported on Discord). Its completion follows at once, except a duet's hand
                    // note, whose other half is the partner's.
                    if (!judgement.StrongHitCompleted && judgement.HitObject.IsStrong && judgement.Result is TaikoHitResult.Great or TaikoHitResult.Good
                        && !(judgement.HitObject.IsHand && partnerHands))
                    {
                        if (heldAward is { } stale) updateScore(stale.Award); // ponytail: a completion that never came
                        heldAward = (judgement.NoteIndex, award);
                        updateScore(award, popup: false);
                    }
                    else
                    {
                        if (heldAward is { } held && judgement.StrongHitCompleted && held.Note == judgement.NoteIndex) award += held.Award;
                        else if (heldAward is { } stale) updateScore(stale.Award);
                        heldAward = null;
                        updateScore(award);
                    }
                }
                if (!judgement.StrongHitCompleted && judgement.Result is TaikoHitResult.Great or TaikoHitResult.Good)
                {
                    if (judgement.HitObject.IsRare) sound(GameplaySoundEvent.RareHit);
                    sound(judgement.HitObject.IsStrong ? GameplaySoundEvent.BigHit
                        : judgement.HitObject.Kind == PlayableNoteKind.Ka ? GameplaySoundEvent.KaHit : GameplaySoundEvent.DonHit);
                    if (score.Combo <= 5000 && gameplaySkin.CallsCombo(course, score.Combo))
                        sound(GameplaySoundEvent.Combo, score.Combo);
                }
                if (gauge.Apply(judgement) && gaugeMovie is not null)
                    _character?.SetGauge(gauge.State);
                if (!judgement.StrongHitCompleted && judgement.Result is { } hit)
                {
                    if (hit == TaikoHitResult.Great) great++;
                    else if (hit == TaikoHitResult.Good) good++;
                    else { miss++; missed = true; }
                    maxCombo = Math.Max(maxCombo, score.Combo);
                    if (danSongEnds.Count < songCombos.Length)
                    {
                        songCombo = score.Combo == 0 ? 0 : songCombo + 1;
                        songCombos[danSongEnds.Count] = Math.Max(songCombos[danSongEnds.Count], songCombo);
                    }
                }
                if (_live is null)
                    _character?.OnJudged(judgement);
                gameMovies.Counted(judgement, gauge);
                publishPlay();
                if (!judgement.StrongHitCompleted && judgement.Result is { } told)
                {
                    emit("note.judged", resultName(told), LumenHostValue.FromBoolean(judgement.HitObject.IsStrong),
                        LumenHostValue.FromString(judgement.HitObject.Kind is PlayableNoteKind.Ka or PlayableNoteKind.BigKa ? "ka" : "don"),
                        LumenHostValue.FromBoolean(!judgement.TimedOut));
                    if (score.Combo > 0 && score.Combo % 100 == 0)
                        emit("combo.milestone", LumenHostValue.FromNumber(score.Combo));
                }
            };
            // A reviewed play shows the baked state of its moment: the score, combo and gauge are set
            // from it after every move (a seek, or playing on: a Go-Go edge timed by the playhead
            // could otherwise score differently from the play itself).
            _restore = state =>
            {
                score.Restore(state?.Score ?? new TaikoScoreState(0, 0, 0, 0, -1, 0));
                gauge.Restore(state?.Gauge ?? 0);
                _character?.SetGauge(gauge.State);
                publishPlay();
            };
            // Static layers in the scene's traced depth order: behind the bar lines (2000) and notes (1002+),
            // or in front of them. Host-placed templates, Don (drawn by his presentation), the other
            // courses' gauges and the movies both players share are left out; so are skin movies
            // without a traced depth.
            bool drawn(string name) => name != "don3d" && name != "lane_syousetsu" && !name.StartsWith("onp_", StringComparison.Ordinal)
                && !otherGauge(name)
                && !(players == 2 && GameplaySceneComposition.SharedRoles.Contains(name));
            var background = layers.Where(pair => drawn(pair.Key) && GameplaySceneComposition.Depth(pair.Key) > 2000).ToArray();
            var foreground = layers.Where(pair => GameplaySceneComposition.Depth(pair.Key) <= 1000
                && (drawn(pair.Key) || pair.Key == flightKey)).ToArray();
            var flightsAt = Array.FindIndex(foreground, pair => pair.Key == flightKey);
            // Don is drawn right after his backdrop (reference frame order).
            // Waiwai: both Dons stand in front of the stage lights and projectors (user-confirmed: the
            // second lane's Don, drawn after them, looked right).
            // The backdrops (skies, dancers' floor, Go-Go splash…: depth 3002 and up) a background video covers;
            // Don-chan (3001) and the chibi runners (3000) stay over it.
            _backdrops = background.Where(static pair => GameplaySceneComposition.Depth(pair.Key) >= 3002)
                .Select(static pair => pair.Value.Player).ToHashSet();
            _characterSlot = stage is not null
                ? background.Count(pair => GameplaySceneComposition.Depth(pair.Key) >= 3000)
                : Math.Max(Array.FindIndex(background, static pair => pair.Key is "donbg" or "donbg_w_00"),
                    gameplaySkin.CharacterOverRolls ? Array.FindIndex(background, static pair => pair.Key == "renda") : -1) + 1;
            _presentation = new TaikoLumenPresentation(chart, _source,
                background.Select(pair => pair.Value),
                foreground.Where(pair => pair.Key != flightKey).Select(pair => pair.Value),
                new Dictionary<PlayableNoteKind, LumenSceneLayer>
                {
                    [PlayableNoteKind.Don] = layers["onp_don"],
                    [PlayableNoteKind.Ka] = layers["onp_katsu"],
                    [PlayableNoteKind.BigDon] = layers["onp_don_dai"],
                    [PlayableNoteKind.BigKa] = layers["onp_katsu_dai"],
                }, layers["lane_syousetsu"], layers["lane_hit"], layers["lane_hit_effect"].Player, layers["lane_obi"].Player,
                _flights.AddActive, _longNotes, flightsAt < 0 ? null : flightsAt,
                layers.TryGetValue("onp_tetunagidon_1p", out var handDonLayer)
                    ? new Dictionary<PlayableNoteKind, LumenSceneLayer>
                    {
                        [PlayableNoteKind.BigDon] = handDonLayer,
                        [PlayableNoteKind.BigKa] = layers["onp_tetunagikatsu_1p"],
                    }
                    : null,
                layers.TryGetValue("onp_synchro_daidon_1p", out var synchroBigDon)
                    ? new Dictionary<PlayableNoteKind, LumenSceneLayer>
                    {
                        [PlayableNoteKind.Don] = layers["onp_synchro_don_1p"],
                        [PlayableNoteKind.Ka] = layers["onp_synchro_katsu_1p"],
                        [PlayableNoteKind.BigDon] = synchroBigDon,
                        [PlayableNoteKind.BigKa] = layers["onp_synchro_daikatsu_1p"],
                    }
                    : null,
                layers.Layer("onp_rare_0_w_00"),
                // 太鼓の達人Wii's sparkling notes: the small synchro notes' glow.
                layers.TryGetValue("onp_synchro_don_1p", out var sparkleDon)
                    ? new Dictionary<PlayableNoteKind, LumenSceneLayer>
                    {
                        [PlayableNoteKind.Don] = sparkleDon,
                        [PlayableNoteKind.Ka] = layers["onp_synchro_katsu_1p"],
                    }
                    : null,
                layers.Layer("onp_kadon"),
                // One onp_moji player per text label (a traced clone per note, parked on its label). Nijiiro's notes carry
                // their own text: no onp_moji.
                !layers.TryGetValue("onp_moji", out var textLayer) ? null : NoteTextLabels.ToDictionary(label => label, label =>
                    {
                        var text = textLayer with { Player = content("onp_moji").CreatePlayer() };
                        if (!text.Player.TryGotoLabel("", label, play: false))
                            throw new InvalidDataException($"Note text movie is missing label '{label}'.");
                        return text;
                    }),
                // The yellow bar line of a 譜面分岐 check.
                chart.Branching is null || branchBar() is not { } bunki ? null : layers["lane_syousetsu"] with { Player = bunki },
                layers.Layer("fukidashi_level_1p")?.Player,
                // Each scene movie's role, the modcharts' universal markers (dancers, gauge, …).
                roles: layers.GroupBy(static pair => pair.Value.Player).ToDictionary(static group => group.Key, static group => group.First().Key),
                flies: _flights.Owns, artScale: gameplaySkin.LaneArtScale, targetClip: gameplaySkin.TargetClip(layers["lane_hit"].Player, content("lane_hit")),
                shortNotes: !layers.TryGetValue("onp_do", out var shortDo) ? null : new Dictionary<string, LumenSceneLayer>
                {
                    ["do"] = shortDo,
                    ["ko"] = layers["onp_ko"],
                    ["ka"] = layers["onp_ka"],
                });
            // The game's flight movies are flown from here (ours hear note.judged and roll.hit and fly themselves).
            _source.Judged += _flights.Trigger;
            _longNotes.Struck += _flights.Trigger;
            // Null: the skin draws its branch bars itself.
            LumenPlayer? branchBar()
            {
                var player = content("lane_syousetsu").CreatePlayer();
                return gameplaySkin.ShowBranchBar(player) ? player : null;
            }
            hitPoint = _presentation.HitPoint;
            // A modchart turns Don-chan's model (yaw, pitch, roll); 0 when it doesn't.
            _presentation.DonTurn = (yaw, pitch, roll) => _character?.Turn(yaw, pitch, roll);
            if (_live is not null)
                _source.Judged += judgement => _character?.OnJudged(judgement);
            _presentation.Shown += judgement => emit("note.shown", resultName(judgement.Result), LumenHostValue.FromBoolean(judgement.HitObject.IsStrong),
                LumenHostValue.FromString(judgement.HitObject.Kind is PlayableNoteKind.Ka or PlayableNoteKind.BigKa ? "ka" : "don"));
            _presentation.Doron = options.Doron;
            _presentation.NoteOffsetX = options.NotePosition;
            gameMovies.ShowOptions(options);
            gameMovies.Start(chart.Branching is not null, kusudama?.Players ?? 1, waiwai: stage is not null);
            hitRadius = _presentation.HitRadius;
            counted.LongNoteHit += progress =>
            {
                if (progress.IsPopped) emit("balloon.popped");
                else if (!progress.Note.IsBalloon && progress.LastAction is { } hand)
                    emit("roll.hit", LumenHostValue.FromString(hand is TaikoInputAction.LeftDon or TaikoInputAction.RightDon ? "don" : "ka"),
                        LumenHostValue.FromBoolean(progress.Note.Kind == PlayableLongNoteKind.BigRoll));
            };
            _presentation.DrumHit += action => emit("drum.hit",
                LumenHostValue.FromString(action is TaikoInputAction.LeftDon or TaikoInputAction.LeftKa ? "left" : "right"),
                LumenHostValue.FromString(action is TaikoInputAction.LeftDon or TaikoInputAction.RightDon ? "don" : "ka"),
                LumenHostValue.FromNumber(Drum));
            // No value on a chart without routes; none either while lanes are built again (a seek back): the route starts over.
            foreach (var movie in mine)
            {
                movie.Publish("play.branch", LumenHostValue.Undefined);
                movie.Publish("play.goGo", LumenHostValue.Undefined);
            }
            if (chart.Branching is not null) publish("play.branch", LumenHostValue.FromString("normal"));
            _presentation.BranchChanged += route => publish("play.branch", LumenHostValue.FromString(route.ToString().ToLowerInvariant()));
            _presentation.GoGoChanged += active =>
            {
                publish("play.goGo", LumenHostValue.FromBoolean(active));
                _character?.SetBalloonVisible(_longNotes.BalloonVisible);
                _character?.SetGoGo(active);
                Console.WriteLine($"Gameplay Go-Go (lane {lane}): {(active ? "start" : "end")} at {_source.CurrentTime.TotalSeconds:F3}s.");
            };
        }

        private static LumenHostValue resultName(TaikoHitResult? result) => LumenHostValue.FromString(result switch
        {
            TaikoHitResult.Great => "good",
            TaikoHitResult.Good => "ok",
            _ => "bad",
        });

        /// <summary>A balloon/kusudama result is still animating; the song should not end under it.</summary>
        public bool OverlayActive => !_stopped && _longNotes.BalloonVisible;

        public void Stop() => _stopped = true;

        public double AdvanceAnimations(TimeSpan chartTime, LumenInputSnapshot input)
        {
            if (_stopped) return 0;
            chartTime = shown(chartTime);
            var delta = _animationClock.Advance(chartTime);
            foreach (var layer in _fixedLayers) layer.Player.Advance(input);
            // The dance movies bring their first dancer in on their first frame; the game holds them until the
            // song starts (reported on Discord: the dancers were already in when the stage appeared).
            for (var i = 0; i < _animationClock.FramesToAdvance; i++)
                foreach (var layer in _beatLayers)
                    if (layer.Player != _dancers || chartTime >= TimeSpan.Zero)
                        layer.Player.Advance(input);
            // Note faces by combo, at the beat's phase: the game's by their adapter, ours by themselves.
            var beat = _animationClock.Position(chartTime) * 89 / 3600;
            _publish("play.beat", LumenHostValue.FromNumber(beat));
            // Each whole beat once, going forward; a review played back counts again from where it lands.
            var whole = (long)Math.Floor(beat);
            if (whole != _wholeBeat)
            {
                if (whole > _wholeBeat && _wholeBeat != long.MinValue) _emit("beat.passed", [LumenHostValue.FromNumber(whole)]);
                _wholeBeat = whole;
            }
            _gameMovies.NoteFaces(_noteFaces, beat);
            _longNotes.ShowFaces(_gameMovies.LongNoteFace);
            _flights.Advance();
            _longNotes.AdvanceAnimations(note => _gameMovies.LongNoteSteps(note, beat));
            _character?.SetBalloonVisible(_longNotes.BalloonVisible);
            // Balloon one-shots follow their authored real-time overlay. Otherwise Don plays BPM / 120 frames a tick
            // (traced: don_combo's 45 frames take 29 ticks at 185 BPM), not the Lumen movies' BPM / 89: he ran
            // 120 / 89 too fast (reported on Discord).
            return _longNotes.BalloonVisible ? 1 : delta * 89 / 120;
        }

        public void ReportDiagnostics()
        {
            foreach (var player in _longNotes.Players)
                foreach (var diagnostic in player.Diagnostics)
                    Console.Error.WriteLine($"Long-note presentation: {diagnostic.Code}: {diagnostic.Message}");
        }

        // Diagnostic: WADDAMBURO_DRUM_TRACE=1 prints each drum hit with the time since the pad's last one
        // (a drum that sends double hits shows pairs a few milliseconds apart) and the ones the debounce drops.
        private static readonly bool TraceDrum = DiagnosticSwitches.DrumTrace;
        private readonly TimeSpan[] _lastPadPress = new TimeSpan[4];
        private readonly DrumDebounce _debounce = new();

        public void ResetCharacter() => _character?.ResetPose();

        public void CloseLongNotes() => _longNotes.Abandon();

        /// <summary>
        /// A reviewed play at <paramref name="time"/>: played on to it (<paramref name="play"/>, the judgements
        /// passed show as they did) or jumped there; either way its baked state is shown.
        /// </summary>
        public void Review(TimeSpan time, bool play)
        {
            if (_review is not { } review) return;
            if (play) review.Play(time);
            else review.Jump(time);
            _restore(review.Timeline.StateAt(time));
            _presentation.Update(time);
            _character?.SetBalloonVisible(_longNotes.BalloonVisible);
            // The end banner, as in play (seeking back rebuilds the lanes, which takes it down).
            // ponytail: a pass over the bake each frame; keep a cursor if long charts show it.
            _setMissed(review.Timeline.Events.Any(e => e.Time <= time && e.Judgement?.Result == TaikoHitResult.Miss));
            _onChartTime(time);
        }

        public void AdvanceGhost(RemoteLaneFeed ghost, TimeSpan time)
        {
            if (_stopped) return;
            ghost.Apply(_session, time, (action, at) =>
            {
                _presentation.Hit(action);
                Replay.Add(action, at);
            });
            _presentation.Update(time);
            _onChartTime(time);
            _character?.SetBalloonVisible(_longNotes.BalloonVisible);
        }

        public void FollowBranch(Lane leader) => _session.FollowBranch = leader._session.BranchAt;

        private readonly bool _helpingHand;

        public void Advance(SdlKeyboardSnapshot keyboard, TimeSpan chartTime, TimeSpan debounce = default, double clockSpeed = 1)
        {
            if (_stopped) return;
            if (_live is not null)
            {
                _live.Advance(chartTime, _presentation.Hit, Replay.Add);
                _presentation.Update(chartTime);
                // Their banner shows once their play has caught up, or after a short wait (a partner who dropped out).
                var late = chartTime - PartnerGrace;
                _onChartTime(_session.CurrentTime > late ? _session.CurrentTime : late);
                _character?.SetBalloonVisible(_longNotes.BalloonVisible);
                return;
            }
            foreach (var press in keyboard.Presses)
            {
                // The player's own drum only: D/F/J/K on the left, Z/X/C/V on the right (ka, don, don, ka); a helping
                // hand's too.
                TaikoInputAction? action = (_helpingHand && press.Key is SdlKeyboardKey.Z or SdlKeyboardKey.X or SdlKeyboardKey.C or SdlKeyboardKey.V ? 1
                    : _helpingHand ? 0 : _side, press.Key) switch
                {
                    (0, SdlKeyboardKey.F) or (1, SdlKeyboardKey.X) => TaikoInputAction.LeftDon,
                    (0, SdlKeyboardKey.J) or (1, SdlKeyboardKey.C) => TaikoInputAction.RightDon,
                    (0, SdlKeyboardKey.D) or (1, SdlKeyboardKey.Z) => TaikoInputAction.LeftKa,
                    (0, SdlKeyboardKey.K) or (1, SdlKeyboardKey.V) => TaikoInputAction.RightKa,
                    _ => null,
                };
                if (action is not { } hit)
                    continue;
                var accepted = _debounce.Accept(hit, press.Timestamp, debounce);
                if (TraceDrum)
                {
                    Console.WriteLine($"[drum] P{_side + 1} {hit} +{(press.Timestamp - _lastPadPress[(int)hit]).TotalMilliseconds:F1} ms"
                        + (accepted ? "" : " dropped"));
                    _lastPadPress[(int)hit] = press.Timestamp;
                }
                if (!accepted)
                    continue;
                var eventTime = chartTime - (keyboard.Timestamp - press.Timestamp) * clockSpeed;
                eventTime = eventTime < _session.CurrentTime ? _session.CurrentTime : eventTime;
                eventTime = eventTime > chartTime ? chartTime : eventTime;
                _presentation.Hit(hit);
                _playHitSound?.Invoke(_soundLane, hit);
                Replay.Add(hit, eventTime);
                _relay?.Record(hit, eventTime);
                // ponytail: live play only; a replay's second hand still shows its press flash.
                if (_session.SubmitInput(hit, eventTime) == TaikoInputResult.SecondHand)
                    _emit("note.secondHand", []);
            }
            _session.AdvanceTo(chartTime);
            _relay?.SetClock(chartTime);
            _presentation.Update(chartTime);
            _onChartTime(chartTime);
            _character?.SetBalloonVisible(_longNotes.BalloonVisible);
        }

        public void ReplaceEffects(ChartEffects effects) => _presentation.ReplaceEffects(effects);

        public IReadOnlyList<StageEffectElement> EffectElements(TimeSpan time) =>
            _presentation.EffectElements(shown(time), _character?.Layer, _characterSlot);

        public (LumenMatrix Matrix, float Red, float Green, float Blue)? Camera => _presentation.Camera;

        public void RemoveNote(int index) => _presentation.RemoveNote(index);

        private GameplayVisual _hiddenVisuals; // a pop-up may share its movie with the score (Nijiiro's): then it is not made at all

        public void FlashTarget() => _gameMovies.FlashTarget();

        /// <summary>The layout editor's "Show hidden": the 100-combo announcement again whenever it is gone.</summary>
        public void PreviewHidden(bool show)
        {
            _previewRoll = show;
            publishRoll();
            if (!show) return;
            if (_presentation.GainHidden) _emit("score.added", [LumenHostValue.FromNumber(100)]);
            if (_presentation.ComboHidden) _emit("combo.milestone", [LumenHostValue.FromNumber(100)]);
        }

        private void publishRoll()
        {
            var active = _longNotes.Active;
            _publish("play.roll", active is { Balloon: false } roll && (!_previewRoll || roll.Count > 0)
                ? LumenHostValue.FromNumber(roll.Count)
                : _previewRoll ? LumenHostValue.FromNumber(42) : LumenHostValue.Undefined);
        }

        public (List<LumenSceneLayer> Back, List<LumenSceneLayer> Front) CreateLayers(TimeSpan time, GameplayVisual hidden)
        {
            _hiddenVisuals = hidden;
            _gameMovies.SetHiddenVisuals(hidden);
            return _presentation.CreateLayers(shown(time),
                (hidden & GameplayVisual.Character) == 0 ? _character?.Layer : null, _characterSlot,
                showBars: (hidden & GameplayVisual.Bars) == 0, showText: (hidden & GameplayVisual.NoteText) == 0,
                showFlights: (hidden & GameplayVisual.Flights) == 0);
        }

        /// <summary>The beat clock's interpolation for this lane's beat-driven movies, else null.</summary>
        public float? BeatInterpolation(LumenPlayer player)
        {
            foreach (var layer in _beatLayers)
                if (layer.Player == player)
                    return _animationClock.Interpolation;
            return null;
        }

        public LumenRenderSnapshot Tint(LumenRenderSnapshot snapshot, bool hideCharacter, float opacity) =>
            _character?.Tint(snapshot, hideCharacter, opacity) ?? snapshot;
    }
}

/// <summary>
/// A judged hit, early or late (<paramref name="Great"/>: within the Great window), at a lane's hit
/// target (X, Y and Radius on the 1280x720 stage); <paramref name="At"/> is a Stopwatch timestamp.
/// <paramref name="Placement"/> is the playfield's placement at the hit (modchart, layout): the glow is drawn through it.
/// </summary>
internal sealed record TimingMark(bool Early, bool Great, float X, float Y, float Radius, long At,
    Waddamburo.Lumen.Runtime.LumenMatrix Placement);

/// <summary>A frame's background video: its width over height, where it goes, and how much it is darkened (0-1).</summary>
internal readonly record struct GameplayVideoLayer(float Aspect, bool UnderLane, float Dim, bool Additive = false,
    (float X, float Y, float Width, float Height)? Area = null, bool HidesDancers = false, float LumaKey = 0,
    bool Shown = true, float Fade = 1, bool Bottom = false, float LaneOpacity = 1, bool Squeezed = false, VideoScaling Scaling = VideoScaling.Cover,
    float UiOpacity = 1)
{
    public bool CoversStage => !UnderLane && Area is null && !HidesDancers && !Additive;
}

