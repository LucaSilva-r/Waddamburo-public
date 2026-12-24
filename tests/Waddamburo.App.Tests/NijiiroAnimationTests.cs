using Waddamburo.Catalog;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tests;

public sealed class NijiiroAnimationTests
{
    [Fact]
    public void CostumePresetPreservesFaceAndLeavesProfileUnchanged()
    {
        var look = new Waddamburo.Game.Scores.DonLook([0, 1, 2, 3, 4], "", "", "")
        {
            Presets = [[5, 6, 7, 8], [9]],
        };
        Assert.Equal([5, 6, 7, 3, 8], NijiiroLuaScreen.Preset(look, 1)!.Costume);
        Assert.Equal([0, 1, 2, 3, 4], look.Costume);
        Assert.Same(look, NijiiroLuaScreen.Preset(look, 0));
        Assert.Same(look, NijiiroLuaScreen.Preset(look, 2));
        Assert.Null(NijiiroLuaScreen.Preset(null, 1));
    }

    [Theory]
    [InlineData(false, "idle")]
    [InlineData(true, null)]
    public void EntrySpinCanHoldItsFinalPoseInsteadOfResumingIdle(bool hold, string? expectedLoop)
    {
        var tick = new DonMotionTick();
        tick.SetLoop("idle");
        tick.SetOneShot("spin", hold);
        var calls = new List<(string? Gesture, string? Loop)>();
        tick.Apply(0, (_, gesture, loop) => calls.Add((gesture, loop)));
        Assert.Equal(("spin", expectedLoop), Assert.Single(calls));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALoopAndGestureInOneTickPlayInSequenceAndAnExitHasNoStaleLoop(bool loopFirst)
    {
        var tick = new DonMotionTick();
        var calls = new List<(int Side, string? Gesture, string? Loop)>();
        void motion(int side, string? gesture, string? loop) => calls.Add((side, gesture, loop));
        if (loopFirst) tick.SetLoop("dance");
        tick.SetOneShot("jump", hold: !loopFirst);
        if (!loopFirst) tick.SetLoop("dance");
        tick.Apply(1, motion);
        tick.Apply(1, motion);
        Assert.Equal((1, "jump", "dance"), Assert.Single(calls));
        tick.SetOneShot("exit", hold: true);
        tick.Apply(1, motion);
        Assert.Equal((1, "exit", (string?)null), calls[1]);
    }

    [Fact]
    public void OnlyAnOpenSongBoardSkipsTheOpeningAnimation()
    {
        const string movie = """
            {
              "format": 1, "root": "root",
              "shapes": { "box": { "rect": [0, 0, 10, 10] } },
              "sprites": {
                "board": { "frames": 6, "labels": { "select_on": 1, "on": 2, "select_off": 4 },
                  "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
                "main": { "frames": 1, "layers": [
                  { "character": "board", "name": "board", "keys": [ { "frame": 0 } ] } ] },
                "root": { "frames": 1, "layers": [
                  { "character": "main", "name": "main", "keys": [ { "frame": 0 } ] } ] }
              }
            }
            """;
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720) { Name = "common_song_select_main_song_board" };
        const string path = "main/board";
        for (var frame = 0; frame < 6; frame++)
        {
            Assert.True(player.TryGotoFrame(path, frame, false));
            Assert.Equal(frame is 2 or 3, NijiiroLuaScreen.AlreadyOpen(player, path, "select_on"));
            Assert.False(NijiiroLuaScreen.AlreadyOpen(player, path, "select_off"));
        }
    }

