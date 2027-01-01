using Waddamburo.Catalog;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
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

    /// <summary>
    /// A screen of its own, before the game's window, that takes the game's data from the player's own dump: the settings
    /// with it, or null when it was closed without. Null: no such import, or not on this device.
    /// </summary>
    public virtual Func<ImportPlace, ArcadeSettings?>? Import => null;

    /// <summary>What Settings calls <see cref="Import"/>.</summary>
    public virtual string ImportLabel => "";

    /// <summary>The settings menu lists it (with why it can't start, if it can't).</summary>
    public virtual bool Offered => true;

    public abstract IScreenCompositions Screens { get; }

    public abstract ISkin CreateSkin();

    /// <summary>The folder of the game's loose movies (the texture upscaler goes through them); null: none.</summary>
    public virtual string? MovieRoot(ArcadeSettings arcade) => null;

    /// <summary>The game data Don-chan's models come from; null: no Don-chan.</summary>
    /// <param name="arcade">The settings.</param>
    /// <param name="installed">The one found in the game folder the app runs in.</param>
    public virtual string? DonRoot(ArcadeSettings arcade, string? installed) => null;

    /// <summary>This frontend's own movie packages, before the shared menus'; null: none.</summary>
    public virtual string? PackageRoot => null;

    /// <summary>The folder whose <c>shaders</c> its scripts use; null: none of its own.</summary>
    public virtual string? ShaderRoot => null;

    /// <summary>The game's sounds, under every sound pack (null: none, or none in <paramref name="soundRoot"/>).</summary>
    public virtual ISoundSet? GameSounds(string? soundRoot) => null;

    /// <summary>The sounds are up: what the game's screens play from its banks themselves.</summary>
    public virtual void SetUpSounds(GameSounds sounds)
    {
    }

    /// <summary>The frontend's sounds over <paramref name="skin"/>'s, which stand in for the names it lacks.</summary>
    public virtual ISoundSet Sounds(ArcadeSettings arcade, ISoundSet skin) => skin;

    /// <summary>Song Select's music, a file (null: none of its own).</summary>
    public virtual string? SelectMusic(ArcadeSettings arcade, bool aiBattle) => null;

    /// <summary>Don-chan is up (<see cref="GameShell.Don"/>): the frontend's screens and lanes may draw him.</summary>
    public virtual void SetUpDon(GameShell shell)
    {
    }

    /// <summary>The game closes: hooks the module keeps into it go (a restart is in the same process, and each would hold all of it).</summary>
    public virtual void Closed()
    {
    }

    /// <summary>The movie source is ready, nothing loaded yet: where the game's movies and art come from.</summary>
    public virtual void SetUpMovies(GameShell shell)
    {
    }

    /// <summary>The game's art outside its movies, from the player's data; null: none.</summary>
    public virtual IGameArt? Art(SdlApplication application, string fontPath, string dataRoot) => null;

    /// <summary>The game's art the shared overlays (games/shared/skin) wear: a package's textures by (assets, archive, movie); null: their own.</summary>
    public virtual Func<string, string, string, Func<string, int, LumenTextureContent?>?>? OverlayArt => null;

    /// <summary>What a game's movie calls, for the movie viewer (traced, not run); null: nothing.</summary>
    public virtual ILumenHostBinding? ViewerHost => null;

    /// <summary>The hosts of the game's own movies; null: Waddamburo's (our movies read the provider).</summary>
    public virtual IScreenHosts? Hosts(GameShell shell, GameFlowSession flow, SongCatalogSnapshot songs, Func<SongDescriptor, int[]> supportCounts) => null;

    /// <summary>The scene changes the entry asks for.</summary>
    public virtual IReadOnlyList<SceneTransitionRoute> Routes => EntryRoute;

    /// <summary>The entry's start, every frontend's: Song Select.</summary>
    public static IReadOnlyList<SceneTransitionRoute> EntryRoute { get; } =
        [new(FlowScenes.Entry, new LumenSceneRequest(1, 0, 0), FlowScenes.SongSelect)];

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

/// <summary>Where a module's import runs.</summary>
/// <param name="Settings">The settings as they are.</param>
/// <param name="Into">A phone's folder for the games' data, to copy (and convert) into; null: a dump is used where it is.</param>
/// <param name="Copies">Where a game copied from a paired PC goes.</param>
/// <param name="Library">A PC's folder to add as songs, picked in Settings › Games &amp; Songs; null: the game's own screens are wanted.</param>
internal sealed record ImportPlace(ArcadeSettings Settings, string? Into, string Copies, string? Library = null);

/// <summary>
/// The frontends built into this app. Each module's folder implements its partial method; without the folder the call
/// compiles to nothing (no reflection: the app must stay NativeAOT-compatible).
/// </summary>
internal static partial class FrontendModules
{
    public static IReadOnlyList<FrontendModule> All { get; } = find();

    public static FrontendModule? For(FrontendKind kind) => All.FirstOrDefault(module => module.Kind == kind);

    /// <summary>What a game's movie calls, for the movie viewer (null: no game built in).</summary>
    public static ILumenHostBinding? ViewerHost => All.Select(static module => module.ViewerHost).FirstOrDefault(static host => host is not null);

    /// <summary>A loose movie read by a tool: whichever game it is from marks it.</summary>
    public static void MovieRead(string path, LumenMovieContent content)
    {
        foreach (var module in All)
            module.MovieRead(path, content);
    }

    private static List<FrontendModule> find()
    {
        var modules = new List<FrontendModule>();
        addGreen(modules);
        addNijiiro(modules);
        return modules;
    }

    static partial void addGreen(List<FrontendModule> modules);

    static partial void addNijiiro(List<FrontendModule> modules);
}
