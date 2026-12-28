using Waddamburo.App.Home;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Sound;

namespace Waddamburo.App.Frontends;

/// <summary>
/// A game's frontend kept apart from the engine (docs/development/frontends.md, "Modules"): everything the shell asks of
/// it, so the app builds and runs without it. Its code is a folder of its own that the build may leave out; the engine
/// never names a type of it.
/// </summary>
internal abstract class FrontendModule
{
    public abstract FrontendKind Kind { get; }

    public abstract Frontend Frontend { get; }

    /// <summary>Why this frontend cannot start with these settings, in the player's language (null: it can).</summary>
    /// <param name="arcade">The settings it would start with.</param>
    /// <param name="full">Everything the player should set up, for the settings menu; else only what a start needs.</param>
    public abstract string? Problem(ArcadeSettings arcade, bool full);

    public abstract IScreenCompositions Screens { get; }

    public abstract ISkin CreateSkin();

    /// <summary>The folder of the game's loose movies (the texture upscaler goes through them); null: none.</summary>
    public virtual string? MovieRoot(ArcadeSettings arcade) => null;

    /// <summary>The game data Don-chan's models come from; null: no Don-chan.</summary>
    public virtual string? DonRoot(ArcadeSettings arcade) => null;

    /// <summary>This frontend's own movie packages, before the shared overlays'; null: none.</summary>
    public virtual string? PackageRoot => null;

    /// <summary>The frontend's sounds over <paramref name="skin"/>'s, which stand in for the names it lacks.</summary>
    public virtual ISoundSet Sounds(ArcadeSettings arcade, ISoundSet skin) => skin;

    /// <summary>Song Select's music, a file (null: none of its own).</summary>
    public virtual string? SelectMusic(ArcadeSettings arcade, bool aiBattle) => null;

    /// <summary>Don-chan is up (<see cref="GameShell.Don"/>): the frontend's screens and lanes may draw him.</summary>
    public virtual void SetUpDon(GameShell shell)
    {
    }

    /// <summary>The movie source is ready, nothing loaded yet: where the game's movies and art come from.</summary>
    public virtual void SetUpMovies(GameShell shell)
    {
    }

    /// <summary>The system indicators from the game's own movies; null: Waddamburo's.</summary>
    public virtual FrontendIndicators? Indicators(GameShell shell) => null;

    /// <summary>Which flow runs each scene.</summary>
    public abstract Dictionary<SceneId, FlowScene> Flows(GameShell shell, EntryFlow entry, SongSelectFlow songSelect, GameplayFlow gameplay,
        CalibrationFlow calibration, BenchmarkFlow benchmark);

    /// <summary>A loose movie read by a tool, outside the game's own loading: marked as the game would.</summary>
    public virtual void MovieRead(string path, LumenMovieContent content)
    {
    }
}

/// <summary>A frontend's own system indicators.</summary>
/// <param name="Definition">Their movies.</param>
/// <param name="Create">Drives the loaded movies.</param>
/// <param name="ResumeTimer">The countdown out of a paused song; null: Waddamburo's.</param>
internal sealed record FrontendIndicators(Func<SceneId, SceneDefinition> Definition, Func<LumenGameSceneInstance, ISystemIndicators> Create,
    ResumeTimer? ResumeTimer = null);

/// <summary>
/// The frontends built into this app. Each module's folder implements its partial method; without the folder the call
/// compiles to nothing (no reflection: the app must stay NativeAOT-compatible).
/// </summary>
internal static partial class FrontendModules
{
    public static IReadOnlyList<FrontendModule> All { get; } = find();

    public static FrontendModule? For(FrontendKind kind) => All.FirstOrDefault(module => module.Kind == kind);

    /// <summary>A loose movie read by a tool: whichever game it is from marks it.</summary>
    public static void MovieRead(string path, LumenMovieContent content)
    {
        foreach (var module in All)
            module.MovieRead(path, content);
    }

    private static List<FrontendModule> find()
    {
        var modules = new List<FrontendModule>();
        addNijiiro(modules);
        return modules;
    }

    static partial void addNijiiro(List<FrontendModule> modules);
}
