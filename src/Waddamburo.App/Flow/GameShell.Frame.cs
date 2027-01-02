using Waddamburo.Game.Scenes;
using Waddamburo.App.Presentation;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.App.Home;

namespace Waddamburo.App.Flow;

// One displayed frame: the scene, the overlays drawn with it, and what is drawn on top of everything.
internal sealed partial class GameShell
{
    /// <summary>
    /// A moved camera's surroundings (TJA #BORDERCOLOR, default black): one big band past each edge of the 1280x720
    /// stage, through the camera, so whatever lies off the stage stays hidden however it is turned or zoomed out.
    /// </summary>
    private IEnumerable<RenderQuad> CameraBorder(LumenMatrix camera, RenderColor colour)
    {
        const float far = 100_000;
        foreach (var (x, y, width, height) in (IEnumerable<(float, float, float, float)>)[
            (-far, -far, far, 720 + 2 * far), (1280, -far, far, 720 + 2 * far), (0, -far, 1280, far), (0, 720, 1280, far)])
        {
            var quad = Painter.Rect(x, y, width, height, colour);
            RenderVertex moved(RenderVertex vertex) => camera.Transform(vertex.X * 1280, vertex.Y * 720) is var point
                ? vertex with { X = point.X / 1280, Y = point.Y / 720 } : vertex;
            yield return quad with { TopLeft = moved(quad.TopLeft), TopRight = moved(quad.TopRight),
                BottomRight = moved(quad.BottomRight), BottomLeft = moved(quad.BottomLeft) };
        }
    }

    private LumenRenderSnapshot? _inspected;
    private (float X, float Y) _pointer; // the pointer (0-1 of the window), for the inspect mode's marker
    private int _pickDepth; // inspect: which of the textures stacked under the pointer (the wheel goes through them)

    /// <summary>What the Studio reads from a picked texture's line: archive, movie, the texture's index in the movie.</summary>
    public const string PickPrefix = "Translation pick: ";

    // Every scene quad under a point (0-1 of the window; the stage is assumed to fill it), topmost first.
    private static LumenRenderQuad[] quadsAt(LumenRenderSnapshot scene, float x, float y)
    {
        float px = x * scene.StageWidth, py = y * scene.StageHeight;
        static float cross(LumenRenderVertex a, LumenRenderVertex b, float px, float py) =>
            (b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X);
        return [.. scene.Quads.Where(quad => quad.MaskOperation == LumenRenderMaskOperation.Draw).Where(quad =>
        {
            var edges = new[]
            {
                cross(quad.TopLeft, quad.TopRight, px, py), cross(quad.TopRight, quad.BottomRight, px, py),
                cross(quad.BottomRight, quad.BottomLeft, px, py), cross(quad.BottomLeft, quad.TopLeft, px, py),
            };
            return edges.All(static edge => edge >= 0) || edges.All(static edge => edge <= 0);
        }).Reverse()];
    }

    // The movie textures under a point, topmost first, each with its layer (native surfaces are not the movie's).
    private (LumenRenderQuad Quad, LoadedLumenLayer Layer)[] texturesAt(LumenRenderSnapshot scene, float x, float y) =>
        [.. quadsAt(scene, x, y).Where(static quad => quad.NativeSurface is null)
            .Select(quad => (quad, layer: Active.Layers.FirstOrDefault(layer =>
                quad.TextureIndex >= layer.TextureOffset && quad.TextureIndex < layer.TextureOffset + layer.TextureCount)))
            .Where(static hit => hit.layer is not null)
            .DistinctBy(static hit => hit.quad.TextureIndex).Select(static hit => (hit.quad, hit.layer!))];

    private (LumenRenderQuad Quad, LoadedLumenLayer Layer, int Depth, int Count)? picked(LumenRenderSnapshot scene)
    {
        var hits = texturesAt(scene, _pointer.X, _pointer.Y);
        if (hits.Length == 0) return null;
        var depth = ((_pickDepth % hits.Length) + hits.Length) % hits.Length;
        return (hits[depth].Quad, hits[depth].Layer, depth, hits.Length);
    }

    // Inspect mode: every scene quad under the click, topmost first; started from the Translation Studio, the texture
    // marked under the pointer goes to it too.
    private void inspectAt(float x, float y)
    {
        if (!LumenPlayer.Inspect || _inspected is not { } scene)
            return;
        var hits = quadsAt(scene, x, y);
        Console.WriteLine($"Inspect at stage ({x * scene.StageWidth:0}, {y * scene.StageHeight:0}): {hits.Length} quads, topmost first.");
        foreach (var quad in hits)
            Console.WriteLine($"  {quad.Source ?? "?"}{(quad.NativeSurface is { } surface ? $" -> surface {surface.Value}" : $" (scene texture {quad.TextureIndex})")}"
                + FormattableString.Invariant($" x({quad.MultiplyColor.Red:0.##} {quad.MultiplyColor.Green:0.##} {quad.MultiplyColor.Blue:0.##} {quad.MultiplyColor.Alpha:0.##})")
                + FormattableString.Invariant($" +({quad.AddColor.Red:0.##} {quad.AddColor.Green:0.##} {quad.AddColor.Blue:0.##})"));
        _pointer = (x, y);
        if (TranslationProject is not null && picked(scene) is { } pick)
        {
            Console.WriteLine($"{PickPrefix}{pick.Layer.Definition.ArchiveId}\t{pick.Layer.Definition.MovieId}\t{pick.Quad.TextureIndex - pick.Layer.TextureOffset}");
            Application.SetInspect(false); // one pick per request
            Sync.Notices.AddLocal($"Opened in the Translation Studio: {Path.GetFileNameWithoutExtension(pick.Layer.Definition?.MovieId)}, texture {pick.Quad.TextureIndex - pick.Layer.TextureOffset}.", Waddamburo.Services.Online.NoticeSeverity.Info);
        }
    }

