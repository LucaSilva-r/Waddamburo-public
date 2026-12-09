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

    // ponytail: no flights yet (onp_jump).
    public INoteFlights Flights(IEnumerable<LumenSceneLayer> layers, IEnumerable<LumenSceneLayer>? kadonLayers, LumenSceneLayer sceneOwn) =>
        new NoFlights();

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

    private sealed class NoFlights : INoteFlights
    {
        public IEnumerable<LumenSceneLayer> ActiveLayers => [];

        public bool Owns(LumenPlayer player) => false;

        public void Trigger(TaikoNoteJudgement judgement)
        {
        }

        public void Trigger(TaikoLongNoteProgress progress)
        {
        }

        public void Advance()
        {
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

    // The judgement's pop (hit_effect) plays this long, then hides (its timeline loops).
    private const int HitEffectTicks = 30;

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
        _gauge?.TryGotoLabel("", course + "_1p", play: false);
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
                    _score.TryGotoLabel($"score/digit{digit}", digit > 1 && score == 0 ? "none" : $"number_{score % 10}", play: false);
                break;
            case "play.combo" when _combo is not null:
                showCombo((int)value.AsNumber());
                break;
            case "play.gauge" when _gauge is not null && Math.Clamp(_gaugeSegments(), 0, 50) is var segments && segments != _segments:
                _segments = segments;
                _gauge.TryGotoLabel(_gaugeClip, $"gage_{segments}", play: false);
                break;
            case "play.gaugeFull" when _gauge is not null:
                var full = value.AsBoolean();
                _gauge.TryGotoLabel(_gaugeClip + "/fire", full ? "fever_start" : "fever_end", play: true);
                _gauge.TryGotoLabel(_gaugeClip + "/rainbow", full ? "fever_start" : "fever_end", play: true);
                break;
            case "play.goGo" when _laneHit is not null:
                _laneHit.TryGotoLabel("gogo", value.AsBoolean() ? "in" : "out", play: true);
                break;
            // song_info: the title (both its slots: one right-aligned, one centred) and the genre's colour.
            case "song.title" when _songInfo is not null:
                _songInfo.SetInstanceText("text_song_title_mc/song_name", value.AsString());
                _songInfo.SetInstanceText("text_song_title_center_mc/song_name_center", value.AsString());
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
            _combo.TryGotoLabel($"{clip}/{shown}/digit_{digit}", $"number_{combo % 10}", play: false);
    }

    public void Item(string name, int index, LumenHostValue value)
    {
    }

    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments)
    {
        switch (name)
        {
            // side: left, right; part: don, ka. The drum lights its quarter, the target its ring.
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

    public void Counted(TaikoNoteJudgement judgement, TaikoSoulGauge gauge)
    {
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

    public void Sized(LumenPlayer note, float length)
    {
    }

    public void Stepped(LumenPlayer note)
    {
    }

    public void Struck(LumenPlayer note)
    {
    }

    public bool Breaking(LumenPlayer kusudama) => false;
}
