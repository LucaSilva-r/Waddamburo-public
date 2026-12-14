using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Waddamburo.Formats.Package;
using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>Appends a compiled script to a movie's class record, after the class is defined (as EntryOnlinePatch does).</summary>
public static class ClassScript
{
    /// <summary>
    /// Compiles <paramref name="script"/>, commits <paramref name="editor"/> and appends the code to the action record that
    /// pushes every one of <paramref name="markers"/> (strings the class defines). False when no record does.
    /// </summary>
    public static bool Append(LumenMovieContent content, LumenMovieEditor editor, string[] markers, string script, string file)
    {
        var marks = markers.Select(editor.AddString).ToArray();
        var code = ActionScript.Compile(script, file, value => checked((ushort)editor.AddString(value)));
        editor.Commit();
        var definition = content.Definition;
        for (var index = 0; index < definition.Actions.Length; index++)
        {
            var action = definition.Actions[index];
            if (!matches(action.Bytecode.AsSpan(), marks))
                continue;
            var bytes = action.Bytecode.AsSpan();
            // The record's top level ends with End (plus padding Ends): the script replaces them.
            var end = bytes.Length;
            while (end > 0 && bytes[end - 1] == 0)
                end--;
            byte[] patched = [.. bytes[..end], .. code];
            content.Replace(definition with
            {
                Actions = definition.Actions.SetItem(index, action.WithBytecode(ImmutableCollectionsMarshal.AsImmutableArray(patched))),
            }, content.Textures);
            return true;
        }
        return false;
    }

    private static bool matches(ReadOnlySpan<byte> bytes, uint[] marks)
    {
        if (bytes.Length == 0 || bytes[^1] != 0)
            return false;
        foreach (var mark in marks)
            if (!pushes(bytes, mark))
                return false;
        return true;
    }

    // A constant push of string <paramref name="index"/> (type 8: one-byte index, type 9: two).
    private static bool pushes(ReadOnlySpan<byte> bytes, uint index) =>
        index < 256 && bytes.IndexOf((ReadOnlySpan<byte>)[8, (byte)index]) >= 0
        || bytes.IndexOf((ReadOnlySpan<byte>)[9, (byte)index, (byte)(index >> 8)]) >= 0;
}
