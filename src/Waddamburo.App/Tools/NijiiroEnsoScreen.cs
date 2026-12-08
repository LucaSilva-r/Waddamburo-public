using System.Diagnostics;
using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Stock;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;
using Waddamburo.Skins.Nijiiro.Screens;

namespace Waddamburo.App.Tools;

/// <summary>
/// Playable 1080p Nijiiro Enso gameplay screen driven by Waddamburo's <see cref="TaikoJudgementSession"/>,
/// <see cref="TaikoScore"/>, <see cref="TaikoSoulGauge"/>, <see cref="NoteGeometry"/>, decrypted fumen charts
/// and <c>datatable/enso_post</c> positions from <see cref="NijiiroCatalogProvider"/>, and Nijiiro's real
/// <c>000_default/enso_normal/enso/*</c> Lumen movies.
/// </summary>
internal sealed class NijiiroEnsoScreen : INijiiroScreen, IDisposable
{
    private const float StageScale = 1.5f; // 1280x720 NoteGeometry -> 1920x1080 Nijiiro stage
    private const float HitX720 = 408f;    // Matches Nijiiro's 1P target center (~612 px on 1920x1080)
    private const float HitY720 = 256f;    // Matches Nijiiro's 1P lane center (276 + 108 = 384 px on 1920x1080)
    private static readonly TimeSpan LeadIn = TimeSpan.FromSeconds(2.0);
    private static readonly TimeSpan EndGrace = TimeSpan.FromSeconds(2.5);
    private const int NotePoolSize = 96;
    private const int BarPoolSize = 24;
    private const int HitEffectDurationTicks = 24;

    private readonly NijiiroSongSelection _selection;
    private readonly NijiiroAudioPlayer _audio;
    private readonly PlayableChart _chart;
    private readonly TaikoJudgementSession _judgement;
    private readonly TaikoScore _score;
    private readonly TaikoSoulGauge _gauge;
    private readonly NoteGeometry _geometry;
    private readonly LumenPlayer _laneHit;
    private readonly LumenPlayer _hitEffect;
    private readonly LumenPlayer _gaugePlayer;
    private readonly string _gaugeMainClip;
    private readonly LumenPlayer? _taiko;
    private readonly LumenPlayer? _scorePlayer;
    private readonly LumenPlayer? _comboPlayer;
    private readonly LumenSceneLayer[] _barPool;
    private readonly int[] _barLayerIndices;
    private readonly LumenSceneLayer[] _notePool;
    private readonly int[] _noteLayerIndices;
    private readonly string[] _noteLabels;

    private readonly AudioStreamTransport? _transport;
    private readonly Stopwatch _fallbackClock = Stopwatch.StartNew();
    private readonly TimeSpan _songEnd;

    private int _greatCount;
    private int _goodCount;
    private int _missCount;
    private int _combo;
    private int _maxCombo;
    private int _rollHits;
    private int _lastShownScore = -1;
    private int _lastShownCombo = -1;
    private int _lastShownGauge = -1;
    private int _hitEffectTicks;
    private bool _disposed;

