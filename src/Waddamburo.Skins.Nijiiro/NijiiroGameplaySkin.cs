using Waddamburo.Catalog;
using Waddamburo.Formats.Lmb;
using Waddamburo.Game;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's enso movies under the engine's lanes. The game drives them from its executable (no scripts, no callbacks):
/// this adapter jumps their labels from what the lane tells it. Its scene plays the engine's roles (the Green names,
/// see <see cref="NijiiroGameplayScene"/>): one movie, onp_all, plays every note role on its own player.
/// </summary>
public sealed class NijiiroGameplaySkin : IGameplaySkin
{
    public LumenSceneLayer? KadonCopy(LumenSceneLayer layer, LumenMovieContent content) => null;

    public INoteFlights Flights(IEnumerable<LumenSceneLayer> layers, IEnumerable<LumenSceneLayer>? kadonLayers, LumenSceneLayer sceneOwn) =>
        new NijiiroFlights([.. layers]);

    public ILaneMovies LaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments,
        LumenSceneLayer? kusudama) => new NijiiroLaneMovies(layers, gaugeRole, gaugeSegments);

    // ponytail: no Don-chan (don_enso is a 2D stand-in for the game's 3D model).
    public ILaneCharacter? Character(LumenSceneLayer layer, int lane, bool stage, (LumenPlayer Balloon, LumenPlayer? Kusudama) overlays) => null;

    public void Waiwai(WaiwaiVoltage voltage, IReadOnlyDictionary<string, LumenPlayer> movies)
    {
    }

    public ILumenHostBinding? LongNoteHost() => null;

    /// <summary>
    /// A Nijiiro movie decoded: lane_hit's judge ring gets the name the lane finds the target by ("target", as Green's
    /// lane_hit has it). It is the unnamed clip between "gogo" and "hit_effect".
    /// </summary>
    public static void Decoded(string archive, LumenMovieContent content)
    {
        if (!archive.EndsWith("/lane_hit.nulm", StringComparison.OrdinalIgnoreCase))
            return;
        var definition = content.Definition;
        string name(uint index) => index < definition.Strings.Length ? definition.Strings[(int)index].Value : "";
        var strings = definition.Strings.ToList();
        var target = (uint)strings.Count;
        var sprites = definition.Sprites.Select(sprite =>
        {
            var places = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).ToArray();
            if (!places.Any(place => name(place.NameStringIndex) == "gogo") || !places.Any(place => name(place.NameStringIndex) == "hit_effect"))
                return sprite;
            var gogo = places.First(place => name(place.NameStringIndex) == "gogo").Depth;
            return sprite with
            {
                Timeline = [.. sprite.Timeline.Select(command => command.Kind == LmbCommandKind.PlaceObject && command.Depth == gogo + 1
                    && name(command.NameStringIndex) == "" && command.CharacterId != 0 ? command with { NameStringIndex = target } : command)],
            };
        }).ToArray();
        strings.Add(new LmbString(strings.Count, "target", -1));
        content.Replace(definition with { Strings = [.. strings], Sprites = [.. sprites] }, content.Textures);
    }

    /// <summary>
    /// onp_jump: root "start", then base/types held on the kind's label and its clip played from frame 0. The clip flies
    /// the note to the gauge (frames 0..29) and lights it (30..49); it does not stop by itself.
    /// </summary>
    private sealed class NijiiroFlights(LumenSceneLayer[] layers) : INoteFlights
    {
        private const int Length = 50;
        private readonly int[] _left = new int[layers.Length];
        private int _next;

        public IEnumerable<LumenSceneLayer> ActiveLayers => layers.Where((_, index) => _left[index] > 0);

        public bool Owns(LumenPlayer player) => Array.Exists(layers, layer => layer.Player == player);

        public void Trigger(TaikoNoteJudgement judgement)
        {
            if (judgement.StrongHitCompleted || judgement.Result is not (TaikoHitResult.Great or TaikoHitResult.Good))
                return;
            fly(judgement.HitObject.Kind switch
            {
                PlayableNoteKind.Don => ("don1p", "don1p"),
                PlayableNoteKind.Ka => ("katsu1p", "katsu1p"),
                PlayableNoteKind.BigDon => ("daiDon1p", "daidon1p"),
                PlayableNoteKind.BigKa => ("daiKatsu1p", "daikatsu1p"),
                _ => default,
            });
        }

        public void Trigger(TaikoLongNoteProgress progress)
        {
            if (progress.LastAction is not { } action)
                return;
            var don = action is TaikoInputAction.LeftDon or TaikoInputAction.RightDon;
            fly(progress.Note.Kind switch
            {
                // As Green: a popped balloon flies the rainbow (geki), a kusudama nothing.
                PlayableLongNoteKind.Balloon => progress.IsPopped ? ("geki1p", "geki1p") : default,
                PlayableLongNoteKind.Kusudama => default,
                PlayableLongNoteKind.BigRoll => don ? ("daiRenda1p", "dairenda_don1p") : ("daiRendaKatsu1p", "dairenda_katsu1p"),
                _ => don ? ("don1p", "don1p") : ("katsu1p", "katsu1p"),
            });
        }

        private void fly((string Type, string Clip) kind)
        {
            if (kind.Type is null)
                return;
            var index = Array.FindIndex(_left, left => left == 0);
            if (index < 0)
                index = _next;
            _next = (index + 1) % layers.Length;
            var player = layers[index].Player;
            player.GotoLabel("start", play: true);
            player.Advance(LumenInputSnapshot.Empty);
            player.TryGotoLabel("base/types", kind.Type, play: false);
            player.Advance(LumenInputSnapshot.Empty);
            player.TryGotoFrame("base/types/" + kind.Clip, 0, play: true);
            _left[index] = Length;
        }

        public void Advance()
        {
            for (var index = 0; index < layers.Length; index++)
                if (_left[index] > 0 && --_left[index] > 0)
                    layers[index].Player.Advance(LumenInputSnapshot.Empty);
        }
    }
}

