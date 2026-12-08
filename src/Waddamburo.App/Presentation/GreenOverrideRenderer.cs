using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using SkiaSharp;
using Waddamburo.Game;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl.Text;
using Waddamburo.Skins.Green;

namespace Waddamburo.App.Presentation;

internal static class GreenOverrideRenderer
{
    public static GreenTextureOverrides Open(string root, string fontPath) => new(root, (bytes, source) => Replacement(bytes, source, fontPath));

    internal static LumenTextureContent Replacement(byte[] bytes, LumenTextureContent source, string fontPath)
    {
        int width = source.Width, height = source.Height;
        byte[] pixels;
        if (bytes is [(byte)'{', ..])
        {
            var composition = TextureTextComposition.Read(JsonNode.Parse(bytes), width, height);
            pixels = Render(composition, width, height, fontPath, composition.KeepOriginal ? source.Pixels() : null);
        }
        else
            (width, height, pixels) = GameMovieContent.DecodeImage(bytes) ?? throw new InvalidDataException("Invalid artwork.");
        return new LumenTextureContent(source.Index, width, height, ImmutableCollectionsMarshal.AsImmutableArray(pixels)) { Upscalable = false };
    }

    private static (byte[] Source, int TargetWidth, int TargetHeight, int Width, int Height, byte[] Rgba)? _cachedBackground;

    private static (int Width, int Height, byte[] Rgba) decodeBackground(byte[] bytes, int width, int height)
    {
        if (_cachedBackground is { } cached && ReferenceEquals(cached.Source, bytes)
            && cached.TargetWidth == width && cached.TargetHeight == height)
            return (cached.Width, cached.Height, cached.Rgba);
        var decoded = GameMovieContent.DecodeSized(bytes, width, height)
            ?? throw new InvalidDataException("Invalid background artwork.");
        _cachedBackground = (bytes, width, height, decoded.Width, decoded.Height, decoded.Rgba);
        return decoded;
    }

