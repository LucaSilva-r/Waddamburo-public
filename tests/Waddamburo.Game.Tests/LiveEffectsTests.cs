using Waddamburo.Catalog;
using Waddamburo.Formats.Lmb;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Tests;

public sealed class LiveEffectsTests
{
    [Fact]
    public void HidingNoteLabelsBarsAndFlightsKeepsPlayableNotesAndCanBeReversed()
    {
        var time = TimeSpan.FromSeconds(1);
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(20),
            [new(time, PlayableNoteKind.Don)], [new(TimeSpan.Zero, 120, 4, 4)],
            [new(TimeSpan.Zero, 1)], [new(TimeSpan.Zero, false)], [new(time, true)]);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        var note = Marker(); var text = Marker(); var bar = Marker(); var flight = Marker();
        var presentation = new TaikoLumenPresentation(chart, session, [], [],
            new Dictionary<PlayableNoteKind, LumenSceneLayer> { [PlayableNoteKind.Don] = note }, bar, Marker(), Marker().Player, Marker().Player,
            flights: into => into.Add(flight), noteTexts: new Dictionary<string, LumenSceneLayer> { [TaikoNoteText.Labels(chart)[0]] = text });
        var quiet = presentation.CreateLayers(time, showBars: false, showText: false, showFlights: false);
        Assert.Same(note.Player, Assert.Single(quiet.Back).Player);
        Assert.Empty(quiet.Front);
        var restored = presentation.CreateLayers(time);
        Assert.Contains(restored.Back, layer => layer.Player == text.Player);
        Assert.Contains(restored.Back, layer => layer.Player == bar.Player);
        Assert.Same(flight.Player, Assert.Single(restored.Front).Player);
    }

    [Fact]
    public void EditorBoundsUseTheLiveSceneRolesPivotsAndCameraTransforms()
    {
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(20),
            [], [new(TimeSpan.Zero, 120, 4, 4)], [new(TimeSpan.Zero, 1)], [new(TimeSpan.Zero, false)], []);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        var initialTime = session.CurrentTime;
        var dancers = Marker(); var don = Marker(); var lane = Marker();
        var presentation = new TaikoLumenPresentation(chart, session, [dancers], [],
            new Dictionary<PlayableNoteKind, LumenSceneLayer>(), lane, lane, lane.Player, lane.Player,
            roles: new Dictionary<LumenPlayer, string> { [dancers.Player] = "dance" });
        var initial = presentation.EffectElements(TimeSpan.Zero, don);
        Assert.Equal(2, initial.Count);
        Assert.Contains(initial, e => e.Target == "dancers" && e.Minimum.X == 396 && e.Pivot.X == 400);
        Assert.Contains(initial, e => e.Target == "don");
        presentation.ReplaceEffects(new() { Mods = [new(TimeSpan.Zero, TimeSpan.Zero, "dancers", "x", 100, ChartEase.Linear),
            new(TimeSpan.Zero, TimeSpan.Zero, "camera", "scale", 2, ChartEase.Linear)] });
        var moved = Assert.Single(presentation.EffectElements(TimeSpan.Zero), e => e.Target == "dancers");
        Assert.Equal(352, moved.Minimum.X, 4); Assert.Equal(368, moved.Maximum.X, 4);
        Assert.Equal(360, moved.Pivot.X, 4); Assert.Equal(140, moved.Pivot.Y, 4);
        Assert.True(moved.Contains(new(360, 140)));
        Assert.Equal(2, moved.Parent.M11);
        Assert.Equal(initialTime, session.CurrentTime);
    }

    [Fact]
    public void ReplacingEffectsRebuildsVisibilityAndResetsTargetWithoutResettingJudgement()
    {
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(20),
            [new(TimeSpan.FromSeconds(1), PlayableNoteKind.Don), new(TimeSpan.FromSeconds(10), PlayableNoteKind.Don)], [new(TimeSpan.Zero, 120, 4, 4)],
            [new(TimeSpan.Zero, 1)], [new(TimeSpan.Zero, false)], [new(TimeSpan.FromSeconds(10), true)]);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        session.SubmitInput(TaikoInputAction.LeftDon, TimeSpan.FromSeconds(1));
        var target = Marker();
        var note = Marker();
        var bar = Marker();
        var presentation = new TaikoLumenPresentation(chart, session, [], [],
            new Dictionary<PlayableNoteKind, LumenSceneLayer> { [PlayableNoteKind.Don] = note }, bar, target, target.Player, target.Player);
        var time = TimeSpan.FromSeconds(6);
        var before = presentation.CreateLayers(time).Back;
        Assert.DoesNotContain(before, layer => layer.Player == note.Player);
        Assert.DoesNotContain(before, layer => layer.Player == bar.Player);
        var effects = new ChartEffects
        {
            JudgeMoves = [new(TimeSpan.Zero, TimeSpan.Zero, 50, 20)],
            Mods = [new(TimeSpan.Zero, TimeSpan.Zero, "playfield", "x", -1000, ChartEase.Linear)],
        };
        presentation.ReplaceEffects(effects);
        presentation.Update(time);
        Assert.Equal((450f, 270f), presentation.HitPoint);
        var moved = presentation.CreateLayers(time).Back;
        Assert.Contains(moved, layer => layer.Player == note.Player);
        Assert.Contains(moved, layer => layer.Player == bar.Player);
        presentation.ReplaceEffects(ChartEffects.None);
        presentation.Update(time);
        Assert.Equal((400f, 250f), presentation.HitPoint);
        Assert.True(target.Player.TryGetInstanceBounds("target", out var restored));
        Assert.Equal(-4, restored.X);
        Assert.Equal(-4, restored.Y);
        Assert.DoesNotContain(presentation.CreateLayers(time).Back, layer => layer.Player == note.Player);
        Assert.Equal(TimeSpan.FromSeconds(1), session.CurrentTime);
        Assert.True(session.IsJudged(0));
        Assert.False(session.IsMissed(0));
    }

    [Fact]
    public void DepthDrawsElementsInFrontAndKeepsTheGameOrderAmongEquals()
    {
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(20),
            [], [new(TimeSpan.Zero, 120, 4, 4)], [new(TimeSpan.Zero, 1)], [new(TimeSpan.Zero, false)], []);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        var (background, dancers, board, don, lane) = (Marker(), Marker(), Marker(), Marker(), Marker());
        var presentation = new TaikoLumenPresentation(chart, session, [background, dancers], [board],
            new Dictionary<PlayableNoteKind, LumenSceneLayer>(), lane, lane, lane.Player, lane.Player,
            roles: new Dictionary<LumenPlayer, string> { [background.Player] = "bg_nomal", [dancers.Player] = "dance", [board.Player] = "lane_obi" });
        LumenPlayer[] order(params ChartModEase[] mods)
        {
            presentation.ReplaceEffects(new() { Mods = [.. mods] });
            var (back, front) = presentation.CreateLayers(TimeSpan.Zero, don, characterSlot: 1);
            return [.. back.Concat(front).Select(layer => layer.Player)];
        }
        ChartModEase depth(string target, double value) => new(TimeSpan.Zero, TimeSpan.Zero, target, "depth", value, ChartEase.Linear);

        Assert.Equal([background.Player, don.Player, dancers.Player, board.Player], order());
        Assert.Equal([background.Player, don.Player, dancers.Player, board.Player], order(depth("dancers", 0)));
        Assert.Equal([background.Player, dancers.Player, board.Player, don.Player], order(depth("don", 1)));
        Assert.Equal([dancers.Player, board.Player, background.Player, don.Player], order(depth("don", 2), depth("background", 1)));
    }

    [Theory]
    [InlineData("background", 720)]
    [InlineData("donbg", 0)]
    [InlineData("gauge", 250)]
    [InlineData("board", 250)]
    [InlineData("gogo", 250)]
    [InlineData("fever", 720)]
    [InlineData("dancers", 676)]
    [InlineData("stage", 720)]
    public void FourThreeUsesTheSameAnchorThroughoutADrop(string target, float anchor)
    {
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), TimeSpan.Zero, TimeSpan.FromSeconds(20),
            [], [new(TimeSpan.Zero, 120, 4, 4)], [new(TimeSpan.Zero, 1)], [new(TimeSpan.Zero, false)], []);
        var zero = TimeSpan.Zero;
        var empty = new ChartModValues([]);
        var geometry = new NoteGeometry(chart, 400, 250, empty);
        var tracks = new ChartModValues([new(zero, zero, "camera", "aspect", .75, ChartEase.Linear),
            new(zero, zero, target, "scaley", .75, ChartEase.Linear)]);
        var preview = new StageEffects(tracks, geometry, false);
        var live = new StageEffects(empty, geometry, false, tracks);
        foreach (var y in new[] { -240, 250, 600, 676 })
        {
            var marker = Marker();
            var layer = marker with { Transform = marker.Transform with { Y = y } };
            var placed = live.Place(layer, target, false, zero);
            Assert.Equal(anchor + .75f * (y - anchor), placed.Transform.Y);
            Assert.Equal(placed.Transform, preview.Place(layer, target, false, zero).Transform);
            Assert.Equal(anchor, preview.Describe(layer, target, false, zero)!.Pivot.Y);
            Assert.Equal(anchor, live.Describe(layer, target, false, zero)!.Pivot.Y);
        }
    }

    [Fact]
    public void CompactLaneExtendsTheStripButLeavesTargetAndNotesRound()
    {
        var zero = TimeSpan.Zero;
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), zero, TimeSpan.FromSeconds(20),
            [], [new(zero, 120, 4, 4)], [new(zero, 1)], [new(zero, false)], []);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        var lane = Marker();
        var presentation = new TaikoLumenPresentation(chart, session, [lane], [],
            new Dictionary<PlayableNoteKind, LumenSceneLayer>(), Marker(), lane, Marker().Player, Marker().Player,
            roles: new Dictionary<LumenPlayer, string> { [lane.Player] = "lane_hit" });
        var effects = new ChartEffects { Layout = [new(zero, zero, "camera", "aspect", .75, ChartEase.Linear),
            new(zero, zero, "playfield", "x", -207, ChartEase.Linear),
            new(zero, zero, "playfield", "scaley", .75, ChartEase.Linear)] };
        presentation.ReplaceEffects(effects);
        var placed = Assert.Single(presentation.CreateLayers(zero).Back);
        float x(float local) => placed.Transform.Transform(placed.StretchX(local), 0).X;
        Assert.Equal(193f, x(0));
        Assert.Equal(8f, x(4) - x(-4));
        Assert.Equal(1280f, x(880));
        var geometry = new NoteGeometry(chart with { Effects = effects }, 400, 250, new ChartModValues([]));
        Assert.True(geometry.WideView);
        Assert.Equal(1587f, geometry.DrawnRight);
        presentation.ReplaceEffects(ChartEffects.None);
        Assert.Null(Assert.Single(presentation.CreateLayers(zero).Back).HorizontalBand);
    }

    [Theory]
    [InlineData(260, 0, 92)]
    [InlineData(436, 720, 628)]
    public void PairedBackdropsAndRunnersHoldTheirLaneAnchors(float hitY, float edge, float face)
    {
        var zero = TimeSpan.Zero;
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), zero, TimeSpan.FromSeconds(20),
            [], [new(zero, 120, 4, 4)], [new(zero, 1)], [new(zero, false)], []);
        var mods = new ChartModValues([new(zero, zero, "camera", "aspect", .75, ChartEase.Linear),
            new(zero, zero, "donbg", "scaley", 1.33, ChartEase.Linear),
            new(zero, zero, "runners", "scaley", .75, ChartEase.Linear)]);
        var stage = new StageEffects(mods, new NoteGeometry(chart, 400, hitY, mods), false);
        var layer = Marker();
        var placed = stage.Place(layer, "donbg", false, zero);
        Assert.Equal(edge, placed.Transform.Transform(0, edge - layer.Transform.Y).Y, 3);
        Assert.Equal(edge, stage.Describe(layer, "donbg", false, zero)!.Pivot.Y, 3);
        var runner = stage.Place(layer, "runners", false, zero);
        Assert.Equal(face, runner.Transform.Transform(0, face - layer.Transform.Y).Y, 3);
        Assert.Equal(face + 15, runner.Transform.Transform(0, face + 20 - layer.Transform.Y).Y, 3);
    }

    [Theory]
    [InlineData(258, -30, 177)]
    [InlineData(434, 28, 543)]
    public void CompactScoreAndSeparateGainsMoveTogetherAndReset(float hitY, float scoreY, float baseline)
    {
        var zero = TimeSpan.Zero;
        var chart = new PlayableChart(new(new(SongSourceKind.Tja, "synthetic"), "oni"), zero, TimeSpan.FromSeconds(20),
            [], [new(zero, 120, 4, 4)], [new(zero, 1)], [new(zero, false)], []);
        var session = new TaikoJudgementSession(chart, new(TimeSpan.FromMilliseconds(35), TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(95)));
        var board = Marker(scoreBoard: true);
        var gain = Marker();
        var counter = Marker();
        var bonus = Marker() with { Transform = LumenMatrix.Identity with { Y = hitY > 360 ? 512 : 0 } };
        var flight = Marker();
        var target = Marker() with { Transform = LumenMatrix.Identity with { Y = hitY } };
        var presentation = new TaikoLumenPresentation(chart, session, [], [board, gain, counter, bonus],
            new Dictionary<PlayableNoteKind, LumenSceneLayer>(), Marker(), target, Marker().Player, board.Player,
            flights: into => into.Add(flight), roles: new Dictionary<LumenPlayer, string> { [board.Player] = "lane_obi",
                [gain.Player] = "score_add_don_1p", [counter.Player] = "renda_num",
                [bonus.Player] = hitY > 360 ? "sinuchi_combo_bonus_don_1p" : "combo_bonus_don_1p" });
        var effects = new ChartEffects { Layout = [new(zero, zero, "camera", "aspect", .75, ChartEase.Linear),
            new(zero, zero, "playfield", "x", -207, ChartEase.Linear), new(zero, zero, "board", "x", -207, ChartEase.Linear),
            new(zero, zero, "nameplate", "scale", 1.15, ChartEase.Linear),
            new(zero, zero, "nameplate", "y", hitY > 360 ? 288 : -289, ChartEase.Linear),
            new(zero, zero, "board", "y", hitY > 360 ? -22 : 22, ChartEase.Linear)] };
        presentation.ReplaceEffects(effects);
        presentation.ReplaceEffects(effects);
        Assert.True(board.Player.TryGetInstanceTransform("score_plate/score", out var score));
        Assert.True(board.Player.TryGetInstanceTransform("icon_course", out var icon));
        Assert.True(board.Player.TryGetInstanceBounds("icon_course", out var badge));
        Assert.Equal(8 * 1.22f, badge.Height, 3);
        Assert.Equal(244 * 1.15f, icon.X + 102 - 207, 3);
        var lower = hitY > 360;
        Assert.Equal(lower ? 687f : 31f, hitY + (lower ? -22 : 22) + .75f * (icon.Y + 1 + (lower ? 26 * 1.22f : 0)), 3);
        Assert.Equal(527f, score.X);
        Assert.Equal(scoreY, score.Y);
        var moved = presentation.CreateLayers(zero).Front.Single(layer => layer.Player == gain.Player);
        Assert.True(board.Player.TryGetInstanceBounds("score_plate/score", out var digits));
        Assert.Equal(8 * .85f, digits.Width, 3);
        var adjust = gain.Player.AdjustClipPlacement!;
        foreach (var column in Enumerable.Range(1, 5))
        {
            var end = 60 - 20 * column;
            var entering = LumenMatrix.Identity with { X = end + 33, Y = 16 };
            Assert.Equal(entering, adjust($"digit{column}", entering));
            Assert.Equal(entering with { X = end }, adjust($"digit{column}", entering with { X = end - 4 }));
        }
        var settled = moved.Transform.Transform(12, 16);
        Assert.Equal(88 + score.X - 207 + 60 * .85f, settled.X, 3);
        var landing = moved.Transform.Transform(12, lower ? -15 : 48);
        Assert.Equal(baseline + (lower ? 7 : -7), landing.Y, 3);
        Assert.True(lower ? settled.Y > landing.Y : settled.Y < landing.Y);
        var front = presentation.CreateLayers(zero).Front;
        var burst = front.Single(layer => layer.Player == counter.Player);
        Assert.Equal(408f, burst.Transform.X);
        var bonusLayer = front.Single(l => l.Player == bonus.Player);
        var adjustBonus = bonus.Player.AdjustClipPlacement!;
        var resting = LumenMatrix.Identity with { X = lower ? 135 : 155, Y = lower ? 82 : 119 };
        var falling = resting with { Y = resting.Y + (lower ? -68 : 68) };
        var start = adjustBonus("", resting).Then(bonusLayer.Transform);
        var bonusEnd = adjustBonus("", falling).Then(bonusLayer.Transform);
        Assert.Equal(settled.X, start.X, 3);
        Assert.Equal(settled.Y, start.Y, 3);
        Assert.Equal(landing.Y, bonusEnd.Y, 3);
        Assert.Equal(resting, adjustBonus("fukidashi", resting));
        Assert.True(lower ? burst.Transform.Y > settled.Y : burst.Transform.Y < settled.Y);
        Assert.True(front.IndexOf(burst) > front.FindIndex(layer => layer.Player == flight.Player));
        Assert.Equal(20 * .85f, settled.X - moved.Transform.Transform(-8, 16).X, 3);
        Assert.True(moved.Transform.Transform(45, 16).X > settled.X);
        presentation.ReplaceEffects(effects with { Layout = [.. effects.Layout,
            new(zero, zero, "combo", "x", 15, ChartEase.Linear),
            new(zero, zero, "score", "x", 13, ChartEase.Linear),
            new(zero, zero, "course", "y", 17, ChartEase.Linear),
            new(zero, zero, "rollcounter", "x", 21, ChartEase.Linear),
            new(zero, zero, "scoregain", "y", 25, ChartEase.Linear)] });
        var edited = presentation.CreateLayers(zero).Front;
        Assert.Equal(15f, edited.Single(l => l.Player == bonus.Player).Transform.X);
        Assert.Equal(429f, edited.Single(l => l.Player == counter.Player).Transform.X);
        Assert.Equal(moved.Transform.Y + 25, edited.Single(l => l.Player == gain.Player).Transform.Y, 3);
        Assert.True(board.Player.TryGetInstanceTransform("score_plate/score", out var total));
        Assert.Equal(score.X + 13, total.X);
        Assert.True(board.Player.TryGetInstanceTransform("icon_course", out var course));
        Assert.Equal(icon.Y + 17, course.Y, 3);
        var targets = presentation.EffectElements(zero).Select(e => e.Target).ToArray();
        foreach (var name in new[] { "score", "course", "rollcounter", "scoregain" }) Assert.Contains(name, targets);
        presentation.ReplaceEffects(ChartEffects.None);
        Assert.True(board.Player.TryGetInstanceTransform("score_plate/score", out var reset));
        Assert.Equal(LumenMatrix.Identity, reset);
        Assert.True(board.Player.TryGetInstanceTransform("icon_course", out var restoredIcon));
        Assert.Equal(LumenMatrix.Identity, restoredIcon);
        Assert.Equal(bonus.Transform, presentation.CreateLayers(zero).Front.Single(l => l.Player == bonus.Player).Transform);
        Assert.Null(bonus.Player.AdjustClipPlacement);
        Assert.Null(gain.Player.AdjustClipPlacement);
        Assert.True(board.Player.TryGetInstanceBounds("icon_course", out var originalBadge));
        Assert.Equal(8f, originalBadge.Height);
        Assert.True(board.Player.TryGetInstanceBounds("score_plate/score", out var restored));
        Assert.Equal(8f, restored.Width);
        Assert.Equal(gain.Transform, presentation.CreateLayers(zero).Front.Single(layer => layer.Player == gain.Player).Transform);
    }

    private static LumenSceneLayer Marker(bool scoreBoard = false)
    {
        var shape = new LmbShapeDefinition(2, 1, [], [new LmbShapeGeometry(
            [new(-4, -4, 0, 0), new(4, -4, 1, 0), new(4, 4, 1, 1), new(-4, 4, 0, 1)], 0, 1 << 16, default)], default);
        var sprite = new LmbSpriteDefinition(1, 1, 1, 1, 0, [],
            [LmbTimelineCommand.FrameLabel(1, 0, 0, default), LmbTimelineCommand.ShowFrame(0, 1, default),
             LmbTimelineCommand.PlaceObject(2, 1, 1, 1, 0, 1, 0, 0, 0, uint.MaxValue, uint.MaxValue, default)], default);
        var names = new[] { "", "target", "flash", "external", "ExternalInterface", "addCallback",
            "SetComboCount", "SetBranchAvailable", "SetGogo" };
        var code = new List<Avm1Instruction>();
        Avm1Instruction Op(byte opcode, Avm1Operand? operand = null, Avm1CodeBlock? body = null) =>
            new(opcode, code.Count, 1, operand, null, body);
        Avm1PushValue Str(int index) => Avm1PushValue.FromString(8, (ushort)index);
        void Push(params Avm1PushValue[] values) => code.Add(Op(0x96, new Avm1PushOperand([.. values])));
        for (var i = 6; i < names.Length; i++)
        {
            code.Add(Op(0x9B, new Avm1FunctionOperand((ushort)i, 0, 0, [], 1),
                new Avm1CodeBlock(0, 1, [new(0, 0, 1, null, null, null)])));
            Push(Str(i)); code.Add(Op(0x1C));
            Push(Avm1PushValue.Null, Str(i), Avm1PushValue.FromInteger(3), Str(2));
            code.Add(Op(0x1C)); Push(Str(3)); code.Add(Op(0x4E));
            Push(Str(4)); code.Add(Op(0x4E)); Push(Str(5)); code.Add(Op(0x52)); code.Add(Op(0x17));
        }
        code.Add(Op(0));
        var action = new LmbAction(0, [], 0) { Code = new(0, code.Count, [.. code.Select((op, i) => op with { Offset = i })]) };
        sprite = sprite with { Timeline = [.. sprite.Timeline, LmbTimelineCommand.DoAction(0, 0, default)] };
        var sprites = new[] { sprite };
        if (scoreBoard)
        {
            names = [.. names, "score_plate", "score", "icon_course"];
            LmbSpriteDefinition clip(uint id, uint child, ushort name) => new(id, 1, 1, 1, 0, [],
                [LmbTimelineCommand.ShowFrame(0, 1, default),
                 LmbTimelineCommand.PlaceObject(child, 1, name, 1, 0, 1, 0, 0, 0, uint.MaxValue, uint.MaxValue, default)], default);
            var root = clip(1, 3, 9);
            root = root with { Timeline = [LmbTimelineCommand.ShowFrame(0, 2, default), root.Timeline[1],
                LmbTimelineCommand.PlaceObject(2, 2, 11, 1, 0, 2, 0, 0, 0, uint.MaxValue, uint.MaxValue, default)] };
            sprites = [root, clip(3, 2, 10)];
        }
        var movie = new LmbMovieDefinition(null!, null, [.. names.Select((name, i) => new LmbString(i, name, 0))],
            [], [new(1, 0, 0, 1, 0, 0)], [], [], [], [action], [shape], [.. sprites], []);
        return new(new LumenPlayer(movie, 1280, 720, rootCharacterId: 1), LumenMatrix.Identity with { X = 400, Y = 250 }, 0, 0);
    }
}
