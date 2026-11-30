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
            pixels = Render(composition, width, height, fontPath);
        }
        else
            (width, height, pixels) = GameMovieContent.DecodeImage(bytes) ?? throw new InvalidDataException("Invalid artwork.");
        return new LumenTextureContent(source.Index, width, height, ImmutableCollectionsMarshal.AsImmutableArray(pixels)) { Upscalable = false };
    }

    public static byte[] Render(TextureTextComposition composition, int width, int height, string fontPath)
    {
        var pixels = new byte[checked(width * height * 4)];
        using var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);
        foreach (var box in composition.Boxes)
        {
            if (box.Text.Length == 0) continue;
            var (style, font) = box.Typography();
            var path = font is not null && File.Exists(font) ? font : fontPath;
            var area = box.ContentArea;
            var m = box.Transform;
            canvas.SetMatrix(new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0, 0, 1));
            Waddamburo.Formats.Text.TextFontRun[]? fonts = null;
            void paint(string text, Waddamburo.Formats.Text.TextStyle look, uint start, uint end, uint paintLayer = 0, float? layoutReach = null)
            {
                // Resolve four coverage samples per texel for small outlined captions.
                var scale = (long)area.Width * area.Height <= 1024 * 1024 && style.Size <= 512 &&
                    (fonts is null || fonts.All(run => run.SizeRatio * style.Size <= 512)) ? 2 : 1;
                int w = area.Width * scale, h = area.Height * scale;
                var layer = NativeVerticalTextRasterizer.RenderStyled(path, text, look with { Size = style.Size }, scale, (uint)w, (uint)h, start, end, layoutReach, paintLayer, fonts).Pixels;
                using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                Marshal.Copy(layer, 0, bitmap.GetPixels(), layer.Length);
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(image, SKRect.Create(area.X, area.Y, area.Width, area.Height), new SKSamplingOptions(SKFilterMode.Linear));
            }
            if (box.RichText)
            {
                var caption = new CompositionText(box.Text, true, SkinText.Current.Styles.ContainsKey);
                fonts = caption.FontRuns(style, fontPath);
                var (text, runs) = CompositionMarkup.Parse(caption, style, (bool?)box.Settings["bold"] == true, (bool?)box.Settings["italic"] == true);
                if (runs.Count == 1)
                    paint(text, runs[0].Look, 0, 0, layoutReach: runs[0].Look.Reach == style.Reach ? null : style.Reach);
                else
                    foreach (var pass in CompositionMarkup.PaintLayers(runs))
                        paint(text, pass.Run.Look, pass.Run.Start, pass.Run.End, pass.Layer, style.Reach);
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
}
