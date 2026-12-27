using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// A skin movie drawing one of the engine's overlays (the notices, the settings): the engine decides what shows and
/// takes the input, the movie only draws what is published to it. Each change is a new revision the movie answers
/// once drawn; one left unanswered for half a second (a script that stopped, a movie that draws nothing) fails it for
/// good, and the engine's built-in look is back.
/// </summary>
internal abstract class SkinOverlayMovie
{
    // Ticks a revision may wait for its answer.
    private const int Patience = 30;

    private readonly Action<LumenRenderSnapshot, List<RenderQuad>> _compose;
    private readonly string _revisionName, _what;
    private int _revision, _answered, _waited;
    private string _key = "";

    /// <param name="scene">The skin's overlay movie, loaded.</param>
    /// <param name="compose">Turns the movie's drawing into quads.</param>
    /// <param name="revision">The state the movie redraws on when it grows.</param>
    /// <param name="drawn">The request the movie answers a revision with.</param>
    /// <param name="what">The overlay's name, for the notice shown when the movie stops answering.</param>
    /// <param name="scope">The screen its requests are of (WdNames), <paramref name="drawn"/> its answer among them.</param>
    protected SkinOverlayMovie(LumenGameSceneInstance scene, Action<LumenRenderSnapshot, List<RenderQuad>> compose,
        string scope, string revision, string drawn, string what)
    {
        Scene = scene;
        _compose = compose;
        (_revisionName, _what) = (revision, what);
        Requests = new WdRequests(scope).Handle(drawn, arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } answered])
                return $"{drawn} takes the revision drawn";
            _answered = Math.Max(_answered, (int)answered.AsNumber());
            return null;
        });
        Requests.Install([Player]);
        Player.Publish(revision, LumenHostValue.FromNumber(_revision = 1));
    }

    /// <summary>A movie of the indicator archive, <c>indicator/&lt;name&gt;/</c>.</summary>
    public static SceneDefinition Definition(string name) => new(SceneDefinition.CurrentVersion, new SceneId(name), [
        new SceneLayerDefinition("indicator/packeddata.ddp", $"{name}/{name}.lm", LumenMatrix.Identity, LayerRoles.SystemIndicators),
    ]);

    public LumenGameSceneInstance Scene { get; }

    protected WdRequests Requests { get; }

    protected LumenPlayer Player => Scene.Player.Layers[0].Player;

    /// <summary>The movie stopped answering: the engine draws its built-in look.</summary>
    public bool Failed { get; private set; }

    /// <summary>Not drawn now (nothing of it is up); an answer isn't waited for meanwhile.</summary>
    public bool Hidden { get; set; }

    /// <summary>Said once when the movie fails.</summary>
    public Action? OnFailed { get; set; }

    /// <summary>A new revision when <paramref name="key"/> (what shows, as text) changed.</summary>
    protected void Changed(string key)
    {
        if (key == _key)
            return;
        _key = key;
        _waited = 0;
        Player.Publish(_revisionName, LumenHostValue.FromNumber(++_revision));
    }

    protected int Revision => _revision;
    protected int Answered => _answered;

    // Script errors that mean the movie isn't doing what it was written to (it may still answer): a call to a function
    // that isn't there, a runaway loop, a broken stack. A method called on nothing (clip.removeMovieClip() on a clip
    // that's gone) does nothing in Flash and is no failure.
    private static readonly string[] Broken = ["LUM_AVM_CALL_UNRESOLVED", "LUM_AVM_CONSTRUCTOR_UNRESOLVED",
        "LUM_AVM_STACK_UNDERFLOW", "LUM_AVM_CALL_LIMIT", "LUM_ACTION_LIMIT", "LUM_HOST_CALL_FAILED"];
    private int _ticks, _unseen;

    /// <summary>One tick: the movie plays; an answer overdue, or a script error, fails it.</summary>
    public void Advance()
    {
        if (Failed)
            return;
        // Out of sight a second, its last revision drawn: it rests until it shows or has something new to draw.
        _unseen = Hidden && _answered >= _revision ? _unseen + 1 : 0;
        if (_unseen > 60)
            return;
        // The interface size (app scope): an overlay that lays out rows by script fits fewer when it grows.
        Player.Publish("ui.scale", LumenHostValue.FromNumber(Math.Round(Home.OverlayMenu.Scale, 3))); // Green's too
        Player.Publish("stage.width", LumenHostValue.FromNumber(Waddamburo.Lumen.Rendering.LumenStage.Width));
        Player.Publish("ui.top", LumenHostValue.FromNumber(Waddamburo.Platform.Sdl.TouchDrum.TopTaken));
        for (var side = 0; side < 2; side++) // the overlays are the session's too (a guest's leaderboard has one list)
            Player.Publish("player.guest", LumenHostValue.FromBoolean(TaikoGuest.Profiles[side]?.Token is null), side + 1);
        Player.Advance();
        // ponytail: the diagnostics are copied out, so they are read twice a second, not every tick.
        if (++_ticks % 30 == 0 && Player.Diagnostics.FirstOrDefault(static diagnostic => Broken.Contains(diagnostic.Code)) is { } broken)
        {
            fail($"its script failed ({broken.Message})");
            return;
        }
        if (Hidden || _answered >= _revision || ++_waited <= Patience)
            return;
        // What its script said, if anything: the likely reason.
        var said = string.Join("; ", Player.Diagnostics.Take(3).Select(static diagnostic => diagnostic.Message));
        fail($"it did not draw revision {_revision}{(said.Length > 0 ? $" ({said})" : "")}");
    }

    private void fail(string why)
    {
        Failed = true;
        Console.Error.WriteLine($"Warning SKIN: the skin's {_what} movie is not used: {why}. The built-in {_what} are shown.");
        OnFailed?.Invoke();
    }

    // Drawn every frame: its stage, quad buffer and composed list are made once and reused.
    private LumenScenePlayer? _stage;
    private readonly LumenQuadBuffer _buffer = new();
    private readonly List<RenderQuad> _drawn = [];

    /// <summary>The movie's quads: a list reused by the next call (add them to a frame at once).</summary>
    public IEnumerable<RenderQuad> Quads(float interpolation)
    {
        if (Failed || Hidden)
            return [];
        _stage ??= new LumenScenePlayer(1280, 720, [Scene.Player.Layers[0]]);
        _drawn.Clear();
        _compose(_stage.CreateRenderSnapshot(interpolation, buffer: _buffer), _drawn);
        return _drawn;
    }

    /// <summary>
    /// Loads indicator/<paramref name="name"/>, or null (none in the skin, or one that does not load). Only the skin
    /// itself counts: a skin without one gets the engine's built-in look, not the bundled skin's movie.
    /// </summary>
    public static LumenGameSceneInstance? Load(LumenGameSceneLoader loader, DirectoryLumenMovieContentSource content, string name)
    {
        // The skin played: its folder, or the bundled one alone (PackageRoot null).
        if ((content.PackageRoot ?? content.BundledRoot) is not { } skin
            || DirectoryLumenMovieContentSource.PackageFolder(skin, "indicator/packeddata.ddp", $"{name}/{name}.lm") is null)
            return null;
        try
        {
            return (LumenGameSceneInstance)loader.LoadAsync(Definition(name), CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Warning SKIN: the skin's {name} movie did not load ({exception.Message}); the built-in look is used.");
            return null;
        }
    }
}
