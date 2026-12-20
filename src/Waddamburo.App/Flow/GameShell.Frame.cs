using Waddamburo.Game.Scenes;
using Waddamburo.App.Presentation;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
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
    public RenderTextureId? ResolveSurface(LumenNativeSurfaceKey surface) =>
        _attract.Movie?.Resolve(surface) ?? _gameplay.ResolveVideo(surface) ?? Don?.Resolve(surface)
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
            "songTool_scores.show" => TouchDrumOverlay.ScoresQuad(Painter, SongSelectFlow.GreenSongFocused && ScoresAllowed).Texture,
            "songTool_search.open" => TouchDrumOverlay.SearchQuad(Painter, hits, now).Texture,
            "songTool_favourite.toggle" => TouchDrumOverlay.FavouriteQuad(Painter, hits, now,
                marked: SongSelectFlow.Cursor() is { } cursor && Select.Favourites?.Contains(cursor.Song.Descriptor.Key) == true,
                enabled: SongSelectFlow.GreenSongFocused, movie: true).Texture,
            "songTool_notices.open" => TouchDrumOverlay.NoticesQuad(Painter, hits, now).Texture,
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
            _presenter.Textures, "Players", ResolveSurface).Quads;
    }

    private RenderFrame createFrame(double interpolationFraction)
    {
        // Packages loaded from now on draw their SVGs for the window's size (the stage is 720 units tall).
        Presentation.GameMovieContent.PixelsPerUnit = Presentation.GameMovieContent.PixelsPerUnitFor(Application.GetPixelSize().Height);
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
        if (_presenter.Held(Tick) is { } held)
        {
            _home.HoldBlack();
            // The rainbow stays up across its scene switch (only a fade is cleared with it).
            return _home.Draw(held.Black && Overlay.IsShown
                ? new RenderFrame(held.Frame.ClearColor,
                    [.. Overlay.Quads(interpolation, ResolveSurface), .. held.Frame.Quads], held.Frame.ContentAspectRatio)
                : held.Frame);
        }
        Titles.UploadCompleted();
        _songBackgrounds.UploadCompleted();
        var still = _gameplay.Rainbow.State == RainbowTransitionState.Covered;
        // The screens ahead load where it cannot be seen or heard: not during a song, not while a transition moves.
        _presenter.UploadAhead(still, warm: !Scenes.OnLane && !Scenes.FadePending && (still || !Overlay.IsShown) && !_attract.PreparingMovie);
        if (SceneTextures.Upscaler is { } upscaler)
        {
            upscaler.Paused = Scenes.OnLane || Bake?.Running == true;
            upscaler.Apply(Application);
        }
        if (_libraries.MetadataCache is { } metadataCache)
            // Not during the attract demo: its notice shows there, and a held check stayed on screen the whole demo.
            metadataCache.Paused = Scenes.OnLane && !_gameplay.Demo;
        if (DonRenderer is not null)
            DonRenderer.Interpolation = interpolation;
        var scene = flowOf(Active.Id).CreateSnapshot(interpolation);
        if (LumenPlayer.Inspect)
            _inspected = scene.Detached(); // read at a click, frames later
        // The scene's quads go straight into the reused frame list (no frame of their own).
        var quads = _frameQuads;
        quads.Clear();
        SceneTextures.ComposeInto(scene, quads, _presenter.Textures, "Scene", ResolveSurface);
        IEnumerable<RenderQuad> indicatorQuads(bool overIntermission) => _indicators is null ? []
            : Unsqueezed(SceneTextures.Compose(_indicators.CreateSnapshot(overIntermission, interpolation), _indicatorTextures,
                "Indicator", ResolveSurface).Quads);
        if (Active.Id == FlowScenes.Gameplay)
        {
            if (Gameplay.Camera is { } camera)
                quads.AddRange(CameraBorder(camera.Matrix, new RenderColor(camera.Red, camera.Green, camera.Blue, 1)));
            quads.AddRange(_timingMarks.Quads(Gameplay.TimingMarks, Arcade.TimingIndicator));
            if (Arcade.Lyrics && Gameplay.Lyric is { } lyric)
                quads.AddRange(LyricsOverlay.Quads(Painter, lyric, Arcade, Gameplay.VideoLaneOffset != 0));
        }
        if (!Editor.IsOpen && _gameplay.Reviewing && _gameplay.Review is { } review)
            quads.AddRange(_reviewBar.Quads(review, _gameplay.Training, _gameplay.AutoplayReview && _gameplay.Training is null));
        if (_playerSetup is not null)
            quads.AddRange(Fitted(_playerSetup.Quads(interpolation), centred: true));
        if (_accountPicker is not null)
            quads.AddRange(Fitted(_accountPicker.Quads(), centred: true));
        quads.AddRange(indicatorQuads(false));
        quads.AddRange(Overlay.Quads(interpolation, ResolveSurface));
        // The online lobby shades (frosts) Song Select, all but its Don-chans and name boards: those come again over it.
        var frosted = 0;
        if (Room.ShadesScene && Active.Id == FlowScenes.SongSelect)
        {
            frosted = quads.Count;
            quads.AddRange(Fitted(Room.Shade(), centred: true));
            quads.AddRange(players(scene, interpolation));
        }
        foreach (var overlay in _inputOverlays)
            if (overlay != _search && overlay != _notices && overlay != Modal)
                quads.AddRange(Fitted(overlay.Quads(), centred: true));
        // The skin's leaderboard: a page over the frosted screen.
        if (_scores.Skinned && _scores.Movie is { } scoreMovie)
        {
            frosted = quads.Count;
            quads.AddRange(Unsqueezed(scoreMovie.Quads(interpolation)));
        }
        quads.AddRange(indicatorQuads(true));
        if (LumenPlayer.Inspect && _inspected is { } inspected)
            quads.AddRange(inspectMarker(inspected));
        var pillQuads = pill(); // also hands the cabinet's state to the pairing
        if (_cardMovie is { Failed: false } cardMovie && Sync.Pairing is { } shownPairing)
        {
            var shown = shownPairing.Shown();
            // The game greets a card itself: the movie shows the code and a link, never the player.
            cardMovie.Show(shown.Player is null ? shown.Code : null, shown.Seconds, shown.Linking);
            if (DiagnosticSwitches.CardShow is { } preview)
                cardMovie.Show(preview == "code" ? "482-715" : null, preview == "code" ? 24 : 43,
                    preview == "linking" ? "わだ どん" : null);
            quads.AddRange(Unsqueezed(cardMovie.Quads(interpolation)));
        }
        else
            quads.AddRange(Fitted(pillQuads));
        if (_notices is not null)
            // A replay being watched shows its toasts (a report's answer, a sanction); a song being played holds them.
        {
            var onLane = Scenes.OnLane && !_gameplay.Demo && !(_gameplay.Reviewing && !_gameplay.Attempting);
            // The open panel is a menu page too: the screen under it frosted (blurred and darkened).
            if (_notices.Open && !onLane)
                frosted = quads.Count;
            _notices.Toasts = Arcade.Notifications;
            quads.AddRange(Fitted(_notices.Quads(onLane, Active.Id == FlowScenes.DonRoom ? "F8" : null)));
            // The skin's notices movie places itself on the stage (its anchors), as the indicators do.
            if (_notices.Movie is { } noticeMovie)
                quads.AddRange(Unsqueezed(noticeMovie.Quads(interpolation)));
        }
        // Song search is a menu page: everything under it frosted, as the settings are.
        if (_search.IsOpen)
        {
            frosted = quads.Count;
            quads.AddRange(_search.Skinned && _search.Movie is { } searchMovie
                ? Unsqueezed(searchMovie.Quads(interpolation)) : Fitted(_search.Quads(), centred: true));
        }
        // Sign in's overlay as well: a menu page over the frosted entry.
        if (_playerSetup is { SignInOpen: true })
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
        var result = RenderFrame.Shared(RenderColor.Black, quads, (double)scene.StageWidth / scene.StageHeight,
            blurredQuads: frosted, backdropBrightness: HomeControls.BackdropBrightness);
        _presenter.Presented(result, Overlay.IsShown);
        Painter.EndFrame();
        return _home.Draw(result);
    }

    /// <summary>
    /// The engine's own overlays on a stage narrower or wider than 1280 (LumenStage; Waddamburo's frontend): a centred
    /// one (a menu) shrinks to fit a narrower stage and stays as it is on a wider one; one across the whole stage (a dim,
    /// a backdrop, a bar) spans the real one; a corner one moves out to its side's edge. And unsqueezed, as below.
    /// </summary>
    public IEnumerable<RenderQuad> Fitted(IEnumerable<RenderQuad> quads, bool centred = false, bool atTop = false)
    {
        quads = Unsqueezed(quads, centred);
        var extra = Waddamburo.Lumen.Rendering.LumenStage.Extra;
        if (extra == 0)
            return quads;
        var width = Waddamburo.Lumen.Rendering.LumenStage.Width;
        var shrink = Math.Min(1, width / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth);
        var edge = extra / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth;
        return quads.Select(quad =>
        {
            var low = Math.Min(Math.Min(quad.TopLeft.X, quad.TopRight.X), Math.Min(quad.BottomRight.X, quad.BottomLeft.X));
            var high = Math.Max(Math.Max(quad.TopLeft.X, quad.TopRight.X), Math.Max(quad.BottomRight.X, quad.BottomLeft.X));
            var across = low <= .001f && high >= .999f;
            RenderVertex v(RenderVertex vertex) => across
                ? vertex with { X = vertex.X * width / Waddamburo.Lumen.Rendering.LumenStage.BaseWidth - edge }
                : centred ? vertex with { X = .5f + (vertex.X - .5f) * shrink, Y = atTop ? vertex.Y * shrink : .5f + (vertex.Y - .5f) * shrink }
                : vertex with { X = vertex.X + (vertex.X >= .5f ? edge : -edge) };
            return quad with { TopLeft = v(quad.TopLeft), TopRight = v(quad.TopRight), BottomRight = v(quad.BottomRight), BottomLeft = v(quad.BottomLeft) };
        });
    }

    /// <summary>
    /// A 4:3 layout squeezes the stage to 3/4 of its width: what isn't part of the layout is widened back by 4/3 to keep
    /// its shape, from its side's edge (the corner indicators: network, coins) or about the centre (the menus).
    /// </summary>
    public IEnumerable<RenderQuad> Unsqueezed(IEnumerable<RenderQuad> quads, bool centred = false)
    {
        if (!Application.Squeeze43)
            return quads;
        RenderVertex v(RenderVertex vertex) => vertex with
        {
            X = centred ? .5f + (vertex.X - .5f) * 4 / 3 : vertex.X >= .5f ? 1 - (1 - vertex.X) * 4 / 3 : vertex.X * 4 / 3,
        };
        return quads.Select(quad => quad with
            { TopLeft = v(quad.TopLeft), TopRight = v(quad.TopRight), BottomRight = v(quad.BottomRight), BottomLeft = v(quad.BottomLeft) });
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
    private RenderFrame onTop(RenderFrame frame)
    {
        var top = new List<RenderQuad>();
        if (BuildInfo.Nightly)
        {
            // A song too: a nightly's plays never reach TaikOnline (ScoreClient.IsDevVersion).
            top.Add(Painter.Rect(400, 0, 480, 26, new RenderColor(0.55f, 0.12f, 0.1f, 0.85f)));
            top.Add(Painter.Text(Strings.T("nightly.banner"), 640, 13, 468, 22));
        }
        var bannerY = BuildInfo.Nightly ? 28 : 0;
        // A phone build left behind by a release: off TaikOnline until updated (the page opens from Settings › System).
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
            top.Add(Painter.Text(Strings.T("song_select.no_music"), 640, bannerY + 13, 508, 22));
        }
        // Banners over the 1280 box: fitted to the stage, kept at its top (the touch controls below keep their places).
        top = [.. Fitted(top, centred: true, atTop: true)];
        // Settings > Gameplay > Lyrics: a sample line over the menu, as the settings stand.
        if (_service?.LyricsPreview is { } lyricsLook)
            top.AddRange(LyricsOverlay.Quads(Painter, Strings.T("service.lyrics.sample"), lyricsLook));
        // Touch screens: the menu's buttons while an overlay that takes the controls is open (settings, pause, search,
        // scores, an online room), else the drum and, in Song Select, the search button. The back button
        // always: touch_drum (auto: until a controller or keys play; off) governs the drum alone, so a player without a
        // controller still reaches every menu.
        Application.TouchDrumEnabled = Arcade.TouchDrum != TouchDrumMode.Off;
        // Green's screens that only wait for a don: a tap anywhere is one, no drum over them. Retry, dan select, the reward
        // shop, the tutorials and the AI story (rims page, the face confirms) and the arcade's entry and song select need
        // both: they keep the drum.
        Application.TapPad = !Frontend.GameMovies || Scenes.OnLane ? null
            : Active.Id == FlowScenes.Result || Active.Id == FlowScenes.GameOver || Active.Id == FlowScenes.AiRemind
                || Active.Id == FlowScenes.AiRankUp || Active.Id == FlowScenes.AiReward ? 1 : null;
        SdlDonRenderer.ResolutionScale = Arcade.DonResolution / 100f;
        TouchDrum.FaceRadius = .42f * Arcade.TouchDrumSize / 100;
        TouchDrum.Squash = 1 - Arcade.TouchDrumTilt / 100f;
        TouchDrum.Lower = TouchDrum.FaceRadius * TouchDrum.Squash * Arcade.TouchDrumLower / 100;
        TouchDrum.Opacity = Arcade.TouchDrumOpacity / 100f;
        TouchDrum.Split = Arcade.TouchDrumLayout == TouchDrumLayout.Split || TouchDrum.Editing;
        if (!TouchDrum.Editing)
            TouchDrum.Dons = [Arcade.TouchDonLeft, Arcade.TouchDonRight];
        // Player setup is played with the drum itself (rims choose, the face picks): not an overlay here.
        Application.OverlayOpen = HomeMenuOpen || _service is { IsOpen: true } || _inputOverlays.Any(static overlay => overlay.IsOpen && overlay.TakesPointer)
            || _playerSetup is { SignInOpen: true };
        Application.DrumMenuCommands = !HomeMenuOpen && _service is not { IsOpen: true }
            && (_search.IsOpen || _scores.IsOpen || Room.Typing || DeviceTransfer.Typing);
        // Waddamburo's own screens draw their buttons (pause, search, notices, scores, an overlay's close): the touch ones
        // are Green's. They stay over a lane (the touch drum) and under an overlay that does not take the pointer.
        updatePointerModes();
        // The startup screens (boot to title) of a skin: a touch anywhere goes on to the entry, no buttons of ours either.
        var startup = Active.Id == FlowScenes.Boot || Active.Id == FlowScenes.Logo || Active.Id == FlowScenes.Title
            || Active.Id == FlowScenes.Caution || Active.Id == FlowScenes.Movie;
        // Green's song select and entry draw the top-right buttons in their movie (songTool_*: ResolveSurface).
        var movieTools = (greenListActive() || providerEntry()) && !Application.OverlayOpen;
        var skinButtons = movieTools || !Frontend.GameMovies && (Application.PointerInput && (!Application.OverlayOpen || _skinOverlay) || startup && !Application.OverlayOpen);
        // Over a lane: the skin's own buttons (a pause button) take their touches, and Green's back button goes while it
        // has any. ponytail: whether it has any is looked at once a second (a drawing pass), not every frame.
        var lane = Scenes.OnLane && !Frontend.GameMovies && !Application.OverlayOpen;
        Application.TouchButtonAt ??= (x, y) => Scenes.OnLane && !Frontend.GameMovies && Active.Player.ButtonAt(x, y);
        if (lane && Tick - _laneButtonsTick >= 60)
        {
            _laneButtonsTick = Tick;
            Active.Player.ButtonAt(-1e6f, -1e6f);
        }
        // The attract (its demo play too) shows no buttons of ours: a touch anywhere starts; an overlay over it keeps its back.
        var attract = (startup || _gameplay.Demo && Scenes.OnLane) && !Application.OverlayOpen;
        // In Green's top-right row, a skin's panel (notices, leaderboard) has its own close there: no back over it.
        Application.TouchBack = !skinButtons && !attract && !(lane && Active.Player.HasButtons)
            && !(Frontend.GameMovies && Application.OverlayOpen && _skinOverlay);
        Application.TouchSearch = !skinButtons && !Application.OverlayOpen && Active.Id == FlowScenes.SongSelect;
        Application.TouchFavourite = Application.TouchSearch && Arcade.Home; // favourites are home only
        // As the notices key: not over a lane (the attract's demo excepted), nor while search takes the letters.
        // E belongs to page navigation inside TaikOnline.
        Application.TouchNoticesKey = Active.Id == FlowScenes.DonRoom ? SdlKeyboardKey.F8 : GameActions.Key(GameAction.Notices);
        Application.TouchNotices = !skinButtons && !attract && !Application.OverlayOpen && _notices is not null && !Scenes.OnLane && !_search.IsOpen;
        Application.TouchKeyboard = PlatformInfo.IsMobile && _search.IsOpen && !_search.Skinned; // the skin's is in the field
        // Green at home: its buttons show on a desktop too, clicked with the mouse (an arcade cabinet has its own); not
        // over a lane, where Escape pauses (the back arrow there is for touch).
        var touch = PlatformInfo.IsMobile || Application.TouchActive;
        Application.MouseTouchButtons = Frontend.GameMovies && Arcade.Home && Arcade.GreenMouseButtons && !Scenes.OnLane;
        var buttons = touch || Application.MouseTouchButtons;
        Application.TouchKeys = !skinButtons && buttons ? touchKeys() : [];
        // Green: its screens' titles are at the top left, so the corner buttons go in one row at the top right, left of
        // the scene's key there (Scores); the notices' toasts move down under it. Over a lane the song's title is at the
        // top right: the back button (all there is there) goes to the top left.
        TouchDrum.TopRightRow = Frontend.GameMovies && !Scenes.OnLane;
        // Over a lane the corners get hit by mistake while drumming: the back button goes to the top centre.
        TouchDrum.BackCentred = Scenes.OnLane;
        TouchDrum.RowRight = Frontend.GameMovies && Application.TouchKeys is [{ Y: < .05f } corner, ..] ? corner.X - 4 / 1280f : 1;
        TouchDrum.TopTaken = TouchDrum.TopRightRow && buttons
            && (movieTools || Application.TouchBack || Application.TouchSearch || Application.TouchNotices) ? 80 : 0;
        // A review's lane drags (not while practice plays live: the drum is played there).
        Application.TouchDragArea = _gameplay.Reviewing && !_gameplay.Attempting && !Application.OverlayOpen
            ? new System.Drawing.RectangleF(0, 150f / 720, 1, 200f / 720) : null;
        var touchFrom = top.Count; // the touch controls from here: each keeps to its nearest side on another stage width
        var unshifted = (From: 0, To: 0);
        if (TouchDrum.Editing)
            top.AddRange(TouchDrumOverlay.EditorQuads(Painter, Application.TouchHits, SdlApplication.TicksNs, Strings.T("settings.touch_drum_edit.help")));
        if (buttons)
        {
            var (hits, now) = (Application.TouchHits, SdlApplication.TicksNs);
            var attractOrBoot = _gameplay.Demo && Scenes.OnLane || startup;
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
                top.Add(TouchDrumOverlay.BackQuad(Painter, hits, now, at(TouchDrum.Back), Active.Id == FlowScenes.DonRoom && DonRoom.BackFocused));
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
        // The F5 HUD last of all, over every button: it keeps to its corner.
        top.AddRange(Fitted(_performance.Quads()));
        if (top.Count == 0)
            return frame;
        return new RenderFrame(frame.ClearColor, frame.Quads.AddRange(top), frame.ContentAspectRatio)
        {
            BlurredQuads = frame.BlurredQuads,
            BackdropBrightness = frame.BackdropBrightness,
        };
    }

    // The touch buttons for what a keyboard does here that the drum can't (each presses the key the scene already reads):
    // song select's scores list and its navigation, a replay's and practice's play controls (their lane drags: TouchDragArea).
    // None under an overlay.
    private int _laneButtonsTick = -60;

    private TouchKey[] touchKeys()
    {
        if (Modal.IsOpen || Application.OverlayOpen)
            return [];
        // In stage pixels (1280x720).
        static TouchKey key(SdlKeyboardKey key, string label, float x, float y, float width = 140, float height = 70) =>
            new(key, label, x / 1280, y / 720, width / 1280, height / 720);
        // A column: at the right edge in song select (its list is centred), at the left over a lane (notes come from the right).
        static TouchKey[] column(float x, params (SdlKeyboardKey Key, string Label)[] keys) =>
            [.. keys.Select((entry, row) => key(entry.Key, entry.Label, x, 100 + row * 80))];
        // A row along the top, right of the back button: over a lane (its notes and drag are below).
        static TouchKey[] row(params (SdlKeyboardKey Key, string Label)[] keys) =>
            [.. keys.Select((entry, index) => key(entry.Key, entry.Label, 100 + index * 150, 8, 140, 63))];
        if (Active.Id == FlowScenes.SongSelect && _scores.IsOpen)
            return column(1132, (SdlKeyboardKey.Up, "^"), (SdlKeyboardKey.Down, "v"), (GameActions.Key(GameAction.Confirm), Strings.T("score_list.replay")),
                (SdlKeyboardKey.Left, "<"), (SdlKeyboardKey.Right, ">"), (GameActions.Key(GameAction.Leaderboard), Strings.T("touch.board")),
                (GameActions.Key(GameAction.Scores), Strings.T("touch.close")));
        if (Active.Id == FlowScenes.SongSelect && !_search.IsOpen)
            return [key(GameActions.Key(GameAction.Scores), Strings.T("touch.scores"), Frontend.GameMovies ? 1122 : 1052, 8, 150, 63)];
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

    private string? _uploadBanner;
    private string? _uploadBannerContext;
    private int _uploadBannerTick = -60;

    private string? uploadBanner()
    {
        var song = Active.Id == FlowScenes.SongSelect
            ? Hosts.SongSelect?.Session.CourseSelectSong ?? Hosts.SongSelect?.SongUnderCursor : null;
        var request = Active.Id == FlowScenes.Gameplay || Active.Id == FlowScenes.Result ? _gameplay.CurrentRequest : null;
        var auto = (Autoplay || DevAutoplay) && (Active.Id == FlowScenes.SongSelect || Active.Id == FlowScenes.Gameplay || Active.Id == FlowScenes.Result);
        var context = $"{Active.Id}:{song?.Descriptor.Key}:{request?.Song}:{Arcade.UploadCustomSongs}:{Arcade.UploadBanner}:{auto}:{_gameplay.Demo}:{SkinEditing}";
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
        if (!Arcade.UploadCustomSongs) return _uploadBanner = "custom_upload.banner_all";
        var blocked = request is not null ? _gameplay.UploadBlocked
            : song?.Descriptor.Charts.Any(chart => Assets.UploadBlocked(chart.ChartAsset)) == true;
        return _uploadBanner = blocked ? "custom_upload.banner_chart" : null;
    }

    private RenderFrame blackLoadingFrame()
    {
        var network = _indicators is null ? []
            : SceneTextures.Compose(_indicators.CreateNetworkSnapshot(1), _indicatorTextures,
                "Network", ResolveSurface).Quads;
        return new RenderFrame(RenderColor.Black, network, 1280d / 720d);
    }

    private IEnumerable<RenderQuad> pill()
    {
        var pairing = Sync.Pairing;
        if (pairing is null && _cardReplay is null)
            return _pill.Quads(); // home: the account picker shows and hides it
        // The game takes cards in the attract loop (its demo play too) and in entry (not from song select on), one at
        // a time.
        var entry = flowOf(Active.Id) is EntryFlow;
        if (pairing is not null)
        {
            pairing.Accepting = Active.Id != FlowScenes.Boot && flowOf(Active.Id) is AttractFlow or GameplayFlow { Demo: true }
                || entry && !Hosts.EntryCardPending;
            pairing.InEntry = entry;
            pairing.Allowed = (Arcade.PairingCode, Arcade.CardLinking);
        }
        if (entry && TakeCardFailure())
            Hosts.RejectEntryCard();
        if (entry && TakeCard() is { } card)
        {
            // A card already on a drum: the game reads it and refuses it (このデータはすでに読みこんでいます).
            if (TaikoGuest.Profiles.Any(profile => profile?.Baid == card.Baid))
            {
                Console.WriteLine($"Pairing: {card.Name} (baid {card.Baid}) is already playing; the card was refused.");
                Hosts.RefuseEntryCard();
            }
            else if (!Hosts.InsertEntryCard(card))
                Console.WriteLine("Pairing: the entry is busy with another card; this one was dropped.");
        }
        if (pairing is null)
            return _pill.Quads();
        // A card prompt of ours shows the code and the paired player itself.
        if (_indicators?.Scene.Player.Layers[1].Player.UsesProvider == true)
            return [];
        pairing.UpdatePill(_pill);
        return _pill.Quads();
    }
}