    public NijiiroEnsoScreen(
        NijiiroSongSelection selection,
        NijiiroCatalogProvider catalog,
        NijiiroCatalogData catalogData,
        NijiiroMovieSource source,
        NijiiroMovieBuilder builder,
        NijiiroAudioPlayer audio)
    {
        _selection = selection;
        _audio = audio;
        var course = (TaikoCourse)Math.Clamp(selection.CourseIndex, 0, 4);
        var courseLetter = "enhmx"[(int)course];
        var songKey = new SongKey(SongSourceKind.Nijiiro, selection.SongId);
        var chartKey = new ChartKey(songKey, course.ToString().ToLowerInvariant());
        var assetKey = new CatalogAssetKey(catalog.Id, $"chart:{selection.SongId}:{courseLetter}");

        _chart = catalog.LoadChartAsync(chartKey, assetKey).AsTask().GetAwaiter().GetResult();
        var windows = TaikoJudgementWindows.ForCourse(course);
        _judgement = new TaikoJudgementSession(_chart, windows);
        _score = new TaikoScore(_chart, windows.Good);
        _gauge = new TaikoSoulGauge(course, _chart);
        _geometry = new NoteGeometry(_chart, HitX720, HitY720, new ChartModValues([]));

        var lastNote = _chart.HitObjects.Length > 0 ? _chart.HitObjects[^1].StartTime : TimeSpan.FromSeconds(10);
        var lastLong = _chart.LongNotes.Length > 0 ? _chart.LongNotes[^1].EndTime : TimeSpan.Zero;
        _songEnd = (lastNote > lastLong ? lastNote : lastLong) + EndGrace;

        // Read real 1P solo Enso layout from datatable/enso_post.bin (target = 0).
        Dictionary<int, NijiiroEnsoPartLayout> layout;
        try { layout = catalog.ReadEnsoPositions(target: 0); }
        catch { layout = []; }

        LumenMatrix partTransform(int part, float fallbackX, float fallbackY) =>
            layout.TryGetValue(part, out var p)
                ? new LumenMatrix(1f, 0f, 0f, 1f, p.X, p.Y)
                : new LumenMatrix(1f, 0f, 0f, 1f, fallbackX, fallbackY);

        var layers = new List<LumenSceneLayer>();

        // 1. Background layers (bottom festival stalls + stage dais + top Don-chan bg)
        layers.Add(builder.CreateLayer("000_default/enso_normal/enso/background/bg_nomal_a_01", partTransform(3, 0f, 540f)));
        if (source.Exists("000_default/enso_normal/enso/background/bg_dai_a_01"))
            layers.Add(builder.CreateLayer("000_default/enso_normal/enso/background/bg_dai_a_01", partTransform(2, 0f, 540f)));
        var donBg = builder.CreateLayer("000_default/enso_normal/enso/donbg/donbg_a_01_1p", partTransform(1, 0f, 0f));
        donBg.Player.TryGotoLabel("", "normal", play: true);
        layers.Add(donBg);

        // 2. Soul gauge & lane track
        var gaugeLayer = builder.CreateLayer("000_default/enso_normal/enso/tamashiigage/tamashii_gage", partTransform(9, 0f, 0f));
        _gaugePlayer = gaugeLayer.Player;
        var (gaugeRootLabel, gaugeMainClip) = course switch
        {
            TaikoCourse.Easy => ("easy_1p", "main_easy_1p"),
            TaikoCourse.Normal => ("normal_1p", "main_normal_1p"),
            _ => ("hard_1p", "main_hard_1p"),
        };
        _gaugeMainClip = gaugeMainClip;
        _gaugePlayer.Advance(LumenInputSnapshot.Empty);
        _gaugePlayer.TryGotoLabel("", gaugeRootLabel, play: false);
        _gaugePlayer.Advance(LumenInputSnapshot.Empty);
        layers.Add(gaugeLayer);

        var lane = builder.CreateLayer("000_default/enso_normal/enso/lane/lane", partTransform(10, 0f, 276f));
        lane.Player.TryGotoLabel("", "solo", play: false);
        layers.Add(lane);

        var laneHitLayer = builder.CreateLayer("000_default/enso_normal/enso/lane/lane_hit", partTransform(18, 0f, 276f));
        _laneHit = laneHitLayer.Player;
        _laneHit.Advance(LumenInputSnapshot.Empty);
        _laneHit.TryGotoLabel("hit_effect", "hit_no", play: false);
        layers.Add(laneHitLayer);

        // 3. Measure bar lines (below notes)
        _barPool = new LumenSceneLayer[BarPoolSize];
        _barLayerIndices = new int[BarPoolSize];
        for (var i = 0; i < BarPoolSize; i++)
        {
            var barLayer = builder.CreateLayer("000_default/enso_normal/enso/onpu/onp_all");
            barLayer.Player.Advance(LumenInputSnapshot.Empty);
            barLayer.Player.SetInstanceHidden("onp_base", true);
            barLayer.Player.TryGotoLabel("bar_base", "bar", play: false);
            barLayer.Player.Hidden = true;
            _barPool[i] = barLayer;
            _barLayerIndices[i] = layers.Count;
            layers.Add(barLayer);
        }

        // 4. Note pool (hit objects + long notes)
        _notePool = new LumenSceneLayer[NotePoolSize];
        _noteLayerIndices = new int[NotePoolSize];
        _noteLabels = new string[NotePoolSize];
        for (var i = 0; i < NotePoolSize; i++)
        {
            var noteLayer = builder.CreateLayer("000_default/enso_normal/enso/onpu/onp_all");
            noteLayer.Player.Advance(LumenInputSnapshot.Empty);
            noteLayer.Player.SetInstanceHidden("bar_base", true);
            noteLayer.Player.Hidden = true;
            _notePool[i] = noteLayer;
            _noteLayerIndices[i] = layers.Count;
            _noteLabels[i] = "";
            layers.Add(noteLayer);
        }

        // 5. Left HUD (over notes that pass the target), hit effect on top, then taiko/course/score/combo/nameplate/song_info
        var laneLeft = builder.CreateLayer("000_default/enso_normal/enso/lane/lane_left", partTransform(11, 0f, 276f));
        laneLeft.Player.TryGotoLabel("", "solo", play: false);
        layers.Add(laneLeft);

        var hitEffectLayer = builder.CreateLayer("000_default/enso_normal/enso/lane/hit_effect", partTransform(19, 0f, 276f));
        _hitEffect = hitEffectLayer.Player;
        _hitEffect.Hidden = true;
        layers.Add(hitEffectLayer);

        if (source.Exists("000_default/enso_normal/enso/information/taiko"))
        {
            var taikoLayer = builder.CreateLayer("000_default/enso_normal/enso/information/taiko", partTransform(14, 0f, 276f));
            _taiko = taikoLayer.Player;
            layers.Add(taikoLayer);
        }

        if (source.Exists("000_default/enso_normal/enso/information/course"))
        {
            var courseLayer = builder.CreateLayer("000_default/enso_normal/enso/information/course", partTransform(20, 0f, 276f));
            courseLayer.Player.Advance(LumenInputSnapshot.Empty);
            var courseLabel = course switch
            {
                TaikoCourse.Easy => "easy",
                TaikoCourse.Normal => "normal",
                TaikoCourse.Hard => "hard",
                TaikoCourse.Oni => "mania",
                TaikoCourse.Ura => "ura",
                _ => "normal",
            };
            courseLayer.Player.TryGotoLabel("course", courseLabel, play: false);
            courseLayer.Player.TryGotoLabel("", courseLabel, play: false);
            layers.Add(courseLayer);
        }

        if (source.Exists("000_default/enso_normal/enso/information/score"))
        {
            var scoreLayer = builder.CreateLayer("000_default/enso_normal/enso/information/score", partTransform(23, 0f, 276f));
            _scorePlayer = scoreLayer.Player;
            _scorePlayer.Advance(LumenInputSnapshot.Empty);
            _scorePlayer.TryGotoLabel("", "solo", play: false);
            _scorePlayer.Advance(LumenInputSnapshot.Empty);
            layers.Add(scoreLayer);
        }

        if (source.Exists("000_default/enso_normal/enso/information/combo_number"))
        {
            var comboLayer = builder.CreateLayer("000_default/enso_normal/enso/information/combo_number", partTransform(22, 0f, 276f));
            _comboPlayer = comboLayer.Player;
            _comboPlayer.Advance(LumenInputSnapshot.Empty);
            layers.Add(comboLayer);
        }

        if (source.Exists("000_default/common/name_plate"))
        {
            var namePlate = builder.CreateLayer("000_default/common/name_plate", partTransform(17, 160f, 485f));
            namePlate.Player.Advance(LumenInputSnapshot.Empty);
            namePlate.Player.TryGotoLabel("main", "1p_coin", play: false);
            namePlate.Player.TryGotoLabel("", "1p_coin", play: false);
            namePlate.Player.Advance(LumenInputSnapshot.Empty);
            namePlate.Player.SetInstanceText("main/text_name", "どんちゃん");
            namePlate.Player.SetInstanceText("text_name", "どんちゃん");
            layers.Add(namePlate);
        }

        if (source.Exists("000_default/enso_normal/enso/information/song_info"))
        {
            var songInfoLayer = builder.CreateLayer("000_default/enso_normal/enso/information/song_info", partTransform(16, 0f, 0f));
            songInfoLayer.Player.Advance(LumenInputSnapshot.Empty);
            var title = catalogData.Wordlist.TryGetValue($"song_{selection.SongId}", out var t) ? t : selection.SongId;
            songInfoLayer.Player.SetInstanceText("text_song_title_mc/song_name", title);
            songInfoLayer.Player.SetInstanceText("text_song_title_center_mc/song_name_center", title);
            songInfoLayer.Player.SetInstanceText("song_name", title);
            songInfoLayer.Player.SetInstanceText("song_name_center", title);
            layers.Add(songInfoLayer);
        }

        Scene = new LumenScenePlayer(NijiiroMovieSource.StageWidth, NijiiroMovieSource.StageHeight, layers);

        _judgement.Judged += onJudged;
        _judgement.LongNoteHit += onLongNoteHit;
        syncScoreDisplay();
        syncComboDisplay();
        syncGaugeDisplay();

        var audioPath = Path.Combine(source.DataRoot, "sound", $"song_{selection.SongId}.nus3bank");
        if (audio.Engine is { } engine && File.Exists(audioPath))
        {
            try
            {
                var stream = File.OpenRead(audioPath);
                BufferedAudioSource buffered;
                try
                {
                    buffered = new BufferedAudioSource(stream, engine.Mixer.Format);
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
                var scheduled = new ScheduledAudioSource(buffered, LeadIn, EndGrace);
                _transport = engine.PlayTransport(scheduled, AudioBus.Bgm);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Enso] Audio stream failed for '{selection.SongId}': {ex.Message}");
            }
        }

        Console.WriteLine($"[Enso] Started '{selection.SongId}' ({course}, {_chart.NoteCount} notes, {_chart.LongNotes.Length} rolls/balloons, layout={layout.Count} parts). Controls: D/K = Ka, F/J = Don, F4 = Result, Esc = back");
    }

