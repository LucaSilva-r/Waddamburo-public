using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Waddamburo.Formats;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Package;
using System.Text.Json.Nodes;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>
/// Adds an Online board to the entry's mode select, patched in memory (the user's movie is never written). The
/// movie has four board clips (BOARD_MAX 4: game, AI battle, dress-up, shop) and the training board's art (label
/// 特訓, MODE_BURST), which the game never lists: it is copied as label "online", its art drawn as text. A fifth clip
/// <c>board4</c> is placed as a copy of <c>board3</c>, and a script appended to ModeSelect's class record wraps its methods:
/// <list type="bullet">
/// <item>Init: after the movie builds its boards, the Online board is added last when the host's
/// <c>Lumen.IsAvailableOnline()</c> says so, and the row is laid out again (the movie's own layout, for one more board).</item>
/// <item>Decide: on that board the host's <c>Lumen.NotifyOnline()</c> starts online play (true) instead of the movie's
/// training flow.</item>
/// </list>
/// </summary>
public static class EntryOnlinePatch
{
    private const string Movie = "entry.lm";

    // The board's parts with a frame per mode (name, name under the cursor, explanation; namegray is the shop's alone):
    // their 特訓 frames are copied as "online", the name and explanation art drawn as text. ponytail: Green's ids.
    private static readonly (uint Sprite, string Style)[] Parts = [(716, "name"), (731, "nameon"), (767, "explain")];
    private const string Script = """
        var ms = _global.ModeSelect;
        if (ms != undefined && ms.prototype.wdBaseInit == undefined)
        {
            ms.BOARD_MAX = 5;
            var p = ms.prototype;
            p.wdBaseInit = p.Init;
            p.Init = function(entry)
            {
                // Init returns early while it waits (no player yet, fading in); boardNum is reset only when it builds.
                var boards = this.boardNum;
                this.boardNum = -1;
                this.wdBaseInit(entry);
                if (this.boardNum < 0)
                {
                    this.boardNum = boards;
                    return;
                }
                if (this.boardNum >= 5 || !Lumen.IsAvailableOnline())
                    return;
                var ms = _global.ModeSelect;
                ms.LABEL_NAME[this.boardNum] = "online";
                this.boardNum++;
                this.Interval = ms.BOARD_W + (7 - this.boardNum) * 20 + 20;
                this.BoardsWidth = this.Interval * this.boardNum;
                for (var i = 0; i < this.boardNum; i++)
                {
                    var board = this.mcBoard[i];
                    board._visible = true;
                    board._x = (this.Interval - this.BoardsWidth) / 2 + this.Interval * i;
                    board.SetDisplay(ms.LABEL_NAME[i], this.currentIndex == i, this.boardNum <= 3);
                    if (ms.LABEL_NAME[i] == ms.LABEL_NAME_SRC[ms.MODE_BATTLE_GRAY] && _global.res.GetCoinEntryNum() < 2)
                        board.SetEnable(false);
                }
                this.Tween_Move();
            };
            p.wdBaseDecide = p.Decide;
            // pid: the drum that decided; its don sounds by it.
            p.Decide = function(pid)
            {
                if (this.mcBoard[this.currentIndex].label != "online")
                    return this.wdBaseDecide(pid);
                if (!this.isWait && !this.isFinish && Lumen.NotifyOnline())
                    this.isWait = true;
                return false;
            };
        }
        """;

    private static bool Japanese => Waddamburo.Game.SongSelect.SongSelectCatalogView.Japanese;

    // The game's look: white on a brown rim (the cursor's: a black rim), the explanation black.
    private static JsonObject text(string part) => part switch
    {
        "explain" => new()
        {
            ["text"] = Japanese ? "ほかのプレイヤーと\nオンラインで\nいっしょにあそぼう!" : "Play together\nwith others\nonline!",
            ["vertical"] = true, ["size"] = 26, ["fit"] = "shrink", ["lineHeight"] = 1.1,
            ["layers"] = new JsonArray(new JsonObject { ["color"] = "#000000" }),
        },
        _ => new()
        {
            ["text"] = Japanese ? "オンライン" : "ONLINE",
            ["vertical"] = true, ["size"] = 44, ["fit"] = "shrink",
            ["layers"] = new JsonArray(
                new JsonObject { ["grow"] = 6, ["color"] = part == "nameon" ? "#000000" : "#5a3214" },
                new JsonObject { ["color"] = "#ffffff" }),
        },
    };

