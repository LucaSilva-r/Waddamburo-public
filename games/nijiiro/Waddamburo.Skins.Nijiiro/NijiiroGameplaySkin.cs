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
    /// <summary>A name_plate movie: the drum, the name, and its title on the title's background.</summary>
    /// <param name="board">The movie holding the plate.</param>
    /// <param name="side">0 = 1P, 1 = 2P.</param>
    /// <param name="name">The player's name.</param>
    /// <param name="title">Their title; empty = none shown.</param>
    /// <param name="plate">The title's background.</param>
    /// <param name="main">The plate's main clip, where the movie is part of another.</param>
    /// <param name="seated">False for an entry not yet at a drum: no drum mark.</param>
    public static void SetNamePlate(LumenPlayer board, int side, string name, string title, int plate, string main = "main", bool seated = true)
    {
        var drum = side == 1 ? "2p" : "1p";
        var titled = !string.IsNullOrWhiteSpace(title);
        // Both timelines are selectors. Playing either one advances into the other layouts or backgrounds.
        board.TryGotoLabel(main, seated ? drum + (titled ? "_shougou" : "_coin") : titled ? "newentry_shougou" : "newentry", play: false);
        board.TryGotoLabel(main + "/plate_player_no", drum, play: false);
        board.TryGotoLabel(main + "/title_instance", NijiiroLaneMovies.TitleLabel(plate), play: false);
        board.SetInstanceHidden(main + "/plate_player_no", !seated);
        board.SetInstanceHidden(main + "/title_instance", !titled);
        board.SetInstanceHidden(main + "/ai_title_instance", true);
        board.SetInstanceText(main + "/text_title", titled ? title : "");
        board.SetInstanceText(main + "/text_name", name);
    }

    public bool ShowBranchBar(LumenPlayer bar)
    {
        bar.Advance(LumenInputSnapshot.Empty); // its clips exist from the first frame on
        bar.SetInstanceHidden("onp_base", true);
        return bar.TryGotoLabel("bar_base/bar0", "branchbar", play: false);
    }

    public LumenSceneLayer? KadonCopy(LumenSceneLayer layer, LumenMovieContent content) => null;

    // The lane's flights, made just before its movies (which tell them the lane's side).
    private NijiiroFlights? _flights;
    public IReadOnlyDictionary<string, string>? Wordlist { get; set; }

    /// <summary>English words in the movies' art too (judgements, banners, the notes'); else Japanese.</summary>
    public bool English { get; set; }

    public INoteFlights Flights(IEnumerable<LumenSceneLayer> layers, IEnumerable<LumenSceneLayer>? kadonLayers, LumenSceneLayer sceneOwn) =>
        _flights = new NijiiroFlights([.. layers]);

    public float LaneArtScale => NijiiroGameplayScene.Scale;

    public ILaneMovies LaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments,
        LumenSceneLayer? kusudama) => new NijiiroLaneMovies(layers, gaugeRole, _flights, Wordlist, English);

    /// <summary>
    /// Don-chan in don_enso (part 15): the app's lane character (Green's motion rules) given the movie's fill clip,
    /// its label and the surface's place; null: no Don (no Nijiiro Don data).
    /// </summary>
    public Func<LumenSceneLayer, int, (LumenPlayer Balloon, LumenPlayer? Kusudama), (string Fill, string? Label, LumenNativeSurfacePlacement Placement, string[] Glow), ILaneCharacter?>? Don { get; set; }

    // don_enso's don1p clip is a whole 1920x1080 frame of the Don render (shown at 0.63), as in every Nijiiro scene.
    private static readonly LumenNativeSurfacePlacement DonPlacement = LumenNativeSurfacePlacement.Centered(1920, 1080);

    // ai_enso_panel's Dons: the same frame in its own quad (their shape's corners).
    private static readonly LumenNativeSurfacePlacement PanelDonPlacement = new(-345.55f, -206.35f, 691.1f, 388.7f);

    public ILaneCharacter? Character(LumenSceneLayer layer, int lane, bool stage, (LumenPlayer Balloon, LumenPlayer? Kusudama) overlays) =>
        Don?.Invoke(layer, lane, overlays, (lane == 1 ? "don2p" : "don1p", stage ? null : lane == 1 ? "player2" : "player1", stage ? PanelDonPlacement : DonPlacement, stage ? [] : Glow));

    // don_enso's glow shows at full gauge only (user-confirmed look).
    private static readonly string[] Glow = ["light", "kirakira"];

    /// <summary>
    /// The combos where the counter first shows, turns silver and turns gold. The notes start moving their mouths, speed
    /// up and change their eyes at the same ones (AC16; every course shared Oni-like steps before).
    /// </summary>
    public static (int Shown, int Silver, int Gold) ComboSteps(TaikoCourse course) => course switch
    {
        TaikoCourse.Easy or TaikoCourse.Normal => (5, 10, 30),
        TaikoCourse.Hard => (10, 30, 50),
        _ => (10, 50, 100),
    };

    public bool CallsCombo(TaikoCourse course, int combo) => Calls(course, combo);

    internal static bool Calls(TaikoCourse course, int combo) => combo == 50 || combo > 0 && combo % 100 == 0
        || combo is 10 or 30 && course is TaikoCourse.Easy or TaikoCourse.Normal or TaikoCourse.Hard;

    /// <summary>
    /// The folder of our translator for one of a play's movies, the loading screens or the ones every screen shares (common), by the movie's own
    /// name; one for all a play's themed ones, which go by their folder. Whether there is one is the caller's to find.
    /// </summary>
    public static string? TranslatorOf(string archive)
    {
        var parts = archive.Split('/', '\\');
        if (parts is [_, "common", var common])
            return "common/" + Path.GetFileNameWithoutExtension(common);
        if (parts.Length > 2 && parts[^2].StartsWith("loading", StringComparison.Ordinal))
            return "loading";
        if (parts.Length < 3 || !archive.Contains("enso/", StringComparison.OrdinalIgnoreCase) && !archive.Contains("/enso_enshutsu/", StringComparison.OrdinalIgnoreCase))
            return null;
        var name = Path.GetFileNameWithoutExtension(parts[^1]);
        return "enso/" + (parts[^2] is "donbg" or "fever" or "dancer" ? parts[^2]
            : name.StartsWith("bg_fever", StringComparison.OrdinalIgnoreCase) ? "bg_fever"
            : name is "tamashii_gage" or "ai_tamashii_gauge" ? "gauge" : name);
    }

    /// <summary>A Nijiiro movie decoded: the roll pictures get their copies.</summary>
    public static void Decoded(string archive, LumenMovieContent content)
    {
        if (archive.Contains("/renda_effect/", StringComparison.OrdinalIgnoreCase))
            NijiiroRollEffect.Decoded(content);
    }

    /// <summary>The ring has no name in Nijiiro's lane_hit: it is the clip right over "gogo", found by its character.</summary>
    public string TargetClip(LumenPlayer lane, LumenMovieContent content)
    {
        var strings = content.Definition.Strings;
        string name(LmbTimelineCommand place) => place.NameStringIndex < strings.Length ? strings[(int)place.NameStringIndex].Value : "";
        foreach (var sprite in content.Definition.Sprites)
        {
            var places = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).ToArray();
            foreach (var gogo in places.Where(place => name(place) == "gogo").Take(1))
                foreach (var ring in places.Where(place => place.Depth == gogo.Depth + 1 && name(place) == "" && place.CharacterId != 0).Take(1))
                    if (lane.FindBelow("", "gogo") is { } path)
                        return $"{path[..^"gogo".Length]}#{ring.CharacterId}";
        }
        return "target";
    }

    /// <summary>
    /// onp_jump: root "start", then base/types held on the kind's label and its clip played from frame 0. The clip flies
    /// the note to the gauge (frames 0..29) and lights it (30..49); it does not stop by itself. As in the game, each takes
    /// the next copy, and a lane sends off one every other frame at most: the last note struck by then. A note is never
    /// seen on the hit circle itself (cabinet footage): it is gone for a frame, then on its way; a roll's notes the same.
    /// </summary>
    internal sealed class NijiiroFlights(LumenSceneLayer[] layers) : INoteFlights
    {
        private const int Length = 50;
        private readonly int[] _left = new int[layers.Length];
        private int _next;
        private uint _ticks;
        private (string Type, string Clip) _struck; // waits for its frame
        public IEnumerable<LumenSceneLayer> ActiveLayers =>
            Enumerable.Range(_next, layers.Length).Select(index => index % layers.Length).Where(index => _left[index] is > 0 and < Length) // the newest on top
                .Select(index => layers[index]);

        public bool Owns(LumenPlayer player) => Array.Exists(layers, layer => layer.Player == player);

        public void Trigger(TaikoNoteJudgement judgement)
        {
            if (judgement.StrongHitCompleted || judgement.Result is not (TaikoHitResult.Great or TaikoHitResult.Good))
                return;
            _struck = judgement.HitObject.Kind switch
            {
                PlayableNoteKind.Don => ("don1p", "don1p"),
                PlayableNoteKind.Ka => ("katsu1p", "katsu1p"),
                PlayableNoteKind.BigDon => ("daiDon1p", "daidon1p"),
                PlayableNoteKind.BigKa => ("daiKatsu1p", "daikatsu1p"),
                _ => default,
            };
        }

        public void Trigger(TaikoLongNoteProgress progress)
        {
            if (progress.LastAction is not { } action)
                return;
            var don = action is TaikoInputAction.LeftDon or TaikoInputAction.RightDon;
            var kind = progress.Note.Kind switch
            {
                // As Green: a popped balloon flies the rainbow (geki), a kusudama nothing.
                PlayableLongNoteKind.Balloon => progress.IsPopped ? ("geki1p", "geki1p") : default,
                PlayableLongNoteKind.Kusudama => default,
                // The big notes and their sparkle; the movie's own daiRenda, without it, is never used.
                PlayableLongNoteKind.BigRoll => don ? ("daiDon1p", "daidon1p") : ("daiKatsu1p", "daikatsu1p"),
                _ => don ? ("don1p", "don1p") : ("katsu1p", "katsu1p"),
            };
            if (kind.Item1 is not null)
                _struck = kind;
        }

        public bool LowerLane { get; set; }

        /// <summary>One player, on the right drum: the upper lane, with the 2P's flower at the gauge.</summary>
        public bool RightDrum { get; set; }

        private void fly((string Type, string Clip) kind)
        {
            var index = _next;
            _next = (index + 1) % layers.Length;
            var player = layers[index].Player;
            player.GotoLabel("start", play: true);
            player.Advance(LumenInputSnapshot.Empty);
            if (LowerLane)
                kind = (kind.Type.Replace("1p", "2p", StringComparison.Ordinal), kind.Clip.Replace("1p", "2p", StringComparison.Ordinal));
            else if (RightDrum)
                kind.Type += "_b";
            player.TryGotoLabel("base/types", kind.Type, play: false);
            player.Advance(LumenInputSnapshot.Empty);
            // Frame 0 is the circle. Length: unseen until the next tick.
            player.TryGotoFrame("base/types/" + kind.Clip, 1, play: true);
            _left[index] = Length;
        }

        public void Advance()
        {
            for (var index = 0; index < layers.Length; index++)
                if (_left[index] > 0 && --_left[index] is > 0 and < Length - 1)
                    layers[index].Player.Advance(LumenInputSnapshot.Empty);
            if ((_ticks++ & 1) == (LowerLane ? 1u : 0u) && _struck.Type is not null)
            {
                fly(_struck);
                _struck = default;
            }
        }
    }
}