/// <summary>One lane's Nijiiro movies, jumped to their labels from the lane's states and events.</summary>
internal sealed class NijiiroLaneMovies : ILaneMovies
{
    // onp_all's note clip (onp_base/onp0) by the lane's note role; its text (moji/language) takes the same label.
    private static readonly Dictionary<string, string> NoteLabels = new(StringComparer.Ordinal)
    {
        ["onp_don"] = "don",
        ["onp_katsu"] = "katsu",
        ["onp_don_dai"] = "daidon",
        ["onp_katsu_dai"] = "daikatsu",
        ["onp_renda"] = "renda",
        ["onp_renda_dai"] = "dairenda",
        ["onp_fusen"] = "fusen",
        ["onp_kusudama"] = "kusudama",
    };

    private static readonly string[] Banners = ["failMc", "successMc", "fullcomboMc", "dondafullMc", "fail_dani_mc", "success_dani_mc",
        "fullcombo_dani_mc", "dondafull_dani_mc"];

    // The judgement's pop (hit_effect) plays this long, then hides (its timeline loops).
    private const int HitEffectTicks = 20; // its origin clip's length

    private readonly Func<int> _gaugeSegments;
    private readonly LumenPlayer? _laneHit;
    private readonly LumenPlayer? _hitEffect;
    private readonly LumenPlayer? _gauge;
    private readonly string _gaugeClip;
    private readonly LumenPlayer? _score;
    private readonly LumenPlayer? _combo;
    private readonly LumenPlayer? _drum;
    private readonly LumenPlayer? _rollDancers;
    private readonly LumenPlayer? _songInfo;
    private readonly LumenPlayer? _course;
    private readonly LumenPlayer? _banner;
    private readonly LumenPlayer? _dancers;
    private readonly LumenPlayer? _donBackdrop;
    private int _dancersShown = 1;
    private int _dancersWanted = 1;
    // Each slot holds Dancer1..3 stacked (three versions): one shows. ponytail: always the first, until the exe's pick is known.
    private const int DancerVariant = 1;
    // Dancer: in 0..79, dance 80..239 (looping), out 240..
    private const int DanceStart = 80, DanceLength = 160;
    private string _backdropState = "normal";
    private bool _full;
    private readonly LumenPlayer? _namePlate;
    private int _hitEffectLeft;
    private int _segments = -1;

