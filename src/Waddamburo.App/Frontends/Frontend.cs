using Waddamburo.Game.Flow;

namespace Waddamburo.App.Frontends;

/// <summary>
/// What a frontend is made of and offers (docs/development/frontends.md): the code asks for a feature or a kind of
/// content, never which frontend runs. Picked by config.cfg's frontend at start.
/// </summary>
/// <param name="Name">The frontend identifier.</param>
/// <param name="GameMovies">The game's movies may load (else packages only, a missing one a placeholder). Only that: how its
/// screens behave is asked by the properties below.</param>
/// <param name="GameSounds">The game's sounds, jingles and screen sounds may play (else our pack only).</param>
/// <param name="Mascot">Don-chan: the 3D Don on the stands and lanes (Green's don3d, or Nijiiro's model folder).</param>
/// <param name="Attract">An attract loop between sessions (else who's playing and the entry).</param>
/// <param name="Waiwai">Two players play Waiwai (else side by side).</param>
/// <param name="AiBattle">AI battle is offered.</param>
/// <param name="Rewards">Don Medals, the reward shop and "New rewards".</param>
/// <param name="ScriptedScreens">Boot, entry, Song Select and results are the game's own scripted scenes, run by its module's flows.</param>
internal sealed record Frontend(string Name, bool GameMovies, bool GameSounds, bool Mascot, bool Attract, bool Waiwai, bool AiBattle,
    bool Rewards, bool ScriptedScreens = false)
{
    // What the screens expect of the engine. A skin of ours gets the defaults.

    /// <summary>Its screens take the pointer, and Backspace steps back on them. Else a click is a don, and a touch plays the
    /// touch drum. A flow may say otherwise for a screen of its own (<c>FlowScene.TakesPointer</c>).</summary>
    public bool TakesPointer { get; init; } = true;

    /// <summary>Its screens draw their own corner buttons (back, search, scores, notices). Else the engine draws them: without
    /// either a touch screen has no way out of a menu.</summary>
    public bool CornerButtons { get; init; } = true;

    /// <summary>The player rearranges its gameplay screen: layouts and their editor, the 4:3 squeeze, hidden visuals (else its
    /// movies lay themselves out for any screen).</summary>
    public bool Layouts => LayoutRules is not null;

    /// <summary>What of that is the game's own (null: it has none of it).</summary>
    public LayoutRules? LayoutRules { get; init; }

    /// <summary>A second player joining in Song Select goes through the entry (else a hit of the other drum joins right there).</summary>
    public bool JoinsThroughEntry { get; init; }

    /// <summary>Song Select comes back on the song's closed folder and opens it from there, and a song counts as under the
    /// cursor only once the movie says so (<c>songFocused</c>).</summary>
    public bool FolderFirst { get; init; }

    /// <summary>The arcade score (the arcade_score setting) goes by Nijiiro's rules: one value a note, for songs of any library.</summary>
    public bool NoteScores { get; init; }

    /// <summary>The random song is a board of Song Select's list itself (else in a folder).</summary>
    public bool RollBoard { get; init; }

    /// <summary>The stage stays 16:9 whatever the window's shape (the game's art is made for it): Green's, Nijiiro's.</summary>
    public bool FixedStage => GameMovies || ScriptedScreens;

    /// <summary>Settings, scores, search and notices from the shared menus (games/shared/skin): Green's, Nijiiro's.</summary>
    public bool SharedMenus => GameMovies || ScriptedScreens;

    /// <summary>Song Select lists every library in one tree; else (the games' own) one at a time, with folders to the others.</summary>
    public bool LibraryTree => !GameMovies && !ScriptedScreens;

    /// <summary>"waddamburo vX.Y.Z" stays in a corner: on any game's screens, so nobody takes them for the original game.</summary>
    public bool VersionMark => Name != "waddamburo";

    public static Frontend Waddamburo { get; } = new("waddamburo", GameMovies: false, GameSounds: false, Mascot: false, Attract: false,
        Waiwai: false, AiBattle: false, Rewards: false);

    /// <summary>The game's module's; a game this app was built without leaves Waddamburo's.</summary>
    public static Frontend For(ArcadeSettings settings) => FrontendModules.For(settings.Frontend)?.Frontend ?? Waddamburo;
}

/// <summary>A game's gameplay layouts and visuals. Its layouts have folders and settings of their own: the games' screens are
/// built differently, so a layout made for one would be wrong on the other.</summary>
/// <param name="Folder">The layouts' folder in modcharts (two players': with "-2p").</param>
/// <param name="FourThree">The built-in 4:3 screen.</param>
/// <param name="Visuals">The visuals its screen has, which the player may hide.</param>
internal sealed record LayoutRules(string Folder, Waddamburo.Editor.EffectsEditorSession.FourThreePlace FourThree, GameplayVisual Visuals);
