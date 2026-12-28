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

    // The lane's flights, made just before its movies: they also play the movies' stacked copies (Pops).
    private NijiiroFlights? _flights;
    public IReadOnlyDictionary<string, string>? Wordlist { get; set; }

    /// <summary>English words in the movies' art too (judgements, banners, the notes'); else Japanese.</summary>
    public bool English { get; set; }

    internal static string LanguageLabel(bool english) => english ? "en_us" : "jpn";

    /// <summary>
    /// Every clip on stage that holds a movie's words by language (labels jpn, en_us, kor, cn_tw) on the player's one.
    /// The game's scripts do it for the menus; in gameplay the program does.
    /// </summary>
    internal static void Localize(LumenPlayer? movie, bool english)
    {
        if (movie is null) return;
        var names = new List<string>();
        foreach (var clip in movie.InspectDisplayList())
        {
            if (clip.Level == 0) continue;
            names.RemoveRange(clip.Level - 1, names.Count - (clip.Level - 1));
            names.Add(clip.Name);
            if (clip.Kind == LumenInstanceKind.Sprite && movie.InspectLabels(clip.Path).Any(static label => label.Label == "en_us"))
                movie.TryGotoLabel(string.Join('/', names), LanguageLabel(english), play: false);
        }
    }

    public IReadOnlyList<long> PreviousBests { get; set; } = [];

    /// <summary>The songs of a credit, for the title's "Song 1 / 2 Songs" (0: no credits, no count).</summary>
    public int CreditSongs { get; set; }

    public INoteFlights Flights(IEnumerable<LumenSceneLayer> layers, IEnumerable<LumenSceneLayer>? kadonLayers, LumenSceneLayer sceneOwn) =>
        _flights = new NijiiroFlights([.. layers]);

    public float LaneArtScale => NijiiroGameplayScene.Scale;

    public ILaneMovies LaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments,
        LumenSceneLayer? kusudama) => new NijiiroLaneMovies(layers, gaugeRole, gaugeSegments, _flights, PreviousBests, Wordlist, CreditSongs, English, kusudama?.Player);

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

    /// <summary>AI battle's own movies follow its progress.</summary>
    public bool StartAiBattle(AiBattleProgress battle, Waddamburo.Game.Scenes.LumenGameSceneInstance scene, Action<string> play)
    {
        _ = new NijiiroAiBattleMovies(battle, scene, Wordlist, English, play);
        return true;
    }

    // don_enso's glow shows at full gauge only (user-confirmed look).
    private static readonly string[] Glow = ["light", "kirakira"];

    public void Waiwai(WaiwaiVoltage voltage, IReadOnlyDictionary<string, LumenPlayer> movies)
    {
    }

    public ILumenHostBinding? LongNoteHost() => null;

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
    /// A Nijiiro movie decoded: lane_hit's judge ring gets the name the lane finds the target by ("target", as Green's
    /// lane_hit has it). It is the unnamed clip between "gogo" and "hit_effect".
    /// </summary>
    public static void Decoded(string archive, LumenMovieContent content)
    {
        if (archive.Contains("/renda_effect/", StringComparison.OrdinalIgnoreCase))
            NijiiroRollEffect.Decoded(content);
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
        // Stacked copies of other movies (each judgement's pop, each score drop): every one plays to its end.
        private readonly List<(LumenSceneLayer Layer, LumenPlayer Source, int Left)> _pops = [];
        private readonly Dictionary<LumenPlayer, Stack<LumenSceneLayer>> _spare = [];

        public IEnumerable<LumenSceneLayer> ActiveLayers =>
            Enumerable.Range(_next, layers.Length).Select(index => index % layers.Length).Where(index => _left[index] is > 0 and < Length) // the newest on top
                .Select(index => layers[index]).Concat(_pops.Select(static pop => pop.Layer));

        public bool Owns(LumenPlayer player) => Array.Exists(layers, layer => layer.Player == player)
            || _pops.Exists(pop => pop.Layer.Player == player);

        /// <summary>A copy of <paramref name="source"/>'s movie, set up, played <paramref name="ticks"/> ticks over the others.</summary>
        public void Pop(LumenSceneLayer source, int ticks, Action<LumenPlayer> setUp)
        {
            var spare = _spare.TryGetValue(source.Player, out var known) ? known : _spare[source.Player] = new();
            var layer = spare.TryPop(out var free) ? free : source with { Player = source.Player.CreateCopy(), Alpha = 1 };
            layer.Player.Hidden = false;
            setUp(layer.Player);
            _pops.Add((layer, source.Player, ticks));
        }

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
            for (var index = _pops.Count - 1; index >= 0; index--)
            {
                var (layer, source, left) = _pops[index];
                if (--left > 0)
                {
                    layer.Player.Advance(LumenInputSnapshot.Empty);
                    _pops[index] = (layer, source, left);
                    continue;
                }
                _pops.RemoveAt(index);
                _spare[source].Push(layer);
            }
        }
    }
}