    public NijiiroLaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments)
    {
        _gaugeSegments = gaugeSegments;
        LumenPlayer? movie(string role) => layers.GetValueOrDefault(role)?.Player;
        // Their clips exist from the first frame on.
        foreach (var layer in layers.Values)
            layer.Player.Advance(LumenInputSnapshot.Empty);
        foreach (var (role, label) in NoteLabels)
            if (movie(role) is { } note)
            {
                note.SetInstanceHidden("bar_base", true);
                note.TryGotoLabel("onp_base/onp0", label, play: false);
                note.Advance(LumenInputSnapshot.Empty);
                note.TryGotoLabel("onp_base/onp0/moji", "japanese", play: false);
                note.Advance(LumenInputSnapshot.Empty);
                note.TryGotoLabel("onp_base/onp0/moji/language", label, play: false);
            }
        if (movie("lane_syousetsu") is { } bar)
        {
            bar.SetInstanceHidden("onp_base", true);
            bar.TryGotoLabel("bar_base/bar0", "bar", play: false);
        }
        movie("lane")?.TryGotoLabel("", "solo", play: false);
        movie("lane_obi")?.TryGotoLabel("", "solo", play: false);
        _laneHit = movie("lane_hit");
        _laneHit?.TryGotoLabel("branch", "no_bunki", play: false);
        _laneHit?.TryGotoLabel("gogo", "normal", play: false);
        _laneHit?.TryGotoLabel("hit_effect", "hit_no", play: false);
        _hitEffect = movie("lane_hit_effect");
        if (_hitEffect is not null) _hitEffect.Hidden = true;
        // tamashii_gage: one movie, the course's clear line by label, its bar main_<course>_1p.
        var course = gaugeRole switch
        {
            "gage_don_1p_easy" => "easy",
            "gage_don_1p_normal" => "normal",
            _ => "hard",
        };
        _gaugeClip = $"main_{course}_1p";
        _gauge = movie(gaugeRole);
        // Its intro plays to the label's stop.
        _gauge?.TryGotoLabel("", course + "_1p", play: true);
        foreach (var role in new[] { "gage_don_1p_easy", "gage_don_1p_normal", "gage_don_1p_hard" })
            if (role != gaugeRole && movie(role) is { } other)
                other.Hidden = true;
        _score = movie("score");
        _score?.TryGotoLabel("", "solo", play: false);
        _combo = movie("combo_number");
        if (_combo is not null) _combo.Hidden = true;
        _drum = movie("taiko");
        _songInfo = movie("song_info");
        _course = movie("course");
        // The end banner's eight versions are all placed: one shows at the song's end.
        _banner = movie("action_result");
        foreach (var version in Banners)
            _banner?.SetInstanceHidden(version, true);
        // Dancers: pos0 (centre) from the start, pos1..4 join (Green's rule, one per quarter of the clear line).
        _dancers = movie("dance");
        for (var slot = 0; slot < 5; slot++)
            for (var variant = 1; variant <= 3; variant++)
                if (variant != DancerVariant)
                    _dancers?.SetInstanceHidden($"pos{slot}/Dancer{variant}", true);
        for (var slot = 1; slot < 5; slot++)
            _dancers?.SetInstanceHidden($"pos{slot}", true);
        _donBackdrop = movie("donbg");
        // The high score glow is for beating the player's best. ponytail: never shown yet.
        _score?.SetInstanceHidden("score/high_score_bg", true);
        _score?.SetInstanceHidden("score/kirakira", true);
        // Each digit's light loops (no stop of its own). ponytail: hidden, as the exe's use of it is not known yet.
        for (var digit = 1; digit <= 7; digit++)
            _score?.SetInstanceHidden($"score/digit{digit}/light", true);
        // name_plate: the player's board (main "1p"), the name told by player.name.
        _namePlate = movie("player_name");
        _namePlate?.TryGotoLabel("main", "1p", play: true);
        _namePlate?.Advance(LumenInputSnapshot.Empty);
        // The roll dancers come out on a roll.
        _rollDancers = movie("renda");
        if (_rollDancers is not null) _rollDancers.Hidden = true;
    }

    public void State(string name, LumenHostValue value)
    {
        switch (name)
        {
            case "play.score" when _score is not null:
                // score/digit1 is the ones; leading zeros blank.
                var score = (long)Math.Max(0, value.AsNumber());
                for (var digit = 1; digit <= 7; digit++, score /= 10)
                    _score.TryGotoLabel($"score/digit{digit}", digit > 1 && score == 0 ? "none" : $"number_{score % 10}", play: true);
                break;
            case "play.combo" when _combo is not null:
                showCombo((int)value.AsNumber());
                break;
            // The bar by segment; each segment filled flashes its glow once.
            case "play.gauge" when _gauge is not null && Math.Clamp(_gaugeSegments(), 0, 50) is var segments && segments != _segments:
                _gauge.TryGotoLabel(_gaugeClip, $"gage_{segments}", play: false);
                for (var glow = Math.Max(_segments, 0) + 1; glow <= segments; glow++)
                    _gauge.TryGotoLabel($"{_gaugeClip}/glow_{glow}", "start", play: true);
                _segments = segments;
                break;
            // The fire and rainbow on a full gauge, out when it drops.
            case "play.gaugeFull" when _gauge is not null && value.AsBoolean() != _full:
                _full = !_full;
                _gauge.TryGotoLabel(_gaugeClip + "/fire", _full ? "fever_start" : "fever_end", play: true);
                _gauge.TryGotoLabel(_gaugeClip + "/rainbow", _full ? "fever_start" : "fever_end", play: true);
                break;
            case "play.goGo" when _laneHit is not null:
                _laneHit.TryGotoLabel("gogo", value.AsBoolean() ? "in" : "out", play: true);
                break;
            // song_info: the title (both its slots: one right-aligned, one centred) and the genre's colour.
            case "song.title" when _songInfo is not null:
                _songInfo.SetInstanceText("text_song_title_mc/song_name", value.AsString());
                break;
            case "player.name" when _namePlate is not null && value.Kind == LumenHostValueKind.Text:
                _namePlate.SetInstanceText("main/text_name", value.AsString());
                break;
            case "song.genre" when _songInfo is not null:
                _songInfo.TryGotoLabel("genre", value.AsString() switch
                {
                    "jpop" => "pops",
                    "vocaloid" => "vocalo",
                    "doyo" => "kids",
                    var genre => genre,
                }, play: false);
                break;
            case "play.roll" when _rollDancers is not null:
                _rollDancers.Hidden = value.Kind != LumenHostValueKind.Number;
                break;
        }
    }

    // combo_num: level1..3 by size (blind under 10), mc_digit<n> the n-digit number, digit_0 the ones.
    private void showCombo(int combo)
    {
        _combo!.Hidden = combo < 10;
        if (combo < 10)
            return;
        var level = combo >= 100 ? "level3" : combo >= 50 ? "level2" : "level1";
        _combo.TryGotoLabel("combo_num", level, play: false);
        _combo.Advance(LumenInputSnapshot.Empty);
        var digits = combo >= 1000 ? 4 : combo >= 100 ? 3 : 2;
        var clip = $"combo_num/combo_{level}";
        var shown = digits switch { 4 => "mc_digit1000", 3 => "mc_digit100", _ => "mc_digit10" };
        foreach (var each in new[] { "mc_digit1", "mc_digit10", "mc_digit100", "mc_digit1000" })
            _combo.SetInstanceHidden($"{clip}/{each}", each != shown);
        for (var digit = 0; digit < digits; digit++, combo /= 10)
            _combo.TryGotoLabel($"{clip}/{shown}/digit_{digit}", $"number_{combo % 10}", play: true);
    }

    public void Item(string name, int index, LumenHostValue value)
    {
    }

    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments)
    {
        switch (name)
        {
            // side: left, right; part: don, ka. The drum lights its quarter, the target its ring.
            case "song.ended" when _banner is not null:
                var cleared = arguments[0].AsBoolean();
                var version = !cleared ? "failMc" : arguments[1].AsBoolean() ? "fullcomboMc" : "successMc";
                _banner.SetInstanceHidden(version, false);
                _banner.TryGotoLabel(version, "start", play: true);
                break;
            // The points scored drop onto the score (add_score_l_mc): "+" then the number, digit1 the ones.
            case "score.added" when _score is not null:
                var points = (long)Math.Max(0, arguments[0].AsNumber());
                var plus = false;
                for (var digit = 1; digit <= 6; digit++, points /= 10)
                {
                    var face = digit == 1 || points > 0 ? $"number_{points % 10}" : plus ? "none" : "plus";
                    plus |= face == "plus";
                    _score.TryGotoLabel($"add_score_l_mc/digit{digit}", face, play: false);
                }
                _score.TryGotoLabel("add_score_l_mc", "score", play: true);
                break;
            case "drum.hit":
                var don = arguments[1].AsString() == "don";
                _drum?.TryGotoLabel(arguments[0].AsString() + (don ? "_don" : "_katsu"), "on", play: true);
                _laneHit?.TryGotoLabel("effect", don ? "don_s" : "katsu_s", play: true);
                break;
        }
    }

    public void SetUpBoard(bool twoPlayers, int side, bool sharedVoltage, TaikoCourse course, bool dan) =>
        _course?.TryGotoLabel("course", dan ? "dani" : course switch
        {
            TaikoCourse.Easy => "easy",
            TaikoCourse.Normal => "normal",
            TaikoCourse.Hard => "hard",
            TaikoCourse.Oni => "mania",
            _ => "ura",
        }, play: false);

    public void HideNameBoard(int side)
    {
    }

    public void ShowDanChallenge(LumenNativeSurfaceKey art)
    {
    }

    public void ShowOptions(TaikoPlayOptions options)
    {
    }

    public void Start(bool routes, int kusudamaPlayers, bool waiwai)
    {
    }

    public void StartNotes(IEnumerable<LumenPlayer> notes)
    {
    }

    // Once a tick. ponytail: onp_base bounces by itself (its level labels loop); the combo tiers are not jumped yet.
    public void NoteFaces(IEnumerable<LumenPlayer> notes, double beat)
    {
        if (_hitEffectLeft > 0 && --_hitEffectLeft == 0 && _hitEffect is not null)
            _hitEffect.Hidden = true;
        joinDancers();
    }

    // A joining dancer's "in" ends as the centre one's dance loop starts over, so all dance in step: it starts at the
    // centre's frame minus one loop, once the centre is far enough into its loop (at most half a loop's wait).
    private void joinDancers()
    {
        if (_dancers is null || _dancersShown >= _dancersWanted
            || _dancers.InstanceFrame($"pos0/Dancer{DancerVariant}") is not { Frame: var centre }
            || centre < DanceLength)
            return;
        var start = centre - DanceLength;
        for (; _dancersShown < _dancersWanted; _dancersShown++)
        {
            _dancers.SetInstanceHidden($"pos{_dancersShown}", false);
            _dancers.TryGotoFrame($"pos{_dancersShown}/Dancer{DancerVariant}", start, play: true);
        }
    }

    public void LongNoteFace(LumenPlayer note)
    {
    }

    public int LongNoteSteps(LumenPlayer note, double beat) => 1;

    public void Shown(TaikoHitResult result, bool big, bool ka)
    {
        _laneHit?.TryGotoLabel("hit_effect", (result, big) switch
        {
            (TaikoHitResult.Great, false) => "hit_ryo",
            (TaikoHitResult.Great, true) => "hit_dai_ryo",
            (TaikoHitResult.Good, false) => "hit_ka",
            (TaikoHitResult.Good, true) => "hit_dai_ka",
            (_, false) => "hit_huka",
            _ => "hit_dai_huka",
        }, play: true);
        if (_hitEffect is null)
            return;
        // The pop (origin) from its start, showing the judgement's clip (base's label).
        _hitEffect.Hidden = false;
        _hitEffect.GotoFrame(0, play: true);
        _hitEffect.TryGotoFrame("origin", 0, play: true);
        _hitEffect.TryGotoLabel("origin/base", (result, big) switch
        {
            (TaikoHitResult.Great, false) => "ryo",
            (TaikoHitResult.Great, true) => "ryoBig",
            (TaikoHitResult.Good, false) => "ka",
            (TaikoHitResult.Good, true) => "kaBig",
            _ => "fuka",
        }, play: false);
        _hitEffectLeft = HitEffectTicks;
    }

    // As Green's skin presentation: the backdrop shows hit / miss and the clear line, the dancers join with the gauge.
    public void Counted(TaikoNoteJudgement judgement, TaikoSoulGauge gauge)
    {
        if (judgement.StrongHitCompleted || judgement.Result is not { } result)
            return;
        _dancersWanted = Math.Max(_dancersWanted, Math.Min(5, 1 + gauge.Value * 4 / gauge.Clear));
        // donbg: normal, fever (clear line reached) or miss, each change by its own transition label (normal_miss...).
        var state = result == TaikoHitResult.Miss ? "miss" : gauge.State != TaikoGaugeState.BelowClear ? "fever" : "normal";
        if (state != _backdropState)
        {
            _donBackdrop?.TryGotoLabel("", $"{_backdropState}_{state}", play: true);
            _backdropState = state;
        }
    }

    public void RollHit()
    {
    }

    public void DanTick()
    {
    }

    public void KeepHitLight()
    {
    }

    public void FlashTarget()
    {
    }

    public void Shown(LumenPlayer note)
    {
    }

    // onp_all draws every long note: its note clip on the kind's label.
    public void Shown(LumenPlayer note, PlayableLongNoteKind kind)
    {
        var label = kind switch
        {
            PlayableLongNoteKind.Roll => "renda",
            PlayableLongNoteKind.BigRoll => "dairenda",
            PlayableLongNoteKind.Kusudama => "kusudama",
            _ => "fusen",
        };
        note.Advance(LumenInputSnapshot.Empty);
        note.SetInstanceHidden("bar_base", true);
        note.TryGotoLabel("onp_base/onp0", label, play: false);
        note.Advance(LumenInputSnapshot.Empty);
        // Its text: a balloon's is the notes' (moji/language on the kind), a roll's three pieces each by language.
        note.TryGotoLabel("onp_base/onp0/moji", "japanese", play: false);
        note.Advance(LumenInputSnapshot.Empty);
        note.TryGotoLabel("onp_base/onp0/moji/language", label, play: false);
        foreach (var piece in new[] { "head", "body", "tail" })
            note.TryGotoLabel("onp_base/onp0/moji/" + piece, "japanese", play: false);
        if (kind == PlayableLongNoteKind.BigRoll)
            _bigRolls.Add(note, null);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<LumenPlayer, object?> _bigRolls = [];

    // A roll's body (72 wide, centred at 36) spans head to tail, its tail cap (left edge at 72) at the end; the text's
    // body (24 wide, from 40; a big roll's from 80) likewise up to its tail piece, 8 short of the roll's end.
    public void Sized(LumenPlayer note, float length)
    {
        var units = length / NijiiroGameplayScene.Scale;
        const string onp = "onp_base/onp0/onp/", moji = "onp_base/onp0/moji/";
        note.SetInstanceOffset(onp + "body", units / 2 - 36, 0, units / 72);
        note.SetInstanceOffset(onp + "tail", units - 72, 0);
        var start = _bigRolls.TryGetValue(note, out _) ? 80 : 40;
        var text = Math.Max(24, units - 8 - start);
        note.SetInstanceOffset(moji + "body", text / 2 - 12, 0, text / 24);
        note.SetInstanceOffset(moji + "tail", text - 24, 0);
    }

    public void Stepped(LumenPlayer note)
    {
    }

    public void Struck(LumenPlayer note)
    {
    }

    public bool Breaking(LumenPlayer kusudama) => false;
}
