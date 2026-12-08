using System.Text;
using System.Numerics;
using ImGuiNET;

namespace Waddamburo.Editor;

internal sealed class CaptionInput
{
    private (int From, int To, int Cursor)? _bytes;
    public (int From, int To, int Cursor)? Selection { get; private set; }

    private (int Anchor, int Cursor)? _requested;

    public void Select(string text, int anchor, int cursor) => _requested =
        (Encoding.UTF8.GetByteCount(text.AsSpan(0, anchor)), Encoding.UTF8.GetByteCount(text.AsSpan(0, cursor)));

    public unsafe bool Draw(ref string text, Vector2? size = null)
    {
        _bytes = null;
        var edited = ImGui.InputTextMultiline("##caption", ref text, (uint)Math.Max(4096, Encoding.UTF8.GetByteCount(text) + 1),
            size ?? new(-1, ImGui.GetTextLineHeightWithSpacing() * 4), ImGuiInputTextFlags.NoUndoRedo | ImGuiInputTextFlags.CallbackAlways,
            capture);
        Selection = _bytes is { } offsets ? ToSelection(text, offsets.From, offsets.To, offsets.Cursor) : null;
        return edited;
    }

    private unsafe int capture(ImGuiInputTextCallbackData* data)
    {
        if (data->EventFlag != ImGuiInputTextFlags.CallbackAlways) return 0;
        if (_requested is { } range)
        {
            data->SelectionStart = Math.Clamp(range.Anchor, 0, data->BufTextLen);
            data->CursorPos = data->SelectionEnd = Math.Clamp(range.Cursor, 0, data->BufTextLen);
            _requested = null;
        }
        _bytes = (data->SelectionStart, data->SelectionEnd, data->CursorPos);
        return 0;
    }

    // Convert after ImGui has returned its edited string. A transient out-of-bounds byte
    // offset clamps to the text, and an offset inside a scalar snaps to its start.
    internal static (int From, int To, int Cursor) ToSelection(string text, int from, int to, int cursor)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int index(int offset)
        {
            offset = Math.Clamp(offset, 0, bytes.Length);
            while (offset > 0 && offset < bytes.Length && (bytes[offset] & 0xC0) == 0x80) offset--;
            return Encoding.UTF8.GetCharCount(bytes.AsSpan(0, offset));
        }
        int caret = index(cursor);
        // ImGui can leave an empty selection at zero after replacing selected text.
        if (from == to) return (caret, caret, caret);
        return (index(Math.Min(from, to)), index(Math.Max(from, to)), caret);
    }
}