/// <summary>One lane's Nijiiro movies, jumped to their labels from the lane's states and events.</summary>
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

    // The movie label also identifies the localized genre. Keep a fallback for incomplete wordlists.
    private static readonly Dictionary<string, (string Label, string Name)> Genres = new(StringComparer.Ordinal)
    {
        ["jpop"] = ("pops", "ポップス"),
        ["anime"] = ("anime", "アニメ"),
        ["vocaloid"] = ("vocalo", "ボーカロイド™曲"),
        ["doyo"] = ("kids", "キッズ"),
        ["variety"] = ("variety", "バラエティ"),
        ["classic"] = ("classic", "クラシック"),
        ["game"] = ("game", "ゲームミュージック"),
        ["namco"] = ("namco", "ナムコオリジナル"),
    };

    private static readonly string[] Banners = ["failMc", "successMc", "fullcomboMc", "dondafullMc", "fail_dani_mc", "success_dani_mc",
        "fullcombo_dani_mc", "dondafull_dani_mc"];

    // The judgement's pop (hit_effect) plays this long, then hides (its timeline loops).
    private const int HitEffectTicks = 20; // its origin clip's length

    private readonly Func<int> _gaugeSegments;
    private readonly LumenPlayer? _laneHit;
    private readonly LumenPlayer? _branchEffect; // "Level Up" and "Level Down" as a 譜面分岐 check changes the route
    private int _route = -1; // the route shown (Routes); -1 on a chart without them
    private static readonly string[] Routes = ["normal", "expert", "master"];
    private static readonly string[] RouteLabels = ["normal", "kurouto", "tatsujin"]; // lane_hit's names for them
    private readonly LumenPlayer? _hitEffect;
    private readonly LumenPlayer? _gauge;
    private string _gaugeClip;
    private readonly LumenPlayer? _score;
    private readonly LumenPlayer? _combo, _bubble;
    private string _bubbleClip = "main_1p";
    private TaikoCourse _courseNow = TaikoCourse.Oni;
    private readonly LumenPlayer? _drum;
    private NijiiroRollEffect? _rollEffect;
    private readonly LumenPlayer? _goGoSplash;
    private readonly LumenPlayer? _rollCounter;
    private int _roll;
    private readonly LumenPlayer? _songInfo;
    private readonly LumenPlayer? _helpingHand, _skip;
    private int _helpingHandFrame;
    private readonly LumenPlayer? _course, _options, _lane, _obi;
    private readonly LumenPlayer? _banner;
    private readonly LumenPlayer? _dancers;
    private readonly LumenPlayer? _donBackdrop;
    // The ordinary dancers start as three and are five at the clear line; the themed ones start as one.
    private readonly bool _dancersAsThree;
    private int _dancersOut; // slots 0.._dancersOut-1 are on stage
    private readonly int[] _dancerFrame = new int[5]; // each slot's last frame: a lower one tells it went round
    private readonly bool[] _dancerLeaving = new bool[5];
    // Each slot holds the movie's versions stacked (Dancer1..N): one shows, its number per slot (0: none).
    private readonly int[] _dancerVariant = new int[5];

    // The dancer movies whose slots each show a random one of their versions; in the others slot n shows Dancer(n+1)
    // (their five versions are five different dancers). Learnt from the game, by movie name.
    private static readonly HashSet<string> RandomDancers = new(StringComparer.OrdinalIgnoreCase)
    {
        "dancer_donko", "dancer_inu", "dancer_kame", "dancer_omen", "dancer_unagi", "dance_b_017",
    };
    private readonly LumenPlayer? _feverBackdrop, _fever; // the stage behind the dancers, and what comes out over it
    private bool _clearShown, _fullShown;
    private string _backdropState = "normal";
    private bool _full;
    private bool _aiDon;
    private readonly LumenPlayer? _namePlate;
    private readonly LumenPlayer? _balloon;
    private readonly LumenPlayer? _kusudama;
    private int _comboNow;
    private double _beat;
    private bool _allGreat = true;
    private int _longNoteHits; // the balloon's or kusudama's quota
    private int _longNoteLeft;
    private int _kusudamaPlayers = 1;
    private int _ballStage = -1;
    private bool _kusudamaClosing; // its break or miss plays; then main goes back to init (empty)
    // Each judgement's pop and each score drop is a copy of its movie, played to its end over the earlier ones.
    private readonly NijiiroGameplaySkin.NijiiroFlights? _pops;
    private readonly LumenSceneLayer? _hitEffectLayer;
    private readonly LumenSceneLayer? _scoreLayer;
    private string _scoreLayout = "solo";
    private string _scoreDrop = "add_score_l_mc";
    private string _rankClip = "scorerank_1p";
    private int _rank; // the score rank last shown
    private static readonly string[] HiddenScoreDropParts =
        ["add_score_l_mc", "base", "score", "scorerank_2p", "scorerank_1p", "add_score_r_2p_mc", "add_score_r_1p_mc", "high_score_anim"];
    private const int ScoreDropTicks = 32; // add_score_l_mc's "score" to its stop
    private int _segments = -1;

    private readonly IReadOnlyDictionary<string, string>? _wordlist;
    private readonly bool _english;
    private string NoteLanguage => _english ? "english_us" : "japanese"; // onp_all's own label names
    private readonly IReadOnlyList<long> _bests;
    private long _previousBest;

    public NijiiroLaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers, string gaugeRole, Func<int> gaugeSegments,
        NijiiroGameplaySkin.NijiiroFlights? pops, IReadOnlyList<long> bests, IReadOnlyDictionary<string, string>? wordlist,
        int creditSongs, bool english, LumenPlayer? sharedKusudama = null)
    {
        _creditSongs = creditSongs;
        _english = english;
        _wordlist = wordlist;
        _bests = bests;
        _gaugeSegments = gaugeSegments;
        _pops = pops;
        _hitEffectLayer = layers.Layer("lane_hit_effect");
        _scoreLayer = layers.Layer("score");
        LumenPlayer? movie(string role) => layers.Layer(role)?.Player;
        // Their clips exist from the first frame on.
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
        (_lane = movie("lane"))?.TryGotoLabel("", "solo", play: false);
        (_obi = movie("lane_obi"))?.TryGotoLabel("", "solo", play: false);
        _laneHit = movie("lane_hit");
        _laneHit?.TryGotoLabel("branch", "no_bunki", play: false);
        _branchEffect = movie("branch_effect");
        _branchEffect?.TryGotoLabel("", "wait", play: false);
        _laneHit?.TryGotoLabel("gogo", "normal", play: false);
        _laneHit?.TryGotoLabel("hit_effect", "hit_no", play: false);
        _hitEffect = movie("lane_hit_effect");
        if (_hitEffect is not null) _hitEffect.Hidden = _hitEffect.Resting = true; // only its copies show
        // tamashii_gage: one movie, the course's clear line by label, its bar main_<course>_1p.
        var course = gaugeRole switch
        {
            "gage_don_1p_easy" => "easy",
            "gage_don_1p_normal" => "normal",
            _ => "hard",
        };
        var dojo = gaugeRole == "gage_don_1p_dani";
        _gaugeClip = dojo ? "gauge_mc" : $"main_{course}_1p";
        _gauge = movie(gaugeRole);
        // Its intro plays to the label's stop.
        // AI battle's has none (nor a stop).
        _gauge?.TryGotoLabel("", dojo ? "dani_enso" : course + "_1p", play: !dojo && _gauge.Labels.ContainsKey("easy_2p"));
        if (dojo && movie("dani_enso") is { } panel && _gauge is not null)
            _dan = new NijiiroDanPanel(panel, movie("dan_rank"), _gauge, movie("between"), wordlist);
        foreach (var role in new[] { "gage_don_1p_easy", "gage_don_1p_normal", "gage_don_1p_hard" })
            if (role != gaugeRole && movie(role) is { } other)
                other.Hidden = true;
        _score = movie("score");
        _score?.TryGotoLabel("", "solo", play: false);
        _combo = movie("combo_number");
        if (_combo is not null) _combo.Hidden = true;
        _combo?.SetInstanceText("text/text_combo", wordlist?.GetValueOrDefault("combo") ?? "コンボ");
        // Don's speech bubble at a combo: each drum's own clip, still (and clear) until its "start".
        _bubble = movie("don_fukidashi");
        _bubble?.SetInstanceHidden("main_2p", true);
        _drum = movie("taiko");
        _songInfo = movie("song_info");
        // The long title slot (right-aligned) shows the title; the short centred one is not used.
        _songInfo?.SetInstanceHidden("text_song_title_center_mc", true);
        if ((_helpingHand = movie("papamama")) is not null)
        {
            _helpingHand.Hidden = true;
            foreach (var (clip, key) in new[] { ("window/window_title_mc/window_title_text", "enso_papamama_window_title"),
                ("window/window_text_mc/window_text", "enso_papamama_window_text"), ("text_mc/text_", "enso_papamama_text") })
                _helpingHand.SetInstanceText(clip, wordlist?.GetValueOrDefault(key) ?? "");
        }
        if ((_skip = movie("skip")) is not null)
            _skip.Hidden = true;
        _course = movie("course");
        _options = movie("option");
        // The end banner's eight versions are all placed: one shows at the song's end.
        _banner = movie("action_result");
        foreach (var version in Banners)
            _banner?.SetInstanceHidden(version, true);
        if (_banner is not null) _banner.Resting = true; // until song.ended
        // Dancers: three (or one) from the start, the others join and leave with the gauge.
        _dancers = movie("dance");
        if (_dancers is not null)
        {
            var versions = Enumerable.Range(1, 9).TakeWhile(n => _dancers.InstanceFrame($"pos0/Dancer{n}") is not null).Count();
            var troupe = Path.GetFileNameWithoutExtension(_dancers.Archive) ?? "";
            var random = RandomDancers.Contains(troupe);
            for (var slot = 0; slot < 5; slot++)
            {
                _dancerVariant[slot] = random ? Random.Shared.Next(versions) + 1 : slot < versions ? slot + 1 : 0;
                for (var variant = 1; variant <= versions; variant++)
                    _dancers.SetInstanceHidden($"pos{slot}/Dancer{variant}", variant != _dancerVariant[slot]);
                _dancers.SetInstanceHidden($"pos{slot}", true);
            }
            _dancersAsThree = random || troupe.StartsWith("dancer_", StringComparison.OrdinalIgnoreCase);
            callDancers(Dancers(_dancersAsThree, 0, 1));
        }
        // Go-Go's splash waits on "wait".
        _goGoSplash = movie("gogo_effect");
        _goGoSplash?.TryGotoLabel("", "wait", play: false);
        _donBackdrop = movie("donbg");
        _feverBackdrop = movie("bg_fever");
        _fever = movie("fever");
        // The high score glow is for beating the player's best.
        _score?.SetInstanceHidden("score/high_score_bg", true);
        _score?.SetInstanceHidden("score/kirakira", true);
        _score?.SetInstanceHidden("add_score_l_mc", true);
        // Each digit's light: hidden in play, as the game does (it lights them only for a counted-up effect).
        for (var digit = 1; digit <= 7; digit++)
            _score?.SetInstanceHidden($"score/digit{digit}/light", true);
        _namePlate = movie("player_name");
        // The roll dancers come out on a roll.
        _balloon = movie("action_fusen_1p");
        _balloon?.TryGotoLabel("main/don", "solo", play: false);
        // Two players share the first lane's ball; either lane's chart may be the one that has it.
        _kusudama = sharedKusudama ?? layers.Layer("action_kusudama")?.Player;
        // One picture flies over the backdrop for each hit on a roll.
        if (movie("renda") is { } rollEffect)
            _rollEffect = new(rollEffect, duet: false);
        // renda_number: hidden until a roll's first hit.
        _rollCounter = movie("renda_num");
        if (_rollCounter is not null) _rollCounter.Hidden = true;
    }

    private readonly NijiiroDanPanel? _dan;

    public void State(string name, LumenHostValue value)
    {
        _dan?.State(name, value);
        switch (name)
        {
            // Its window opens the song; the reminder stays.
            case "player.support" when _helpingHand is not null:
                _helpingHand.Hidden = !value.AsBoolean();
                _helpingHand.TryGotoFrame("", _helpingHandFrame = 0, play: true);
                break;
            case "play.score" when _score is not null:
                // score/digit1 is the ones; leading zeros blank.
                var score = (long)Math.Max(0, value.AsNumber());
                var hideGlow = _previousBest <= 0 || score <= _previousBest;
                _score.SetInstanceHidden("score/high_score_bg", hideGlow);
                _score.SetInstanceHidden("score/kirakira", hideGlow);
                // A score rank reached: its emblem slides in at the top left and leaves by itself. ponytail: not in a dan course
                // (its score spans several songs).
                var rank = Lua.NijiiroLuaScreen.ScoreRank(score);
                if (rank > _rank && _dan is null && _score.TryGotoLabel(_rankClip, "in", play: true))
                {
                    _score.Advance(LumenInputSnapshot.Empty);
                    _score.TryGotoLabel(_rankClip + "/scorerank_panel", $"rank_{rank}", play: false);
                }
                _rank = rank;
                for (var digit = 1; digit <= 7; digit++, score /= 10)
                    _score.TryGotoLabel($"score/digit{digit}", digit > 1 && score == 0 ? "none" : $"number_{score % 10}", play: true);
                break;
            case "play.combo":
                var combo = (int)value.AsNumber();
                if (combo > _comboNow && combo <= 5000 && NijiiroGameplaySkin.Calls(_courseNow, combo))
                    showBubble(combo);
                _comboNow = combo;
                if (_combo is not null) showCombo(combo);
                break;
            // The bar by segment; each segment filled flashes its glow once.
            case "play.gauge" when _gauge is not null && Math.Clamp(_gaugeSegments(), 0, 50) is var segments && segments != _segments:
                _gauge.SetInstanceText(_gaugeClip + "/clear_text/text", _wordlist?.GetValueOrDefault("clear") ?? "クリア");
                _gauge.TryGotoLabel(_gaugeClip == "gauge_mc" ? "gauge_mc/gauge_lamp_mc" : _gaugeClip, $"gage_{segments}", play: false);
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
                if (value.AsBoolean() && _goGoSplash?.TryGotoLabel("", "splash", play: true) == true)
                {
                    _goGoSplash.Advance(LumenInputSnapshot.Empty);
                    for (var jet = 1; jet <= 6; jet++)
                        _goGoSplash.TryGotoFrame($"splash{jet}", 0, play: true);
                }
                break;
            // The first value is where the song starts. From then on the lane changes to the route a check picked.
            case "play.branch" when Array.IndexOf(Routes, value.AsString()) is var route and >= 0 && route != _route:
                _laneHit?.TryGotoLabel("branch", _route < 0 ? "normal_start" : $"{RouteLabels[_route]}_{RouteLabels[route]}", play: true);
                if (_route >= 0)
                    _branchEffect?.TryGotoLabel("", route > _route ? "level_up" : "level_down", play: true);
                _route = route;
                branchTexts();
                break;
            // song_info: the title (both its slots: one right-aligned, one centred) and the genre's colour.
            case "song.title" when _songInfo is not null:
                _songInfo.SetInstanceText("text_song_title_mc/song_name", value.AsString());
                break;
            // The pill takes turns: the genre, "Song 1 / 3 Songs" (a credit's or a dan's).
            case "dan.song" when _songInfo is not null:
                songNumber((int)value.AsNumber(), _danSongs);
                break;
            case "song.stage" when _songInfo is not null && _dan is null && _creditSongs > 0 && value.Kind == LumenHostValueKind.Number:
                songNumber((int)value.AsNumber(), _creditSongs);
                break;
                void songNumber(int song, int songs)
                {
                    _songInfo.SetInstanceText("song_number/text_song_count", counted("attract_numberofsong_pre", "Song %s", song));
                    _songInfo.SetInstanceText("song_number/text_song_max", counted("attract_numberofstage_pre", "%s Songs", songs));
                    _songInfo.TryGotoLabel("", "loop", play: true);
                }
                string counted(string key, string fallback, int count) =>
                    (_wordlist?.GetValueOrDefault(key) ?? fallback).Replace("%s", count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Trim();
            // The pill's colour by label, its name in genre_name.
            case "song.genre" when _songInfo is not null && Genres.TryGetValue(value.AsString(), out var genre):
                _songInfo.TryGotoLabel("genre", genre.Label, play: false);
                var genreName = _wordlist?.GetValueOrDefault($"genre_{genre.Label}");
                _songInfo.SetInstanceText("genre_name_mc/genre_name", string.IsNullOrWhiteSpace(genreName) ? genre.Name : genreName);
                break;
            // Hits left: the balloon fills a stage at a time, its speech bubble counts down.
            case "play.balloon" when _balloon is not null && value.Kind == LumenHostValueKind.Number && (int)value.AsNumber() is var left and > 0
                && left != _longNoteLeft:
                var first = _longNoteLeft == 0;
                _longNoteLeft = left;
                _balloon.TryGotoLabel("main/fusen", $"geki_0{stage(left)}", play: true);
                if (!first)
                    _balloon.TryGotoLabel("main/fukidashi", "geki_hit", play: true);
                count(_balloon, "main/fukidashi", left, "number_");
                break;
            case "play.kusudama" when _kusudama is not null && value.Kind == LumenHostValueKind.Number && (int)value.AsNumber() is var ballLeft
                and > 0 && ballLeft != _longNoteLeft:
                _longNoteLeft = ballLeft;
                _longNoteHits = Math.Max(_longNoteHits, ballLeft); // both drums' hits on a shared ball
                // A hit only cracks the ball further, a stage at a time: its opening plays on under the hits.
                if (_ballStage != ballStage(ballLeft))
                    _kusudama.TryGotoLabel("main/kusudama_hit", $"geki_0{_ballStage = ballStage(ballLeft)}", play: true);
                count(_kusudama, "main/renda_counter", ballLeft, "number_");
                break;
            case "play.roll":
                showRoll(value.Kind == LumenHostValueKind.Number ? (int)value.AsNumber() : 0);
                break;
        }
    }

    private void branchTexts()
    {
        _laneHit?.Advance(LumenInputSnapshot.Empty);
        _branchEffect?.Advance(LumenInputSnapshot.Empty);
        // The game calls 玄人 "pro" and 達人 "expert".
        foreach (var (clip, key, fallback) in new[] { ("normal", "bunki_normal", "普通譜面"), ("pro", "bunki_pro", "玄人譜面"), ("expert", "bunki_expert", "達人譜面") })
            _laneHit?.SetInstanceText($"branch/{clip}_moji/{clip}_text", _wordlist?.GetValueOrDefault(key) ?? fallback);
        foreach (var (clip, key, fallback) in new[] { ("level_up", "bunki_up", "レベルアップ"), ("level_down", "bunki_down", "レベルダウン") })
            _branchEffect?.SetInstanceText(clip + "_text", _wordlist?.GetValueOrDefault(key) ?? fallback);
    }

    private string _rollLayout = "solo";
    private string _rollClip = "main_solo_mc";
    private string _balloonLayout = "solo";

    private void showRoll(int hits)
    {
        if (_rollCounter is not { } counter || hits == _roll)
            return;
        if (hits <= 0)
        {
            if (_roll > 0) counter.TryGotoLabel(_rollClip, "out", play: true);
            _roll = 0;
            return;
        }
        if (_roll == 0)
        {
            counter.Hidden = false;
            counter.TryGotoLabel("", _rollLayout, play: false);
            counter.Advance(LumenInputSnapshot.Empty);
        }
        // The fan opens once (hit) and stays open (held before out) until the roll ends; each hit pops the digits.
        if (_roll == 0)
            counter.TryGotoLabel(_rollClip, "hit", play: true);
        _roll = hits;
        var digits = Math.Min(hits, 999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (label, place) = digits.Length switch { 1 => ("renda_hit_1", "digit1"), 2 => ("renda_hit_10", "digit10"), _ => ("renda_hit_100", "digit100") };
        counter.TryGotoLabel($"{_rollClip}/renda_num", label, play: false);
        counter.Advance(LumenInputSnapshot.Empty);
        counter.SetInstanceText($"{_rollClip}/renda_num/text_renda", _wordlist?.GetValueOrDefault("renda") ?? "連打！！");
        // Every digit count's clips are placed: only this count's show.
        foreach (var (other, length) in new[] { ("digit1", 1), ("digit10", 2), ("digit100", 3) })
            for (var index = 0; index < length; index++)
                counter.SetInstanceHidden($"{_rollClip}/renda_num/{other}_{index}", other != place);
        for (var index = 0; index < digits.Length; index++)
            counter.TryGotoLabel($"{_rollClip}/renda_num/{place}_{index}", "number_" + digits[^(index + 1)], play: true);
    }

    // Holds the open fan on the frame before "out" while the roll goes on.
    private void holdRoll()
    {
        if (_roll <= 0 || _rollCounter is not { } counter || !counter.TryGetLabelFrame(_rollClip, "out", out var leave))
            return;
        if (counter.InstanceFrame(_rollClip) is { Frame: var frame } && frame >= leave - 1)
            counter.TryGotoFrame(_rollClip, leave - 1, play: false);
    }

    private void showBubble(int combo)
    {
        if (_bubble is null) return;
        _bubble.TryGotoLabel($"{_bubbleClip}/combo_num", $"combo{combo}", play: false);
        _bubble.Advance(LumenInputSnapshot.Empty);
        _bubble.SetInstanceText($"{_bubbleClip}/combo_num/text_mc/text_combo", _wordlist?.GetValueOrDefault("combo_fukidasi") ?? "コンボ！");
        _bubble.TryGotoLabel(_bubbleClip, "start", play: true);
    }

    // combo_num: level1..3 by the course's steps (hidden under the first), mc_digit<n> the n-digit number, digit_0 the ones.
    private void showCombo(int combo)
    {
        _combo!.Hidden = combo < _steps.Shown;
        if (combo < _steps.Shown)
            return;
        var level = combo >= _steps.Gold ? "level3" : combo >= _steps.Silver ? "level2" : "level1";
        _combo.TryGotoLabel("combo_num", level, play: false);
        _combo.Advance(LumenInputSnapshot.Empty);
        var digits = combo >= 1000 ? 4 : combo >= 100 ? 3 : combo >= 10 ? 2 : 1;
        var clip = $"combo_num/combo_{level}";
        var shown = digits switch { 4 => "mc_digit1000", 3 => "mc_digit100", 2 => "mc_digit10", _ => "mc_digit1" };
        foreach (var each in new[] { "mc_digit1", "mc_digit10", "mc_digit100", "mc_digit1000" })
            _combo.SetInstanceHidden($"{clip}/{each}", each != shown);
        for (var digit = 0; digit < digits; digit++, combo /= 10)
            _combo.TryGotoLabel($"{clip}/{shown}/digit_{digit}", $"number_{combo % 10}", play: true);
    }

    public void Item(string name, int index, LumenHostValue value)
    {
        _dan?.Item(name, index, value);
        if (name == "dan.songTitle") _danSongs = Math.Max(_danSongs, index + 1);
    }

    private int _danSongs;
    private readonly int _creditSongs;

    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments)
    {
        switch (name)
        {
            case "note.shown":
                shown(arguments[0].AsString() switch { "good" => TaikoHitResult.Great, "ok" => TaikoHitResult.Good, _ => TaikoHitResult.Miss },
                    arguments[1].AsBoolean(), arguments[2].AsString() == "ka");
                break;
            case "dan.songStart":
                _dan?.ShowSong();
                break;
            // side: left, right; part: don, ka. The drum lights its quarter, the target its ring.
            // The end banner: its version from the start, its words in the player's language (that language's clip started).
            case "song.ended" when _banner is not null:
                var cleared = arguments[0].AsBoolean();
                var (version, text) = !cleared ? ("failMc", "fail")
                    : !arguments[1].AsBoolean() ? ("successMc", "clear")
                    : (_allGreat ? "dondafullMc" : "fullcomboMc", "full");
                _banner.Resting = false;
                _banner.SetInstanceHidden(version, false);
                _banner.TryGotoLabel(version, "start", play: true);
                _banner.Advance(LumenInputSnapshot.Empty);
                NijiiroGameplaySkin.Localize(_banner, _english);
                _banner.Advance(LumenInputSnapshot.Empty);
                _banner.TryGotoLabel($"{version}/enso_{text}_lang/{text}_lang_{NijiiroGameplaySkin.LanguageLabel(_english)}", "start", play: true);
                break;
            case "balloon.started" when _balloon is not null:
                _longNoteHits = (int)arguments[0].AsNumber();
                _longNoteLeft = 0;
                _balloon.TryGotoLabel("main", "start", play: true);
                _balloon.TryGotoLabel("main/don", _balloonLayout, play: false);
                // The balloon count occupies the same space as the outgoing roll fan.
                if (_rollCounter is not null) _rollCounter.Hidden = true;
                break;
            // Burst: "break"; else "miss", its balloon at the stage it reached. The lane keeps the overlay up, Don in it,
            // while either plays (Breaking).
            case "balloon.ended" when _balloon is not null:
                var burst = arguments[0].AsBoolean();
                _balloon.TryGotoLabel("main", burst ? "break" : "miss", play: true);
                if (!burst)
                    _balloon.TryGotoLabel("main/missfusen", stage(_longNoteLeft) switch
                    {
                        5 => "geki05_miss",
                        4 => "geki04_miss",
                        3 => "geki_03_miss",
                        2 => "geki02_miss",
                        _ => "geki01_miss",
                    }, play: true);
                if (burst)
                    _balloon.TryGotoLabel("main/breakfusen", "breakstart", play: true);
                _longNoteLeft = 0;
                break;
            case "kusudama.started" when _kusudama is not null:
                _longNoteHits = (int)arguments[0].AsNumber();
                _longNoteLeft = 0;
                _ballStage = -1;
                _kusudamaClosing = false;
                // The other lane may have opened it already ("start" to the end of "hit").
                if (_kusudama.InstanceFrame("main") is not { Frame: >= 5 and < 33 })
                    _kusudama.TryGotoLabel("main", "start", play: true);
                NijiiroGameplaySkin.Localize(_kusudama, _english);
                showKatsu("main");
                break;
            case "kusudama.ended" when _kusudama is not null:
                var broke = arguments[0].AsBoolean();
                if (!Breaking(_kusudama)) // the other lane's end may play already
                {
                    // ponytail: always the big burst; when the game takes success_low is untraced.
                    var (clip, label) = broke ? ("kusudama_success_high", "start") : ("kusudama_miss", $"geki_0{ballStage(_longNoteLeft)}");
                    _kusudama.TryGotoLabel("main", broke ? "success_high" : "miss", play: true);
                    _kusudama.Advance(LumenInputSnapshot.Empty);
                    _kusudama.TryGotoLabel("main/" + clip, label, play: true);
                    showKatsu("main/" + clip);
                }
                _longNoteLeft = 0;
                _kusudamaClosing = true;
                break;
            // The points scored drop onto the score (add_score_l_mc): "+" then the number, digit1 the ones.
            case "score.added" when _scoreLayer is { } scoreLayer && _pops is not null:
                var points = (long)Math.Max(0, arguments[0].AsNumber());
                _pops.Pop(scoreLayer, ScoreDropTicks, drop =>
                {
                    drop.Advance(LumenInputSnapshot.Empty);
                    drop.TryGotoLabel("", _scoreLayout, play: false);
                    drop.Advance(LumenInputSnapshot.Empty);
                    foreach (var other in HiddenScoreDropParts)
                        drop.SetInstanceHidden(other, other != _scoreDrop);
                    var left = points;
                    var plus = false;
                    for (var digit = 1; digit <= 6; digit++, left /= 10)
                    {
                        var face = digit == 1 || left > 0 ? $"number_{left % 10}" : plus ? "none" : "plus";
                        plus |= face == "plus";
                        drop.TryGotoLabel($"{_scoreDrop}/digit{digit}", face, play: false);
                    }
                    drop.TryGotoLabel(_scoreDrop, "score", play: true);
                });
                break;
            case "drum.hit":
                var don = arguments[1].AsString() == "don";
                _drum?.TryGotoLabel(arguments[0].AsString() + (don ? "_don" : "_katsu"), "on", play: true);
                // An empty hit: a hit note's own flash (Shown) stands, whichever comes first.
                if (!_noteFlash)
                    _laneHit?.TryGotoLabel("effect", don ? "don_s" : "katsu_s", play: true);
                break;
        }
    }

    internal static string TitleLabel(int plate) => s_titlePlates.ElementAtOrDefault(plate) ?? s_titlePlates[0];

    // name_plate's title backgrounds, by a title's plate (shougou's rarity): in the movie's own order.
    private static readonly string[] s_titlePlates = ["wood", "rainbow", "gold", "purple", "ai_1", "ai_2", "ai_3", "ai_4", "onp_1",
        "toho_y22_qr", "toho_y22_1", "toho_y22_2", "toho_y22_3", "toho_y22_4", "toho_y22_5",
        "aprilfool_1", "aprilfool_2", "aprilfool_3", "aprilfool_4", "aprilfool_5", "aprilfool_6"];

    public void SetUpBoard(bool twoPlayers, int side, bool sharedVoltage, TaikoCourse course, bool dan)
    {
        _previousBest = _bests.ElementAtOrDefault(twoPlayers ? side : 0);
        if (twoPlayers)
        {
            _rollLayout = "duet";
            if (_rollEffect is { } effect) _rollEffect = new(effect.Movie, duet: true);
            _rollClip = "main_duet_mc";
            _balloonLayout = side == 0 ? "duet_player1" : "duet_player2";
            var label = side == 0 ? "duet1p" : "duet2p";
            _lane?.TryGotoLabel("", label, play: false);
            _obi?.TryGotoLabel("", label, play: false);
            _scoreDrop = side == 0 ? "add_score_l_mc" : "add_score_r_2p_mc";
            _scoreLayout = side == 0 ? "duet_player1" : "duet_player2";
            _rankClip = side == 0 ? "scorerank_1p" : "scorerank_2p";
            _score?.TryGotoLabel("", _scoreLayout, play: false);
            if (side == 1)
            {
                _bubble?.SetInstanceHidden("main_1p", true);
                _bubble?.SetInstanceHidden(_bubbleClip = "main_2p", false);
                if (_pops is not null) _pops.LowerLane = true;
                // AI battle's gauge has the 1P's clips only: the lanes' two are placed apart.
                if (_gauge?.Labels.ContainsKey(_gaugeClip["main_".Length..].Replace("_1p", "_2p", StringComparison.Ordinal)) == true)
                    _gaugeClip = _gaugeClip.Replace("_1p", "_2p", StringComparison.Ordinal);
                _gauge?.TryGotoLabel("", _gaugeClip["main_".Length..], play: _gauge.Labels.ContainsKey("easy_2p"));
            }
        }
        else if (_pops is not null)
            _pops.RightDrum = side == 1;
        if (_namePlate is not null)
            // Only AI battle tells a lane it shares: AI-Don's (Nijiiro has no Waiwai).
            if (_aiDon = sharedVoltage)
            {
                _lane?.TryGotoLabel("", "ai", play: false);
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
        _courseNow = course;
        // The drum's panel has the dojo's own look.
        if (dan) _obi?.TryGotoLabel("", "dani", play: false);
        var difficulty = dan ? "dani" : course switch
        {
            TaikoCourse.Easy => "easy",
            TaikoCourse.Normal => "normal",
            TaikoCourse.Hard => "hard",
            TaikoCourse.Oni => "mania",
            _ => "ura",
        };
        _course?.TryGotoLabel("course", difficulty, play: false);
        _course?.Advance(LumenInputSnapshot.Empty);
        _course?.SetInstanceText("course/text_mc/course_text", _wordlist?.GetValueOrDefault("course_" + difficulty) ?? "");
    }

    public void HideNameBoard(int side)
    {
    }

    public void ShowDanChallenge(LumenNativeSurfaceKey art)
    {
    }

    internal static IEnumerable<string> OptionLabels(TaikoPlayOptions options)
    {
        if (options.ScrollSpeed > 1)
            yield return FormattableString.Invariant($"speedx{options.ScrollSpeed:0.#}");
        if (options.Doron) yield return "doron";
        if (options.Abekobe) yield return "abekobe";
        if (options.Random == TaikoRandom.Kimagure) yield return "kimagure";
        if (options.Random == TaikoRandom.Detarame) yield return "detarame";
        if (options.NotePosition != 0) yield return "note_pos";
    }

    public void ShowOptions(TaikoPlayOptions options)
    {
        if (_options is null) return;
        _options.TryGotoLabel("", "enso_game", play: false);
        _options.Advance(LumenInputSnapshot.Empty);
        var slot = 0;
        foreach (var label in OptionLabels(options))
            _options.TryGotoLabel($"option/option{slot++}", label, play: false);
        while (slot < 5)
            _options.TryGotoLabel($"option/option{slot++}", "none", play: false);
    }

    public void Start(bool routes, int kusudamaPlayers, bool waiwai) => _kusudamaPlayers = kusudamaPlayers;

    // Katsu's place in the ball, off until two players share it.
    private void showKatsu(string clip)
    {
        if (_kusudamaPlayers > 1)
            _kusudama?.TryGotoLabel(clip + "/don_player2", "enable", play: false);
    }

    // The ball's stage as the game counts it: 5 untouched, 0 for the last hits.
    private int ballStage(int left) => Math.Min(5, left / Math.Max(1, _longNoteHits / 6));

    // The balloon's or kusudama's stage by hits left: 5 untouched .. 1 nearly burst.
    private int stage(int left) => _longNoteHits <= 0 ? 5 : Math.Clamp((int)Math.Ceiling(5.0 * left / _longNoteHits), 1, 5);

    // A counter's digit sets: digit1_1; digit10_1 (units), digit10_2 (tens); digit100_1..3. The set for the number's length shows.
    private static void count(LumenPlayer movie, string clip, int value, string prefix)
    {
        var digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (place, length) in new[] { ("digit1", 1), ("digit10", 2), ("digit100", 3) })
            for (var index = 1; index <= length; index++)
            {
                var path = $"{clip}/{place}_{index}";
                movie.SetInstanceHidden(path, length != digits.Length);
                if (length == digits.Length)
                    movie.TryGotoLabel(path, prefix + digits[length - index], play: true); // _1 is the units
            }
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
        holdRoll(); // once a tick
        foreach (var note in notes)
            face(note, _comboNow, beat);
        if (_kusudamaClosing && _kusudama is not null && !Breaking(_kusudama))
        {
            _kusudamaClosing = false;
            _kusudama.TryGotoLabel("main", "init", play: false);
        }
        dance();
        _rollEffect?.Tick();
    }

    /// <summary>Dancers on stage at a gauge value: three to five, or one to five, all five at the clear line.</summary>
    internal static int Dancers(bool asThree, int gauge, int clear) =>
        Math.Clamp(asThree ? 3 + gauge * 2 / clear : 1 + gauge * 4 / clear, asThree ? 3 : 1, 5);

    private string dancer(int slot) => $"pos{slot}/Dancer{_dancerVariant[slot]}";

    // A dancer comes on at once with its "in", and leaves with its "out".
    private void callDancers(int wanted)
    {
        if (_dancers is null) return;
        for (; _dancersOut < wanted; _dancersOut++)
        {
            if (_dancerVariant[_dancersOut] == 0) continue;
            _dancers.SetInstanceHidden($"pos{_dancersOut}", false);
            _dancers.TryGotoLabel(dancer(_dancersOut), "in", play: true);
            _dancerLeaving[_dancersOut] = false;
            _dancerFrame[_dancersOut] = 0;
        }
        while (_dancersOut > wanted)
        {
            if (_dancerVariant[--_dancersOut] == 0) continue;
            _dancers.TryGotoLabel(dancer(_dancersOut), "out", play: true);
            _dancerLeaving[_dancersOut] = true;
        }
    }

    // Once its entrance is over, a dancer falls in step with the centre one; one that has left is taken off.
    private void dance()
    {
        if (_dancers is null) return;
        for (var slot = 0; slot < 5; slot++)
        {
            if (_dancerVariant[slot] == 0 || slot >= _dancersOut && !_dancerLeaving[slot]
                || _dancers.InstanceFrame(dancer(slot)) is not { Frame: var frame })
                continue;
            if (_dancerLeaving[slot])
            {
                // "out" stops on its last frame.
                if (frame < _dancers.InstanceFrameCount(dancer(slot)) - 1) continue;
                _dancers.SetInstanceHidden($"pos{slot}", true);
                _dancerLeaving[slot] = false;
                continue;
            }
            _dancers.TryGetLabelFrame(dancer(slot), "dance", out var danceStart);
            var over = frame < _dancerFrame[slot]; // its loop starts over
            var entered = _dancerFrame[slot] < danceStart && frame >= danceStart;
            _dancerFrame[slot] = frame;
            if (!over && !entered) continue;
            if (slot > 0 && _dancers.InstanceFrame(dancer(0)) is { Frame: var centre } && centre >= danceStart && centre != frame)
                _dancers.TryGotoFrame(dancer(slot), _dancerFrame[slot] = centre, play: true);
        }
    }

    public void LongNoteFace(LumenPlayer note)
    {
        if (_rolls.TryGetValue(note, out var roll)) roll.Cool(); // once a tick
        face(note, _comboNow, _beat);
    }

    // Long notes are put on their face frame by LongNoteFace: their timeline does not play on.
    public int LongNoteSteps(LumenPlayer note, double beat) => 0;

    private bool _noteFlash; // a note was hit this tick

    private void shown(TaikoHitResult result, bool big, bool ka)
    {
        // The lane flashes yellow over the drum's colour when a note was hit.
        if (result != TaikoHitResult.Miss)
            _noteFlash = _laneHit?.TryGotoLabel("effect", ka ? "katsu_hit" : "don_hit", play: true) == true;
        _laneHit?.TryGotoLabel("hit_effect", (result, big) switch
        {
            (TaikoHitResult.Great, false) => "hit_ryo",
            (TaikoHitResult.Great, true) => "hit_dai_ryo",
            (TaikoHitResult.Good, false) => "hit_ka",
            (TaikoHitResult.Good, true) => "hit_dai_ka",
            (_, false) => "hit_huka",
            _ => "hit_dai_huka",
        }, play: true);
        if (_hitEffectLayer is not { } hitLayer || _pops is null)
            return;
        // The pop (origin) from its start, showing the judgement's clip (base's label).
        var face = (result, big) switch
        {
            (TaikoHitResult.Great, false) => "ryo",
            (TaikoHitResult.Great, true) => "ryoBig",
            (TaikoHitResult.Good, false) => "ka",
            (TaikoHitResult.Good, true) => "kaBig",
            _ => "fuka",
        };
        _pops.Pop(hitLayer, HitEffectTicks, pop =>
        {
            pop.Advance(LumenInputSnapshot.Empty);
            pop.GotoFrame(0, play: true);
            pop.TryGotoFrame("origin", 0, play: true);
            pop.TryGotoLabel("origin/base", face, play: false);
            pop.TryGotoLabel($"origin/base/{face}/language", NijiiroGameplaySkin.LanguageLabel(_english), play: false);
        });
    }

    // The backdrop shows the clear line, the dancers come and go with the gauge.
    public void Counted(TaikoNoteJudgement judgement, TaikoSoulGauge gauge)
    {
        if (judgement.StrongHitCompleted || judgement.Result is not { } result)
            return;
        _allGreat &= result == TaikoHitResult.Great;
        callDancers(Dancers(_dancersAsThree, gauge.Value, gauge.Clear));
        // donbg: normal or fever (clear line reached). Its miss labels, which dim it, are not used by the game.
        var state = gauge.State != TaikoGaugeState.BelowClear ? "fever" : "normal";
        if (state != _backdropState)
        {
            _donBackdrop?.TryGotoLabel("", $"{_backdropState}_{state}", play: true);
            _backdropState = state;
        }
        // As Green's: the stage changes at the clear line, the overlay comes at a full gauge.
        follow(_feverBackdrop, gauge.State != TaikoGaugeState.BelowClear, ref _clearShown);
        follow(_fever, gauge.State == TaikoGaugeState.Full, ref _fullShown);

        static void follow(LumenPlayer? movie, bool on, ref bool shown)
        {
            if (on == shown) return;
            shown = on;
            movie?.TryGotoLabel("", on ? "normal_fever" : "fever_normal", play: true);
        }
    }

    public void RollHit() => _rollEffect?.Hit();

    public void Tick()
    {
        _noteFlash = false;
        _dan?.Update();
        // The timeline has no script to loop by: past its end it goes on at "loop", not at the window again.
        if (_helpingHand is { Hidden: false } && _helpingHand.InstanceFrame("") is { Frame: var frame })
        {
            if (frame < _helpingHandFrame)
                _helpingHand.TryGotoLabel("", "loop", play: true);
            _helpingHandFrame = frame;
        }
    }

    // The panel comes in with a count of one, also when a wrong hit started the count over, and leaves at none.
    public void SongSkip(int hits)
    {
        if (_skip is null) return;
        _skip.Hidden = false;
        if (hits is 0 or 1)
            _skip.TryGotoLabel("skip_end", hits == 0 ? "out" : "in", play: true);
        if (hits > 0)
            _skip.TryGotoLabel("skip_end/skip_end_panel", $"count_{Math.Min(hits, 10)}", play: true);
        _skip.TryGotoLabel("skip_end/skip_end_panel/lang_skip_text", NijiiroGameplaySkin.LanguageLabel(_english), play: false);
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