    public NijiiroScreenId Id => NijiiroScreenId.Enso;

    public LumenScenePlayer Scene { get; }

    public NijiiroScreenId? PendingTransition { get; private set; }

    public NijiiroEnsoResult BuildResult() => new(
        _selection.SongId,
        _selection.CourseIndex,
        (int)_score.Value,
        _greatCount,
        _goodCount,
        _missCount,
        _maxCombo,
        _rollHits,
        _gauge.FilledSegments,
        _gauge.State != TaikoGaugeState.BelowClear);

    public void HandleInput(NijiiroInputAction action)
    {
        if (action == NijiiroInputAction.Cancel)
            PendingTransition = NijiiroScreenId.SongSelect;
    }

    public void HandleDrumInput(TaikoInputAction action)
    {
        var isDon = action is TaikoInputAction.LeftDon or TaikoInputAction.RightDon;
        _audio.PlaySound("se_common_v12a", isDon ? "don_c" : "katsu_c", -1);
        var taikoClip = action switch
        {
            TaikoInputAction.LeftDon => "left_don",
            TaikoInputAction.RightDon => "right_don",
            TaikoInputAction.LeftKa => "left_katsu",
            TaikoInputAction.RightKa => "right_katsu",
            _ => "left_don",
        };
        _taiko?.TryGotoLabel(taikoClip, "on", play: true);
        _laneHit.TryGotoLabel("effect", isDon ? "don_hit" : "katsu_hit", play: true);
        _laneHit.TryGotoLabel("", isDon ? "don_s" : "katsu_s", play: true);
        _judgement.SubmitInput(action, currentSongTime());
    }