    public static byte[] Render(TextureTextComposition composition, int width, int height, string fontPath, byte[]? originalPixels = null)
    {
        var pixels = new byte[checked(width * height * 4)];
        using var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);
        if (composition.KeepOriginal && originalPixels is not null)
        {
            if (originalPixels.Length != pixels.Length)
                throw new InvalidDataException("Original texture size does not match composition dimensions.");
            using var sourceBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            Marshal.Copy(originalPixels, 0, sourceBitmap.GetPixels(), originalPixels.Length);
            using var sourceImage = SKImage.FromBitmap(sourceBitmap);
            canvas.DrawImage(sourceImage, 0, 0, SKSamplingOptions.Default);
        }
        if (composition.Background is { Length: > 0 } backgroundBytes)
        {
            var (bgWidth, bgHeight, bgRgba) = decodeBackground(backgroundBytes, width, height);
            using var bgBitmap = new SKBitmap(new SKImageInfo(bgWidth, bgHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            Marshal.Copy(bgRgba, 0, bgBitmap.GetPixels(), bgRgba.Length);
            using var bgImage = SKImage.FromBitmap(bgBitmap);
            if (bgWidth == width && bgHeight == height)
                canvas.DrawImage(bgImage, 0, 0, SKSamplingOptions.Default);
            else
                canvas.DrawImage(bgImage, SKRect.Create(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        foreach (var box in composition.Boxes)
        {
            var m = box.Transform;
            canvas.SetMatrix(new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0, 0, 1));
            if (box.IsShape)
            {
                drawShape(canvas, box);
                continue;
            }
            if (box.Text.Length == 0) continue;
            var (style, font) = box.Typography();
            var path = font is not null && File.Exists(font) ? font : fontPath;
            var area = box.ContentArea;
            Waddamburo.Formats.Text.TextFontRun[]? fonts = null;
            float layoutReach = box.LayoutReach(style);
            void paint(string text, Waddamburo.Formats.Text.TextStyle look, uint start, uint end, uint paintLayer = 0, bool recolour = false)
            {
                // Reserve the full outline/style reach inside ContentArea so outlines never spill out or get clipped
                // at the box/texture edge, plus a small outer margin for negative glyph sidebearings.
                const int extra = NativeVerticalTextRasterizer.CompositionMargin;
                int logicalW = area.Width + 2 * extra;
                int logicalH = area.Height + 2 * extra;
                // Resolve four coverage samples per texel for small outlined captions.
                var scale = NativeVerticalTextRasterizer.CompositionScale(logicalW, logicalH, style, fonts);
                int w = logicalW * scale, h = logicalH * scale;
                var layer = NativeVerticalTextRasterizer.RenderStyled(path, text, look with { Size = style.Size }, scale, (uint)w, (uint)h,
                    start, end, layoutReach + extra, paintLayer, fonts).Pixels;
                using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                Marshal.Copy(layer, 0, bitmap.GetPixels(), layer.Length);
                using var image = SKImage.FromBitmap(bitmap);
                // recolour: over a pass of the whole text, only its colour changes (its coverage is the whole text's).
                using var blend = new SKPaint { BlendMode = recolour ? SKBlendMode.SrcATop : SKBlendMode.SrcOver };
                canvas.DrawImage(image, SKRect.Create(area.X - extra, area.Y - extra, logicalW, logicalH), new SKSamplingOptions(SKFilterMode.Linear), blend);
            }
            if (box.RichText)
            {
                var caption = new CompositionText(box.Text, true, SkinText.Current.Styles.ContainsKey);
                fonts = caption.FontRuns(style, fontPath);
                var (text, runs) = CompositionMarkup.Parse(caption, style, (bool?)box.Settings["bold"] == true, (bool?)box.Settings["italic"] == true);
                if (runs.Count == 1)
                    paint(text, runs[0].Look, 0, 0);
                else
                {
                    var passes = CompositionMarkup.PaintLayers(runs).ToList();
                    var sameDepth = runs.All(run => run.Look.Layers.Length == runs[0].Look.Layers.Length);
                    var whole = 0u;
                    for (var index = 0; index < passes.Count; index++)
                    {
                        var (run, layer) = passes[index];
                        // Runs of one layer meeting inside a word: two partial edges composited over each other leave
                        // the layer below showing through the seam. The layer over the whole text first closes it.
                        if (sameDepth && (index == 0 || passes[index - 1].Layer != layer)
                            && index + 1 < passes.Count && passes[index + 1].Layer == layer)
                            paint(text, runs[0].Look, 0, 0, whole = layer);
                        paint(text, run.Look, run.Start, run.End, layer, recolour: whole == layer);
                    }
                }
            }
            else paint(box.Text, style, 0, 0);
        }
        Marshal.Copy(target.GetPixels(), pixels, 0, pixels.Length);
        // Composite premultiplied layers first, then convert the finished texture to straight alpha.
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] is > 0 and < 255 and var alpha)
                for (var c = 0; c < 3; c++)
                    pixels[i + c] = (byte)Math.Min(255, pixels[i + c] * 255 / alpha);
        return pixels;
    }

    private static void drawShape(SKCanvas canvas, TextureTextComposition.Box box)
    {
        static SKColor toSkColor(uint rgba) => new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);

        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        SKShader? shader = null;
        SKMaskFilter? maskFilter = null;
        try
        {
            var fill = box.Fill;
            if (fill.Type == TextureTextComposition.ShapeFillType.Erase)
            {
                paint.BlendMode = SKBlendMode.DstOut;
                paint.Color = SKColors.White;
            }
            else if (fill.Type == TextureTextComposition.ShapeFillType.Solid || fill.Stops.Count < 2)
            {
                paint.Color = toSkColor(fill.Type == TextureTextComposition.ShapeFillType.Solid
                    ? fill.Color
                    : fill.Stops.Count == 1 ? fill.Stops[0].Color : fill.Color);
            }
            else
            {
                var ordered = fill.Stops.OrderBy(static s => s.Offset).ToArray();
                var colors = new SKColor[ordered.Length];
                var positions = new float[ordered.Length];
                for (int i = 0; i < ordered.Length; i++)
                {
                    colors[i] = toSkColor(ordered[i].Color);
                    positions[i] = Math.Clamp(ordered[i].Offset, 0f, 1f);
                }
                if (fill.Type == TextureTextComposition.ShapeFillType.Linear)
                {
                    float radians = fill.Angle * (MathF.PI / 180f);
                    float dx = MathF.Sin(radians), dy = MathF.Cos(radians);
                    float halfSpan = (MathF.Abs(dx) * box.Width + MathF.Abs(dy) * box.Height) / 2f;
                    float cx = box.Width / 2f, cy = box.Height / 2f;
                    shader = SKShader.CreateLinearGradient(
                        new SKPoint(cx - dx * halfSpan, cy - dy * halfSpan),
                        new SKPoint(cx + dx * halfSpan, cy + dy * halfSpan),
                        colors, positions, SKShaderTileMode.Clamp);
                }
                else
                {
                    shader = SKShader.CreateRadialGradient(
                        new SKPoint(fill.CenterX, fill.CenterY),
                        MathF.Max(0.001f, fill.Radius),
                        colors, positions, SKShaderTileMode.Clamp,
                        SKMatrix.CreateScale(box.Width, box.Height));
                }
                paint.Shader = shader;
            }
            if (box.Blur > 0)
            {
                maskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, box.Blur);
                paint.MaskFilter = maskFilter;
            }
            var rect = SKRect.Create(0, 0, box.Width, box.Height);
            if (box.Kind == TextureTextComposition.BoxKind.Ellipse)
                canvas.DrawOval(rect, paint);
            else if (box.CornerRadius > 0)
            {
                float radius = MathF.Min(box.CornerRadius, MathF.Min(box.Width, box.Height) / 2f);
                canvas.DrawRoundRect(rect, radius, radius, paint);
            }
            else
                canvas.DrawRect(rect, paint);
        }
        finally
        {
            shader?.Dispose();
            maskFilter?.Dispose();
        }
    }
}
