using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;

namespace Waddamburo.Formats.Tests;

/// <summary>Movies put into another's clips (MovieMerge), and our script on a root that had none (MovieRescript).</summary>
public sealed class MovieMergeTests
{
    private const uint None = uint.MaxValue;

    [Fact]
    public void FillsEachClipWithTheChild()
    {
        // Root 3 holds "main" (2), which holds "left" and "right" (both the empty 1).
        var movie = Movie(3, ["", "main", "left", "right"],
            Sprite(1), Sprite(2, Place(1, 2, 0), Place(1, 3, 1)), Sprite(3, Place(2, 1, 0))) with { ColorTransforms = [default, default] };
        // The child: its own "right" string has another number, and its art its own texture 0.
        var child = Movie(2, ["", "art", "right"], Sprite(2, Place(1, 1, 0), LmbTimelineCommand.FrameLabel(2, 0, 0, default),
            LmbTimelineCommand.DoAction(0, 0, default))) with
        {
            // (Without a texture a shape names its colour in its place.)
            Shapes = [new(1, 1, [], [new([], 0, 0x410000, default), new([], 0, 0, default)], default)],
            Translations = [new(5, 6)],
            // gotoAndPlay("right"), then end.
            Actions = [Action([0x8C, 0x02, 0x00, 0x02, 0x00, 0x06, 0x00])],
        };

        var merged = MovieMerge.Mount(movie, ["main/left", "main/right"], child, textureOffset: 7);

        var holder = merged.Sprites.Single(static sprite => sprite.CharacterId == 2);
        var placed = holder.Timeline.OfKind(LmbCommandKind.PlaceObject).Select(static each => each.CharacterId).ToArray();
        Assert.Equal(2, placed.Length);
        Assert.Equal(placed[0], placed[1]);
        var root = merged.Sprites.Single(sprite => sprite.CharacterId == placed[0]);
        Assert.Equal("right", merged.Strings[(int)root.Timeline.FirstOfKind(LmbCommandKind.FrameLabel)!.Value.StringIndex].Value);
        var art = root.Timeline.FirstOfKind(LmbCommandKind.PlaceObject)!.Value;
        Assert.Equal("art", merged.Strings[(int)art.NameStringIndex].Value);
        Assert.Equal(new(5, 6), merged.Translations[art.PositionIndex]);
        Assert.Equal([7u, 2u], merged.Shapes.Single(shape => shape.CharacterId == art.CharacterId).Geometry.Select(static each => each.TextureIndex));
        var action = merged.Actions[(int)root.Timeline.FirstOfKind(LmbCommandKind.DoAction)!.Value.ActionIndex];
        Assert.Equal("right", merged.Strings[action.Bytecode[3]].Value);
    }

    [Fact]
    public void RefusesAnUnknownClipAndAChildWithScriptsOfItsOwn()
    {
        var movie = Movie(2, ["", "main"], Sprite(1), Sprite(2, Place(1, 1, 0)));
        var child = Movie(1, [""], Sprite(1));
        Assert.Throws<FormatException>(() => MovieMerge.Mount(movie, ["main/other"], child, 0));
        // push 1 (an operand the merge does not know)
        var scripted = child with { Actions = [Action([0x96, 0x05, 0x00, 0x07, 0x01, 0x00, 0x00, 0x00, 0x00])] };
        Assert.Throws<FormatException>(() => MovieMerge.Mount(movie, ["main"], scripted, 0));
    }

    [Fact]
    public void LeavesAnActionOtherTimelinesShareAlone()
    {
        // The root (2) and the clip on it (1) both run action 0, a bare stop().
        var stop = LmbTimelineCommand.DoAction(0, 0, default);
        var ours = MovieRescript.Apply(Movie(2, ["", "clip"], Sprite(1, stop), Sprite(2, Place(1, 1, 0), stop)) with
        {
            Actions = [Action([0x07, 0x00])],
        }, "var ours = 1;", "main.as");
        uint runs(uint id) => ours.Sprites.Single(sprite => sprite.CharacterId == id).Timeline.FirstOfKind(LmbCommandKind.DoAction)!.Value.ActionIndex;
        Assert.Equal([0x07, 0x00], ours.Actions[(int)runs(1)].Bytecode.ToArray());
        Assert.NotEqual(runs(1), runs(2));
        Assert.True(ours.Actions[(int)runs(2)].Bytecode.Length > 2);
    }

    [Fact]
    public void RunsOurScriptOnARootWithoutOne()
    {
        var ours = MovieRescript.Apply(Movie(1, [""], Sprite(1)), "stop();", "main.as");
        var timeline = ours.Sprites[0].Timeline;
        Assert.Equal(1u, timeline.FirstOfKind(LmbCommandKind.ShowFrame)!.Value.DeclaredCommandCount);
        Assert.Contains(ours.Actions[(int)timeline.FirstOfKind(LmbCommandKind.DoAction)!.Value.ActionIndex].Code.Instructions,
            static instruction => instruction.Opcode == 0x07);
    }

    private static LmbMovieDefinition Movie(uint root, string[] strings, params LmbSpriteDefinition[] sprites) =>
        new(null, new([0, 0, 0, root], default), [.. strings.Select(static (value, index) => new LmbString(index, value, 0))],
            [], [], [new(0, 0), new(0, 0)], [], [], [], [], [.. sprites], []);

    private static LmbSpriteDefinition Sprite(uint id, params LmbTimelineCommand[] commands) =>
        new(id, 0, 1, 0, 0, [], [LmbTimelineCommand.ShowFrame(0, (uint)commands.Length, default), .. commands], default);

    private static LmbTimelineCommand Place(uint character, uint name, ushort depth) =>
        LmbTimelineCommand.PlaceObject(character, 0, name, 1, 0, depth, 0, 0x8000, 0, None, None, default);

    private static LmbAction Action(ImmutableArray<byte> code) =>
        new LmbAction(0, [0x00], 0) { Code = new(0, 0, []) }.WithBytecode(code);
}