    public void Advance(LumenInputSnapshot input)
    {
        var songTime = currentSongTime();
        _judgement.AdvanceTo(songTime);
        updateBarPool(songTime);
        updateNotePool(songTime);

        if (_hitEffectTicks > 0)
        {
            _hitEffectTicks--;
            if (_hitEffectTicks == 0)
            {
                _hitEffect.Hidden = true;
                _laneHit.TryGotoLabel("hit_effect", "hit_no", play: false);
            }
        }

        Scene.Advance(input);

        if (songTime >= _songEnd)
        {
            Console.WriteLine($"[Enso] Finished: Score={_score.Value} Great={_greatCount} Good={_goodCount} Miss={_missCount} MaxCombo={_maxCombo} Gauge={_gauge.FilledSegments}/50");
            PendingTransition = NijiiroScreenId.Result;
        }
    }

    private TimeSpan currentSongTime()
    {
        if (_transport is not null && _audio.Engine is { } engine)
            return engine.GetPosition(_transport) - LeadIn;
        return _fallbackClock.Elapsed - LeadIn;
    }

    private void onJudged(TaikoNoteJudgement judgement)
    {
        var songTime = currentSongTime();
        _score.Apply(judgement, songTime);
        _gauge.Apply(judgement);

        var isBig = judgement.HitObject.Kind is PlayableNoteKind.BigDon or PlayableNoteKind.BigKa;
        switch (judgement.Result)
        {
            case TaikoHitResult.Great:
                _greatCount++;
                _combo++;
                _maxCombo = Math.Max(_maxCombo, _combo);
                triggerHitEffect(isBig ? "hit_dai_ryo" : "hit_ryo", isBig ? "hit_ryo_big" : "hit_ryo");
                break;
            case TaikoHitResult.Good:
                _goodCount++;
                _combo++;
                _maxCombo = Math.Max(_maxCombo, _combo);
                triggerHitEffect(isBig ? "hit_dai_ka" : "hit_ka", isBig ? "hit_ka_big" : "hit_ka");
                break;
            case TaikoHitResult.Miss:
                _missCount++;
                _combo = 0;
                triggerHitEffect("hit_huka", "hit_huka");
                break;
        }

        syncScoreDisplay();
        syncComboDisplay();
        syncGaugeDisplay();
    }