    // Inspect mode: the texture under the pointer outlined, and what it is in a box at the top left.
    private IEnumerable<RenderQuad> inspectMarker(LumenRenderSnapshot scene)
    {
        if (picked(scene) is not { } pick) yield break;
        var template = Painter.Rect(0, 0, 1, 1, new RenderColor(1, .2f, .6f, 1));
        RenderVertex at(LumenRenderVertex point) => new(point.X / scene.StageWidth, point.Y / scene.StageHeight, 0, 0);
        LumenRenderVertex[] corners = [pick.Quad.TopLeft, pick.Quad.TopRight, pick.Quad.BottomRight, pick.Quad.BottomLeft];
        yield return Painter.Rect(0, 0, 1, 1, new RenderColor(1, .2f, .6f, .18f)) with
            { TopLeft = at(corners[0]), TopRight = at(corners[1]), BottomRight = at(corners[2]), BottomLeft = at(corners[3]) };
        const float thickness = 3; // stage pixels
        for (var i = 0; i < 4; i++)
        {
            LumenRenderVertex a = corners[i], b = corners[(i + 1) % 4];
            float dx = b.X - a.X, dy = b.Y - a.Y, length = MathF.Max(.001f, MathF.Sqrt(dx * dx + dy * dy));
            float nx = -dy / length * thickness / 2, ny = dx / length * thickness / 2;
            yield return template with
            {
                TopLeft = at(a with { X = a.X - nx, Y = a.Y - ny }), TopRight = at(b with { X = b.X - nx, Y = b.Y - ny }),
                BottomRight = at(b with { X = b.X + nx, Y = b.Y + ny }), BottomLeft = at(a with { X = a.X + nx, Y = a.Y + ny }),
            };
        }
        var index = pick.Quad.TextureIndex - pick.Layer.TextureOffset;
        var texture = Active.Textures.Length > pick.Quad.TextureIndex ? Active.Textures[(int)pick.Quad.TextureIndex] : default;
        var label = $"{Path.GetFileNameWithoutExtension(pick.Layer.Definition?.MovieId)} · texture {index} · {texture?.Width}x{texture?.Height}"
            + (pick.Count > 1 ? $" · {pick.Depth + 1}/{pick.Count} (wheel: next)" : "")
            + (TranslationProject is not null ? " · click: open in the Studio" : "");
        foreach (var quad in Fitted([Painter.Rect(8, 8, 720, 34, new RenderColor(0, 0, 0, .75f)), Painter.Text(label, 16, 25, 704, 26, anchor: 0)]))
            yield return quad;
    }

    // A decoded movie: cached upscales, then its Lumen patch. The layout check comes first (upscales change
    // texture sizes); a patched movie keeps its upscales as RGBA (the patch derives textures from them) and
    // its derived textures are not upscaled again (a split layer upscaled alone gets sharpened edges).
    /// <summary><see cref="ResolveSurface"/> as one kept delegate (a method group passed on makes a new one each time).</summary>
    public Func<LumenNativeSurfaceKey, RenderTextureId?> ResolveSurfaceFunc => _resolveSurface ??= ResolveSurface;
    private Func<LumenNativeSurfaceKey, RenderTextureId?>? _resolveSurface;

    public RenderTextureId? ResolveSurface(LumenNativeSurfaceKey surface) =>
        surface == Presentation.BackgroundVideo.Surface ? _gameplay.ResolveVideo(surface)
        // A text not drawn yet (or that can't be) is nobody else's to look for.
        : surface.Value.StartsWith(LumenTextSurface.Prefix, StringComparison.Ordinal) ? _art.ResolveText(surface)
        : flowOf(Active.Id).ResolveOwn(surface) ?? Don?.Resolve(surface)
        ?? _art.Resolve(surface)
        ?? DonRoom.Resolve(surface)
        ?? _songBackgrounds.Resolve(surface)
        ?? songTool(surface) ?? Titles.Resolve(surface);

    private RenderTextureId? songTool(LumenNativeSurfaceKey surface)
    {
        if (!surface.Value.StartsWith("songTool", StringComparison.Ordinal))
            return null;
        var hits = Application.TouchHits;
        var now = SdlApplication.TicksNs;
        return surface.Value switch
        {
            "songTool_scores.show" => TouchDrumOverlay.ScoresQuad(Painter, SongSelectFlow.SongFocused && ScoresAllowed).Texture,
            "songTool_search.open" => TouchDrumOverlay.SearchQuad(Painter, hits, now).Texture,
            "songTool_favourite.toggle" => TouchDrumOverlay.FavouriteQuad(Painter, hits, now,
                marked: SongSelectFlow.Cursor() is { } cursor && Select.Favourites?.Contains(cursor.Song.Descriptor.Key) == true,
                enabled: SongSelectFlow.SongFocused, movie: true).Texture,
            "songTool_notices.open" => TouchDrumOverlay.NoticesQuad(Painter, hits, now).Texture,
            "songTool_courses.turn" => TouchDrumOverlay.TurnQuad(Painter).Texture,
            "songTool_app.back" => TouchDrumOverlay.BackQuad(Painter, hits, now).Texture,
            _ => null
        };
    }

    // One displayed frame. Depth order (traced): scene, msg_coins (-950), intermission (-2000),
    // network/card (-3000); then Waddamburo's own overlays and the home menu over everything.
    private readonly List<RenderQuad> _frameQuads = [];

    /// <summary>The displayed scene's Lumen quads, reused each frame (a snapshot lasts until the next).</summary>
    public LumenQuadBuffer SceneQuads { get; } = new();

    // The scene's Don-chans (their native surfaces) and its name board layers, on their own.
    private System.Collections.Immutable.ImmutableArray<RenderQuad> players(LumenRenderSnapshot scene, float interpolation)
    {
        var dons = scene.Quads.Where(quad => quad.NativeSurface is { } surface && Don?.Resolve(surface) is not null);
        var boards = Active.Layers.Select((layer, index) => (layer, index))
            .Where(entry => Path.GetFileNameWithoutExtension(entry.layer.Definition.MovieId) == "player_name")
            .Select(entry => Active.Player.Layers[entry.index]);
        var boardQuads = new LumenScenePlayer(scene.StageWidth, scene.StageHeight, boards).CreateRenderSnapshot(interpolation).Quads;
        return SceneTextures.Compose(new LumenRenderSnapshot(scene.StageWidth, scene.StageHeight, [.. dons, .. boardQuads]),
            _presenter.Textures, "Players", ResolveSurfaceFunc).Quads;
    }

