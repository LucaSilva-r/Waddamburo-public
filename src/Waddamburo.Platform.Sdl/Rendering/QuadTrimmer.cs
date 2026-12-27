using System.Numerics;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Leaves out the pixels of a frame's quads that change nothing: a big texture's transparent cells, and what is under
/// opaque ones. Nijiiro's songs stack ten half-screen layers, mostly clear or covered: most of a weak GPU's frame.
/// </summary>
internal sealed class QuadTrimmer
{
    // The stage in tiles, a bit each: set where something opaque was drawn over everything met later (the quads are
    // walked from the front).
    private const int TilesX = 128, TilesY = 72;
    private readonly UInt128[] _covered = new UInt128[TilesY];
    private readonly ulong[] _tileColumns = new ulong[TilesX];
    private readonly List<RenderQuad> _kept = [];

    // Below this share of the stage a quad goes as it is, or whole when nearly all of it shows.
    private const float SmallestArea = 0.01f, WorthTrimming = 0.9f;

    /// <summary>The quads to draw instead, valid until the next call.</summary>
    /// <param name="quads">The frame's, in drawing order.</param>
    /// <param name="cells">A texture's cells, if it has any.</param>
    /// <param name="region">The part of a texture that was drawn at all (Don-chan's), if less than the whole.</param>
    /// <param name="stageOnly">Nothing past the stage's edges is on screen.</param>
    public ReadOnlySpan<RenderQuad> Trim(ReadOnlySpan<RenderQuad> quads, Func<uint, TextureCells?> cells,
        Func<uint, RenderRectangle?> region, bool stageOnly)
    {
        Array.Clear(_covered);
        _kept.Clear();
        for (var index = quads.Length - 1; index >= 0; index--)
        {
            var quad = quads[index];
            if (quad.MaskOperation != RenderMaskOperation.Draw || quad.Shader is not null || !upright(ref quad))
            {
                _kept.Add(quad);
                continue;
            }
            if (region(quad.Texture.Value) is { } part)
            {
                if (!crop(ref quad, part)) continue;
            }
            add(quad, cells, stageOnly);
        }
        var kept = CollectionsMarshal.AsSpan(_kept);
        kept.Reverse();
        return kept;
    }

