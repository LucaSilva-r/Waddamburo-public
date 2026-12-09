using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Waddamburo.Formats.Package;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>
/// Lets a song board's spine show another genre's colours than the folder band behind it (the search folder's results
/// show their library's colours, see <c>Lumen.GetSpineLabel</c>). A board's <c>base_</c> holds both, one frame per genre:
/// the band (<c>folder_</c>, which the script animates as the folder opens and closes) and the spine (<c>expand_</c>). A
/// copy <c>spine_</c> is placed directly above <c>base_</c>, and a script appended to MusicBoard's class record wraps:
/// <list type="bullet">
/// <item>ResetMusicInfo: base_ keeps the folder's genre; spine_ goes to the host's label with only its spine shown, and
/// base_'s spine goes transparent. No label (or a folder board): spine_ is hidden, base_ as the game has it.</item>
/// <item>SetExpand / Tween_Expand (the centre spine widening): spine_'s spine follows base_'s frame and visibility.</item>
/// </list>
/// </summary>
public static class SongSelectSpinePatch
{
    private const string Script = """
        var mb = _global.MusicBoard;
        if (mb != undefined && mb.prototype.wdBaseReset == undefined)
        {
            var p = mb.prototype;
            p.wdSpine = function(play)
            {
                var spine = this.mc.spine_;
                var own = this.base.expand_;
                var shown = this.wdLabel != undefined && this.wdLabel != "";
                spine._visible = shown;
                own._alpha = shown ? 0 : 100;
                if (!shown)
                    return;
                spine.expand_._visible = own._visible;
                if (play)
                    spine.expand_.gotoAndPlay(own._currentframe);
                else
                    spine.expand_.gotoAndStop(own._currentframe);
            };
            p.wdBaseReset = p.ResetMusicInfo;
            p.ResetMusicInfo = function(genre, board)
            {
                this.wdBaseReset(genre, board);
                this.wdLabel = undefined;
                if (this.state == _global.MusicBoard.STATE_MUSIC)
                    this.wdLabel = Lumen.GetSpineLabel(genre, this.resource.Board2MusicIndex(genre, board));
                if (this.wdLabel != undefined && this.wdLabel != "")
                {
                    this.mc.spine_.gotoAndStop(this.wdLabel);
                    this.mc.spine_.folder_._visible = false;
                    this.mc.spine_.backboard_._visible = false;
                }
                this.wdSpine(false);
            };
            p.wdBaseSetExpand = p.SetExpand;
            p.SetExpand = function(flag)
            {
                var result = this.wdBaseSetExpand(flag);
                this.wdSpine(false);
                return result;
            };
            p.wdBaseTweenExpand = p.Tween_Expand;
            p.Tween_Expand = function()
            {
                var result = this.wdBaseTweenExpand();
                this.wdSpine(true);
                return result;
            };
        }
        """;

    /// <summary>Patches a song select movie <paramref name="content"/> that has Green's boards.</summary>
    public static void Apply(LumenMovieContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var editor = new LumenMovieEditor(content);
        if (!editor.InsertPlacementCopy("base_", "backword_", "spine_"))
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no song board; search results keep the folder's colour.");
            return;
        }
        // MusicBoard's class record: the one defining BackBoardDisp and FeatureIconSet.
        var marks = new[] { editor.AddString("BackBoardDisp"), editor.AddString("FeatureIconSet") };
        var code = ActionScript.Compile(Script, "song-select-spine.as", value => checked((ushort)editor.AddString(value)));
        editor.Commit();
        var definition = content.Definition;
        for (var index = 0; index < definition.Actions.Length; index++)
        {
            var action = definition.Actions[index];
            var bytes = action.Bytecode.AsSpan();
            if (bytes.Length == 0 || bytes[^1] != 0 || !pushes(bytes, marks[0]) || !pushes(bytes, marks[1]))
                continue;
            // Appended after the class definition, as EntryOnlinePatch does.
            var end = bytes.Length;
            while (end > 0 && bytes[end - 1] == 0)
                end--;
            byte[] patched = [.. bytes[..end], .. code];
            content.Replace(definition with
            {
                Actions = definition.Actions.SetItem(index, action.WithBytecode(ImmutableCollectionsMarshal.AsImmutableArray(patched))),
            }, content.Textures);
            return;
        }
        Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no MusicBoard class; search results keep the folder's colour.");
    }

    // A constant push of string <paramref name="index"/> (type 8: one-byte index, type 9: two).
    private static bool pushes(ReadOnlySpan<byte> bytes, uint index) =>
        index < 256 && bytes.IndexOf((ReadOnlySpan<byte>)[8, (byte)index]) >= 0
        || bytes.IndexOf((ReadOnlySpan<byte>)[9, (byte)index, (byte)(index >> 8)]) >= 0;
}