    private RenderFrame createFrame(double interpolationFraction)
    {
        // Packages loaded from now on draw their SVGs for the window's size (the stage is 720 units tall).
        Presentation.GameMovieContent.PixelsPerUnit = Presentation.GameMovieContent.PixelsPerUnitFor(Application.DrawnHeight);
        // And those already up are drawn again for a resized window.
        Presentation.SceneTextures.Sharpen(Application, Presentation.GameMovieContent.PixelsPerUnit);
        if (Modal.Timed)
            return new RenderFrame(RenderColor.Black, Modal.Movie is { } dialog
                ? [.. Unsqueezed(dialog.Quads((float)interpolationFraction))] : [.. Fitted(Modal.Quads(), centred: true)], 16d / 9);
        if (_service is { IsOpen: true } service && !Arcade.Home)
        {
            // The menu's frame is the one shown: the switch under it lets go of its held frame, and the switch out
            // of it (EXIT) holds this one, not the scene from before the menu.
            _presenter.Held(Tick);
            var menu = service.Frame();
            _presenter.Presented(menu, withIntermission: false);
            return menu;
        }
        // Freeze animations (the editors): everything stands on one tick, Don and the overlays too.
        var interpolation = Editor.FreezeAnimations && Editor.IsOpen ? 1 : _home.Interpolation(interpolationFraction);
        // A new screen comes up with its texts: the black before it waits for those its first picture asks for.
        if (_presenter.HoldsBlack && !Scenes.FadePending && !Overlay.IsShown && !Scenes.OnLane)
        {
            _frameQuads.Clear();
            SceneTextures.ComposeInto(flowOf(Active.Id).CreateSnapshot(interpolation), _frameQuads,
                flowOf(Active.Id).Textures(_presenter.Textures), "Scene", ResolveSurfaceFunc);
            Titles.UploadCompleted(all: true);
        }
        if (_presenter.Held(Tick, waiting: Titles.Pending) is { } held)
        {
            _home.HoldBlack();
            // The rainbow stays up across its scene switch (only a fade is cleared with it).
            return _home.Draw(held.Black && Overlay.IsShown
                ? new RenderFrame(held.Frame.ClearColor,
                    [.. Overlay.Quads(interpolation, ResolveSurfaceFunc), .. held.Frame.Quads], held.Frame.ContentAspectRatio)
                : held.Frame);
        }
        Titles.UploadCompleted();
        _songBackgrounds.UploadCompleted();
        var still = _gameplay.Rainbow.State == RainbowTransitionState.Covered;
        // The screens ahead load where it cannot be seen or heard: not during a song, not while a transition moves.
        _presenter.UploadAhead(still, warm: !Scenes.OnLane && !Scenes.FadePending && (still || !Overlay.IsShown) && !flowOf(Active.Id).Preparing);
        SceneTextures.Upscaler?.Apply(Application);
        if (DonRenderer is not null)
            DonRenderer.Interpolation = interpolation;
        var scene = flowOf(Active.Id).CreateSnapshot(interpolation);
        if (LumenPlayer.Inspect)
            _inspected = scene.Detached(); // read at a click, frames later
        // The scene's quads go straight into the reused frame list (no frame of their own).
        var quads = _frameQuads;
        quads.Clear();
        SceneTextures.ComposeInto(scene, quads, flowOf(Active.Id).Textures(_presenter.Textures), "Scene", ResolveSurfaceFunc);
        if (Active.Id == FlowScenes.Gameplay)
        {
            if (Gameplay.Camera is { } camera)
                quads.AddRange(CameraBorder(camera.Matrix, new RenderColor(camera.Red, camera.Green, camera.Blue, 1)));
            _marks.Clear();
            Gameplay.AddTimingMarks(_marks);
            _timingMarks.AddQuads(quads, _marks, Arcade.TimingIndicator);
            if (Arcade.Lyrics && Gameplay.Lyric is { } lyric)
                quads.AddRange(LyricsOverlay.Quads(Painter, lyric, Arcade, Gameplay.VideoLaneOffset != 0));
        }
        if (!Editor.IsOpen && _gameplay.Reviewing && _gameplay.Review is { } review)
            quads.AddRange(_reviewBar.Quads(review, _gameplay.Training, _gameplay.AutoplayReview && _gameplay.Training is null));
        if (_playerSetup is not null)
            addFitted(quads, _playerSetup.Quads(interpolation), centred: true);
        addIndicators(quads, overIntermission: false, interpolation);
        if (_buttonsUnderFade)
            addTouch(quads, buttons: true);
        Overlay.AddQuads(quads, interpolation, ResolveSurfaceFunc);
        // The online lobby shades (frosts) Song Select, all but its Don-chans and name boards: those come again over it.
        var frosted = 0;
        if (Room.ShadesScene && Active.Id == FlowScenes.SongSelect)
        {
            frosted = quads.Count;
            addFitted(quads, Room.Shade(), centred: true);
            quads.AddRange(players(scene, interpolation));
        }
        foreach (var overlay in _inputOverlays)
            if (overlay != _search && overlay != _notices && overlay != Modal)
                addFitted(quads, overlay.Quads(), centred: true);
        // The skin's leaderboard: a page over the frosted screen.
        if (_scores.Skinned && _scores.Movie is { } scoreMovie)
        {
            frosted = quads.Count;
            addFitted(quads, scoreMovie.Quads(interpolation), squeezeOnly: true);
        }
        addIndicators(quads, overIntermission: true, interpolation);
        if (LumenPlayer.Inspect && _inspected is { } inspected)
            quads.AddRange(inspectMarker(inspected));
        if (_cardMovie is { Failed: false } cardMovie && Sync.Pairing is not null)
            addFitted(quads, cardMovie.Quads(interpolation), squeezeOnly: true);
        else
            addFitted(quads, pillQuads());
        if (_notices is not null)
            // A replay being watched shows its toasts (a report's answer, a sanction); a song being played holds them.
        {
            var onLane = Scenes.OnLane && !_gameplay.Demo && !(_gameplay.Reviewing && !_gameplay.Attempting);
            // The open panel is a menu page too: the screen under it frosted (blurred and darkened).
            if (_notices.Open && !onLane)
                frosted = quads.Count;
            addFitted(quads, _notices.Quads(onLane, Active.Id == FlowScenes.DonRoom ? "F8" : null));
            // The skin's notices movie places itself on the stage (its anchors), as the indicators do.
            if (_notices.Movie is { } noticeMovie)
                addFitted(quads, noticeMovie.Quads(interpolation), squeezeOnly: true);
        }
        // Song search is a menu page: everything under it frosted, as the settings are.
        if (_search.IsOpen)
        {
            frosted = quads.Count;
            quads.AddRange(_search.Skinned && _search.Movie is { } searchMovie
                ? Unsqueezed(searchMovie.Quads(interpolation)) : Fitted(_search.Quads(), centred: true));
        }
        // Sign in's overlay as well: a menu page over the frosted entry.
        if (PromptMenu is not null)
        {
            frosted = quads.Count;
            quads.AddRange(ShrunkTo43(SettingsMovie!.Quads(interpolation)));
        }
        else if (_playerSetup is { SignInOpen: true })
        {
            frosted = quads.Count;
            quads.AddRange(_playerSetup.SignInQuads());
        }
        if (Modal.IsOpen)
        {
            frosted = quads.Count;
            quads.AddRange(Modal.Movie is { } movie ? Unsqueezed(movie.Quads(interpolation)) : Fitted(Modal.Quads(), centred: true));
        }
        // The frame reads the reused list without a copy: valid until the next one (the presenter detaches what it holds).
        var result = _sceneFrame = RenderFrame.Shared(RenderColor.Black, quads, (double)scene.StageWidth / scene.StageHeight,
            blurredQuads: frosted, backdropBrightness: HomeControls.BackdropBrightness, reuse: _sceneFrame);
        _presenter.Presented(result, Overlay.IsShown);
        Painter.EndFrame();
        return _home.Draw(result);
    }

