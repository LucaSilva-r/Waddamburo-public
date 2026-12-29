using Waddamburo.App.Home;
using Waddamburo.App.Presentation;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl.Text;

namespace Waddamburo.App.Frontends;

/// <summary>
/// The pictures the entry's window needs and the game has none of: an account's tile in the row of outfit icons, and the
/// card with a code to scan in Don-chan's place. Drawn in the movie's own units.
/// </summary>
internal static class NijiiroSeatPictures
{
    private const int TileSide = 88;
    private const int CardWidth = 600, CardHeight = 320;
    private static readonly (byte, byte, byte) White = (255, 255, 255), Ink = (40, 40, 40);

    // An account's tile keeps its colour.
    private static readonly (byte, byte, byte)[] Colours = [(63, 127, 224), (240, 138, 184), (139, 195, 74), (255, 176, 46), (150, 110, 220), (60, 190, 190)];

    public static LumenNativeSurfaceKey Tile(SongTitleTextureCache cache, SetupChoice choice) =>
        cache.GetDrawn($"seat:{choice.Kind}:{choice.Baid}:{choice.Avatar is not null}", scale =>
        {
            var canvas = new VectorCanvas(TileSide, TileSide, scale, "");
            var colour = choice.Kind == SetupChoiceKind.Account ? Colours[(int)(choice.Baid % Colours.Length)]
                : choice.Kind == SetupChoiceKind.AddAccount ? ((byte)255, (byte)230, (byte)91) : ((byte)162, (byte)218, (byte)84);
            box(canvas, 0, 0, TileSide, TileSide, colour);
            switch (choice.Kind)
            {
                case SetupChoiceKind.Account when choice.Avatar is { } avatar:
                    canvas.Image(avatar, null, 44, 44, 74, 74);
                    break;
                case SetupChoiceKind.Account:
                    pixels(canvas, Person, 44, 44, Pixel);
                    break;
                default:
                    pixels(canvas, choice.Kind == SetupChoiceKind.AddAccount ? Plus : Phone, 44, 44, Pixel);
                    break;
            }
            cutCorners(canvas);
            return surface(canvas);
        });

    public static LumenNativeSurfaceKey Card(SongTitleTextureCache cache, SetupChoiceKind kind, string? code, string? url, string message) =>
        cache.GetDrawn($"seat-card:{kind}:{code}:{message}", scale =>
        {
            var canvas = new VectorCanvas(CardWidth, CardHeight, scale, cache.FontPath);
            canvas.RoundedRect(0, 0, CardWidth, CardHeight, 28, White, 8);
            var middle = CardWidth / 2f;
            if (url is not null)
            {
                qr(canvas, url, 2, 2, CardHeight - 4); // (its own white margin is part of it)
                middle = (CardHeight + CardWidth) / 2f - 5;
            }
            else
                pixels(canvas, kind == SetupChoiceKind.Friend ? Phone : Plus, middle, 118, 10);
            if (code is not null)
                canvas.Text($"{code[..3]}-{code[3..]}", middle, 130, 250, 60, tint: (249, 76, 44));
            // ponytail: a line breaks at spaces only (Japanese shrinks to fit its line).
            var lines = wrap(message, url is null ? 40 : 20);
            for (var line = 0; line < lines.Count; line++)
                canvas.Text(lines[line], middle, (url is not null ? 200 : lines.Count > 1 ? 232 : 246) + line * 28, url is null ? 540 : 250, 28, tint: Ink);
            return surface(canvas);
        });

    internal static List<string> wrap(string text, int length)
    {
        var lines = new List<string> { "" };
        foreach (var word in text.Split(' '))
            if (lines[^1].Length > 0 && lines[^1].Length + 1 + word.Length > length)
                lines.Add(word);
            else
                lines[^1] += (lines[^1].Length > 0 ? " " : "") + word;
        return lines;
    }

    // The game's outfit icons are pixel art, 17 pixels of 3.8 units a side: ours too.
    private const float Pixel = 3.8f;

    private static readonly string[] Phone =
    [
        "..#######..", ".#bb###bb#.", "#bbbbbbbbw#", "#bbbbbbbwb#", "#brrrbyyyb#",
        "#brrrbyyyb#", "#brrrbyyyb#", "#bbbbbbbbb#", "#byyybrrrb#", "#byyybrrrb#",
        "#byyybrrrb#", "#bbbbbbbbb#", "#bbbbbbbbb#", "#sssssssss#", "#sss###sss#",
        ".#sssssss#.", "..#######..",
    ];

