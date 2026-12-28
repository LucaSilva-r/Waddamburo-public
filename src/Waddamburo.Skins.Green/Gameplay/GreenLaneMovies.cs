using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Gameplay;

/// <summary>
/// A lane's game movies: their translators (skins/green/enso) hear the lane themselves; the notes and hidden effects are
/// here (GameplayGameMovies), and the backdrop (TaikoSkinPresentation).
/// </summary>
public sealed class GreenLaneMovies : ILaneMovies
{
    private readonly IReadOnlyDictionary<string, LumenSceneLayer> _layers;
    private readonly GameplayGameMovies _movies;
    private readonly TaikoSkinPresentation _backdrop;

    public GreenLaneMovies(IReadOnlyDictionary<string, LumenSceneLayer> layers)
    {
        _layers = layers;
        LumenPlayer? skin(string role) => layers.TryGetValue(role, out var layer) ? layer.Player : null;
        _movies = new GameplayGameMovies(layers["lane_obi"].Player, layers["lane_hit"].Player, layers["lane_hit_effect"].Player);
        // Waiwai has its own roll art and backdrop in place of the normal ones.
        _backdrop = new TaikoSkinPresentation(new(skin("chibi"), skin("donbg") ?? skin("donbg_w_00"),
            skin("dance"), skin("bg_fever"), skin("fever"), skin("renda") ?? skin("renda_w_00")));
    }

    public void SetHiddenVisuals(Game.Flow.GreenVisual hidden) => _movies.SetHiddenVisuals(hidden);

    public void State(string name, LumenHostValue value) => _movies.State(name, value);

    public void Item(string name, int index, LumenHostValue value) { }

    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments) => _movies.Event(name, arguments);

    public void SetUpBoard(bool twoPlayers, int side, bool sharedVoltage, TaikoCourse course, bool dan) { }

    // Traced call sequence; the name is host text (NameText).
    public void HideNameBoard(int side) => GuestNameBoard.Show(_layers["player_name"].Player, side, visible: false);

    public void ShowDanChallenge(LumenNativeSurfaceKey art) => GameplayGameMovies.ShowDanChallenge(_layers["dani_enso"].Player, art);

    public void ShowOptions(TaikoPlayOptions options) { }

    public void Start(bool routes, int kusudamaPlayers, bool waiwai) { }

    public void StartNotes(IEnumerable<LumenPlayer> notes) => GameplayGameMovies.StartNotes(notes);

    public void NoteFaces(IEnumerable<LumenPlayer> notes, double beat) => _movies.NoteFaces(notes, beat);

    public void LongNoteFace(LumenPlayer note) => _movies.LongNoteFace(note);

    public int LongNoteSteps(LumenPlayer note, double beat) => _movies.LongNoteSteps(note, beat);

    public void Counted(TaikoNoteJudgement judgement, TaikoSoulGauge gauge) => _backdrop.OnJudged(judgement, gauge);

    public void RollHit() => _backdrop.OnRollHit();

    public void Tick() { }

    public void FlashTarget() => _movies.FlashTarget();

    public void Shown(LumenPlayer note) => _movies.Shown(note);

    public void Sized(LumenPlayer note, float length) => _movies.Sized(note, length);

    public void Stepped(LumenPlayer note) => _movies.Stepped(note);

    public void Struck(LumenPlayer note) => _movies.Struck(note);

    public bool Breaking(LumenPlayer overlay) => _movies.Breaking(overlay);
}