    /// <summary>
    /// The engine's own overlays on a stage narrower or wider than 1280 (LumenStage; Waddamburo's frontend): a centred
    /// one (a menu) shrinks to fit a narrower stage and stays as it is on a wider one; one across the whole stage (a dim,
    /// a backdrop, a bar) spans the real one; a corner one moves out to its side's edge. And unsqueezed, as below.
    /// </summary>
    public IEnumerable<RenderQuad> Fitted(IEnumerable<RenderQuad> quads, bool centred = false, bool atTop = false) =>
        !Application.Squeeze43 && Waddamburo.Lumen.Rendering.LumenStage.Extra == 0 ? quads : fittedAll(quads, centred, atTop);

    // The lambdas in their own methods: a captured parameter allocates its closure on entry, even when returning early.
    private IEnumerable<RenderQuad> fittedAll(IEnumerable<RenderQuad> quads, bool centred, bool atTop) =>
        quads.Select(quad => fitted(quad, centred, atTop));

    private IEnumerable<RenderQuad> unsqueezedAll(IEnumerable<RenderQuad> quads, bool centred) =>
        quads.Select(quad => unsqueezed(quad, centred));

    // Fitted (or only unsqueezed) into the frame's own list, in place: no Select or closure per overlay per frame.
    private void addFitted(List<RenderQuad> quads, IEnumerable<RenderQuad> add, bool centred = false, bool atTop = false,
        bool squeezeOnly = false)
    {
        var from = quads.Count;
        quads.AddRange(add);
        if (squeezeOnly)
        {
            if (Application.Squeeze43)
                for (var index = from; index < quads.Count; index++)
                    quads[index] = unsqueezed(quads[index], centred);
        }
        else
            FitInPlace(quads, from, centred, atTop);
    }

    /// <summary><see cref="Fitted"/> on a list's quads from <paramref name="from"/> on, in place (a frame's own list: no copy).</summary>
    internal void FitInPlace(List<RenderQuad> quads, int from = 0, bool centred = false, bool atTop = false)
    {
        if (!Application.Squeeze43 && Waddamburo.Lumen.Rendering.LumenStage.Extra == 0)
            return;
        for (var index = from; index < quads.Count; index++)
            quads[index] = fitted(quads[index], centred, atTop);
    }

    private RenderQuad fitted(RenderQuad quad, bool centred, bool atTop)
    {
        quad = unsqueezed(quad, centred);
        var extra = Waddamburo.Lumen.Rendering.LumenStage.Extra;
        if (extra == 0)
            return quad;
        var width = Waddamburo.Lumen.Rendering.LumenStage.Width;
        var shrink = Math.Min(1, width / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth);
        var edge = extra / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth;
        var low = Math.Min(Math.Min(quad.TopLeft.X, quad.TopRight.X), Math.Min(quad.BottomRight.X, quad.BottomLeft.X));
        var high = Math.Max(Math.Max(quad.TopLeft.X, quad.TopRight.X), Math.Max(quad.BottomRight.X, quad.BottomLeft.X));
        var across = low <= .001f && high >= .999f;
        RenderVertex v(RenderVertex vertex) => across
            ? vertex with { X = vertex.X * width / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth - edge }
            : centred ? vertex with { X = .5f + (vertex.X - .5f) * shrink, Y = atTop ? vertex.Y * shrink : .5f + (vertex.Y - .5f) * shrink }
            : vertex with { X = vertex.X + (vertex.X >= .5f ? edge : -edge) };
        return quad with { TopLeft = v(quad.TopLeft), TopRight = v(quad.TopRight), BottomRight = v(quad.BottomRight), BottomLeft = v(quad.BottomLeft) };
    }

    // The system indicators straight into the frame's list, unsqueezed there (no frame, array or enumerable of their own).
    private void addIndicators(List<RenderQuad> quads, bool overIntermission, float interpolation)
    {
        if (_indicators is null)
            return;
        var from = quads.Count;
        SceneTextures.ComposeInto(_indicators.CreateSnapshot(overIntermission, interpolation), quads, _indicatorTextures,
            "Indicator", ResolveSurfaceFunc);
        if (Application.Squeeze43)
            for (var index = from; index < quads.Count; index++)
                quads[index] = unsqueezed(quads[index], centred: false);
    }