    private static readonly string[] Plus =
    [
        ".....####.....", "....#laaw#....", "....#laaa#....", "....#laaa#....", ".####laaa####.",
        "#llllaaaaaaww#", "#aaaaaaaaaaaw#", "#aaaaaaaaaaaa#", "#ddddaaaadddd#", ".####aaaa####.",
        "....#aaaa#....", "....#aaaa#....", "....#dddd#....", ".....####.....",
    ];

    private static readonly string[] Person =
    [
        ".....#####.....", "....#wwwww#....", "...#wwwwwww#...", "..#wwwwwwwww#..", "..#ww#www#ww#..",
        "..#ww#www#ww#..", "..#www#w#www#..", "...#gww#wwg#...", "....#ggggg#....", "...##wwwww##...",
        "..#wwwwwwwww#..", ".#wwwwwwwwwww#.", "#wwwwwwwwwwwww#", "#gwwwwwwwwwwwg#", ".#ggggggggggg#.",
        "..###########..",
    ];

    private static void pixels(VectorCanvas canvas, string[] art, float x, float y, float size)
    {
        // By canvas pixel, not cell by cell: soft cell edges would show as seams.
        float left = (x - art[0].Length * size / 2) * canvas.Scale, top = (y - art.Length * size / 2) * canvas.Scale, cell = size * canvas.Scale;
        for (var row = (int)top; row < top + art.Length * cell; row++)
            for (var column = (int)left; column < left + art[0].Length * cell; column++)
            {
                int across = (int)MathF.Floor((column + .5f - left) / cell), down = (int)MathF.Floor((row + .5f - top) / cell);
                if (down < 0 || down >= art.Length || across < 0 || across >= art[0].Length || art[down][across] is '.')
                    continue;
                canvas.Blend(column, row, art[down][across] switch
                {
                    '#' => (0, 0, 0),
                    'g' => (185, 199, 221), // white in the shade
                    'b' => (64, 220, 255), // the phone's screen, its shade and its apps
                    's' => (33, 130, 255),
                    'r' => (255, 73, 51),
                    'y' => (255, 229, 65),
                    'a' => (255, 121, 16), // the plus, its shade and its light
                    'd' => (219, 66, 0),
                    'l' => (255, 186, 80),
                    _ => White,
                }, 1);
            }
    }

    // The icons' own frame, measured: 85 units a side, its corners cut by 16, a black edge of 4.4. What stands out goes.
    private static void cutCorners(VectorCanvas canvas)
    {
        const float half = 42.7f, cut = 16, edge = 4.4f;
        float middle = canvas.PixelWidth / 2f, scale = canvas.Scale;
        for (var row = 0; row < canvas.PixelHeight; row++)
            for (var column = 0; column < canvas.PixelWidth; column++)
            {
                float x = Math.Abs(column + .5f - middle) / scale, y = Math.Abs(row + .5f - middle) / scale;
                var outside = Math.Max(Math.Max(x, y) - half, (x + y - (2 * half - cut)) / MathF.Sqrt(2)) * scale;
                canvas.Blend(column, row, (0, 0, 0), Math.Clamp(outside + edge * scale + .5f, 0, 1));
                ref var alpha = ref canvas.Pixels[(row * canvas.PixelWidth + column) * 4 + 3];
                alpha = (byte)(alpha * Math.Clamp(.5f - outside, 0, 1));
            }
    }

    // Hard edges, on whole units (a rounded box without a radius is half see-through).
    private static void box(VectorCanvas canvas, int x, int y, int width, int height, (byte, byte, byte) colour)
    {
        for (var row = y * canvas.Scale; row < (y + height) * canvas.Scale; row++)
            for (var column = x * canvas.Scale; column < (x + width) * canvas.Scale; column++)
                canvas.Blend(column, row, colour, 1);
    }

    // Whole units a module, so its edges stay sharp.
    private static void qr(VectorCanvas canvas, string url, int left, int top, int size)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        var unit = Math.Max(1, size / modules.Count);
        var margin = (size - unit * modules.Count) / 2;
        for (var y = 0; y < modules.Count; y++)
            for (var x = 0; x < modules.Count; x++)
                if (modules[y][x])
                    box(canvas, left + margin + x * unit, top + margin + y * unit, unit, unit, (0, 0, 0));
    }

    private static RgbaTextSurface surface(VectorCanvas canvas) => new((uint)canvas.PixelWidth, (uint)canvas.PixelHeight, canvas.Pixels);
}
