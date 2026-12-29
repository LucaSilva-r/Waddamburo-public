using System.Buffers.Binary;
using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

public sealed class LumenPlayerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewMethodColorTransformAppliesChannelsAndRollsBackUnsupportedActions(bool fail)
    {
        var code = new List<byte>();
        void constant(byte index) => code.AddRange([0x96, 2, 0, 8, index]);
        void integer(int value) { code.AddRange([0x96, 5, 0, 7]); code.AddRange(BitConverter.GetBytes(value)); }
        constant(31); code.Add(0x1C); // named clip
        constant(53); code.Add(0x4E); // transform
        constant(54); // colorTransform assignment
        foreach (var value in new[] { 0, 0, 128, 255, 1, 1, 0, 0 }) integer(value);
        integer(8);
        constant(11); code.Add(0x1C); // flash
        constant(55); code.Add(0x4E); // geom
        constant(56); code.Add(0x53); // new ColorTransform
        code.Add(0x4F);
        if (fail) code.Add(0x04); // unsupported; preflight must leave colors untouched
        code.Add(0);
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31,
            removeOnThirdFrame: false, actionBytecode: code.ToArray()), 1280, 720);
        player.Advance();
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);
        if (fail)
        {
            Assert.Equal(new LumenRenderColor(0.5f, 1, 1, 0.5f), quad.MultiplyColor);
            Assert.Equal(LumenRenderColor.Transparent, quad.AddColor);
        }
        else
        {
            Assert.Equal(new LumenRenderColor(0, 0, 1, 1), quad.MultiplyColor);
            Assert.Equal(new LumenRenderColor(1, 128f / 255, 0, 0), quad.AddColor);
            Assert.Empty(player.Diagnostics);
            player.Advance(); player.Advance();
            Assert.Equal(quad.MultiplyColor, Assert.Single(player.CreateRenderSnapshot().Quads).MultiplyColor);
        }
    }

    [Fact]
    public void NamedChildSeekPreservesParentStateAndTransforms()
    {
        var movie = createMovie(placementNameStringIndex: 31);
        var child = movie.Sprites.Single(sprite => sprite.CharacterId == 7);
        var placement = child.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var wrapper = child with
        {
            CharacterId = 99,
            DeclaredFrameCount = 1,
            DeclaredLabelCount = 0,
            RepeatedLabelCount = 0,
            Timeline = [child.Timeline.OfKind(LmbCommandKind.ShowFrame).First(), placement with { CharacterId = 7 }],
        };
        var player = new LumenPlayer(movie with { Sprites = movie.Sprites.Add(wrapper) }, 1280, 720, rootCharacterId: 99);
        Assert.True(player.TryGetInstanceBounds("placed/placed", out var before));
        Assert.Equal(20, before.X);
        Assert.True(player.TryGotoLabel("placed", movie.Strings[0].Value, play: false));
        Assert.Equal(0, player.CurrentFrame);
        Assert.True(player.TryGetInstanceBounds("placed/placed", out var after));
        Assert.Equal(40, after.X);
        Assert.Equal(60, after.Y);
    }

    [Fact]
    public void InstanceOverlaysFollowTheirClipAndMatchByAncestorPath()
    {
        var movie = createMovie(placementNameStringIndex: 31);
        var child = movie.Sprites.Single(sprite => sprite.CharacterId == 7);
        var wrapper = child with
        {
            CharacterId = 99,
            DeclaredFrameCount = 1,
            DeclaredLabelCount = 0,
            RepeatedLabelCount = 0,
            Timeline = [child.Timeline.OfKind(LmbCommandKind.ShowFrame).First(),
                child.Timeline.OfKind(LmbCommandKind.PlaceObject).First() with { CharacterId = 7 }],
        };
        var player = new LumenPlayer(movie with { Sprites = movie.Sprites.Add(wrapper) }, 1280, 720, rootCharacterId: 99);
        var surface = new LumenNativeSurfaceKey("name:test");
        int overlays() => player.CreateRenderSnapshot(1).Quads.Count(quad => quad.NativeSurface == surface);

        player.SetInstanceOverlay("placed/placed", surface, new LumenNativeSurfacePlacement(0, 0, 10, 10));
        Assert.Equal(1, overlays()); // only the inner clip
        player.SetInstanceOverlay("placed/placed", null);
        player.SetInstanceOverlay("placed", surface, new LumenNativeSurfacePlacement(0, 0, 10, 10));
        Assert.Equal(2, overlays()); // every clip with that name
        player.SetInstanceOverlay("placed", null);
        player.SetInstanceOverlay("other/placed", surface, new LumenNativeSurfacePlacement(0, 0, 10, 10));
        Assert.Equal(0, overlays());
    }

    [Fact]
    public void FastForwardRunsANamedClipAheadOfTheRest()
    {
        var movie = createMovie(placementNameStringIndex: 31, actionBytecode: [0x00]);
        var child = movie.Sprites.Single(sprite => sprite.CharacterId == 7);
        var wrapper = child with
        {
            CharacterId = 99,
            DeclaredFrameCount = 1,
            DeclaredLabelCount = 0,
            RepeatedLabelCount = 0,
            Timeline = [child.Timeline.OfKind(LmbCommandKind.ShowFrame).First(),
                child.Timeline.OfKind(LmbCommandKind.PlaceObject).First() with { CharacterId = 7 }],
        };
        var player = new LumenPlayer(movie with { Sprites = movie.Sprites.Add(wrapper) }, 1280, 720, rootCharacterId: 99);
        Assert.Equal((0, true), player.InstanceFrame("placed"));
        Assert.True(player.TryGetLabelFrame("placed", "end", out var end));
        Assert.Equal(2, end);
        Assert.True(player.TryFastForward("placed", end));
        Assert.Equal((end, true), player.InstanceFrame("placed"));
        Assert.Equal(0, player.CurrentFrame);
        // Already there, or no such clip or label.
        Assert.False(player.TryFastForward("placed", end));
        Assert.False(player.TryFastForward("missing", 1));
        Assert.False(player.TryGetLabelFrame("placed", "missing", out _));
        Assert.Null(player.InstanceFrame("missing"));
    }

    [Fact]
    public void NamedClipBoundsUseItsAuthoredTransform()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31), 1280, 720);
        Assert.True(player.TryGetInstanceBounds("placed", out var bounds));
        Assert.Equal(new LumenNativeSurfacePlacement(10, 20, 100, 50), bounds);
        Assert.False(player.TryGetInstanceBounds("missing", out _));
        Assert.False(player.TryGotoLabel("placed", "missing"));
        Assert.False(player.TryGotoLabel("missing", "idle"));
    }

    [Fact]
    public void NativeCallbackCanRevealAndHideAnAuthoredEffectClip()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31), 1280, 720);

        Assert.True(player.TrySetInstanceAlpha("placed", 1));
        Assert.Equal(1, Assert.Single(player.CreateRenderSnapshot().Quads).MultiplyColor.Alpha);
        Assert.True(player.TrySetInstanceAlpha("placed", 0));
        Assert.Equal(0, Assert.Single(player.CreateRenderSnapshot().Quads).MultiplyColor.Alpha);
        // The movie's own snapshot still tells where it is; a scene's frame leaves it out until it shows again.
        var scene = new LumenScenePlayer(1280, 720, [new LumenSceneLayer(player, LumenMatrix.Identity, 0, 4096)]);
        Assert.Empty(scene.CreateRenderSnapshot().Quads);
        Assert.True(player.TrySetInstanceAlpha("placed", 1));
        Assert.Single(scene.CreateRenderSnapshot().Quads);
        Assert.False(player.TrySetInstanceAlpha("missing", 1));
    }

    [Fact]
    public void FramePlacementsProduceImmutableTransformedRenderSnapshots()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        var first = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(4U, first.TextureIndex);
        Assert.Equal(new LumenRenderVertex(10, 20, 0, 0), first.TopLeft);
        Assert.Equal(new LumenRenderVertex(110, 70, 1, 1), first.BottomRight);
        Assert.Equal(new LumenRenderColor(0.5f, 1, 1, 0.5f), first.MultiplyColor);

        player.Advance();

        var second = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), second.TopLeft);
        Assert.Equal(new LumenRenderVertex(130, 90, 1, 1), second.BottomRight);
        Assert.Equal(first.MultiplyColor, second.MultiplyColor);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");

        player.Advance();
        Assert.Empty(player.CreateRenderSnapshot().Quads);

        player.Advance();
        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(0, player.CurrentFrame);
    }

    [Theory]
    [InlineData(8, LumenRenderBlend.Add)]
    [InlineData(4, LumenRenderBlend.Screen)]
    public void BlendModeFlowsIntoRenderSnapshot(ushort flashMode, LumenRenderBlend expected)
    {
        var player = new LumenPlayer(createMovie(firstBlendMode: flashMode), 1280, 720);

        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);

        Assert.Equal(expected, quad.Blend);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_BLEND_MODE_DEFERRED");
    }

    [Fact]
    public void HostSurfaceRendersIntoNamedFillZeroGeometry()
    {
        var movie = createMovie(placementNameStringIndex: 31, geometryFlags: 0);
        var gray = new LmbColorTransform(102, 102, 102, 255);
        movie = movie with
        {
            ColorTransforms = [.. movie.ColorTransforms, gray],
            Shapes = [.. movie.Shapes.Select(shape => shape with
            {
                Geometry = [.. shape.Geometry.Select(geometry => geometry with { TextureIndex = (uint)movie.ColorTransforms.Length })],
            })],
        };
        var player = new LumenPlayer(movie, 1280, 720);
        var surface = new LumenNativeSurfaceKey("song-title:7");

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        player.SetNativeFill("placed", surface);
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);

        Assert.Equal(surface, quad.NativeSurface);
        Assert.Equal(new LumenRenderVertex(10, 20, 0, 0), quad.TopLeft);
        Assert.Equal(new LumenRenderVertex(110, 70, 1, 1), quad.BottomRight);
        // The colour the shape names in its texture's place tints a fill only when asked.
        player.SetTintedNativeFill("placed", surface);
        var tinted = Assert.Single(player.CreateRenderSnapshot().Quads).MultiplyColor;
        Assert.Equal(quad.MultiplyColor.Red * 0.4f, tinted.Red, 0.001f);
        Assert.True(player.RemoveNativeFill("placed"));
        Assert.Empty(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void HostSurfaceCanUseACharacterSizedPlacementCenteredOnTheSlotOrigin()
    {
        var player = new LumenPlayer(
            createMovie(placementNameStringIndex: 31, geometryFlags: 0),
            1280,
            720);

        player.SetNativeFill(
            "placed",
            new LumenNativeSurfaceKey("don:0"),
            LumenNativeSurfacePlacement.Centered(600, 600));
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);

        Assert.Equal(new LumenRenderVertex(-290, -280, 0, 0), quad.TopLeft);
        Assert.Equal(new LumenRenderVertex(310, 320, 1, 1), quad.BottomRight);
    }

    [Fact]
    public void CharacterReplacementRetainsTheAuthoredInstanceName()
    {
        var player = new LumenPlayer(
            createMovie(
                placementNameStringIndex: 31,
                geometryFlags: 0,
                replaceOnSecondFrame: true),
            1280,
            720);
        var surface = new LumenNativeSurfaceKey("replacement-surface");
        player.SetNativeFill("placed", surface);

        player.Advance();

        Assert.Equal(surface, Assert.Single(player.CreateRenderSnapshot().Quads).NativeSurface);
    }

    [Fact]
    public void MatrixCompositionAppliesChildBeforeParent()
    {
        var local = new LumenMatrix(2, 0, 0, 3, 5, 7);
        var parent = new LumenMatrix(0, 1, -1, 0, 20, 30);

        var sequential = parent.Transform(local.Transform(4, 6).X, local.Transform(4, 6).Y);
        var composed = local.Then(parent).Transform(4, 6);

        Assert.Equal(sequential, composed);
    }

    [Fact]
    public void RenderSnapshotInterpolatesBetweenPreviousAndCurrentTickState()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        player.Advance();
        var previous = Assert.Single(player.CreateRenderSnapshot(0).Quads);
        var halfway = Assert.Single(player.CreateRenderSnapshot(0.5f).Quads);
        var current = Assert.Single(player.CreateRenderSnapshot(1).Quads);

        Assert.Equal(new LumenRenderVertex(10, 20, 0, 0), previous.TopLeft);
        Assert.Equal(new LumenRenderVertex(20, 30, 0, 0), halfway.TopLeft);
        Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), current.TopLeft);
    }

    [Fact]
    public void RenderSnapshotTreatsLargeTranslationAsCut()
    {
        var player = new LumenPlayer(createMovie(secondX: 250), 1280, 720);

        player.Advance();
        var atStartOfPresentationInterval = Assert.Single(player.CreateRenderSnapshot(0).Quads);

        Assert.Equal(new LumenRenderVertex(250, 40, 0, 0), atStartOfPresentationInterval.TopLeft);
    }

    [Fact]
    public void SceneCanInterpolateBeatAndRealtimePlayersIndependently()
    {
        var beat = new LumenPlayer(createMovie(), 1280, 720);
        var realtime = new LumenPlayer(createMovie(), 1280, 720);
        beat.Advance();
        realtime.Advance();
        var scene = new LumenScenePlayer(1280, 720,
            [new(beat, LumenMatrix.Identity, 0, 5), new(realtime, LumenMatrix.Identity, 5, 5)]);
        var snapshot = scene.CreateRenderSnapshot(1, player => player == beat ? .25f : 1);
        Assert.Equal(15, snapshot.Quads[0].TopLeft.X);
        Assert.Equal(30, snapshot.Quads[1].TopLeft.X);
    }

    [Fact]
    public void RenderSnapshotTreatsAbruptMultiplyColorChangeAsCut()
    {
        var player = new LumenPlayer(createMovie(secondColorIndex: 1), 1280, 720);

        player.Advance();
        var atStartOfPresentationInterval = Assert.Single(player.CreateRenderSnapshot(0).Quads);

        Assert.Equal(LumenRenderColor.Transparent, atStartOfPresentationInterval.MultiplyColor);
    }

    [Fact]
    public void RenderSnapshotDoesNotExposeHiddenChildPositionsWhenParentAppears()
    {
        var player = new LumenPlayer(createRevealMovie(), 1280, 720);
        var hidden = Assert.Single(player.CreateRenderSnapshot(1).Quads);

        player.Advance();
        var firstPresented = Assert.Single(player.CreateRenderSnapshot(0).Quads);
        var current = Assert.Single(player.CreateRenderSnapshot(1).Quads);

        Assert.Equal(0, hidden.MultiplyColor.Alpha);
        Assert.NotEqual(hidden.TopLeft, current.TopLeft);
        Assert.Equal(current.TopLeft, firstPresented.TopLeft);
        Assert.Equal(current.TopRight, firstPresented.TopRight);
        Assert.Equal(current.MultiplyColor, firstPresented.MultiplyColor);
    }

    [Theory]
    [InlineData(-0.01f)]
    [InlineData(1.01f)]
    [InlineData(float.NaN)]
    public void RenderSnapshotRejectsInvalidInterpolationFraction(float fraction)
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        Assert.Throws<ArgumentOutOfRangeException>(() => player.CreateRenderSnapshot(fraction));
    }

    [Fact]
    public void SeekRestoresExactF105SnapshotAndResetsInterpolation()
    {
        var player = new LumenPlayer(createMovie(includeSeekKey: true), 1280, 720);

        player.Seek(2);

        Assert.Equal(2, player.CurrentFrame);
        var previous = Assert.Single(player.CreateRenderSnapshot(0).Quads);
        var current = Assert.Single(player.CreateRenderSnapshot(1).Quads);
        Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), current.TopLeft);
        Assert.Equal(current, previous);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_KEYFRAMES_DEFERRED");
    }

    [Fact]
    public void SeekWithoutSnapshotReplaysOrdinaryFramesFromStart()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        player.Seek(1);

        Assert.Equal(1, player.CurrentFrame);
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), quad.TopLeft);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void TimelineScrubbingRestoresEarlierFrameAfterSeekingToEnd()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);
        var first = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(3, player.FrameCount);

        player.Seek(player.FrameCount - 1);
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        player.Seek(0);

        Assert.Equal(0, player.CurrentFrame);
        Assert.Equal(first, Assert.Single(player.CreateRenderSnapshot(0).Quads));
        Assert.Equal(first, Assert.Single(player.CreateRenderSnapshot(1).Quads));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void SeekRejectsFramesOutsideRootTimeline(int frame)
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        Assert.Throws<ArgumentOutOfRangeException>(() => player.Seek(frame));
    }

    [Fact]
    public void StopAndPlayControlRootTimelineAdvancement()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        player.Stop();
        player.Advance();
        Assert.False(player.IsPlaying);
        Assert.Equal(0, player.CurrentFrame);

        player.Play();
        player.Advance();
        Assert.True(player.IsPlaying);
        Assert.Equal(1, player.CurrentFrame);
    }

    [Fact]
    public void TimelineLoopReusesSurvivingPlacementScriptState()
    {
        var player = new LumenPlayer(createMovie(
            placementNameStringIndex: 31,
            removeOnThirdFrame: false,
            actionBytecode:
            [
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
                0x4F,
                0x00,
            ]), 1280, 720);

        player.Advance();
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        player.Advance();
        player.Advance();

        Assert.Equal(0, player.CurrentFrame);
        Assert.Empty(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void OneFrameTimelineDoesNotLoopOrRerunItsFrameScript()
    {
        // Root: one frame whose script does n = n + "x" (Flash leaves a one-frame timeline alone).
        var file = createLmb(
            words(LmbTags.MovieProperties, 0, 0, 0, 7, 0, 0, 0, bits(60)),
            record(LmbTags.StringPool, stringPool("n", "x")),
            record(LmbTags.ActionPool, actionPool(
            [
                0x96, 0x03, 0x00, 0x09, 0x00, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x00, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x01, 0x00,
                0x47,
                0x1D,
                0x00,
            ])),
            words(LmbTags.DefineSprite, 7, 0, 0, 0, 1, 0, 0),
            words(LmbTags.ShowFrame, 0, 1),
            words(LmbTags.DoAction, 0, 0));
        var player = new LumenPlayer(LmbSemanticReader.Read(file).Value, 1280, 720);

        for (var tick = 0; tick < 3; tick++)
            player.Advance();

        Assert.Equal("undefinedx", player.ReadScriptValue("n"));
    }

    [Fact]
    public void TimelineUpdatesDoNotOverwriteAScriptOwnedTransform()
    {
        var player = new LumenPlayer(createMovie(
            placementNameStringIndex: 31,
            removeOnThirdFrame: false,
            actionBytecode:
            [
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x96, 0x08, 0x00,
                    0x09, 0x2E, 0x00,
                    0x07, 0x4D, 0x00, 0x00, 0x00,
                0x4F,
                0x00,
            ]), 1280, 720);

        player.Advance();
        Assert.Equal(77, Assert.Single(player.CreateRenderSnapshot().Quads).TopLeft.X);
        player.Advance();
        player.Advance();

        Assert.Equal(0, player.CurrentFrame);
        Assert.Equal(77, Assert.Single(player.CreateRenderSnapshot().Quads).TopLeft.X);
    }

    [Fact]
    public void GotoLabelRestoresFrameAndAppliesRequestedPlaybackState()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        player.GotoLabel("middle", play: false);
        Assert.False(player.IsPlaying);
        Assert.Equal(1, player.CurrentFrame);
        Assert.Single(player.CreateRenderSnapshot().Quads);
        player.Advance();
        Assert.Equal(1, player.CurrentFrame);

        player.GotoLabel("end", play: true);
        Assert.True(player.IsPlaying);
        Assert.Equal(2, player.CurrentFrame);
        Assert.Empty(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void GotoLabelRejectsUnknownLabelWithoutChangingState()
    {
        var player = new LumenPlayer(createMovie(), 1280, 720);

        Assert.Throws<KeyNotFoundException>(() => player.GotoLabel("missing", play: false));
        Assert.True(player.IsPlaying);
        Assert.Equal(0, player.CurrentFrame);
    }

    [Fact]
    public void SimpleStopFrameActionRunsAfterEnteringFrame()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [0x07, 0x00]), 1280, 720);

        player.Advance();

        Assert.Equal(1, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
        player.Advance();
        Assert.Equal(1, player.CurrentFrame);
    }

    [Fact]
    public void TimelineGoToLabelActionJumpsCurrentClipAndContinuesPlaying()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x8C, 0x02, 0x00, 0x01, 0x00,
            0x06,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Equal(2, player.CurrentFrame);
        Assert.True(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void TimelineJumpExecutesTheDestinationFramesAction()
    {
        var player = new LumenPlayer(createMovie(
            actionBytecode: [
                0x8C, 0x02, 0x00, 0x01, 0x00,
                0x06,
                0x00,
            ],
            targetActionBytecode: [0x07, 0x00]), 1280, 720);

        player.Advance();

        Assert.Equal(2, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void EmbeddedFrameJumpUsesZeroBasedFrameIndex()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x81, 0x02, 0x00, 0x02, 0x00, 0x06, 0x00,
        ], targetActionBytecode: [0x07, 0x00]), 1280, 720);
        player.Advance();
        Assert.Equal(2, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void StopAfterEmbeddedFrameJumpAppliesToDestination()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x81, 0x02, 0, 0x02, 0, 0x07, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.Equal(2, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        player.Advance();
        Assert.Equal(2, player.CurrentFrame);
    }

    [Theory]
    [InlineData(0x07, 1, 0, true)]
    [InlineData(0x06, 0, 0, false)]
    [InlineData(0x07, 1, 0x07, false)]
    [InlineData(0x06, 0, 0x06, true)]
    public void ExplicitPlaybackAndStackJumpRespectInstructionOrder(byte prefix, byte jumpFlags,
        byte suffix, bool expectedPlaying)
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            prefix,
            0x96, 0x05, 0, 0x07, 3, 0, 0, 0,
            0x9F, 0x01, 0, jumpFlags, suffix, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.Equal(2, player.CurrentFrame);
        Assert.Equal(expectedPlaying, player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void PlayingJumpToCurrentFrameOverridesEarlierStop()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x07, 0x96, 0x05, 0, 0x07, 2, 0, 0, 0,
            0x9F, 0x01, 0, 1, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.Equal(1, player.CurrentFrame);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void TraceDiscardsItsValueAndContinues()
    {
        // push true; trace; stop
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x02, 0, 0x05, 1,
            0x26, 0x07, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.False(player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void EmptyDiscardAfterGuardDoesNotAbortRemainingActions()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x02, 0, 0x05, 1,
            0x9D, 0x02, 0, 0x05, 0,
            0x96, 0x02, 0, 0x05, 0,
            0x17, 0x07, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.False(player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void HostNotificationDoesNotPreventFollowingStop()
    {
        var payload = System.Text.Encoding.UTF8.GetBytes("FSCommand:synthetic\0done\0");
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x83, (byte)payload.Length, 0, .. payload, 0x07, 0x00,
        ]), 1280, 720);
        var commands = new List<(string, string)>();
        player.HostCommand += (command, argument) => commands.Add((command, argument));
        player.Advance();
        Assert.Equal(("synthetic", "done"), Assert.Single(commands));
        Assert.False(player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Theory]
    [InlineData(2.75f, 2f)]
    [InlineData(-2.75f, -2f)]
    public void IntegerConversionTruncatesTowardZero(float input, float expected)
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x03, 0, 0x09, 9, 0, 0x1C,
            0x96, 0x03, 0, 0x09, 46, 0,
            0x96, 0x05, 0, 0x01, .. BitConverter.GetBytes(input),
            0x18, 0x4F, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.Equal(30 + expected, Assert.Single(player.CreateRenderSnapshot().Quads).TopLeft.X);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void MathRandomReturnsFiniteValuesInUnitInterval()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x03, 0, 0x09, 9, 0, 0x1C,
            0x96, 0x03, 0, 0x09, 46, 0,
            0x96, 0x08, 0, 0x07, 0, 0, 0, 0, 0x09, 41, 0, 0x1C,
            0x96, 0x03, 0, 0x09, 52, 0, 0x52, 0x4F, 0x00,
        ]), 1280, 720);
        for (var sample = 0; sample < 20; sample++)
        {
            player.GotoFrame(1, false);
            var x = Assert.Single(player.CreateRenderSnapshot().Quads).TopLeft.X;
            Assert.InRange(x, 30, 31);
        }
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void ExternalUrlRemainsUnsupportedWithoutExecutingPrefix()
    {
        var payload = System.Text.Encoding.UTF8.GetBytes("https://example.invalid/\0_blank\0");
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x07, 0x83, (byte)payload.Length, 0, .. payload, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, item => item.Code == "LUM_ACTION_DEFERRED");
    }

    [Theory]
    [InlineData(3, 0, 0, 2, false)]
    [InlineData(3, 1, 0, 2, true)]
    [InlineData(2, 0, 0, 1, false)]
    [InlineData(2, 2, 1, 2, false)]
    [InlineData(0, 0, 0, 1, true)]
    [InlineData(4, 0, 0, 1, true)]
    public void StackFrameJumpUsesOneBasedFramesAndIgnoresInvalidTargets(
        byte frame, byte flags, byte bias, int expectedFrame, bool expectedPlaying)
    {
        byte[] jump = (flags & 2) != 0
            ? [0x9F, 0x03, 0x00, flags, bias, 0x00]
            : [0x9F, 0x01, 0x00, flags];
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x05, 0x00, 0x07, frame, 0x00, 0x00, 0x00,
            .. jump, 0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Equal(expectedFrame, player.CurrentFrame);
        Assert.Equal(expectedPlaying, player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void StackLabelJumpRunsDestinationAction()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x03, 0x00, 0x00, 0x01, 0x00,
            0x9F, 0x01, 0x00, 0x01, 0x00,
        ], targetActionBytecode: [0x07, 0x00]), 1280, 720);

        player.Advance();

        Assert.Equal(2, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Theory]
    [InlineData(50, 2, false)]
    [InlineData(51, 1, true)]
    public void StackFrameJumpResolvesAbsolutePathsAndIgnoresNonTimelineTargets(
        byte stringIndex, int expectedFrame, bool expectedPlaying)
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x03, 0x00, 0x00, stringIndex, 0x00,
            0x9F, 0x01, 0x00, 0x00, 0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Equal(expectedFrame, player.CurrentFrame);
        Assert.Equal(expectedPlaying, player.IsPlaying);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void TargetFrameActionTakesPrecedenceOverRequestedPlaybackState()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [0x06, 0x00]), 1280, 720);

        player.GotoFrame(1, play: false);

        Assert.Equal(1, player.CurrentFrame);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void UnsupportedFrameActionDoesNotPartiallyExecuteSimplePrefix()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [0x07, 0x04, 0x00]), 1280, 720);

        player.Advance();

        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ConditionalFrameActionUsesTypedPushAndBranchOperands()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x02, 0x00, 0x05, 0x01,
            0x9D, 0x02, 0x00, 0x06, 0x00,
            0x06,
            0x99, 0x02, 0x00, 0x01, 0x00,
            0x07,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.False(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void FailedPrimitiveActionDoesNotCommitPlaybackChanges()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [0x07, 0x12, 0x00]), 1280, 720);

        player.Advance();

        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void PrimitiveActionInstructionBudgetStopsInfiniteBranchWithoutSideEffects()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x07,
            0x99, 0x02, 0x00, 0xFB, 0xFF,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_LIMIT");
    }

    [Fact]
    public void RuntimeLimitsRejectInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LumenRuntimeLimits(maxInstructionsPerAction: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LumenRuntimeLimits(maxStackValues: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LumenRuntimeLimits(maxPendingActions: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LumenRuntimeLimits(maxRegisters: 0));
    }

    [Fact]
    public void ConfiguredInstructionLimitRollsBackPlaybackMutation()
    {
        var player = new LumenPlayer(
            createMovie(actionBytecode: [0x07, 0x00]),
            1280,
            720,
            limits: new LumenRuntimeLimits(maxInstructionsPerAction: 1));

        player.Advance();

        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_LIMIT");
    }

    [Fact]
    public void ConfiguredStackLimitRollsBackPlaybackMutation()
    {
        var player = new LumenPlayer(
            createMovie(actionBytecode: [0x07, 0x96, 0x02, 0x00, 0x02, 0x02, 0x00]),
            1280,
            720,
            limits: new LumenRuntimeLimits(maxStackValues: 1));

        player.Advance();

        Assert.True(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_LIMIT");
    }

    [Fact]
    public void PendingActionLimitDropsExcessWorkWithStableDiagnostic()
    {
        var player = new LumenPlayer(
            createMovie(actionBytecode: [0x07, 0x00], duplicateAction: true),
            1280,
            720,
            limits: new LumenRuntimeLimits(maxPendingActions: 1));

        player.Advance();

        Assert.False(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_QUEUE_LIMIT");
    }

    [Fact]
    public void PrimitiveArithmeticAndComparisonCanDrivePlaybackBranch()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x0A, 0x00,
            0x07, 0x02, 0x00, 0x00, 0x00,
            0x07, 0x03, 0x00, 0x00, 0x00,
            0x47,
            0x96, 0x05, 0x00, 0x07, 0x05, 0x00, 0x00, 0x00,
            0x49,
            0x9D, 0x02, 0x00, 0x06, 0x00,
            0x06,
            0x99, 0x02, 0x00, 0x01, 0x00,
            0x07,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.False(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void NamedClipMemberActionCanHidePlacedContent()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void AFailedActionKeepsWhatItAlreadyWrote()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
            0x4F,
            0x12,
            0x00,
        ]), 1280, 720);

        player.Advance();

        // clip._visible = false ran before the Not on an empty stack failed the action: as in Flash, it stays.
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void RegisterValuesCanFeedNamedClipMembers()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x02, 0x00, 0x05, 0x00,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void UnresolvedFunctionReturnsUndefinedAndAllowsInitializerToFinish()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x0D, 0x00,
            0x07, 0x2A, 0x00, 0x00, 0x00,
            0x07, 0x01, 0x00, 0x00, 0x00,
            0x09, 0x01, 0x00,
            0x3D,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_CALL_UNRESOLVED");
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ClassBootstrapValuesCompleteAndReachAuthoredStop()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x9B, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00,
                0x00,
            0x96, 0x03, 0x00, 0x09, 0x00, 0x00,
            0x1C,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x04, 0x00,
            0x1C,
            0x69,
            0x96, 0x0F, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
                0x07, 0x02, 0x00, 0x00, 0x00,
                0x07, 0x02, 0x00, 0x00, 0x00,
            0x42,
            0x17,
            0x96, 0x08, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x09, 0x04, 0x00,
            0x40,
            0x17,
            0x96, 0x0A, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x04, 0x00,
                0x09, 0x01, 0x00,
            0x52,
            0x17,
            0x96, 0x0A, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
            0x63,
            0x96, 0x05, 0x00, 0x07, 0x02, 0x00, 0x00, 0x00,
            0x61,
            0x17,
            0x07,
            0x00,
        ]), 1280, 720);

        player.Advance();
        player.Advance();

        Assert.Equal(1, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void RegisterClassBindsAnExistingExportAndRunsItsConstructor()
    {
        var player = new LumenPlayer(createMovie(
            rootExportStringIndex: 5,
            actionBytecode: [
                0x8E, 0x09, 0x00,
                    0x00, 0x00,
                    0x00, 0x00,
                    0x02,
                    0x01, 0x00,
                    0x0F, 0x00,
                    0x96, 0x02, 0x00, 0x04, 0x01,
                    0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
                    0x4F,
                    0x00,
                0x96, 0x03, 0x00, 0x09, 0x00, 0x00,
                0x1C,
                0x96, 0x0B, 0x00,
                    0x09, 0x05, 0x00,
                    0x07, 0x02, 0x00, 0x00, 0x00,
                    0x09, 0x04, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x06, 0x00,
                0x52,
                0x17,
                0x07,
                0x00,
            ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.False(player.IsPlaying);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void ConstructorQueuedCallbacksAreReadyOnLoadWithinTheSharedActionBudget(int budget, bool exported)
    {
        var movie = createMovie(rootExportStringIndex: 5,
            actionBytecode: [
                // Register a class whose constructor seeks the callback registration frame.
                0x8E, 9, 0, 16, 0, 0, 0, 2, 1, 0, 7, 0,
                    0x81, 2, 0, 2, 0, 0x07, 0,
                0x96, 3, 0, 9, 5, 0,
                0x96, 5, 0, 7, 2, 0, 0, 0,
                0x96, 3, 0, 9, 4, 0, 0x1C,
                0x96, 3, 0, 9, 6, 0, 0x52, 0x17, 0,
            ],
            targetActionBytecode: [
                // Export a callback that changes this._visible.
                0x8E, 12, 0, 16, 0, 1, 0, 3, 1, 0, 2, 0, 0, 15, 0,
                    0x96, 2, 0, 4, 1,
                    0x96, 5, 0, 9, 2, 0, 4, 2, 0x4F, 0,
                0x96, 3, 0, 9, 9, 0, 0x1C,
                0x96, 8, 0, 9, 15, 0, 7, 3, 0, 0, 0,
                0x96, 3, 0, 9, 11, 0, 0x1C,
                0x96, 3, 0, 9, 12, 0, 0x4E,
                0x96, 3, 0, 9, 13, 0, 0x4E,
                0x96, 3, 0, 9, 14, 0, 0x52, 0x17, 0,
            ]);
        var root = movie.Sprites.Single(sprite => sprite.CharacterId == 7);
        movie = movie with { Sprites = [root with { Timeline = [
            LmbTimelineCommand.ShowFrame(0, 1, default), LmbTimelineCommand.DoAction(0, 0, default),
            LmbTimelineCommand.ShowFrame(1, 0, default),
            LmbTimelineCommand.ShowFrame(2, 1, default), LmbTimelineCommand.DoAction(1, 0, default),
        ] }, .. movie.Sprites.Where(sprite => sprite.CharacterId != 7)] };

        var player = new LumenPlayer(movie, 1280, 720, limits: new(maxPendingActions: budget));

        Assert.Equal(exported, player.CallbackNames.Contains("SetVisible"));
        Assert.Equal(!exported, player.Diagnostics.Any(diagnostic => diagnostic.Code == "LUM_ACTION_QUEUE_LIMIT"));
        if (exported)
        {
            Assert.True(player.TryInvokeCallback("SetVisible", [LumenHostValue.FromBoolean(false)]));
            Assert.Empty(player.Diagnostics);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChildConstructorCanReadParentStateWhenClassesRegisterInEitherOrder(bool beforePlacement)
    {
        var template = createMovie();
        var childExport = (ushort)template.Strings.Length;
        var childName = (ushort)(childExport + 1);
        var parentMember = (ushort)(childExport + 2);
        ushort name(string value) => (ushort)template.Strings.Single(item => item.Value == value).Index;
        static void constant(List<byte> code, ushort index) => code.AddRange([0x96, 3, 0, 9, (byte)index, (byte)(index >> 8)]);
        static void integer(List<byte> code, int value) { code.AddRange([0x96, 5, 0, 7]); code.AddRange(BitConverter.GetBytes(value)); }
        static void self(List<byte> code) => code.AddRange([0x96, 2, 0, 4, 1]);
        var parentBody = new List<byte>();
        self(parentBody); constant(parentBody, name("value")); integer(parentBody, 37); parentBody.AddRange([0x4F, 0]);
        var childBody = new List<byte>();
        self(childBody); constant(childBody, name("copy")); self(childBody); constant(childBody, parentMember);
        childBody.Add(0x4E); constant(childBody, name("value")); childBody.AddRange([0x4E, 0x4F, 0]);
        var registration = new List<byte>();
        void register(ushort export, List<byte> body)
        {
            var anonymous = name("");
            registration.AddRange([0x8E, 9, 0, (byte)anonymous, (byte)(anonymous >> 8), 0, 0, 2, 1, 0, (byte)body.Count, (byte)(body.Count >> 8)]);
            registration.AddRange(body);
            constant(registration, export); integer(registration, 2); constant(registration, name("Object"));
            registration.Add(0x1C); constant(registration, name("registerClass")); registration.AddRange([0x52, 0x17]);
        }
        // Register the child first; both classes must be ready before constructing the display tree.
        register(childExport, childBody); register(name("RootExport"), parentBody); registration.Add(0);
        var readState = new List<byte>();
        constant(readState, name("placed")); readState.Add(0x1C);
        constant(readState, childName); readState.Add(0x4E);
        constant(readState, name("copy")); readState.Add(0x4E);
        integer(readState, 1); constant(readState, name("resource")); readState.Add(0x1C);
        constant(readState, name("ResolveVisible")); readState.AddRange([0x52, 0x17, 0]);
        var movie = createMovie(actionBytecode: beforePlacement ? [0] : [.. registration],
            packageActionBytecode: beforePlacement ? [.. registration] : null,
            targetActionBytecode: [.. readState]);
        var original = movie.Sprites.Single(sprite => sprite.CharacterId == 7);
        var place = original.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var root = original with { Timeline = [LmbTimelineCommand.ShowFrame(0, 1, default),
            place with { CharacterId = 100, NameStringIndex = name("placed") },
            LmbTimelineCommand.ShowFrame(1, 2, default),
            LmbTimelineCommand.DoAction(0, 0x01000000, default), LmbTimelineCommand.DoAction(1, 0, default)] };
        var parent = new LmbSpriteDefinition(100, 0, 1, 0, 0, [0, name("RootExport")],
            [LmbTimelineCommand.ShowFrame(0, 1, default), place with { CharacterId = 101, NameStringIndex = childName }], default);
        var child = new LmbSpriteDefinition(101, 0, 1, 0, 0, [0, childExport], [LmbTimelineCommand.ShowFrame(0, 0, default)], default);
        movie = movie with { Strings = movie.Strings.AddRange(new LmbString[] { new(childExport, "ChildExport", 0), new(childName, "child", 0), new(parentMember, "_parent", 0) }),
            Sprites = [root, parent, child, .. movie.Sprites.Where(sprite => sprite.CharacterId != 7)] };
        var observed = false;
        var player = new LumenPlayer(movie, 1280, 720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", call =>
                {
                    observed = true;
                    Assert.Equal(37d, call.Arguments[0].AsNumber());
                    return LumenHostValue.Undefined;
                }))));

        player.Advance();

        Assert.Equal(37d, player.ReadScriptValue("placed.value"));
        Assert.Equal(37d, player.ReadScriptValue("placed.child.copy"));
        Assert.True(observed);
        Assert.Empty(player.Diagnostics);
    }

    [Fact]
    public void PackageTimelineBootstrapsBeforeRootTimeline()
    {
        var calls = 0;
        var packageAction = new byte[]
        {
            0x96, 0x0A, 0x00,
                0x07, 0x2A, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x07, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x08, 0x00,
            0x52,
            0x17,
            0x00,
        };

        _ = new LumenPlayer(
            createMovie(packageActionBytecode: packageAction),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", call =>
                {
                    calls++;
                    Assert.Equal(42, call.Arguments[0].AsNumber());
                    return LumenHostValue.Undefined;
                }))));

        Assert.Equal(1, calls);
    }

    [Fact]
    public void PackageTimelineVariablesBecomeAuthoredGlobals()
    {
        var seen = 0d;
        var player = new LumenPlayer(
            createMovie(
                actionBytecode: [
                    0x96, 0x03, 0x00, 0x09, 0x31, 0x00,
                    0x1C,
                    0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
                    0x96, 0x03, 0x00, 0x09, 0x07, 0x00,
                    0x1C,
                    0x96, 0x03, 0x00, 0x09, 0x08, 0x00,
                    0x52,
                    0x17,
                    0x00,
                ],
                packageActionBytecode: [
                    0x96, 0x08, 0x00,
                        0x09, 0x31, 0x00,
                        0x07, 0x47, 0x00, 0x00, 0x00,
                    0x1D,
                    0x00,
                ]),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", call =>
                {
                    seen = call.Arguments[0].AsNumber();
                    return LumenHostValue.Undefined;
                }))));

        player.Advance();

        Assert.Equal(71, seen);
    }

    [Fact]
    public void HostObjectCallsAreSynchronousAndScopedToOnePlayer()
    {
        var firstCalls = 0;
        var secondCalls = 0;
        var firstArgument = double.NaN;
        var action = new byte[]
        {
            0x96, 0x0A, 0x00,
                0x07, 0x2A, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x07, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x08, 0x00,
            0x52,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x00,
            0x4F,
            0x00,
        };
        var first = new LumenPlayer(
            createMovie(actionBytecode: action),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", call =>
                {
                    firstCalls++;
                    firstArgument = call.Arguments[0].AsNumber();
                    return LumenHostValue.FromBoolean(false);
                }))));
        var second = new LumenPlayer(
            createMovie(actionBytecode: action),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", _ =>
                {
                    secondCalls++;
                    return LumenHostValue.FromBoolean(true);
                }))));

        first.Advance();
        second.Advance();

        Assert.Equal(1, firstCalls);
        Assert.Equal(1, secondCalls);
        Assert.Equal(42, firstArgument);
        Assert.Empty(first.CreateRenderSnapshot().Quads);
        Assert.Single(second.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(first.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
        Assert.DoesNotContain(second.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void PendingGlobalMemberWriteIsVisibleThroughBareVariableLookup()
    {
        var calls = 0;
        var player = new LumenPlayer(
            createMovie(actionBytecode: [
                0x96, 0x03, 0x00, 0x09, 0x1E, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x1C, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x07, 0x00,
                0x1C,
                0x4F,
                0x96, 0x08, 0x00,
                    0x07, 0x00, 0x00, 0x00, 0x00,
                    0x09, 0x1C, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x1D, 0x00,
                0x52,
                0x17,
                0x00,
            ]),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context =>
            {
                context.RegisterObject("alias", alias => alias.RegisterMethod("Ping", _ =>
                {
                    calls += 100;
                    return LumenHostValue.Undefined;
                }));
                context.RegisterObject("resource", resource => resource.RegisterMethod("Ping", _ =>
                {
                    calls++;
                    return LumenHostValue.Undefined;
                }));
            }));

        player.Advance();

        Assert.Equal(1, calls);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void KeyIsDownReadsOnlyTheCurrentPlayersImmutableInputSnapshot()
    {
        var action = new byte[]
        {
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x0A, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x22, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x23, 0x00,
            0x52,
            0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x20, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x21, 0x00,
            0x52,
            0x4F,
            0x00,
        };
        var released = new LumenPlayer(
            createMovie(placementNameStringIndex: 31, actionBytecode: action),
            1280,
            720);
        var pressed = new LumenPlayer(
            createMovie(placementNameStringIndex: 31, actionBytecode: action),
            1280,
            720);

        released.Advance(LumenInputSnapshot.Empty);
        pressed.Advance(new LumenInputSnapshot([68]));

        Assert.Empty(released.CreateRenderSnapshot().Quads);
        Assert.Single(pressed.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(pressed.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void ConstructedArrayExposesItsRequestedLength()
    {
        var player = new LumenPlayer(
            createMovie(placementNameStringIndex: 31, actionBytecode: [
                0x96, 0x0D, 0x00,
                    0x07, 0x02, 0x00, 0x00, 0x00,
                    0x07, 0x01, 0x00, 0x00, 0x00,
                    0x09, 0x24, 0x00,
                0x40,
                0x87, 0x01, 0x00, 0x00,
                0x17,
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x19, 0x00,
                0x4E,
                0x4F,
                0x00,
            ]),
            1280,
            720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void AuthoredFunctionReturnsPropagateToCallers()
    {
        var player = new LumenPlayer(
            createMovie(actionBytecode: [
                0x9B, 0x06, 0x00,
                    0x14, 0x00,
                    0x00, 0x00,
                    0x15, 0x00,
                    0x96, 0x08, 0x00,
                        0x07, 0x00, 0x00, 0x00, 0x00,
                        0x09, 0x07, 0x00,
                    0x1C,
                    0x96, 0x03, 0x00, 0x09, 0x08, 0x00,
                    0x52,
                    0x3E,
                    0x00,
                0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
                0x96, 0x08, 0x00,
                    0x07, 0x00, 0x00, 0x00, 0x00,
                    0x09, 0x14, 0x00,
                0x3D,
                0x4F,
                0x00,
            ]),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterObject("resource", resource =>
                resource.RegisterMethod("ResolveVisible", _ => LumenHostValue.FromBoolean(true)))));

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void NestedFunctionSeesSiblingDefinedInTheSameActionBlock()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            // alias() returns true; Ctor() calls alias before the outer action commits.
            0x9B, 0x06, 0x00, 0x1C, 0x00, 0x00, 0x00, 0x07, 0x00,
                0x96, 0x02, 0x00, 0x05, 0x01, 0x3E, 0x00,
            0x9B, 0x06, 0x00, 0x14, 0x00, 0x00, 0x00, 0x0E, 0x00,
                0x96, 0x08, 0x00, 0x07, 0, 0, 0, 0, 0x09, 0x1C, 0,
                0x3D, 0x3E, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00, 0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x08, 0x00, 0x07, 0, 0, 0, 0, 0x09, 0x14, 0,
            0x3D, 0x4F, 0x00,
        ]), 1280, 720);
        player.Advance();
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_CALL_UNRESOLVED");
        Assert.Single(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void BooleanConvertsItsArgument()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            // value = Boolean(1)
            0x96, 0x03, 0x00, 0x09, 0x12, 0x00,
            0x96, 0x0D, 0x00, 0x07, 1, 0, 0, 0, 0x07, 1, 0, 0, 0, 0x09, 0x39, 0x00,
            0x3D, 0x1D, 0x00,
        ]), 1280, 720);
        player.Advance();
        player.Advance();
        Assert.Equal(true, player.ReadScriptValue("value"));
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_CALL_UNRESOLVED");
    }

    [Fact]
    public void AuthoredGotoAndStopUsesOneBasedClipFrames()
    {
        var player = new LumenPlayer(createMovie(removeOnThirdFrame: false, placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
            0x4F,
            0x96, 0x0A, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x15, 0x00,
            0x52,
            0x17,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Equal(2, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void PrimitiveToStringReturnsAnAvmString()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x0A, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x16, 0x00,
            0x52,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void ObjectInitializersRun()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x0D, 0x00,
                0x09, 0x09, 0x00,
                0x07, 0x05, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x43,
            0x17,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ArrayIndexWritesOverrideInitialValues()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x07, 0x00,
                0x05, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x42,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x07, 0x00,
                0x04, 0x00,
                0x09, 0x17, 0x00,
                0x05, 0x01,
            0x4F,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x17, 0x00,
            0x4E,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ArrayIndexWritesExtendLengthLikeAvm1Arrays()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x07, 0x00,
                0x05, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x42,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x09, 0x00,
                0x04, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
                0x05, 0x01,
            0x4F,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x19, 0x00,
            0x4E,
            0x96, 0x05, 0x00, 0x07, 0x04, 0x00, 0x00, 0x00,
            0x49,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ArrayIndexWritesDoNotTruncateHigherElements()
    {
        var player = new LumenPlayer(createMovie(placementNameStringIndex: 31, actionBytecode: [
            0x96, 0x0B, 0x00,
                0x05, 0x00,
                0x05, 0x00,
                0x05, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
            0x42,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x09, 0x00,
                0x04, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x05, 0x01,
            0x4F,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x19, 0x00,
            0x4E,
            0x96, 0x05, 0x00, 0x07, 0x03, 0x00, 0x00, 0x00,
            0x49,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ArrayPushAppendsValuesAndUpdatesLengthTransactionally()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x05, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00,
            0x42,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x07, 0x00,
                0x05, 0x01,
                0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x02, 0x00, 0x04, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x28, 0x00,
            0x52,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x17, 0x00,
            0x4E,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void MathFloorReturnsTheGreatestIntegerBelowItsArgument()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x0A, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
                0x07, 0x02, 0x00, 0x00, 0x00,
            0x0D,
            0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x29, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x2A, 0x00,
            0x52,
            0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
            0x49,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void MathAbsReturnsTheMagnitudeOfItsArgument()
    {
        var player = new LumenPlayer(createMovie(actionBytecode:
        [
            0x96, 0x05, 0x00, 0x07, 0xF9, 0xFF, 0xFF, 0xFF,
            0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x29, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x2D, 0x00,
            0x52,
            0x96, 0x05, 0x00, 0x07, 0x07, 0x00, 0x00, 0x00,
            0x49,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x2C, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void StringLengthAndCharAtReturnAvmValues()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
            0x96, 0x06, 0x00, 0x09, 0x18, 0x00, 0x09, 0x19, 0x00,
            0x4E,
            0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00,
            0x49,
            0x60,
            0x4F,
            0x96, 0x0D, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x07, 0x01, 0x00, 0x00, 0x00,
                0x09, 0x18, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x1A, 0x00,
            0x52,
            0x96, 0x03, 0x00, 0x09, 0x1B, 0x00,
            0x49,
            0x60,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void HostFailuresReturnUndefinedWithStableDiagnostic()
    {
        var player = new LumenPlayer(
            createMovie(actionBytecode: [
                0x96, 0x0D, 0x00,
                    0x07, 0x2A, 0x00, 0x00, 0x00,
                    0x07, 0x01, 0x00, 0x00, 0x00,
                    0x09, 0x0A, 0x00,
                0x3D,
                0x17,
                0x00,
            ]),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context => context.RegisterFunction(
                "FailingHost",
                _ => throw new InvalidOperationException("test"))));

        player.Advance();

        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_HOST_CALL_FAILED");
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ExternalInterfaceCallbacksAreRegisteredAndInvokedSynchronously()
    {
        // The edge log records the same session (other test classes may write to it too: only this movie's lines count).
        var edges = new StringWriter();
        LumenEdgeLog.Writer = edges;
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x8E, 0x0C, 0x00,
                0x10, 0x00,
                0x01, 0x00,
                0x03,
                0x01, 0x00,
                0x02, 0x00, 0x00,
                0x0F, 0x00,
                0x96, 0x02, 0x00, 0x04, 0x01,
                0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x02,
                0x4F,
                0x00,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x08, 0x00,
                0x09, 0x0F, 0x00,
                0x07, 0x03, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x0B, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x0C, 0x00,
            0x4E,
            0x96, 0x03, 0x00, 0x09, 0x0D, 0x00,
            0x4E,
            0x96, 0x03, 0x00, 0x09, 0x0E, 0x00,
            0x52,
            0x17,
            0x00,
        ]), 1280, 720);

        player.Name = "probe";
        Assert.Empty(player.CallbackNames);
        player.Advance();

        Assert.True(
            player.CallbackNames.SequenceEqual(["SetVisible"]),
            string.Join(" | ", player.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")));
        var callback = Assert.Single(player.Callbacks);
        Assert.Equal("SetVisible", callback.Name);
        Assert.Equal("middle", Assert.Single(callback.Parameters));
        Assert.True(player.TryInvokeCallback(
            "SetVisible",
            [LumenHostValue.FromBoolean(false)]));
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.False(player.TryInvokeCallback("Missing", []));
        Assert.False(player.TryGotoLabel("nowhere", "label"));
        LumenEdgeLog.Writer = null;
        Assert.Equal(
            [
                "1\tprobe\texport\tSetVisible(middle)",
                "1\tprobe\tin\tSetVisible(false) -> undefined",
                "1\tprobe\tin\tMissing() -> (no such callback)",
                "1\tprobe\tgoto\tnowhere 'label' -> (missing)",
            ],
            edges.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(static line => line.Contains("\tprobe\t", StringComparison.Ordinal)));
    }

    [Fact]
    public void ExportedCallbacksRetainTheirDefiningLexicalScope()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x9B, 0x06, 0x00,
                0x1D, 0x00,
                0x00, 0x00,
                0x59, 0x00,
                0x96, 0x05, 0x00,
                    0x09, 0x14, 0x00,
                    0x05, 0x00,
                0x3C,
                0x8E, 0x09, 0x00,
                    0x10, 0x00,
                    0x00, 0x00,
                    0x02,
                    0x01, 0x00,
                    0x14, 0x00,
                    0x96, 0x02, 0x00, 0x04, 0x01,
                    0x96, 0x03, 0x00, 0x09, 0x02, 0x00,
                    0x96, 0x03, 0x00, 0x09, 0x14, 0x00,
                    0x1C,
                    0x4F,
                    0x00,
                0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
                0x1C,
                0x96, 0x08, 0x00,
                    0x09, 0x0F, 0x00,
                    0x07, 0x03, 0x00, 0x00, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x0B, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x0C, 0x00,
                0x4E,
                0x96, 0x03, 0x00, 0x09, 0x0D, 0x00,
                0x4E,
                0x96, 0x03, 0x00, 0x09, 0x0E, 0x00,
                0x52,
                0x17,
                0x00,
            0x96, 0x08, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x09, 0x1D, 0x00,
            0x3D,
            0x17,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.True(
            player.TryInvokeCallback("SetVisible", []),
            string.Join(" | ", player.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")));
        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ExternalInterfaceCallsReachThePlayersHostBindingSynchronously()
    {
        ImmutableArray<LumenHostValue> received = [];
        var player = new LumenPlayer(
            createMovie(actionBytecode: [
                0x96, 0x0D, 0x00,
                    0x07, 0x07, 0x00, 0x00, 0x00,
                    0x09, 0x26, 0x00,
                    0x07, 0x02, 0x00, 0x00, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x0B, 0x00,
                0x1C,
                0x96, 0x03, 0x00, 0x09, 0x0C, 0x00,
                0x4E,
                0x96, 0x03, 0x00, 0x09, 0x0D, 0x00,
                0x4E,
                0x96, 0x03, 0x00, 0x09, 0x25, 0x00,
                0x52,
                0x17,
                0x00,
            ]),
            1280,
            720,
            hostBinding: new DelegateHostBinding(context =>
                context.RegisterExternalInterfaceCall(call =>
                {
                    received = call.Arguments;
                    return LumenHostValue.Undefined;
                })));

        player.Advance();

        Assert.Equal(2, received.Length);
        Assert.Equal("Confirm", received[0].AsString());
        Assert.Equal(7, received[1].AsNumber());
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
    }

    [Fact]
    public void CloneAndRemoveSpriteCommitAsOneDisplayListTransaction()
    {
        var player = new LumenPlayer(createMovie(
            placementNameStringIndex: 31,
            actionBytecode: [
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x96, 0x08, 0x00,
                    0x09, 0x27, 0x00,
                    0x07, 0xE8, 0x03, 0x00, 0x00,
                0x24,
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x25,
                0x00,
            ]), 1280, 720);

        player.Advance();

        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), quad.TopLeft);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void ScriptDepthsDoNotReplaceTimelineDepthsWithTheSameNumericValue()
    {
        var player = new LumenPlayer(createMovie(
            placementNameStringIndex: 31,
            actionBytecode: [
                0x96, 0x03, 0x00, 0x09, 0x1F, 0x00,
                0x1C,
                0x96, 0x08, 0x00,
                    0x09, 0x27, 0x00,
                    0x07, 0x03, 0x00, 0x00, 0x00,
                0x24,
                0x00,
            ]), 1280, 720);

        player.Advance();

        var quads = player.CreateRenderSnapshot().Quads;
        Assert.Equal(2, quads.Length);
        Assert.All(quads, quad => Assert.Equal(new LumenRenderVertex(30, 40, 0, 0), quad.TopLeft));
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void EmptyMovieClipsCanBeCreatedAndRemovedThroughMovieClipMethods()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x96, 0x0D, 0x00,
                0x07, 0xE8, 0x03, 0x00, 0x00,
                0x09, 0x27, 0x00,
                0x07, 0x02, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x2F, 0x00,
            0x52,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x05, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00,
            0x96, 0x02, 0x00, 0x04, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x30, 0x00,
            0x52,
            0x17,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_AVM_METHOD_UNRESOLVED");
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void MovieClipLoaderDrawsTheLoadedMovieInsideItsTargetClip()
    {
        var child = new LumenPlayer(createMovie(), 1280, 720);
        string? requested = null;
        var player = new LumenPlayer(createMovie(actionBytecode: [
            // var loader = new MovieClipLoader() (register 1)
            0x96, 0x08, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00, 0x09, 0x3A, 0x00,
            0x40,
            0x87, 0x01, 0x00, 0x01,
            0x17,
            // var clip = this.createEmptyMovieClip("copy", 1000) (register 0)
            0x96, 0x0D, 0x00,
                0x07, 0xE8, 0x03, 0x00, 0x00,
                0x09, 0x27, 0x00,
                0x07, 0x02, 0x00, 0x00, 0x00,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x03, 0x00, 0x09, 0x2F, 0x00,
            0x52,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            // loader.loadClip("child.lm", clip)
            0x96, 0x0A, 0x00, 0x04, 0x00, 0x09, 0x3C, 0x00, 0x07, 0x02, 0x00, 0x00, 0x00,
            0x96, 0x05, 0x00, 0x04, 0x01, 0x09, 0x3B, 0x00,
            0x52,
            0x17,
            0x00,
        ]), 1280, 720)
        {
            MovieLoader = url =>
            {
                requested = url;
                return new LumenLoadedMovie(child, 100);
            },
        };

        player.Advance();

        Assert.Equal("child.lm", requested);
        var childIndices = child.CreateRenderSnapshot().Quads.Select(quad => quad.TextureIndex + 100).ToArray();
        Assert.NotEmpty(childIndices);
        Assert.Equal(childIndices, player.CreateRenderSnapshot().Quads.Select(quad => quad.TextureIndex).Where(index => index >= 100));
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code is "LUM_AVM_METHOD_UNRESOLVED"
            or "LUM_AVM_CONSTRUCTOR_UNRESOLVED" or "LUM_AVM_LOADCLIP_UNRESOLVED");
    }

    [Fact]
    public void NewObjectInvokesAuthoredConstructorWithPrototype()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x8E, 0x09, 0x00,
                0x11, 0x00,
                0x00, 0x00,
                0x02,
                0x01, 0x00,
                0x0F, 0x00,
                0x96, 0x02, 0x00, 0x04, 0x01,
                0x96, 0x05, 0x00, 0x09, 0x12, 0x00, 0x05, 0x00,
                0x4F,
                0x00,
            0x96, 0x08, 0x00,
                0x07, 0x00, 0x00, 0x00, 0x00,
                0x09, 0x11, 0x00,
            0x40,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x05, 0x00, 0x04, 0x00, 0x09, 0x12, 0x00,
            0x4E,
            0x87, 0x01, 0x00, 0x01,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x04, 0x01,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void FrameScriptsInstallHandlersBeforeTheSameTicksEnterFramePhase()
    {
        var player = new LumenPlayer(createMovie(actionBytecode: [
            0x9B, 0x06, 0x00,
                0x10, 0x00,
                0x00, 0x00,
                0x11, 0x00,
                0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
                0x1C,
                0x96, 0x05, 0x00, 0x09, 0x02, 0x00, 0x05, 0x00,
                0x4F,
                0x00,
            0x87, 0x01, 0x00, 0x00,
            0x17,
            0x96, 0x03, 0x00, 0x09, 0x09, 0x00,
            0x1C,
            0x96, 0x05, 0x00, 0x09, 0x13, 0x00, 0x04, 0x00,
            0x4F,
            0x00,
        ]), 1280, 720);

        player.Advance();

        Assert.Empty(player.CreateRenderSnapshot().Quads);
        Assert.DoesNotContain(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_DEFERRED");
    }

    [Fact]
    public void SceneComposesChildTransformsTextureNamespacesAndLayerOrder()
    {
        var first = new LumenPlayer(createMovie(), 1280, 720);
        var second = new LumenPlayer(createMovie(), 1280, 720);
        var scene = new LumenScenePlayer(
            1280,
            720,
            [
                new LumenSceneLayer(first, LumenMatrix.Identity, 0, 5),
                new LumenSceneLayer(second, new LumenMatrix(2, 0, 0, 2, 200, 100), 5, 5),
            ]);

        var snapshot = scene.CreateRenderSnapshot();

        Assert.Equal([4u, 9u], snapshot.Quads.Select(quad => quad.TextureIndex));
        Assert.Equal(new LumenRenderVertex(10, 20, 0, 0), snapshot.Quads[0].TopLeft);
        Assert.Equal(new LumenRenderVertex(220, 140, 0, 0), snapshot.Quads[1].TopLeft);
        Assert.Equal(new LumenRenderVertex(420, 240, 1, 1), snapshot.Quads[1].BottomRight);

        scene.Advance();
        Assert.Equal(1, first.CurrentFrame);
        Assert.Equal(1, second.CurrentFrame);
    }

    [Fact]
    public void SharedSceneSnapshotIsReusedForTheBuffersNextFrameAndDetachedKeepsACopy()
    {
        var scene = new LumenScenePlayer(1280, 720,
            [new LumenSceneLayer(new LumenPlayer(createMovie(), 1280, 720), LumenMatrix.Identity, 0, 5)]);
        var buffer = new LumenQuadBuffer();
        var own = scene.CreateRenderSnapshot();
        var shared = scene.CreateRenderSnapshot(buffer: buffer);

        Assert.Equal(own.Count, shared.Count);
        Assert.Equal(own.Quads[0], shared[0]);
        Assert.Same(shared, shared.Map(quad => quad with { TextureIndex = 3 }));
        Assert.Equal(3u, shared[0].TextureIndex);
        Assert.Equal(3u, shared.Quads[0].TextureIndex);
        Assert.Equal(4u, own.Map(quad => quad with { TextureIndex = 4 })[0].TextureIndex);
        var kept = shared.Detached();
        // One snapshot object per buffer, pointed at each new frame made into it (no object per frame).
        var next = scene.CreateRenderSnapshot(buffer: buffer);
        Assert.Same(shared, next);
        Assert.Equal(own.Quads[0], next[0]);
        Assert.Equal(3u, kept[0].TextureIndex);
        Assert.Equal(own.Quads.AsEnumerable(), scene.CreateRenderSnapshot(buffer: buffer).Quads);
    }

    [Fact]
    public void EmptySceneStillRejectsInvalidInterpolationFraction()
    {
        var scene = new LumenScenePlayer(1280, 720, []);

        Assert.Throws<ArgumentOutOfRangeException>(() => scene.CreateRenderSnapshot(float.PositiveInfinity));
    }

    // The movie editor clears depths with `template with { PackedDepth = depth << 16 }`: the removal follows PackedDepth
    // (custom genre folders kept the stock description under their own when it followed Depth).
    [Fact]
    public void RemoveObjectFollowsItsPackedDepth()
    {
        var movie = createMovie();
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var template = LmbTimelineCommand.RemoveObject(0, 9u << 16, default); // Depth 9: nothing there
        movie = movie with { Sprites = [sprite with { Timeline = [
            LmbTimelineCommand.ShowFrame(0, 2, default), placement with { Depth = 0 }, placement with { Depth = 5 },
            LmbTimelineCommand.ShowFrame(1, 1, default), template with { PackedDepth = 5u << 16 },
        ] }] };
        var player = new LumenPlayer(movie, 1280, 720);
        Assert.Equal(2, player.CreateRenderSnapshot().Quads.Length);
        player.Advance();
        Assert.Single(player.CreateRenderSnapshot().Quads);
    }

    [Fact]
    public void ClipDepthMasksOnlyFollowingSiblingsAndSurvivesMoveAndSeek()
    {
        var movie = createMovie();
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var mask = placement with { Depth = 0, ClipDepth = 1 };
        var target = placement with { Depth = 1 };
        var outside = placement with { Depth = 2 };
        movie = movie with { Sprites = [sprite with { Timeline = [
            LmbTimelineCommand.ShowFrame(0, 3, default), mask, target, outside,
            LmbTimelineCommand.ShowFrame(1, 1, default), mask with { Mode = 2, ClipDepth = 0, PositionKind = 0 },
            LmbTimelineCommand.ShowFrame(2, 1, default), LmbTimelineCommand.RemoveObject(42, 0, default),
        ] }] };
        var player = new LumenPlayer(movie, 1280, 720);
        assertMasked(player.CreateRenderSnapshot());
        player.Advance();
        var moved = player.CreateRenderSnapshot();
        assertMasked(moved);
        Assert.Equal(30, moved.Quads[0].TopLeft.X);
        player.Advance();
        Assert.All(player.CreateRenderSnapshot().Quads, quad => Assert.Equal(LumenRenderMaskOperation.Draw, quad.MaskOperation));
        player.Seek(0);
        assertMasked(player.CreateRenderSnapshot());
        Assert.Empty(player.Diagnostics);

        static void assertMasked(LumenRenderSnapshot snapshot)
        {
            Assert.Equal([LumenRenderMaskOperation.Push, LumenRenderMaskOperation.Draw,
                LumenRenderMaskOperation.Pop, LumenRenderMaskOperation.Draw], snapshot.Quads.Select(q => q.MaskOperation));
            Assert.Equal(new byte[] { 0, 1, 1, 0 }, snapshot.Quads.Select(q => q.MaskDepth));
        }
    }

    [Fact]
    public void OneMaskOverSeveralSiblingsIsPushedOnce()
    {
        // Each push and pop draws the mask's shape into the stencil: once per run of siblings, not once per sibling.
        var movie = createMovie();
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        movie = movie with { Sprites = [sprite with { Timeline = [
            LmbTimelineCommand.ShowFrame(0, 4, default),
            placement with { Depth = 0, ClipDepth = 2 }, placement with { Depth = 1 }, placement with { Depth = 2 },
            placement with { Depth = 3 },
        ] }] };
        var quads = new LumenPlayer(movie, 1280, 720).CreateRenderSnapshot().Quads;
        Assert.Equal([LumenRenderMaskOperation.Push, LumenRenderMaskOperation.Draw, LumenRenderMaskOperation.Draw,
            LumenRenderMaskOperation.Pop, LumenRenderMaskOperation.Draw], quads.Select(q => q.MaskOperation));
        Assert.Equal(new byte[] { 0, 1, 1, 1, 0 }, quads.Select(q => q.MaskDepth));
    }

    [Fact]
    public void AMaskWithoutAPictureIsSolid()
    {
        var movie = createMovie(geometryFlags: 0);
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        movie = movie with { Sprites = [sprite with { Timeline = [
            LmbTimelineCommand.ShowFrame(0, 2, default), placement with { Depth = 0, ClipDepth = 1 }, placement with { Depth = 1 }] }] };
        // What it clips is a native slot too here, with no picture: only the mask draws.
        var quad = Assert.Single(new LumenPlayer(movie, 1280, 720).CreateRenderSnapshot().Quads, q => q.MaskOperation == LumenRenderMaskOperation.Push);
        Assert.Equal((0f, 1f), (quad.MultiplyColor.Alpha, quad.AddColor.Alpha));
    }

    [Fact]
    public void AMaskMayHaveAnyNumberOfCorners()
    {
        var movie = createMovie(geometryFlags: 0);
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var shape = movie.Shapes.First();
        var geometry = shape.Geometry[0];
        movie = movie with
        {
            Shapes = [shape with { Geometry = [geometry with { Vertices = [.. geometry.Vertices, geometry.Vertices[0]], Indices = [0, 1, 2, 0, 2, 3, 0, 3, 4], TextureIndex = 0 }] }],
            Sprites = [sprite with { Timeline = [
                LmbTimelineCommand.ShowFrame(0, 2, default), placement with { Depth = 0, ClipDepth = 1 }, placement with { Depth = 1 }] }],
        };
        Assert.Equal(3, new LumenPlayer(movie, 1280, 720).CreateRenderSnapshot().Quads.Count(q => q.MaskOperation == LumenRenderMaskOperation.Push));
    }

    [Fact]
    public void CrossingMasksAndNestedSpriteMasksComposeWithoutLeakingToOtherLayers()
    {
        var movie = createMovie();
        var sprite = movie.Sprites.Single();
        var placement = sprite.Timeline.OfKind(LmbCommandKind.PlaceObject).First();
        var child = sprite with { CharacterId = 8, DeclaredFrameCount = 1, Timeline = [
            LmbTimelineCommand.ShowFrame(0, 2, default),
            placement with { Depth = 0, ClipDepth = 1 }, placement with { Depth = 1 },
        ] };
        var root = sprite with { Timeline = [LmbTimelineCommand.ShowFrame(0, 5, default),
            placement with { Depth = 0, ClipDepth = 2 },
            placement with { Depth = 1, ClipDepth = 3 },
            placement with { Depth = 2, CharacterId = 8 },
            placement with { Depth = 3 }, placement with { Depth = 4 },
        ] };
        movie = movie with { Sprites = [root, child] };
        var player = new LumenPlayer(movie, 1280, 720);
        var quads = player.CreateRenderSnapshot().Quads;
        Assert.Equal(new byte[] { 3, 1, 0 }, quads.Where(q => q.MaskOperation == LumenRenderMaskOperation.Draw).Select(q => q.MaskDepth));
        Assert.Equal(new byte[] { 0, 1, 2, 3, 3, 2, 1, 0, 1, 1, 0 }, quads.Select(q => q.MaskDepth));
        var scene = new LumenScenePlayer(1280, 720, [
            new(player, LumenMatrix.Identity with { X = 100 }, 5, 5),
            new(new LumenPlayer(createMovie(), 1280, 720), LumenMatrix.Identity, 0, 5),
        ]);
        var composed = scene.CreateRenderSnapshot().Quads;
        Assert.Equal(9U, composed[0].TextureIndex);
        Assert.Equal(110, composed[0].TopLeft.X);
        Assert.Equal(LumenRenderMaskOperation.Push, composed[0].MaskOperation);
        Assert.Equal(0, composed[^1].MaskDepth);
        Assert.Empty(player.Diagnostics);
    }

    private static LmbMovieDefinition createRevealMovie()
    {
        var geometry = new uint[]
        {
            bits(0), bits(0), bits(0), bits(0),
            bits(100), bits(0), bits(1), bits(0),
            bits(100), bits(50), bits(1), bits(1),
            bits(0), bits(50), bits(0), bits(1),
            4, 0x00410000,
        };
        var file = createLmb(
            words(LmbTags.MovieProperties, 0, 0, 0, 7, 0, 0, 0, bits(60)),
            record(LmbTags.StringPool, stringPool("")),
            words(LmbTags.ColorTransformPool, 2, 0x00800100, 0x01000080, 0, 0),
            words(LmbTags.MatrixPool, 1, bits(1), bits(0), bits(0), bits(1), bits(30), bits(40)),
            words(LmbTags.TranslationPool, 1, bits(10), bits(20)),
            record(LmbTags.ActionPool, actionPool([0x00])),
            words(LmbTags.DefineShape, 42, 0, 0, 1),
            words(LmbTags.ShapeGeometry, geometry),
            words(LmbTags.DefineSprite, 8, 0, 0, 0, 2, 0, 0),
            words(LmbTags.ShowFrame, 0, 1),
            words(LmbTags.PlaceObject, 42, 1, 0, 0, 0x00010000, 0x00030000, 0, 0x80000000, 0, uint.MaxValue, 0, 0),
            words(LmbTags.ShowFrame, 1, 1),
            words(LmbTags.PlaceObject, 42, 1, 0, 0, 0x00020000, 0x00030000, 0, 0, uint.MaxValue, uint.MaxValue, 0, 0),
            words(LmbTags.DefineSprite, 7, 0, 0, 0, 2, 0, 0),
            words(LmbTags.ShowFrame, 0, 1),
            words(LmbTags.PlaceObject, 8, 1, 0, 0, 0x00010000, 0x00030000, 0, 0x80000000, 1, uint.MaxValue, 0, 0),
            words(LmbTags.ShowFrame, 1, 1),
            words(LmbTags.PlaceObject, 8, 1, 0, 0, 0x00020000, 0x00030000, 0, 0, 0, uint.MaxValue, 0, 0));
        return LmbSemanticReader.Read(file, validationContext: new LmbSemanticValidationContext(textureCount: 5)).Value;
    }

    private static LmbMovieDefinition createMovie(
        float secondX = 30,
        uint secondColorIndex = uint.MaxValue,
        bool includeSeekKey = false,
        byte[]? actionBytecode = null,
        bool duplicateAction = false,
        uint rootExportStringIndex = 0,
        ushort firstBlendMode = 0,
        uint geometryFlags = 0x00410000,
        bool removeOnThirdFrame = true,
        uint placementNameStringIndex = 0,
        byte[]? targetActionBytecode = null,
        byte[]? packageActionBytecode = null,
        bool replaceOnSecondFrame = false)
    {
        var geometry = new uint[]
        {
            bits(0), bits(0), bits(0), bits(0),
            bits(100), bits(0), bits(1), bits(0),
            bits(100), bits(50), bits(1), bits(1),
            bits(0), bits(50), bits(0), bits(1),
            4, geometryFlags,
        };
        var actionValues = new List<byte[]> { actionBytecode ?? [0x04, 0x00] };
        if (targetActionBytecode is not null)
            actionValues.Add(targetActionBytecode);
        if (packageActionBytecode is not null)
            actionValues.Add(packageActionBytecode);
        var records = new List<(uint Tag, byte[] Payload)>
        {
            words(LmbTags.MovieProperties, 0, 0, 0, 7, 0, 0, 0, bits(60)),
            record(LmbTags.StringPool, stringPool(
                "middle", "end", "_visible", "prototype", "Object", "RootExport", "registerClass",
                "resource", "ResolveVisible", "this", "FailingHost", "flash", "external",
                "ExternalInterface", "addCallback", "SetVisible", "", "Ctor", "value", "onEnterFrame",
                "HostVisible", "gotoAndStop", "toString", "0", "7", "length", "charAt", "7",
                "alias", "Ping", "_global", "placed", "Key", "isDown", "D", "charCodeAt", "Array",
                "call", "Confirm", "copy", "push", "Math", "floor", "__Packages.Synthetic", "_root", "abs", "_x",
                "createEmptyMovieClip", "removeMovieClip", "DON_SELECT_LOOP", "/:3", "placed:3", "random", "transform", "colorTransform", "geom", "ColorTransform", "Boolean",
                "MovieClipLoader", "loadClip", "child.lm")),
            words(LmbTags.ColorTransformPool, 2, 0x00800100, 0x01000080, 0, 0),
            words(LmbTags.MatrixPool, 1, bits(1), bits(0), bits(0), bits(1), bits(secondX), bits(40)),
            words(LmbTags.TranslationPool, 1, bits(10), bits(20)),
            record(LmbTags.ActionPool, actionPool([.. actionValues])),
            words(LmbTags.DefineShape, 42, 0, 0, 1),
            words(LmbTags.ShapeGeometry, geometry),
            words(LmbTags.DefineSprite, 7, 0, rootExportStringIndex, 2, 3, 2, 0),
            words(LmbTags.FrameLabel, 0, 1, 0),
            words(LmbTags.FrameLabel, 1, 2, 0),
            words(LmbTags.ShowFrame, 0, 1),
            words(LmbTags.PlaceObject, 42, 1, 0, placementNameStringIndex, 0x00010000U | firstBlendMode, 0x00030000, 0, 0x80000000, 0, uint.MaxValue, 0, 0),
            words(LmbTags.ShowFrame, 1, duplicateAction ? 3U : 2U),
            words(
                LmbTags.PlaceObject,
                replaceOnSecondFrame ? 43U : 42U,
                1,
                0,
                0,
                replaceOnSecondFrame ? 0x00030000U : 0x00020000U,
                0x00030000,
                0,
                0,
                secondColorIndex,
                uint.MaxValue,
                0,
                0),
            words(LmbTags.DoAction, 0, 0),
            words(LmbTags.ShowFrame, 2, targetActionBytecode is null ? 1U : 2U),
            words(LmbTags.RemoveObject, 42, 0x00030000),
        };
        if (replaceOnSecondFrame)
        {
            var rootIndex = records.FindIndex(item => item.Tag == LmbTags.DefineSprite);
            records.InsertRange(rootIndex,
            [
                words(LmbTags.DefineShape, 43, 0, 0, 1),
                words(LmbTags.ShapeGeometry, geometry),
            ]);
        }
        if (packageActionBytecode is not null)
        {
            var rootIndex = records.FindIndex(record => record.Tag == LmbTags.DefineSprite);
            var packageActionIndex = targetActionBytecode is null ? 1U : 2U;
            records.InsertRange(rootIndex,
            [
                words(LmbTags.DefineSprite, 8, 0, 43, 1, 1, 0, 0),
                words(LmbTags.ShowFrame, 0, 1),
                words(LmbTags.DoAction, packageActionIndex, 0),
            ]);
        }
        if (targetActionBytecode is not null)
            records.Insert(records.Count - 1, words(LmbTags.DoAction, 1, 0));
        if (!removeOnThirdFrame)
            records.RemoveAt(records.Count - 1);
        if (duplicateAction)
            records.Insert(records.Count - 2, words(LmbTags.DoAction, 0, 0));
        if (includeSeekKey)
        {
            records.Add(words(LmbTags.FrameKey, 2, 1));
            records.Add(words(
                LmbTags.PlaceObject,
                42, 2, 0, uint.MaxValue, 0x00010000, 0x00020000,
                0x00020000, 0, uint.MaxValue, uint.MaxValue, 0, 0));
        }
        var file = createLmb([.. records]);
        return LmbSemanticReader.Read(file, validationContext: new LmbSemanticValidationContext(textureCount: 5)).Value;
    }

    private static LmbFile createLmb(params (uint Tag, byte[] Payload)[] records)
    {
        using var stream = new MemoryStream();
        stream.Write("LMB\0"u8);
        stream.Write(new byte[LmbFile.HeaderLength - 4]);
        foreach (var (tag, payload) in records)
        {
            writeUInt32(stream, tag);
            writeUInt32(stream, checked((uint)payload.Length / 4));
            stream.Write(payload);
        }
        return LmbFile.Parse(stream.ToArray());
    }

    private static (uint Tag, byte[] Payload) record(uint tag, byte[] payload) => (tag, payload);

    private static (uint Tag, byte[] Payload) words(uint tag, params uint[] values)
    {
        var payload = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(index * 4, 4), values[index]);
        return (tag, payload);
    }

    private static byte[] actionPool(params byte[][] values)
    {
        using var stream = new MemoryStream();
        writeUInt32(stream, checked((uint)values.Length));
        foreach (var value in values)
        {
            writeUInt32(stream, checked((uint)value.Length));
            stream.Write(value);
            while (stream.Position % 4 != 0)
                stream.WriteByte(0);
        }
        return stream.ToArray();
    }

    private static byte[] stringPool(params string[] values)
    {
        using var stream = new MemoryStream();
        writeUInt32(stream, checked((uint)values.Length));
        foreach (var value in values)
        {
            var encoded = System.Text.Encoding.UTF8.GetBytes(value);
            writeUInt32(stream, checked((uint)encoded.Length));
            stream.Write(encoded);
            stream.WriteByte(0);
            while (stream.Position % 4 != 0)
                stream.WriteByte(0);
        }
        return stream.ToArray();
    }

    private static uint bits(float value) => BitConverter.SingleToUInt32Bits(value);

    private static void writeUInt32(Stream stream, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private sealed class DelegateHostBinding(Action<LumenHostContext> install) : ILumenHostBinding
    {
        public void Install(LumenHostContext context) => install(context);
    }
}