    private void add(in RenderQuad quad, Func<uint, TextureCells?> cells, bool stageOnly)
    {
        var (a, b, d) = (quad.TopLeft, quad.TopRight, quad.BottomLeft);
        if (!same(a.Y, b.Y) || !same(a.X, d.X) || quad.LumaKey > 0) // turned
        {
            _kept.Add(quad);
            return;
        }
        if (hidden(a.X, a.Y, b.X, d.Y, stageOnly))
            return;
        var covers = quad.Blend == RenderBlend.Normal && quad.MaskDepth == 0;
        // Opaque whatever its texture holds (a plain colour).
        if (covers && quad.AddColor.Alpha >= 1)
            cover(a.X, a.Y, b.X, d.Y);
        covers &= quad.MultiplyColor.Alpha + quad.AddColor.Alpha >= 1 && quad.AddColor.Alpha >= 0;
        // An alpha offset shows in the clear cells too; UVs past the texture tile it.
        if (Math.Abs((b.X - a.X) * (d.Y - a.Y)) < SmallestArea || quad.AddColor.Alpha > 0
            || outside(a.U) || outside(b.U) || outside(a.V) || outside(d.V) || same(a.U, b.U) || same(a.V, d.V)
            || cells(quad.Texture.Value) is not { } map)
        {
            _kept.Add(quad);
            return;
        }

        var (uLow, uHigh) = (Math.Min(a.U, b.U), Math.Max(a.U, b.U));
        var (vLow, vHigh) = (Math.Min(a.V, d.V), Math.Max(a.V, d.V));
        // Where a UV is on the stage.
        var (xScale, yScale) = ((b.X - a.X) / (b.U - a.U), (d.Y - a.Y) / (d.V - a.V));
        float x(float u) => a.X + (Math.Clamp(u, uLow, uHigh) - a.U) * xScale;
        float y(float v) => a.Y + (Math.Clamp(v, vLow, vHigh) - a.V) * yScale;
        var (left, right) = (cell(uLow, map.CellU, map.Columns), cell(uHigh, map.CellU, map.Columns));
        var (top, bottom) = (cell(vLow, map.CellV, map.Rows), cell(vHigh, map.CellV, map.Rows));
        Span<ulong> shown = stackalloc ulong[64];
        var all = bits(left, right);
        var (count, of) = (0, (right - left + 1) * (bottom - top + 1));
        for (var row = top; row <= bottom; row++)
        {
            var left64 = map.Visible[row] & all;
            for (var rest = left64; rest != 0; rest &= rest - 1)
            {
                var column = BitOperations.TrailingZeroCount(rest);
                if (hidden(x(column * map.CellU), y(row * map.CellV), x((column + 1) * map.CellU), y((row + 1) * map.CellV), stageOnly))
                    left64 &= ~(1ul << column);
            }
            shown[row - top] = left64;
            count += BitOperations.PopCount(left64);
        }

        if (count > of * WorthTrimming)
            _kept.Add(quad);
        else
            // Rows alike go together, a quad per run of columns.
            for (var row = top; row <= bottom;)
            {
                var mask = shown[row - top];
                var end = row + 1;
                while (end <= bottom && shown[end - top] == mask) end++;
                for (var rest = mask; rest != 0;)
                {
                    var first = BitOperations.TrailingZeroCount(rest);
                    var length = BitOperations.TrailingZeroCount(~(rest >> first));
                    rest &= ~bits(first, first + length - 1);
                    var piece = quad;
                    crop(ref piece, first * map.CellU, row * map.CellV, (first + length) * map.CellU, end * map.CellV);
                    _kept.Add(piece);
                }
                row = end;
            }

        if (covers)
            coverSolid(map, a, xScale, yScale, uLow, uHigh, vLow, vHigh);
    }

    // The tiles wholly under solid cells.
    private void coverSolid(TextureCells map, RenderVertex a, float xScale, float yScale, float uLow, float uHigh, float vLow, float vHigh)
    {
        // Each column of tiles: the columns of cells over it (0: the quad does not reach across it).
        for (var tile = 0; tile < TilesX; tile++)
            _tileColumns[tile] = span(tile / (float)TilesX, (tile + 1) / (float)TilesX, a.X, a.U, xScale, uLow, uHigh, map.CellU, map.Columns) is var (from, to)
                ? bits(from, to) : 0;
        for (var tile = 0; tile < TilesY; tile++)
        {
            if (span(tile / (float)TilesY, (tile + 1) / (float)TilesY, a.Y, a.V, yScale, vLow, vHigh, map.CellV, map.Rows) is not var (from, to))
                continue;
            var solid = ulong.MaxValue;
            for (var row = from; row <= to; row++) solid &= map.Solid[row];
            if (solid == 0) continue;
            for (var column = 0; column < TilesX; column++)
                if (_tileColumns[column] is var needed and not 0 && (solid & needed) == needed)
                    _covered[tile] |= UInt128.One << column;
        }

        static (int From, int To)? span(float start, float end, float at, float uv, float scale, float low, float high, float size, int count)
        {
            var (first, last) = (uv + (start - at) / scale, uv + (end - at) / scale);
            if (first > last) (first, last) = (last, first);
            return first < low - 1e-5f || last > high + 1e-5f ? null : (cell(first, size, count), cell(last, size, count));
        }
    }

    private void cover(float x0, float y0, float x1, float y1)
    {
        sort(ref x0, ref x1);
        sort(ref y0, ref y1);
        var (left, right) = ((int)MathF.Ceiling(Math.Clamp(x0, 0, 1) * TilesX), (int)MathF.Floor(Math.Clamp(x1, 0, 1) * TilesX));
        var (top, bottom) = ((int)MathF.Ceiling(Math.Clamp(y0, 0, 1) * TilesY), (int)MathF.Floor(Math.Clamp(y1, 0, 1) * TilesY));
        for (var row = top; row < bottom && left < right; row++)
            _covered[row] |= tiles(left, right);
    }

