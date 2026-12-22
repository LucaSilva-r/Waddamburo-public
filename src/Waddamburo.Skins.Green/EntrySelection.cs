using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

/// <summary>Sample display-list tracks from the installed entry movie, without running entry's scene actions.</summary>
internal sealed record EntrySelection(uint Start, double[] Width, double[] Border, double[] Travel, double[] Opacity, double[] Glow)
{
    internal static EntrySelection? Read(DdpMovieView view)
    {
        var movie = LmbSemanticReader.Read(LmbFile.Parse(view.Data)).Value;
        string name(uint index) => index < movie.Strings.Length ? movie.Strings[(int)index].Value : "";
        var board = movie.Sprites.FirstOrDefault(s => s.ExportStringIndex is uint id && name(id) == "ModeBoard");
        if (board is null) return null;
        var arrowId = board.Timeline.FirstOrDefault(c => c.Kind == LmbCommandKind.PlaceObject && name(c.NameStringIndex) == "arrowL").CharacterId;
        var arrow = movie.Sprites.FirstOrDefault(s => s.CharacterId == arrowId);
        if (arrow is null) return null;

        uint label(string text) => board.Timeline.FirstOrDefault(c =>
            c.Kind == LmbCommandKind.FrameLabel && name(c.StringIndex) == text).Frame;
        var start = label("オンカーソルin");
        var hold = label("オンカーソル");
        var end = label("オンカーソルend");
        if (start >= hold || hold >= end || end >= board.DeclaredFrameCount) return null;

        // Only ordinary display frames contribute. Seek keys repeat placements.
        static IEnumerable<LmbTimelineCommand> track(LmbSpriteDefinition clip, ushort depth, uint first, uint last)
        {
            var active = false;
            foreach (var c in clip.Timeline)
            {
                if (c.Kind == LmbCommandKind.ShowFrame) active = c.Frame >= first && c.Frame <= last;
                else if (c.Kind == LmbCommandKind.FrameKey) active = false;
                else if (active && c.Kind == LmbCommandKind.PlaceObject && c.Depth == depth) yield return c;
            }
        }
        double x(LmbTimelineCommand c) => c.PositionKind switch
        {
            0x8000 when c.PositionIndex < movie.Translations.Length => movie.Translations[c.PositionIndex].X,
            0 when c.PositionIndex < movie.Matrices.Length => movie.Matrices[c.PositionIndex].X,
            _ => double.NaN
        };
        double alpha(LmbTimelineCommand c) => c.ColorMultiplyIndex < movie.ColorTransforms.Length
            ? movie.ColorTransforms[(int)c.ColorMultiplyIndex].Alpha / 256.0 : double.NaN;
        var left = track(board, 1, start, hold - 1).Select(x).ToArray();
        var right = track(board, 2, start, hold - 1).Select(x).ToArray();
        var border = track(board, 4, hold, end).Select(alpha).ToArray();
        var arrows = track(arrow, 0, 0, arrow.DeclaredFrameCount).ToArray();
        if (left.Length != hold - start || left.Length != right.Length || border.Length != end - hold + 1
            || arrows.Length == 0 || arrows.Length != arrow.DeclaredFrameCount) return null;
        var width = right.Zip(left, (r, l) => r - l).ToArray();
        var span = width[^1] - width[0];
        if (span <= 0) return null;
        var opening = width.Select(w => (w - width[0]) / span).ToArray();
        var travel = arrows.Select(x).ToArray();
        var opacity = arrows.Select(alpha).ToArray();
        if (opening.Concat(border).Concat(opacity).Any(v => !(v >= 0 && v <= 1)) || !travel.All(double.IsFinite)) return null;
        return new(start, opening, border, travel, opacity, readGlow(movie));
    }

    // Play just the scenery inside nameEntry. Its additive light belongs to a nested sprite,
    // with a shorter loop than the outer backdrop. Keep only the rendered alpha for each frame.
    private static double[] readGlow(LmbMovieDefinition movie)
    {
        var root = movie.Sprites.FirstOrDefault(s => s.CharacterId == movie.Properties?.RootCharacterId);
        if (root is null) return [];
        var backdropId = root.Timeline.FirstOrDefault(c => c.Kind == LmbCommandKind.PlaceObject
            && c.NameStringIndex < movie.Strings.Length && movie.Strings[(int)c.NameStringIndex].Value == "nameEntry").CharacterId;
        var backdrop = movie.Sprites.FirstOrDefault(s => s.CharacterId == backdropId);
        if (backdrop is null) return [];
        var sceneryId = backdrop.Timeline.FirstOrDefault(c => c.Kind == LmbCommandKind.PlaceObject && c.Depth == 0).CharacterId;
        var scenery = movie.Sprites.FirstOrDefault(s => s.CharacterId == sceneryId);
        if (scenery is null || scenery.DeclaredFrameCount is 0 or > 120) return [];
        var player = new LumenPlayer(movie, 1280, 720, rootCharacterId: sceneryId, scriptsEnabled: false);
        var glow = new double[scenery.DeclaredFrameCount];
        for (var i = 0; i < glow.Length; i++)
        {
            var light = player.CreateRenderSnapshot().Quads.FirstOrDefault(q => q.TextureIndex == 374);
            if (light.Blend != Waddamburo.Lumen.Rendering.LumenRenderBlend.Add) return [];
            glow[i] = light.MultiplyColor.Alpha;
            player.Advance();
        }
        return glow;
    }

    internal void Install(LumenPlayer player)
    {
        void write(string key, double[] samples)
        {
            for (var i = 0; i < samples.Length; i++)
                player.TryWriteScriptValue($"entryMotion.{key}.{i}", samples[i]);
        }
        // Seeking ModeBoard advances its nested arrows from their placement at frame zero.
        player.TryWriteScriptValue("entryMotion.start", (double)Start);
        write("width", Width);
        write("border", Border);
        write("travel", Travel);
        write("opacity", Opacity);
        write("glow", Glow);
    }
}
