using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow;

/// <summary>One tick's input as the scenes see it.</summary>
/// <param name="Keys">The keyboard after scene remapping.</param>
/// <param name="DrumSide">The drum hit this tick: 0 left (D/F/J/K), 1 right (Z/X/C/V).</param>
/// <param name="Skip">Space: skips the boot screens.</param>
/// <param name="Escape">Escape went down this tick.</param>
internal readonly record struct FlowInput(SdlKeyboardSnapshot Keys, int? DrumSide, bool Skip, bool Escape);

/// <summary>
/// The game-side behaviour of one or more scenes: what happens as they are shown and left, each
/// tick, and what they draw. The shell calls these for the active scene only.
/// </summary>
internal abstract class FlowScene(GameShell shell)
{
    protected GameShell Shell { get; } = shell;

    /// <summary>The system indicators' mode while <paramref name="scene"/> is shown.</summary>
    public abstract ScreenKind ScreenFor(SceneId scene);

    /// <summary>A cabinet may read a card (or take one paired from the website) now.</summary>
    public virtual bool AcceptsCards => false;

    /// <summary>
    /// A movie of the scene is being loaded, before its first frame runs: publish what it should read from the start
    /// (the app's state is already on it). Enter comes once the whole scene is loaded.
    /// </summary>
    public virtual void Prepare(SceneId scene, Waddamburo.Lumen.Runtime.LumenPlayer movie)
    {
    }

    /// <summary>The scene was just loaded and is now active.</summary>
    public virtual void Enter(SceneId scene)
    {
    }

    /// <summary>The scene is about to be replaced.</summary>
    public virtual void Exit(SceneId scene)
    {
    }

    /// <summary>Remaps the keyboard before the scene sees it.</summary>
    public virtual SdlKeyboardSnapshot MapKeys(SdlKeyboardSnapshot keys) => keys;

    /// <summary>Advances the scene's movies by one tick.</summary>
    public virtual void Advance(LumenInputSnapshot input)
    {
        Shell.Active.Player.Advance(input);
        Shell.DonRenderer?.Advance();
    }

    /// <summary>The scene's own logic, once the movies have advanced (skipped while a transition is pending).</summary>
    public virtual void Tick(FlowInput input)
    {
    }

    /// <summary>The back button: the scene's movie steps back itself (true), or has no such step.</summary>
    public virtual bool Back() => false;

    /// <summary>The scene's movies read the pointer. Else a click is a don and a touch plays the touch drum.</summary>
    public virtual bool TakesPointer => Shell.Frontend.TakesPointer;

    /// <summary>At home, each tick: the rim (or arrow key) held down, left -1, right 1, neither 0. For a movie whose list scrolls while it is.</summary>
    public virtual void HoldRim(int direction)
    {
    }

    /// <summary>Per display frame (live input reaches only this callback).</summary>
    public virtual void UpdateFrame(SdlKeyboardSnapshot keys)
    {
    }

    /// <summary>A surface only this scene draws (a video); null: not its.</summary>
    public virtual RenderTextureId? ResolveOwn(LumenNativeSurfaceKey surface) => null;

    /// <summary>Something heavy opens on a worker: the background uploads wait.</summary>
    public virtual bool Preparing => false;

    /// <summary>One step of what the flow itself loads ahead; true once there is no more. The boot takes them in a row.</summary>
    public virtual bool LoadAhead() => true;

    /// <summary>The texture table <see cref="CreateSnapshot"/>'s quads index: the loaded scene's, unless the flow draws its own movies.</summary>
    public virtual RenderTextureId[] Textures(RenderTextureId[] scene) => scene;

    public virtual LumenRenderSnapshot CreateSnapshot(float interpolation) =>
        Shell.Active.Player.CreateRenderSnapshot(interpolation, buffer: Shell.SceneQuads);
}