    private bool hidden(float x0, float y0, float x1, float y1, bool stageOnly)
    {
        sort(ref x0, ref x1);
        sort(ref y0, ref y1);
        if (x0 < 0 || y0 < 0 || x1 > 1 || y1 > 1)
        {
            if (!stageOnly) return false;
            (x0, y0, x1, y1) = (Math.Max(x0, 0), Math.Max(y0, 0), Math.Min(x1, 1), Math.Min(y1, 1));
            if (x0 >= x1 || y0 >= y1) return true;
        }
        var wanted = tiles((int)(x0 * TilesX), Math.Min(TilesX, (int)MathF.Ceiling(x1 * TilesX)));
        var bottom = Math.Min(TilesY, (int)MathF.Ceiling(y1 * TilesY));
        for (var row = (int)(y0 * TilesY); row < bottom; row++)
            if ((_covered[row] & wanted) != wanted)
                return false;
        return true;
    }

    /// <summary>Turned round until its UVs run along its sides, U first; false when they do not (or it is no parallelogram).</summary>
    private static bool upright(ref RenderQuad quad)
    {
        var (a, b, c, d) = (quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft);
        if (!same(a.X + c.X, b.X + d.X) || !same(a.Y + c.Y, b.Y + d.Y) || !same(a.U + c.U, b.U + d.U) || !same(a.V + c.V, b.V + d.V))
            return false;
        if (same(a.V, b.V) && same(a.U, d.U))
            return true;
        if (!same(a.U, b.U) || !same(a.V, d.V))
            return false;
        quad = quad with { TopRight = d, BottomLeft = b };
        return true;
    }

    private static bool crop(ref RenderQuad quad, RenderRectangle part) =>
        crop(ref quad, part.X, part.Y, part.X + part.Width, part.Y + part.Height);

    // The part of an upright quad between these UVs; false when none is.
    private static bool crop(ref RenderQuad quad, float u0, float v0, float u1, float v1)
    {
        var (a, b, d) = (quad.TopLeft, quad.TopRight, quad.BottomLeft);
        var (s0, s1) = part(a.U, b.U, u0, u1);
        var (t0, t1) = part(a.V, d.V, v0, v1);
        if (s0 >= s1 || t0 >= t1)
            return false;
        RenderVertex at(float s, float t) => new(a.X + (b.X - a.X) * s + (d.X - a.X) * t, a.Y + (b.Y - a.Y) * s + (d.Y - a.Y) * t,
            a.U + (b.U - a.U) * s, a.V + (d.V - a.V) * t);
        quad = quad with { TopLeft = at(s0, t0), TopRight = at(s1, t0), BottomRight = at(s1, t1), BottomLeft = at(s0, t1) };
        return true;

        static (float, float) part(float from, float to, float low, float high)
        {
            if (same(from, to)) return (0, 1);
            var (first, last) = ((low - from) / (to - from), (high - from) / (to - from));
            sort(ref first, ref last);
            return (Math.Clamp(first, 0, 1), Math.Clamp(last, 0, 1));
        }
    }

    private static int cell(float uv, float size, int count) => Math.Clamp((int)(uv / size), 0, count - 1);

    // Bits from..to, both in.
    private static ulong bits(int from, int to) => (ulong.MaxValue >> (63 - (to - from))) << from;

    // Bits from..to, the last out.
    private static UInt128 tiles(int from, int to) => from >= to ? 0 : (UInt128.MaxValue >> (128 - (to - from))) << from;

    private static bool same(float a, float b) => Math.Abs(a - b) < 1e-5f;

    private static bool outside(float uv) => uv is < -1e-5f or > 1.00001f;

    private static void sort(ref float low, ref float high)
    {
        if (low > high) (low, high) = (high, low);
    }
}