    /// <summary>
    /// A 4:3 layout squeezes the stage to 3/4 of its width: what isn't part of the layout is widened back by 4/3 to keep
    /// its shape, from its side's edge (the corner indicators: network, coins) or about the centre (the menus).
    /// </summary>
    public IEnumerable<RenderQuad> Unsqueezed(IEnumerable<RenderQuad> quads, bool centred = false) =>
        !Application.Squeeze43 ? quads : unsqueezedAll(quads, centred);

    private RenderQuad unsqueezed(RenderQuad quad, bool centred)
    {
        if (!Application.Squeeze43)
            return quad;
        RenderVertex v(RenderVertex vertex) => vertex with
        {
            X = centred ? .5f + (vertex.X - .5f) * 4 / 3 : vertex.X >= .5f ? 1 - (1 - vertex.X) * 4 / 3 : vertex.X * 4 / 3,
        };
        return quad with { TopLeft = v(quad.TopLeft), TopRight = v(quad.TopRight), BottomRight = v(quad.BottomRight), BottomLeft = v(quad.BottomLeft) };
    }

    /// <summary>
    /// A whole-screen menu movie (the skin's settings and pause menu) on a 4:3 layout: kept undistorted by shrinking it
    /// to 3/4 of its height about the centre instead of widening it (it fits the 4:3 picture, at 3/4 size). What spans
    /// the whole height (a dim, a backdrop) still does.
    /// </summary>
    public IEnumerable<RenderQuad> ShrunkTo43(IEnumerable<RenderQuad> quads)
    {
        if (!Application.Squeeze43)
            return quads;
        return quads.Select(quad =>
        {
            var low = Math.Min(Math.Min(quad.TopLeft.Y, quad.TopRight.Y), Math.Min(quad.BottomRight.Y, quad.BottomLeft.Y));
            var high = Math.Max(Math.Max(quad.TopLeft.Y, quad.TopRight.Y), Math.Max(quad.BottomRight.Y, quad.BottomLeft.Y));
            if (low <= .001f && high >= .999f)
                return quad;
            static RenderVertex v(RenderVertex vertex) => vertex with { Y = .5f + (vertex.Y - .5f) * .75f };
            return quad with { TopLeft = v(quad.TopLeft), TopRight = v(quad.TopRight), BottomRight = v(quad.BottomRight), BottomLeft = v(quad.BottomLeft) };
        });
    }

    // Drawn last over every frame (the pause menu, the service menu, a held frame), never frosted with it.
    private readonly List<RenderQuad> _topQuads = [];
    private readonly List<TimingMark> _marks = [];

    private RenderFrame onTop(RenderFrame frame)
    {
        // Reused every frame: WithOnTop copies it into the frame.
        var top = _topQuads;
        top.Clear();
        if (BuildInfo.Nightly)
        {
            // A song too: a nightly's plays never reach TaikOnline (ScoreClient.IsDevVersion).
            top.Add(Painter.Rect(400, 0, 480, 26, new RenderColor(0.55f, 0.12f, 0.1f, 0.85f)));
            top.Add(Painter.Text(Strings.T("nightly.banner"), 640, 13, 468, 22));
        }
        var bannerY = BuildInfo.Nightly ? 28 : 0;
        // A phone build left behind by a release: off TaikOnline until updated (the page opens from Settings › General).
        if (Online.UpdateGate.Newer is { } newer && Active.Id != FlowScenes.Gameplay)
        {
            top.Add(Painter.Rect(330, bannerY, 620, 26, new RenderColor(0.55f, 0.32f, 0.05f, 0.85f)));
            top.Add(Painter.Text(Strings.T("update.banner", newer.Tag), 640, bannerY + 13, 608, 22));
            bannerY += 28;
        }
        if (uploadBanner() is { } uploadMessage)
        {
            top.Add(Painter.Rect(380, bannerY, 520, 26, new RenderColor(0.55f, 0.12f, 0.1f, 0.85f)));
            top.Add(Painter.Text(Strings.T(uploadMessage), 640, bannerY + 13, 508, 22));
            bannerY += 28;
        }
        // A song without its music (a withdrawn one whose newer data kept only a placeholder): no preview, a silent play.
        if (Active.Id == FlowScenes.SongSelect
            && (Hosts.SongSelect?.Session.CourseSelectSong ?? Hosts.SongSelect?.SongUnderCursor) is { Descriptor.AudioAsset: null } silent
            && !Waddamburo.Game.SongSelect.SongSelectCatalogView.IsSpine(silent.Descriptor.Key))
        {
            top.Add(Painter.Rect(380, bannerY, 520, 26, new RenderColor(0.45f, 0.32f, 0.05f, 0.85f)));
            top.Add(Painter.Text(Strings.T(silent.Descriptor.Key.Source == Waddamburo.Catalog.SongSourceKind.Tja ? "song_select.no_audio_file" : "song_select.no_music"), 640, bannerY + 13, 508, 22));
        }
        // Banners over the 1280 box: fitted to the stage, kept at its top (the touch controls below keep their places).
        FitInPlace(top, centred: true, atTop: true);
        // Settings > Gameplay visuals > Lyrics: a sample line over the menu, as the settings stand.
        if (_service?.LyricsPreview is { } lyricsLook)
            top.AddRange(LyricsOverlay.Quads(Painter, Strings.T("service.lyrics.sample"), lyricsLook));
        addTouch(top, buttons: false);
        // They fade out with their screen (drawn under the fade), and the next screen's wait for it.
        if (!_buttonsUnderFade && !_presenter.HoldsBlack)
            addTouch(top, buttons: true);
        // The F5 HUD last of all, over every button: it keeps to its corner. The version mark too: always there, no setting.
        var hudFrom = top.Count;
        if (Frontend.VersionMark) // (bottom left: Nijiiro's network icon has the other corner)
            top.Add(Painter.Text(BuildInfo.Mark, 8, 708, 260, 14, anchor: 0, alpha: 0.75f));
        top.AddRange(_performance.Quads());
        FitInPlace(top, hudFrom);
        _hudQuads = top.Count - hudFrom;
        return frame.WithOnTop(top, _topFrame) is var withTop && withTop != frame ? _topFrame = withTop : withTop;
    }

