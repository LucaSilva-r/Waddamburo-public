namespace Waddamburo.Game.Flow;

/// <summary>Optional visuals in Green gameplay. The settings store the ones the player has hidden.</summary>
[Flags]
public enum GreenVisual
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

public enum GreenVisualPreset { Full, Simple, SuperSimple, Custom }

public sealed partial record ArcadeSettings
{
    // Green displays a Great hit as "Good" and a Good hit as "OK".
    private const GreenVisual SimpleVisuals = GreenVisual.HitRings | GreenVisual.Flights | GreenVisual.Great;
    public GreenVisualPreset VisualPreset { get; init; }
    public GreenVisual CustomHiddenVisuals { get; init; }
    public GreenVisual HiddenGreenVisuals => VisualPreset switch
    {
        GreenVisualPreset.Simple => SimpleVisuals,
        GreenVisualPreset.SuperSimple => SimpleVisuals | GreenVisual.Dancers | GreenVisual.Runners | GreenVisual.GoGo,
        GreenVisualPreset.Custom => CustomHiddenVisuals,
        _ => GreenVisual.None,
    };

    // Menu order and stable config names. ON always means visible.
    public static IEnumerable<(GreenVisual Visual, string Key)> GreenVisualOptions()
    {
        yield return (GreenVisual.Background, "green_show_background");
        yield return (GreenVisual.Stage, "green_show_stage");
        yield return (GreenVisual.Dancers, "green_show_dancers");
        yield return (GreenVisual.Crowd, "green_show_crowd");
        yield return (GreenVisual.Runners, "green_show_runners");
        yield return (GreenVisual.RollDancers, "green_show_roll_dancers");
        yield return (GreenVisual.CharacterBackdrop, "green_show_character_backdrop");
        yield return (GreenVisual.Character, "green_show_character");
        yield return (GreenVisual.GoGo, "green_show_gogo");
        yield return (GreenVisual.NoteMotion, "green_show_note_motion");
        yield return (GreenVisual.DrumLights, "green_show_drum_lights");
        yield return (GreenVisual.Flashes, "green_show_flashes");
        yield return (GreenVisual.HitRings, "green_show_hit_rings");
        yield return (GreenVisual.Flights, "green_show_flights");
        yield return (GreenVisual.NoteText, "green_show_note_text");
        yield return (GreenVisual.Bars, "green_show_bars");
        yield return (GreenVisual.Great, "green_show_great");
        yield return (GreenVisual.Good, "green_show_good");
        yield return (GreenVisual.Miss, "green_show_miss");
        yield return (GreenVisual.ScorePopups, "green_show_score_popups");
        yield return (GreenVisual.Combo, "green_show_combo");
        yield return (GreenVisual.RollCount, "green_show_roll_count");
        yield return (GreenVisual.GaugeFire, "green_show_gauge_fire");
        yield return (GreenVisual.Gauge, "green_show_gauge");
        yield return (GreenVisual.Board, "green_show_board");
        yield return (GreenVisual.Nameplate, "green_show_nameplate");
        yield return (GreenVisual.SongInfo, "green_show_song_info");
        yield return (GreenVisual.Banner, "green_show_banner");
        yield return (GreenVisual.CutIns, "green_show_cut_ins");
    }

    public bool Shows(GreenVisual visual) => (HiddenGreenVisuals & visual) == 0;

    public ArcadeSettings WithVisibility(GreenVisual visual, bool show) => this with
    {
        VisualPreset = GreenVisualPreset.Custom,
        CustomHiddenVisuals = show ? HiddenGreenVisuals & ~visual : HiddenGreenVisuals | visual,
    };
}