/// <summary>
/// One lane's Nijiiro movies: their translators (games/nijiiro/skin/enso) hear the lane themselves; here are the notes, the roll
/// pictures, the name plate and what the lane asks of a movie.
/// </summary>
internal sealed class NijiiroLaneMovies : ILaneMovies
{
    // onp_all's note clip (onp_base/onp0) by the lane's note role, and its text's (moji/language) label.
    private static readonly Dictionary<string, (string Note, string Text)> NoteLabels = new(StringComparer.Ordinal)
    {
        ["onp_don"] = ("don", "don"),
        ["onp_do"] = ("don", "do"),
        ["onp_ko"] = ("don", "ko"),
        ["onp_katsu"] = ("katsu", "katsu"),
        ["onp_ka"] = ("katsu", "ka"),
        ["onp_don_dai"] = ("daidon", "daidon"),
        ["onp_katsu_dai"] = ("daikatsu", "daikatsu"),
        ["onp_renda"] = ("renda", "renda"),
        ["onp_renda_dai"] = ("dairenda", "dairenda"),
        ["onp_fusen"] = ("fusen", "fusen"),
        ["onp_kusudama"] = ("kusudama", "kusudama"),
    };

    private readonly LumenPlayer? _balloon;
    private NijiiroRollEffect? _rollEffect;
    private readonly LumenPlayer? _namePlate;
    private readonly NijiiroGameplaySkin.NijiiroFlights? _flights;
    private int _comboNow;
    private double _beat;
    private readonly IReadOnlyDictionary<string, string>? _wordlist;
    private readonly bool _english;
    private string NoteLanguage => _english ? "english_us" : "japanese"; // onp_all's own label names

