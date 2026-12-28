using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Gameplay;

/// <summary>
/// What is left of one drum's gameplay movies' driving in C#: the notes (their combo faces, and the long notes' own calls:
/// level01, SetWidth, OnUpdate, HitAction), which the engine makes and steps many of a frame, and the player's hidden
/// effects inside the movies. Everything the lane tells its other movies goes through their translators
/// (games/green/skin/enso); the game's flight pool is TaikoHitFlights beside this.
/// </summary>
public sealed class GameplayGameMovies(LumenPlayer board, LumenPlayer target, LumenPlayer judgement) : ITaikoLongNoteMovies
{
    private static readonly string[] DrumLights = ["taiko/left_don", "taiko/right_don", "taiko/left_katsu", "taiko/right_katsu"];
    private GreenVisual? _hidden;
    private GreenVisual _word;
    private int _combo;
    private int faceCombo => _hidden?.HasFlag(GreenVisual.NoteMotion) == true ? 0 : _combo;

    public void SetHiddenVisuals(GreenVisual hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        // These effects share a movie with the hit target. The target itself must stay visible.
        target.SetInstanceHidden("hit_effect", hidden.HasFlag(GreenVisual.HitRings));
        target.SetInstanceHidden("effect", hidden.HasFlag(GreenVisual.Flashes));
        target.SetInstanceHidden("gogo", hidden.HasFlag(GreenVisual.GoGo));
        judgement.Hidden = (hidden & _word) != 0;
        foreach (var light in DrumLights) board.SetInstanceHidden(light, hidden.HasFlag(GreenVisual.DrumLights));
    }

    /// <summary>The game's dan panel: a challenge course's level art in its corner.</summary>
    public static void ShowDanChallenge(LumenPlayer panel, LumenNativeSurfaceKey art) => game(panel)?.SetNativeFill("challenge_lv_mini", art);

    /// <summary>The movie when it is the game's; one of ours: null.</summary>
    private static LumenPlayer? game(LumenPlayer? movie) => movie is { UsesProvider: true, Translated: false } ? null : movie;

    /// <summary>A state of the lane changed (or is told for the first time).</summary>
    public void State(string name, LumenHostValue value)
    {
        if (name == "play.combo") _combo = (int)value.AsNumber();
    }

    /// <summary>Something happened on the lane.</summary>
    public void Event(string name, ReadOnlySpan<LumenHostValue> arguments)
    {
        if (name != "note.shown") return;
        // The player may hide each judgement's word.
        _word = arguments[0].AsString() switch { "good" => GreenVisual.Great, "ok" => GreenVisual.Good, _ => GreenVisual.Miss };
        judgement.Hidden = (_hidden.GetValueOrDefault() & _word) != 0;
    }

    // The game's long notes (onp_renda, onp_fusen, onp_kusudama and the roll texts): a new one starts on level01; a
    // roll's body and text are sized with SetWidth every tick; each frame played is followed by OnUpdate (the movie
    // lays its tail out there); each hit on a roll is a HitAction.
    public void Shown(LumenPlayer note)
    {
        if (game(note) is { } movie && !movie.TryGotoLabel("", "level01"))
            throw new InvalidDataException("Long-note movie has no initial note state.");
    }

    public void Sized(LumenPlayer note, float length)
    {
        if (game(note) is { } movie) call(movie, "SetWidth", number(length));
    }

    public void Stepped(LumenPlayer note)
    {
        if (game(note) is { } movie && movie.HasCallback("OnUpdate")) call(movie, "OnUpdate");
    }

    public void Struck(LumenPlayer note)
    {
        if (game(note) is { } movie) call(movie, "HitAction");
    }

    // The game's kusudama root stops right after EndResult; its 'kusudama' clip then plays the break
    // (ResultHigh/Low/Miss) and stops once the ball has faded out.
    public bool Breaking(LumenPlayer overlay) => game(overlay)?.IsInstancePlaying("kusudama") == true;

    /// <summary>The target's hit ring (a GOOD's), alone: no judgement, combo or score (the audio calibration).</summary>
    public void FlashTarget() => game(target)?.TryGotoLabel("hit_effect", "hit_ryo");

    /// <summary>The game's note movies start on their first face (ours pick their own from play.combo).</summary>
    public static void StartNotes(IEnumerable<LumenPlayer> notes)
    {
        foreach (var note in notes)
            if (game(note) is { } movie && !movie.TryGotoLabel("", "level01"))
                throw new InvalidDataException("Gameplay note movie is missing its initial state.");
    }

    /// <summary>The game's note movies on their combo face at <paramref name="beat"/>'s phase, once a tick (TaikoNoteFaces).</summary>
    public void NoteFaces(IEnumerable<LumenPlayer> notes, double beat)
    {
        foreach (var note in notes)
            if (game(note) is { } movie) TaikoNoteFaces.Show(movie, faceCombo, beat);
    }

    /// <summary>A long note of the game's on its combo face.</summary>
    public void LongNoteFace(LumenPlayer note)
    {
        if (game(note) is { } movie) TaikoNoteFaces.ShowTier(movie, faceCombo);
    }

    /// <summary>Frames a long note plays this tick: the game's keep their face at the beat's phase, ours play one.</summary>
    public int LongNoteSteps(LumenPlayer note, double beat) =>
        game(note) is { } movie ? TaikoNoteFaces.LongNoteSteps(movie, faceCombo, beat) : 1;

    private static LumenHostValue number(double value) => LumenHostValue.FromNumber(value);

    private static void call(LumenPlayer movie, string name, params LumenHostValue[] arguments)
    {
        if (!movie.TryInvokeCallback(name, arguments))
            throw new InvalidDataException($"Gameplay movie is missing its {name} callback.");
    }
}
