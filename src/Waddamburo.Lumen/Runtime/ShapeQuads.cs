using System.Runtime.CompilerServices;
using Waddamburo.Formats.Lmb;

namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// An indexed shape's triangles as quads: two that make a parallelogram go as one (nearly all of Nijiiro's shapes are
/// rectangles in two triangles), any other as a quad with its last corner twice.
/// </summary>
internal static class ShapeQuads
{
    private static readonly ConditionalWeakTable<LmbShapeGeometry, (int A, int B, int C, int D)[]> s_quads = [];

    public static (int A, int B, int C, int D)[] Of(LmbShapeGeometry geometry) =>
        s_quads.TryGetValue(geometry, out var quads) ? quads : s_quads.GetValue(geometry, create);

    private static (int, int, int, int)[] create(LmbShapeGeometry geometry)
    {
        var (vertices, indices) = (geometry.Vertices, geometry.Indices);
        var quads = new List<(int, int, int, int)>();
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            if (i + 5 < indices.Length && pair(i) is { } whole)
            {
                quads.Add(whole);
                i += 3;
            }
            else
                quads.Add((indices[i], indices[i + 1], indices[i + 2], indices[i + 2]));
        }
        return [.. quads];

        // The corner of the first triangle the second lacks, a shared one, the second's own, the other shared one.
        (int, int, int, int)? pair(int first)
        {
            for (var a = 0; a < 3; a++)
                for (var c = 0; c < 3; c++)
                {
                    var (own, b, d) = (indices[first + a], indices[first + (a + 1) % 3], indices[first + (a + 2) % 3]);
                    var (other, e, f) = (indices[first + 3 + c], indices[first + 3 + (c + 1) % 3], indices[first + 3 + (c + 2) % 3]);
                    var shared = vertices[b] == vertices[e] && vertices[d] == vertices[f] || vertices[b] == vertices[f] && vertices[d] == vertices[e];
                    if (shared && parallelogram(vertices[own], vertices[b], vertices[other], vertices[d]))
                        return (own, b, other, d);
                }
            return null;
        }
    }

    // Its texture then runs evenly over both triangles, whichever way the renderer cuts it.
    private static bool parallelogram(LmbVertex a, LmbVertex b, LmbVertex c, LmbVertex d) =>
        Math.Abs(a.X + c.X - b.X - d.X) < 1e-3f && Math.Abs(a.Y + c.Y - b.Y - d.Y) < 1e-3f
        && Math.Abs(a.U + c.U - b.U - d.U) < 1e-5f && Math.Abs(a.V + c.V - b.V - d.V) < 1e-5f && a != c;
}