    public NijiiroLaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole,
        NijiiroGameplaySkin.NijiiroFlights? flights, IReadOnlyDictionary<string, string>? wordlist, bool english)
    {
        (_flights, _wordlist, _english) = (flights, wordlist, english);
        LumenPlayer? movie(string role) => layers.Layer(role)?.Player;
        // Their clips exist, and their translators listen, from the first frame on.
        foreach (var layer in layers.Values)
            layer.Player.Advance(LumenInputSnapshot.Empty);
        foreach (var (role, (label, text)) in NoteLabels)
            if (movie(role) is { } note)
            {
                note.SetInstanceHidden("bar_base", true);
                note.TryGotoLabel("onp_base/onp0", label, play: false);
                note.Advance(LumenInputSnapshot.Empty);
                note.TryGotoLabel("onp_base/onp0/moji", NoteLanguage, play: false);
                note.Advance(LumenInputSnapshot.Empty);
                note.TryGotoLabel("onp_base/onp0/moji/language", text, play: false);
            }
        if (movie("lane_syousetsu") is { } bar)
        {
            bar.SetInstanceHidden("onp_base", true);
            bar.TryGotoLabel("bar_base/bar0", "bar", play: false);
        }
        // One movie on three roles: the course's shows.
        foreach (var role in new[] { "gage_don_1p_easy", "gage_don_1p_normal", "gage_don_1p_hard" })
            if (role != gaugeRole && movie(role) is { } other)
                other.Hidden = true;
        _namePlate = movie("player_name");
        _balloon = movie("action_fusen_1p");
        // One picture flies over the backdrop for each hit on a roll.
        if (movie("renda") is { } rollEffect)
            _rollEffect = new(rollEffect, duet: false);
    }

    public void State(string name, LumenHostValue value)
    {
        if (name == "play.combo") _comboNow = (int)value.AsNumber();
    }

    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments)
    {
    }

    internal static string TitleLabel(int plate) => s_titlePlates.ElementAtOrDefault(plate) ?? s_titlePlates[0];

    // name_plate's title backgrounds, by a title's plate (shougou's rarity): in the movie's own order.
    private static readonly string[] s_titlePlates = ["wood", "rainbow", "gold", "purple", "ai_1", "ai_2", "ai_3", "ai_4", "onp_1",
        "toho_y22_qr", "toho_y22_1", "toho_y22_2", "toho_y22_3", "toho_y22_4", "toho_y22_5",
        "aprilfool_1", "aprilfool_2", "aprilfool_3", "aprilfool_4", "aprilfool_5", "aprilfool_6"];

    public void SetUpBoard(bool twoPlayers, int side, bool sharedVoltage, TaikoCourse course, bool dan)
    {
        if (twoPlayers && _rollEffect is { } effect) _rollEffect = new(effect.Movie, duet: true);
        if (_flights is not null)
        {
            if (twoPlayers) _flights.LowerLane = side == 1;
            else _flights.RightDrum = side == 1;
        }
        if (_namePlate is not null)
            // Only AI battle tells a lane it shares: AI-Don's (Nijiiro has no Waiwai).
            if (sharedVoltage)
            {
                NijiiroGameplaySkin.SetNamePlate(_namePlate, side, "", "", 0);
                _namePlate.TryGotoLabel("main", "ai", play: false);
                _namePlate.Advance(LumenInputSnapshot.Empty);
                _namePlate.SetInstanceText("main/text_name", _wordlist?.GetValueOrDefault("ai_result_rival_name_default") ?? "AIどん");
            }
            else
            {
                // A lone right-drum player is shown as 1P, as on Song Select (the game's entry makes them 1P).
                var shown = twoPlayers ? side : 0;
                NijiiroGameplaySkin.SetNamePlate(_namePlate, shown, TaikoGuest.Profiles[side] is null && _wordlist?.GetValueOrDefault($"name_entry_default_name_0{shown + 1}")
                    is { Length: > 0 } name ? name : TaikoGuest.Name(side), TaikoGuest.Title(side), TaikoGuest.TitlePlate(side));
            }
        _steps = NijiiroGameplaySkin.ComboSteps(course);
    }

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

    // As Green's note faces (TaikoNoteFaces), with the course's own steps: the tier by combo, every note on the same frame at the beat's phase (40 frames a
    // beat). Nijiiro's notes carry the tiers twice, on onp_base and on the note's face (onp0/onp).
    private static readonly string[] FaceClips = ["onp_base", "onp_base/onp0/onp"];
    private static readonly string[] TierLabels = ["level02", "level03", "level04", "onp_wait", "onp_douji_miss"];

    private (int Shown, int Silver, int Gold) _steps = NijiiroGameplaySkin.ComboSteps(TaikoCourse.Oni);

    private string tier(int combo) => combo >= _steps.Gold ? "level04" : combo >= _steps.Silver ? "level03"
        : combo >= _steps.Shown ? "level02" : "level01";

    private void face(LumenPlayer note, int combo, double beat)
    {
        var label = tier(combo);
        foreach (var clip in FaceClips)
        {
            int frame;
            if (label == "level01")
            {
                if (!note.TryGetLabelFrame(clip, "_stop_level01", out frame) && !note.TryGetLabelFrame(clip, "level01", out frame))
                    continue;
            }
            else
            {
                if (!note.TryGetLabelFrame(clip, label, out var start))
                    continue;
                // The loop runs to the next tier's label (level04: 20 frames, to onp_wait / onp_douji_miss or the end).
                var end = TierLabels.Select(next => note.TryGetLabelFrame(clip, next, out var at) && at > start ? at : int.MaxValue)
                    .Min() is var found and < int.MaxValue ? found : start + 20;
                var length = end - start;
                frame = start + (int)Math.Floor(((beat * 40 % length) + length) % length);
            }
            if (note.InstanceFrame(clip) is not { Frame: var current } || current != frame)
                note.TryGotoFrame(clip, frame, play: false);
        }
    }

    public void StartNotes(IEnumerable<LumenPlayer> notes)
    {
    }

    // Keep the note faces synchronized with the beat and combo tier.
    public void NoteFaces(IEnumerable<LumenPlayer> notes, double beat)
    {
        _beat = beat;
        foreach (var note in notes)
            face(note, _comboNow, beat);
        _rollEffect?.Tick();
    }

    public void LongNoteFace(LumenPlayer note)
    {
        if (_rolls.TryGetValue(note, out var roll)) roll.Cool(); // once a tick
        face(note, _comboNow, _beat);
    }

    // Long notes are put on their face frame by LongNoteFace: their timeline does not play on.
    public int LongNoteSteps(LumenPlayer note, double beat) => 0;

    public void Counted(TaikoNoteJudgement judgement, TaikoSoulGauge gauge)
    {
    }

    public void RollHit() => _rollEffect?.Hit();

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
        note.TryGotoLabel("onp_base/onp0/moji", NoteLanguage, play: false);
        note.Advance(LumenInputSnapshot.Empty);
        note.TryGotoLabel("onp_base/onp0/moji/language", label, play: false);
        foreach (var piece in new[] { "head", "body", "tail" })
            note.TryGotoLabel("onp_base/onp0/moji/" + piece, NoteLanguage, play: false);
        if (kind is PlayableLongNoteKind.Roll or PlayableLongNoteKind.BigRoll)
            _rolls.Add(note, new() { Big = kind == PlayableLongNoteKind.BigRoll });
    }

    // Hits heat a roll: its body and tail lose green and blue, all of it at Heat 100, and it cools between hits.
    private sealed class RollNote
    {
        public bool Big { get; init; }
        public int Heat { get; private set; }
        public void Hit() => Heat = Math.Min(150, Heat + 20);
        public void Cool() => Heat = Math.Max(0, Heat - 1);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<LumenPlayer, RollNote> _rolls = [];

    // A roll's body (72 wide, centred at 36) spans head to tail, its tail cap (left edge at 72) at the end; the text's
    // body (24 wide, from 40; a big roll's from 80) likewise up to its tail piece, 8 short of the roll's end.
    public void Sized(LumenPlayer note, float length)
    {
        // The lane measures in the note movie's own units (its scale is applied when drawn).
        var units = length;
        const string onp = "onp_base/onp0/onp/", moji = "onp_base/onp0/moji/";
        note.SetInstanceOffset(onp + "body", units / 2 - 36, 0, units / 72);
        note.SetInstanceOffset(onp + "tail", units - 72, 0);
        var roll = _rolls.TryGetValue(note, out var known) ? known : null;
        var cold = 1 - Math.Min(1, (roll?.Heat ?? 0) / 100f);
        note.SetInstanceTint(onp + "body", 1, cold, cold);
        note.SetInstanceTint(onp + "tail", 1, cold, cold);
        var start = roll is { Big: true } ? 80 : 40;
        var text = Math.Max(24, units - 8 - start);
        note.SetInstanceOffset(moji + "body", text / 2 - 12, 0, text / 24);
        note.SetInstanceOffset(moji + "tail", text - 24, 0);
    }

    public void Stepped(LumenPlayer note)
    {
    }

    public void Struck(LumenPlayer note)
    {
        if (_rolls.TryGetValue(note, out var roll)) roll.Hit();
    }

    // The kusudama's root and main clip stop early: the burst (or the miss) plays on in its own clip, main holding on
    // "success_high" (or "miss"). The game takes the ball away on the burst's frame 70, or the miss's "finish".
    // The balloon's main clip plays "break" or "miss" itself, then goes back to its idle frame.
    public bool Breaking(LumenPlayer overlay) => overlay == _balloon ? overlay.InstanceFrame("main") is { Frame: >= 34, Playing: true }
        : overlay.InstanceFrame("main")?.Frame switch
    {
        >= 41 and < 53 => overlay.InstanceFrame("main/kusudama_success_high") is { Frame: > 0 and < 69 },
        >= 33 and < 41 => overlay.InstanceFrame("main/kusudama_miss") is { Frame: < 150 },
        _ => false,
    };
}
