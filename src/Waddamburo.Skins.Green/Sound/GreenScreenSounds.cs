namespace Waddamburo.Skins.Green.Sound;

/// <summary>
/// The game's screens' sound controllers over its sound tree (its movies ask for bank cues), and the screen's music, one
/// track at a time (the engine's: a name, looped or not; stopped with a fade or at once).
/// </summary>
public sealed class GreenScreenSounds(GreenSounds green, Action<string, bool> startMusic, Action<TimeSpan?> stopMusic)
{
    public GreenSounds Green { get; } = green;
    public AttractSounds Attract { get; } = new(green);
    public FrontendSounds Frontend { get; } = new(green);
    public RewardShopSounds RewardShop { get; } = new(green, startMusic);

    public void StopMusic(TimeSpan? fade = null) => stopMusic(fade);
}