    // A fade to another screen is under way (a menu opened over it keeps its buttons on top).
    private bool _buttonsUnderFade => Scenes.FadePending && !Application.OverlayOpen;

    // The corner buttons, or the touch drum (its keyboard and editor too). What they are this frame was decided in the
    // tick (publishTouch).
    private void addTouch(List<RenderQuad> top, bool buttons)
    {
        var touch = PlatformInfo.IsMobile || Application.TouchActive;
        var touchFrom = top.Count; // the touch controls from here: each keeps to its nearest side on another stage width
        var unshifted = (From: 0, To: 0);
        if (TouchDrum.Editing && !buttons)
            top.AddRange(TouchDrumOverlay.EditorQuads(Painter, Application.TouchHits, SdlApplication.TicksNs, Strings.T("settings.touch_drum_edit.help")));
        var (hits, now) = (Application.TouchHits, SdlApplication.TicksNs);
        var shown = touch || Application.MouseTouchButtons;
        if (shown && !buttons)
        {
            var attractOrBoot = _gameplay.Demo && Scenes.OnLane || startupScene();
            if (Application.TouchKeyboard)
                top.Add(TouchDrumOverlay.KeyboardQuad(Painter, hits, now));
            // Not under an overlay: its touches go to the menu buttons, the drum would only cover the page.
            // Not drawn over the boot and the attract (its demo play too): a touch anywhere there goes to the entry.
            else if (touch && !Application.OverlayOpen && !attractOrBoot && !Application.PointerInput && Application.TapPad is null && (Arcade.TouchDrum == TouchDrumMode.On || Arcade.TouchDrum == TouchDrumMode.Auto && Application.TouchActive))
            {
                // The single drum stays whole in the middle (its halves would part or overlap); the split one keeps to the sides.
                var drumFrom = top.Count;
                top.AddRange(TouchDrumOverlay.Quads(Painter, hits, now));
                if (!TouchDrum.Split)
                    unshifted = (drumFrom, top.Count);
            }
        }
        else if (shown)
        {
            // In the top-right row: the square's left edge (stage pixels at 16:9) and the button's margin in it.
            float? at(int code)
            {
                if (code == TouchDrum.Back && TouchDrum.BackCentred)
                    return 640 - TouchDrum.BackSize * 720 / 2 + 7;
                if (!TouchDrum.TopRightRow)
                    return null;
                var (search, favourite, notices) = Application.OverlayOpen ? (false, false, false)
                    : (Application.TouchSearch, Application.TouchFavourite, Application.TouchNotices);
                return TouchDrum.RowLeft(code, 16f / 9, search, favourite, notices) * 1280 + 7;
            }
            if (Application.TouchSearch)
                top.Add(TouchDrumOverlay.SearchQuad(Painter, hits, now, at(TouchDrum.Search)));
            if (Application.TouchFavourite)
                top.Add(TouchDrumOverlay.FavouriteQuad(Painter, hits, now, at(TouchDrum.Favourite),
                    Hosts.SongSelect?.SongUnderCursor is { } cursor && Select.Favourites?.Contains(cursor.Descriptor.Key) == true));
            if (!Application.OverlayOpen)
                top.AddRange(TouchDrumOverlay.KeyQuads(Painter, Application.TouchKeys, hits, now));
            if (Application.TouchBack)
                top.Add(TouchDrumOverlay.BackQuad(Painter, hits, now, at(TouchDrum.Back)));
            if (Application.TouchBack && Active.Id == FlowScenes.DonRoom && DonRoom.BackFocused)
                top.Add(TouchDrumOverlay.BackFocusQuad(Painter, at(TouchDrum.Back)));
            if (Application.TouchNotices)
                top.Add(TouchDrumOverlay.NoticesQuad(Painter, hits, now, at(TouchDrum.Notices)));
        }
        if (Waddamburo.Lumen.Rendering.LumenStage.SidesShift)
            for (var index = touchFrom; index < top.Count; index++)
            {
                if (index >= unshifted.From && index < unshifted.To)
                    continue;
                var quad = top[index];
                var by = Waddamburo.Lumen.Rendering.LumenStage.SideShift((quad.TopLeft.X + quad.TopRight.X + quad.BottomRight.X + quad.BottomLeft.X) / 4);
                if (by != 0)
                    top[index] = quad with
                    {
                        TopLeft = quad.TopLeft with { X = quad.TopLeft.X + by }, TopRight = quad.TopRight with { X = quad.TopRight.X + by },
                        BottomRight = quad.BottomRight with { X = quad.BottomRight.X + by }, BottomLeft = quad.BottomLeft with { X = quad.BottomLeft.X + by },
                    };
            }
    }

    // The frame objects over the reused lists, pointed at each new frame (no object per frame).
    private RenderFrame? _sceneFrame, _topFrame, _widenedFrame;
    private int _hudQuads; // the frame's last quads: the HUD and the version mark

    // The touch buttons for what a keyboard does here that the drum can't (each presses the key the scene already reads):
    // song select's scores list, a replay's and practice's play controls (their lane drags: TouchDragArea). None under an
    // overlay (the open scores list draws its own).
    private int _laneButtonsTick = -60;