    // A legacy fifth-board edit leaves the name clips and explanation referring to different labels.
    // Avoid layering two mode selectors. Only use a compatible backup, before texture overrides run.
    internal static void RestoreOriginal(LumenMovieContent content, string backup)
    {
        if (content.Name != "entry/entry.lm" || !File.Exists(backup))
            return;
        var current = new LumenMovieEditor(content);
        if (!Parts.All(part => current.IsSprite(part.Sprite)
            && current.Labels(part.Sprite).Contains(part.Style == "explain" ? "特訓" : "SetIndicator")))
            return;
        try
        {
            if (new FileInfo(backup).Length > ParserLimits.Default.MaxFileBytes)
                throw new InvalidDataException("Entry backup exceeds the archive size limit.");
            var archive = DdpArchive.Open(File.ReadAllBytes(backup));
            var original = LumenMovieContent.Load(archive.OpenMovie(content.Name),
                keepCompressed: content.Textures.Any(texture => !texture.Blocks.IsEmpty));
            var editor = new LumenMovieEditor(original);
            if (!Parts.All(part => editor.IsSprite(part.Sprite) && editor.Labels(part.Sprite).Contains("特訓")))
                throw new InvalidDataException("Entry backup lacks the original mode labels.");
            content.Replace(original.Definition, original.Textures);
            Console.WriteLine("Entry: using packeddata.orig.ddp for the modified mode menu.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidDataException or FormatException or KeyNotFoundException)
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: cannot use entry backup: {exception.Message}");
        }
    }

    /// <summary>Patches entry movie <paramref name="content"/> (no-op for other movies).</summary>
    public static void Apply(LumenMovieContent content, bool artOnly = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Name != Movie && !content.Name.EndsWith("/" + Movie, StringComparison.Ordinal))
            return;
        var editor = new LumenMovieEditor(content);
        if (!artOnly && !editor.AddPlacementCopy("board3", "board4"))
        {
            Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no board3; no Online board.");
            return;
        }
        foreach (var (sprite, style) in Parts)
        {
            if (!editor.IsSprite(sprite) || !editor.Labels(sprite).Contains("特訓"))
            {
                Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} sprite {sprite} has no 特訓 frame; no Online board.");
                return;
            }
            // The tall art is the vertical text; the rest of the training frame (its BanaCoin badge) goes.
            editor.CloneLabel(sprite, "特訓", "online", texture => editor.TextureSize(texture) is var (width, height) && height > width * 2
                ? new TextureRule.Text(text(style)) : new TextureRule.Hide());
        }
        if (artOnly)
        {
            editor.Commit();
            return;
        }
        var trainingEnable = editor.AddString("TrainingEnable");
        var code = ActionScript.Compile(Script, "entry-online.as", value => checked((ushort)editor.AddString(value)));
        // ModeSelect's class record: the one pushing "TrainingEnable" (a constant16 push: type 9, little-endian index).
        byte[] push = [9, (byte)trainingEnable, (byte)(trainingEnable >> 8)];
        var definition = content.Definition;
        for (var index = 0; index < definition.Actions.Length; index++)
        {
            var action = definition.Actions[index];
            var bytes = action.Bytecode.AsSpan();
            if (bytes.IndexOf(push) < 0 || bytes[^1] != 0)
                continue;
            // The record's top level ends with End (plus a padding End): the script replaces them and runs after the
            // class is defined (relative jumps to the old end land on the script's start, which runs either way).
            var end = bytes.Length;
            while (end > 0 && bytes[end - 1] == 0)
                end--;
            byte[] patched = [.. bytes[..end], .. code];
            // Publish the extra clip only when its class wrapper is ready.
            editor.Commit();
            content.Replace(content.Definition with
            {
                Actions = definition.Actions.SetItem(index, action.WithBytecode(ImmutableCollectionsMarshal.AsImmutableArray(patched))),
            }, content.Textures);
            return;
        }
        Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no ModeSelect class; no Online board.");
    }
}