    private void onLongNoteHit(TaikoLongNoteProgress progress)
    {
        _rollHits++;
        _score.Apply(progress, currentSongTime());
        syncScoreDisplay();
    }

    private void triggerHitEffect(string laneLabel, string effectLabel)
    {
        _hitEffectTicks = HitEffectDurationTicks;
        _laneHit.TryGotoLabel("hit_effect", laneLabel, play: true);
        _hitEffect.Hidden = false;
        _hitEffect.TryGotoLabel("origin", effectLabel, play: true);
        _hitEffect.TryGotoLabel("base", effectLabel, play: true);
        _hitEffect.TryGotoLabel("", effectLabel, play: true);
    }

    private void syncScoreDisplay()
    {
        if (_scorePlayer is null || _score.Value == _lastShownScore)
            return;
        _lastShownScore = (int)_score.Value;
        var val = Math.Max(0, _lastShownScore);
        for (var d = 1; d <= 7; d++)
        {
            var digit = val % 10;
            var label = (d > 1 && val == 0) ? "none" : $"number_{digit}";
            val /= 10;
            var name = $"digit{d}";
            if (!_scorePlayer.TryGotoLabel($"score/base/{name}", label, play: false)
                && !_scorePlayer.TryGotoLabel($"base/{name}", label, play: false)
                && !_scorePlayer.TryGotoLabel($"score/{name}", label, play: false))
                _scorePlayer.TryGotoLabel(name, label, play: false);
        }
    }

    private void syncComboDisplay()
    {
        if (_comboPlayer is null || _combo == _lastShownCombo)
            return;
        _lastShownCombo = _combo;
        if (_combo < 10)
        {
            _comboPlayer.TryGotoLabel("combo_num", "blind", play: false);
            _comboPlayer.TryGotoLabel("", "blind", play: false);
            return;
        }
        var levelLabel = _combo >= 100 ? "level3" : _combo >= 50 ? "level2" : "level1";
        _comboPlayer.TryGotoLabel("combo_num", levelLabel, play: false);
        _comboPlayer.TryGotoLabel("", levelLabel, play: false);
        var val = _combo;
        for (var d = 0; d < 4; d++)
        {
            var digit = val % 10;
            var label = (d > 0 && val == 0) ? "number_none" : $"number_{digit}";
            val /= 10;
            var name = $"digit_{d}";
            if (!_comboPlayer.TryGotoLabel($"combo_num/{name}", label, play: false))
                _comboPlayer.TryGotoLabel(name, label, play: false);
        }
    }

    private void syncGaugeDisplay()
    {
        var seg = Math.Clamp(_gauge.FilledSegments, 0, 50);
        if (seg == _lastShownGauge)
            return;
        _lastShownGauge = seg;
        var label = $"gage_{seg}";
        if (!_gaugePlayer.TryGotoLabel(_gaugeMainClip, label, play: false))
            _gaugePlayer.TryGotoLabel("", label, play: false);
    }