    private TouchKey[] touchKeys()
    {
        if (Modal.IsOpen || Application.OverlayOpen)
            return [];
        // In stage pixels (1280x720).
        static TouchKey key(SdlKeyboardKey key, string label, float x, float y, float width = 140, float height = 70) =>
            new(key, label, x / 1280, y / 720, width / 1280, height / 720);
        // A row along the top, right of the back button: over a lane (its notes and drag are below).
        static TouchKey[] row(params (SdlKeyboardKey Key, string Label)[] keys) =>
            [.. keys.Select((entry, index) => key(entry.Key, entry.Label, 100 + index * 150, 8, 140, 63))];
        var corner = _performance.Visible ? toolbarEdge(true) - 158 : 1122; // the top right, left of the FPS box
        // A round button's square with its right edge at x (KeyQuads; the corner row's buttons are as big).
        static TouchKey roundKey(SdlKeyboardKey pressed, string label, float right) =>
            key(pressed, label, right - TouchDrum.BackSize * 720 + 4, 0, TouchDrum.BackSize * 720 - 4, TouchDrum.BackSize * 720);
        // The attract: the way to the settings on a touch screen (a touch anywhere else starts). None on a cabinet.
        if (InAttract || _gameplay.Demo && Scenes.OnLane)
            return PlatformInfo.IsMobile || Arcade.Home && Application.TouchActive
                ? [roundKey(SdlKeyboardKey.Escape, TouchDrumOverlay.SettingsKey,
                    Scenes.OnLane ? 640 + TouchDrum.BackSize * 720 / 2 : corner + 158)] : []; // over the demo: clear of its title
        // The engine's own corner row (Nijiiro): Green's round button at its end, only where the scores open.
        if (Active.Id == FlowScenes.SongSelect && !_search.IsOpen && !Frontend.CornerButtons)
            return ScoresAllowed ? [roundKey(GameActions.Key(GameAction.Scores),
                ScoreCursor() is null ? TouchDrumOverlay.ScoresKeyOff : TouchDrumOverlay.ScoresKey, corner + 158)] : [];
        if (Active.Id == FlowScenes.SongSelect && !_search.IsOpen)
            return [key(GameActions.Key(GameAction.Scores), Strings.T("touch.scores"),
                Frontend.TakesPointer && Frontend.CornerButtons ? 1052 : corner, 8, 150, 63)];
        if (_gameplay.Reviewing && _gameplay.Training is not null)
            return row((SdlKeyboardKey.Space, Strings.T("touch.pause")),
                (SdlKeyboardKey.Down, Strings.T("touch.slower")), (SdlKeyboardKey.Up, Strings.T("touch.faster")),
                (GameActions.Key(GameAction.LoopStart), Strings.T("touch.loop_start")), (GameActions.Key(GameAction.LoopEnd), Strings.T("touch.loop_end")));
        if (_gameplay.Reviewing)
            return row([(SdlKeyboardKey.Space, Strings.T("touch.pause")),
                (SdlKeyboardKey.Down, Strings.T("touch.slower")), (SdlKeyboardKey.Up, Strings.T("touch.faster")),
                .. _gameplay.CanPractise ? [(GameActions.Key(GameAction.Practise), Strings.T("touch.practise"))] : Array.Empty<(SdlKeyboardKey, string)>()]);
        return [];
    }

    // Arcade mode on a phone, which has no coin switch, card reader or keys for the saved cards: their buttons, at the left
    // in the attract and the entry (a cabinet has the real ones).
    private TouchKey[] cabinetKeys()
    {
        if (Arcade.Home || !PlatformInfo.IsMobile || Modal.IsOpen || Application.OverlayOpen || Scenes.OnLane || !flowOf(Active.Id).AcceptsCards)
            return [];
        var cards = Sync.Pairing?.TakesCards == true;
        return [.. new (bool Shown, SdlKeyboardKey Key, string Label)[]
            {
                (Coins is not null, SdlKeyboardKey.F2, TouchDrumOverlay.CoinKey),
                (cards && Arcade.Card1P is not null, SdlKeyboardKey.CardP1, TouchDrumOverlay.Card1Key),
                (cards && Arcade.Card2P is not null, SdlKeyboardKey.CardP2, TouchDrumOverlay.Card2Key),
            }.Where(static entry => entry.Shown)
            .Select(static (entry, index) => new TouchKey(entry.Key, entry.Label, 5f / 1280, 166f / 720 + index * TouchDrum.BackSize, TouchDrum.BackSize * 720 / 1280, TouchDrum.BackSize))];
    }

    private string? _uploadBanner;
    private (SceneId, SongKey?, SongKey?, bool, bool, bool, bool, bool)? _uploadBannerContext;
    private int _uploadBannerTick = -60;

    private string? uploadBanner()
    {
        var song = Active.Id == FlowScenes.SongSelect
            ? Hosts.SongSelect?.Session.CourseSelectSong ?? Hosts.SongSelect?.SongUnderCursor : null;
        var request = Active.Id == FlowScenes.Gameplay || Active.Id == FlowScenes.Result ? _gameplay.CurrentRequest : null;
        var auto = (Autoplay || DevAutoplay) && (Active.Id == FlowScenes.SongSelect || Active.Id == FlowScenes.Gameplay || Active.Id == FlowScenes.Result);
        // Compared every frame: the parts as a value, not a string built each time.
        var context = (Active.Id, song?.Descriptor.Key, request?.Song, Arcade.UploadCustomSongs, Arcade.UploadBanner, auto, _gameplay.Demo, SkinEditing);
        // Marker checks touch the filesystem; refresh once a second and immediately when the context changes.
        if (_uploadBannerContext == context && Tick - _uploadBannerTick < 60) return _uploadBanner;
        (_uploadBannerContext, _uploadBannerTick) = (context, Tick);
        // The attract's demo play uploads nothing and says nothing about it.
        if (!Arcade.UploadBanner || _gameplay.Demo) return _uploadBanner = null;
        if (auto) return _uploadBanner = "custom_upload.banner_auto";
        if (SkinEditing && (Active.Id == FlowScenes.SongSelect || Active.Id == FlowScenes.Gameplay || Active.Id == FlowScenes.Result))
            return _uploadBanner = "custom_upload.banner_skin";
        var source = song?.Descriptor.Key.Source ?? request?.Song.Source
            ?? (Active.Id == FlowScenes.SongSelect ? SelectMemory.Library : (SongSourceKind?)null);
        if (source is not (SongSourceKind.Tja or SongSourceKind.OsuLazer or SongSourceKind.OsuStable))
            return _uploadBanner = null;
        // A ranked chart's scores upload even with custom uploads off.
        if (!Arcade.UploadCustomSongs)
        {
            ChartKey[] charts = request is not null ? [.. request.Players.Select(static player => player.Chart)]
                : [.. song?.Descriptor.Charts.Where(static chart => chart.Course is not null).Select(static chart => chart.Key) ?? []];
            if (charts.Length == 0 || !charts.All(chart => ChartHashes.HashOf(chart) is { } hash && Sync.Ranked.Contains(hash)))
                return _uploadBanner = "custom_upload.banner_all";
        }
        var blocked = request is not null ? _gameplay.UploadBlocked
            : song?.Descriptor.Charts.Any(chart => Assets.UploadBlocked(chart.ChartAsset)) == true;
        return _uploadBanner = blocked ? "custom_upload.banner_chart" : null;
    }

