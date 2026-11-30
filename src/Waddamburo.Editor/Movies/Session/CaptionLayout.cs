using System.Numerics;
using ImGuiNET;
using static Waddamburo.Platform.Sdl.Text.NativeVerticalTextRasterizer;

namespace Waddamburo.Editor;

internal sealed partial class CaptionField
{
    public int Hit(TextCell[] cells, Vector2 point, bool vertical)
    {
        float best = float.MaxValue;
        int hit = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            var c = cells[i];
            var min = new Vector2(c.X, c.Y);
            var size = new Vector2(c.Width, c.Height);
            float distance = Vector2.DistanceSquared(point, Vector2.Clamp(point, min, min + size));
            if (distance >= best) continue;
            best = distance;
            bool after = vertical ? point.Y > c.Y + c.Height / 2 : point.X > c.X + c.Width / 2;
            hit = after ? i + 1 < cells.Length ? cells[i + 1].Offset : Text.Length : c.Offset;
        }
        return hit;
    }

    public void DrawSelection(ImDrawListPtr draw, TextCell[] cells, Func<Vector2, Vector2> screen, bool vertical, float emptyHeight)
    {
        Vector2 caret = default;
        float extent = emptyHeight;
        foreach (var c in cells)
        {
            Vector2 p = new(c.X, c.Y), size = new(c.Width, c.Height);
            if (c.Offset >= _selectionFrom && c.Offset < _selectionTo)
                draw.AddQuadFilled(screen(p), screen(p + new Vector2(size.X, 0)), screen(p + size),
                    screen(p + new Vector2(0, size.Y)), 0x885f9bff);
            if (c.Offset > Cursor) continue;
            caret = p;
            if (c.Offset < Cursor) caret += vertical ? new Vector2(0, size.Y) : new Vector2(size.X, 0);
            extent = vertical ? size.X : size.Y;
        }
        if (_selectionFrom == _selectionTo)
            draw.AddLine(screen(caret), screen(caret + (vertical ? new Vector2(extent, 0) : new Vector2(0, extent))), 0xffffffff, 2);
    }
}