    private void updateBarPool(TimeSpan songTime)
    {
        var used = 0;
        var branch = _judgement.Branch;
        foreach (var bar in _chart.BarLines)
        {
            if (used >= BarPoolSize)
                break;
            if (!bar.IsVisible)
                continue;
            var placement = _geometry.Place(bar.Time, songTime, branch, barLine: true);
            if (placement is null)
            {
                if (bar.Time > songTime + TimeSpan.FromSeconds(5))
                    break;
                continue;
            }
            var layer = _barPool[used];
            layer.Player.Hidden = false;
            var updated = layer with
            {
                Transform = new LumenMatrix(1f, 0f, 0f, 1f,
                    placement.Value.Transform.X * StageScale,
                    placement.Value.Transform.Y * StageScale),
            };
            _barPool[used] = updated;
            Scene.ReplaceLayer(_barLayerIndices[used], updated);
            used++;
        }
        for (var i = used; i < BarPoolSize; i++)
            _barPool[i].Player.Hidden = true;
    }

    private void updateNotePool(TimeSpan songTime)
    {
        var used = 0;
        var branch = _judgement.Branch;

        // Place visible long notes (rolls / balloons)
        for (var i = 0; i < _chart.LongNotes.Length && used < NotePoolSize; i++)
        {
            var ln = _chart.LongNotes[i];
            if (ln.Branch is { } lb && lb != branch)
                continue;
            if (ln.EndTime < songTime - TimeSpan.FromMilliseconds(200))
                continue;
            if (ln.StartTime > songTime + TimeSpan.FromSeconds(5))
                break;
            var placement = _geometry.Place(ln.StartTime, songTime, branch, hitNote: true);
            if (placement is null)
                continue;
            var label = ln.Kind switch
            {
                PlayableLongNoteKind.BigRoll => "dairenda",
                PlayableLongNoteKind.Balloon => "fusen",
                PlayableLongNoteKind.Kusudama => "kusudama",
                _ => "renda",
            };
            placePoolItem(used++, label, placement.Value.Transform.X * StageScale, placement.Value.Transform.Y * StageScale);
        }

        // Place visible hit objects (from earliest unjudged onward).
        var startIdx = Math.Max(0, _judgement.NextNoteIndex - 4);
        for (var i = startIdx; i < _chart.HitObjects.Length && used < NotePoolSize; i++)
        {
            if (_judgement.IsJudged(i))
                continue;
            var note = _chart.HitObjects[i];
            if (note.Branch is { } b && b != branch)
                continue;
            var placement = _geometry.Place(note.StartTime, songTime, branch, hitNote: true);
            if (placement is null)
            {
                if (note.StartTime > songTime + TimeSpan.FromSeconds(5))
                    break;
                continue;
            }
            var label = note.Kind switch
            {
                PlayableNoteKind.Don => "don",
                PlayableNoteKind.Ka => "katsu",
                PlayableNoteKind.BigDon => "daidon",
                PlayableNoteKind.BigKa => "daikatsu",
                _ => "don",
            };
            placePoolItem(used++, label, placement.Value.Transform.X * StageScale, placement.Value.Transform.Y * StageScale);
        }

        for (var i = used; i < NotePoolSize; i++)
            _notePool[i].Player.Hidden = true;
    }

    private void placePoolItem(int slot, string label, float x, float y)
    {
        var layer = _notePool[slot];
        layer.Player.Hidden = false;
        var updated = layer with { Transform = new LumenMatrix(1f, 0f, 0f, 1f, x, y) };
        _notePool[slot] = updated;
        Scene.ReplaceLayer(_noteLayerIndices[slot], updated);
        if (_noteLabels[slot] != label)
        {
            _noteLabels[slot] = label;
            layer.Player.TryGotoLabel("onp_base", label, play: false);
            layer.Player.TryGotoLabel("", label, play: false);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _judgement.Judged -= onJudged;
        _judgement.LongNoteHit -= onLongNoteHit;
        if (_transport is { Handle: var h } && _audio.Engine is { } engine)
            engine.Mixer.Stop(h, TimeSpan.FromMilliseconds(50));
    }
}