    private RenderFrame blackLoadingFrame()
    {
        var network = _indicators is null ? []
            : SceneTextures.Compose(_indicators.CreateNetworkSnapshot(1), _indicatorTextures,
                "Network", ResolveSurfaceFunc).Quads;
        return new RenderFrame(RenderColor.Black, network, 1280d / 720d);
    }

    private bool ownCardPrompt => _indicators?.Scene.Player.Layers[1].Player is { UsesProvider: true, Translated: false };

    // A card prompt of ours (the indicators' provider movie) shows the code and the paired player itself.
    private IEnumerable<RenderQuad> pillQuads() =>
        Sync.Pairing is not null && ownCardPrompt ? [] : _pill.Quads();

    // Frames built and the time spent building them (scene snapshots, quads; not the GPU): one line at exit, the
    // number to compare when optimizing.
    private long _framesBuilt, _frameBuildTicks, _firstFrameAt;

    // The interface size the window asks for: the 720-line stage drawn at least ~0.83 points a line (600 points tall),
    // so a phone (~390 points tall in landscape) gets ~1.5; a desktop window, 1.
    private static float autoUiScale(float heightInPoints) => Math.Clamp(600 / heightInPoints, 1, MaxUiScale);

    // Past 150% the menus stop making sense (too little fits), so the interface size stops there.
    private const float MaxUiScale = 1.5f;

    // The active skin's settings (skin.json): its "screen" shape is read each frame.
    private Waddamburo.Game.Scenes.SkinSettings _skinSettings = Waddamburo.Game.Scenes.SkinSettings.None;

    private RenderFrame countFrame(double interpolation)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_firstFrameAt == 0)
            _firstFrameAt = start;
        // The stage as wide as the window's shape asks (Waddamburo's frontend; Green's and Nijiiro's movies are 16:9 art, and a
        // player's squeezed 4:3 layout is made for the 1280 stage): everything made on the 1280 stage, centred in it.
        var (pixelWidth, pixelHeight) = Application.GetPixelSize();
        // A skin's "screen" setting: "4:3 everywhere", or "4:3 in songs" (menus stay as wide as the window), the narrowest
        // stage with bars at the sides.
        Waddamburo.Lumen.Rendering.LumenStage.Width = Frontend.FixedStage || Application.Squeeze43 || pixelHeight <= 0
            ? Waddamburo.Lumen.Rendering.LumenStage.BaseWidth
            : _skinSettings.Get("screen") is System.Text.Json.Nodes.JsonValue shape && shape.TryGetValue<string>(out var screen)
                && (screen == "4:3 everywhere" || screen == "4:3 in songs" && Active?.Id == Waddamburo.Game.Scenes.FlowScenes.Gameplay)
            ? Waddamburo.Lumen.Rendering.LumenStage.MinWidth : Waddamburo.Lumen.Rendering.LumenStage.Fit((double)pixelWidth / pixelHeight);
        // A phone's notch: what holds the left or right edge keeps clear of it (Waddamburo's frontend).
        var (safeLeft, safeRight) = Frontend.FixedStage ? (0f, 0f) : Application.SafeSides;
        Waddamburo.Lumen.Rendering.LumenStage.SafeLeft = safeLeft * Waddamburo.Lumen.Rendering.LumenStage.Width;
        Waddamburo.Lumen.Rendering.LumenStage.SafeRight = safeRight * Waddamburo.Lumen.Rendering.LumenStage.Width;
        Waddamburo.App.Home.OverlayMenu.Scale = pixelHeight <= 0 ? 1
            : Arcade.UiSize >= 100 ? Math.Min(Arcade.UiSize / 100f, MaxUiScale) : autoUiScale(pixelHeight / Application.DisplayScale);
        Waddamburo.Lumen.Rendering.LumenStage.UiScale = Waddamburo.App.Home.OverlayMenu.Scale; // only skin layers ("fit" ui) grow: Green's own movies have none
        _hudQuads = 0;
        var frame = widen(onTop(createFrame(interpolation)));
        frame.SharpQuads = _hudQuads;
        _frameBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        _framesBuilt++;
        return frame;
    }

    // The frame made on the 1280 stage, centred on the real one (its anchored layers already moved to its edges), in a
    // list reused every frame (as the window's frame is: a frame kept longer is Detached).
    private readonly List<RenderQuad> _widened = [];

    private RenderFrame widen(RenderFrame frame)
    {
        var width = Waddamburo.Lumen.Rendering.LumenStage.Width;
        if (width == Waddamburo.Lumen.Rendering.LumenStage.BaseWidth || frame.ContentAspectRatio is not { } aspect || Math.Abs(aspect - 16d / 9) > .01)
            return frame;
        static RenderVertex at(RenderVertex vertex) => vertex with { X = Waddamburo.Lumen.Rendering.LumenStage.ToStage(vertex.X * Waddamburo.Lumen.Rendering.LumenStage.BaseWidth) };
        _widened.Clear();
        foreach (var quad in frame.QuadSpan)
            _widened.Add(quad with { TopLeft = at(quad.TopLeft), TopRight = at(quad.TopRight), BottomRight = at(quad.BottomRight), BottomLeft = at(quad.BottomLeft) });
        return _widenedFrame = RenderFrame.Shared(frame.ClearColor, _widened, width / Waddamburo.Lumen.Rendering.LumenStage.Height,
            frame.BlurredQuads, frame.BackdropBrightness, _widenedFrame);
    }
}
