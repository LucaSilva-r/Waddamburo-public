using Waddamburo.Game.Flow;

namespace Waddamburo.App.Frontends;

/// <summary>
/// What a frontend is made of and offers (docs/development/frontends.md): the code asks for a feature or a kind of
/// content, never which frontend runs. Picked by config.cfg's frontend at start.
/// </summary>
/// <param name="Name">The frontend identifier.</param>
/// <param name="GameMovies">The game's movies may load (else packages only, a missing one a placeholder).</param>
/// <param name="GameSounds">The game's sounds, jingles and screen sounds may play (else our pack only).</param>
/// <param name="Mascot">Don-chan: the 3D Don on the stands and lanes (Green's don3d, or Nijiiro's model folder).</param>
/// <param name="Attract">An attract loop between sessions (else who's playing and the entry).</param>
/// <param name="Waiwai">Two players play Waiwai (else side by side).</param>
/// <param name="AiBattle">AI battle is offered.</param>
/// <param name="Rewards">Don Medals, the reward shop and "New rewards".</param>
/// <param name="ScriptedScreens">Boot, entry, Song Select and results are Nijiiro's Lua scenes (NijiiroSceneFlow).</param>
internal sealed record Frontend(string Name, bool GameMovies, bool GameSounds, bool Mascot, bool Attract, bool Waiwai, bool AiBattle,
    bool Rewards, bool ScriptedScreens = false)
{
    /// <summary>The stage stays 16:9 whatever the window's shape (the game's art is made for it): Green's, Nijiiro's.</summary>
    public bool FixedStage => GameMovies || ScriptedScreens;

    /// <summary>Settings, scores, search and notices in the Green-styled overlay package (skins/green): Green's, Nijiiro's.</summary>
    public bool GreenOverlays => GameMovies || ScriptedScreens;

    /// <summary>Song Select lists every library in one tree; else (the games' own) one at a time, with folders to the others.</summary>
    public bool LibraryTree => !GameMovies && !ScriptedScreens;

    /// <summary>"Waddamburo vX.Y.Z" stays in a corner: on any game's screens, so nobody takes them for the original game.</summary>
    public bool VersionMark => Name != "waddamburo";

    public static Frontend Green { get; } = new("green", GameMovies: true, GameSounds: true, Mascot: true, Attract: true, Waiwai: true,
        AiBattle: true, Rewards: true);

    public static Frontend Waddamburo { get; } = new("waddamburo", GameMovies: false, GameSounds: false, Mascot: false, Attract: false,
        Waiwai: false, AiBattle: false, Rewards: false);

    public static Frontend Nijiiro { get; } = new("nijiiro", GameMovies: false, GameSounds: false, Mascot: true, Attract: false,
        Waiwai: false, AiBattle: false, Rewards: false, ScriptedScreens: true);

    public static Frontend For(ArcadeSettings settings) => settings.Frontend switch
    {
        FrontendKind.Waddamburo => Waddamburo,
        FrontendKind.Nijiiro => Nijiiro,
        _ => Green,
    };
}
