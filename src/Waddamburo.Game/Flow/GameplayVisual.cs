namespace Waddamburo.Game.Flow;

/// <summary>Optional visuals of a game's gameplay screen (Green's, Nijiiro's). The settings store the ones the player has hidden.</summary>
[Flags]
public enum GameplayVisual
{
    None = 0,
    Background = 1 << 0,
    Stage = 1 << 1,
    Dancers = 1 << 2,
    Crowd = 1 << 3,
    Runners = 1 << 4,
    RollDancers = 1 << 5,
    CharacterBackdrop = 1 << 6,
    Character = 1 << 7,
    GoGo = 1 << 8,
    Flashes = 1 << 9,
    HitRings = 1 << 10,
    Flights = 1 << 11,
    NoteText = 1 << 12,
    Bars = 1 << 13,
    Great = 1 << 14,
    Good = 1 << 15,
    Miss = 1 << 16,
    ScorePopups = 1 << 17,
    Combo = 1 << 18,
    RollCount = 1 << 19,
    GaugeFire = 1 << 20,
    Gauge = 1 << 21,
    Board = 1 << 22,
    Nameplate = 1 << 23,
    SongInfo = 1 << 24,
    Banner = 1 << 25,
    CutIns = 1 << 26,
    NoteMotion = 1 << 27,
    DrumLights = 1 << 28,
}

public enum GameplayVisualPreset { Full, Simple, SuperSimple, Custom }

/// <summary>A game's visuals as the player chose them: a preset, and the switches of the custom one.</summary>
public readonly record struct VisualChoice(GameplayVisualPreset Preset, GameplayVisual CustomHidden)
{
    // The games display a Great hit as "Good" and a Good hit as "OK".
    private const GameplayVisual Simple = GameplayVisual.HitRings | GameplayVisual.Flights | GameplayVisual.Great;

    public GameplayVisual Hidden => Preset switch
    {
        GameplayVisualPreset.Simple => Simple,
        GameplayVisualPreset.SuperSimple => Simple | GameplayVisual.Dancers | GameplayVisual.Runners | GameplayVisual.GoGo,
        GameplayVisualPreset.Custom => CustomHidden,
        _ => GameplayVisual.None,
    };
}

public sealed partial record ArcadeSettings
{
    public VisualChoice GreenVisuals { get; init; }
    public VisualChoice NijiiroVisuals { get; init; }

    /// <summary>The running frontend's.</summary>
    public VisualChoice Visuals => NijiiroFrontend ? NijiiroVisuals : GreenVisuals;
    public GameplayVisual HiddenVisuals => Visuals.Hidden;

    public ArcadeSettings WithVisuals(VisualChoice visuals) =>
        NijiiroFrontend ? this with { NijiiroVisuals = visuals } : this with { GreenVisuals = visuals };

    // Menu order and stable config names (Nijiiro's: nijiiro_ for green_). ON always means visible.
    public static IEnumerable<(GameplayVisual Visual, string Key)> VisualOptions()
    {
        yield return (GameplayVisual.Background, "green_show_background");
        yield return (GameplayVisual.Stage, "green_show_stage");
        yield return (GameplayVisual.Dancers, "green_show_dancers");
        yield return (GameplayVisual.Crowd, "green_show_crowd");
        yield return (GameplayVisual.Runners, "green_show_runners");
        yield return (GameplayVisual.RollDancers, "green_show_roll_dancers");
        yield return (GameplayVisual.CharacterBackdrop, "green_show_character_backdrop");
        yield return (GameplayVisual.Character, "green_show_character");
        yield return (GameplayVisual.GoGo, "green_show_gogo");
        yield return (GameplayVisual.NoteMotion, "green_show_note_motion");
        yield return (GameplayVisual.DrumLights, "green_show_drum_lights");
        yield return (GameplayVisual.Flashes, "green_show_flashes");
        yield return (GameplayVisual.HitRings, "green_show_hit_rings");
        yield return (GameplayVisual.Flights, "green_show_flights");
        yield return (GameplayVisual.NoteText, "green_show_note_text");
        yield return (GameplayVisual.Bars, "green_show_bars");
        yield return (GameplayVisual.Great, "green_show_great");
        yield return (GameplayVisual.Good, "green_show_good");
        yield return (GameplayVisual.Miss, "green_show_miss");
        yield return (GameplayVisual.ScorePopups, "green_show_score_popups");
        yield return (GameplayVisual.Combo, "green_show_combo");
        yield return (GameplayVisual.RollCount, "green_show_roll_count");
        yield return (GameplayVisual.GaugeFire, "green_show_gauge_fire");
        yield return (GameplayVisual.Gauge, "green_show_gauge");
        yield return (GameplayVisual.Board, "green_show_board");
        yield return (GameplayVisual.Nameplate, "green_show_nameplate");
        yield return (GameplayVisual.SongInfo, "green_show_song_info");
        yield return (GameplayVisual.Banner, "green_show_banner");
        yield return (GameplayVisual.CutIns, "green_show_cut_ins");
    }

    public bool Shows(GameplayVisual visual) => (HiddenVisuals & visual) == 0;

    public ArcadeSettings WithVisibility(GameplayVisual visual, bool show) =>
        WithVisuals(new(GameplayVisualPreset.Custom, show ? HiddenVisuals & ~visual : HiddenVisuals | visual));
}
