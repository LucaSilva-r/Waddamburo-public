using System.Text;
using Waddamburo.Formats.Text;
using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Presentation;

internal static class CompositionMarkup
{
    internal readonly record struct Run(uint Start, uint End, TextStyle Look);

    // Paint every outline before any face. Adjacent runs sharing a layer also share its
    // coverage mask, including the union used for borders wrapping other layers.
    internal static IEnumerable<(Run Run, uint Layer)> PaintLayers(List<Run> runs)
    {
        int depth = runs.Count == 0 ? 0 : runs.Max(run => run.Look.Layers.Length);
        for (int fromFace = depth; fromFace > 0; fromFace--)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                var layers = run.Look.Layers;
                int layer = layers.Length - fromFace;
                if (layer < 0) continue;
                while (i + 1 < runs.Count && sameMaskAndPaint(run.Look, runs[i + 1].Look, layer))
                    run = run with { End = runs[++i].End };
                yield return (run, (uint)layer + 1);
            }
        }
    }

    private static bool sameMaskAndPaint(TextStyle a, TextStyle b, int layer)
    {
        if (a.Slant != b.Slant || a.Layers.Length != b.Layers.Length || a.Layers[layer] != b.Layers[layer])
            return false;
        if (a.Layers[layer].Wrap)
            for (int i = layer + 1; i < a.Layers.Length; i++)
            {
                var x = a.Layers[i];
                var y = b.Layers[i];
                if (x.Grow != y.Grow || x.OffsetX != y.OffsetX || x.OffsetY != y.OffsetY || x.Wrap != y.Wrap)
                    return false;
            }
        return true;
    }

    // Keep byte offsets into one UTF-8 string. FreeType lays out that entire string for every paint
    // range, preserving kerning, wrapping, alignment and fitting across markup boundaries.
    internal static (string Text, List<Run> Runs) Parse(string markup, TextStyle initial)
    {
        return Parse(new CompositionText(markup, true, SkinText.Current.Styles.ContainsKey), initial);
    }

    internal static (string Text, List<Run> Runs) Parse(CompositionText plain, TextStyle initial, bool baseBold = false, bool baseItalic = false)
    {
        var runs = new List<Run>();
        uint start = 0;
        foreach (var (offset, length, tags) in plain.Runs())
        {
            var look = CompositionText.ResolveLook(tags, initial, baseBold, baseItalic);
            var end = start + (uint)Encoding.UTF8.GetByteCount(plain.Text.AsSpan(offset, length));
            runs.Add(new(start, end, look));
            start = end;
        }
        return (plain.Text, runs);
    }
}