    [Fact]
    public void ALoadingScreenKeepsItsDanAndHiddenNoticesAsItOpens()
    {
        const string movie = """
            {
              "format": 1, "root": "root",
              "shapes": { "box": { "rect": [0, 0, 10, 10] } },
              "sprites": {
                "rank": { "frames": 4, "labels": { "5kyuu": 0, "10dan": 2 },
                  "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
                "root": { "frames": 8, "labels": { "in": 1, "out": 5 }, "layers": [
                  { "character": "rank", "name": "dani_rank", "keys": [ { "frame": 0 } ] },
                  { "character": "rank", "name": "save_caution", "keys": [ { "frame": 0 } ] } ] }
              }
            }
            """;
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.Advance(LumenInputSnapshot.Empty);
        player.Publish("dan.rank", LumenHostValue.FromNumber(20));
        var transitions = new Waddamburo.App.Frontends.NijiiroSkin().Transitions;
        transitions.Cover(player, title: false, side: 0);
        player.Advance(LumenInputSnapshot.Empty);
        var drawn = player.CreateRenderSnapshot().Quads.Length;
        transitions.Reveal(player, title: false);
        player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal((2, false), player.InstanceFrame("dani_rank"));
        Assert.Equal(drawn, player.CreateRenderSnapshot().Quads.Length);
    }

    [Fact]
    public void AChildAScriptNamesIsFoundAtAnyDepth()
    {
        const string movie = """
            {
              "format": 1, "root": "root",
              "shapes": { "box": { "rect": [0, 0, 10, 10] } },
              "sprites": {
                "text": { "frames": 1, "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
                "balloon": { "frames": 1, "layers": [ { "character": "text", "name": "close_text", "keys": [ { "frame": 0 } ] } ] },
                "position": { "frames": 1, "layers": [
                  { "character": "balloon", "name": "balloon", "keys": [ { "frame": 0 } ] },
                  { "character": "text", "name": "own", "keys": [ { "frame": 0 } ] } ] },
                "root": { "frames": 1, "layers": [
                  { "character": "position", "name": "left", "keys": [ { "frame": 0 } ] },
                  { "character": "position", "name": "right", "keys": [ { "frame": 0 } ] } ] }
              }
            }
            """;
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720);
        string named(string clip, string child) => NijiiroLuaScreen.Named(player, clip, child, $"{clip}/{child}");
        Assert.Equal("right/balloon/close_text", named("right", "close_text"));
        Assert.Equal("left/own", named("left", "own"));
        Assert.Equal("left/none", named("left", "none"));
    }

    [Fact]
    public void ASlotIsFoundInAMovieMountedBelow()
    {
        // 0 holds 1 (under two spellings) and 2; 2 holds 3, the only one with the clip.
        var mounted = new Dictionary<(int, string), int> { [(0, "a")] = 1, [(0, "main/a")] = 1, [(0, "b")] = 2, [(2, "c")] = 3 };
        Assert.Equal(3, NijiiroLuaScreen.OwnerOf(0, static id => id == 3, mounted));
        Assert.Equal(0, NijiiroLuaScreen.OwnerOf(0, static id => id is 0 or 3, mounted));
        Assert.Null(NijiiroLuaScreen.OwnerOf(1, static id => id == 3, mounted));
    }

    [Theory]
    [InlineData(TaikoCourse.Easy, 5, 10, 30, new[] { 10, 30, 50, 100, 200 })]
    [InlineData(TaikoCourse.Normal, 5, 10, 30, new[] { 10, 30, 50, 100, 200 })]
    [InlineData(TaikoCourse.Hard, 10, 30, 50, new[] { 10, 30, 50, 100, 200 })]
    [InlineData(TaikoCourse.Oni, 10, 50, 100, new[] { 50, 100, 200 })]
    [InlineData(TaikoCourse.Ura, 10, 50, 100, new[] { 50, 100, 200 })]
    public void ComboStepsAndCallsFollowTheCourse(TaikoCourse course, int shown, int silver, int gold, int[] calls)
    {
        Assert.Equal((shown, silver, gold), NijiiroGameplaySkin.ComboSteps(course));
        Waddamburo.Game.Gameplay.IGameplaySkin skin = new NijiiroGameplaySkin();
        Assert.Equal(calls, Enumerable.Range(0, 250).Where(combo => skin.CallsCombo(course, combo)));
    }
}
