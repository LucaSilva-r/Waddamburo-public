using SkiaSharp;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>Eight dots turning in the middle of a square: what a card shows while its picture is on its way.</summary>
internal sealed class LoadingIcon(SdlApplication application)
{
    private const int Dots = 8, Side = 192, StepMilliseconds = 90;
    private readonly RenderTextureId?[] _steps = new RenderTextureId?[Dots];

    /// <summary>The icon as it is now: ask each frame.</summary>
    public RenderTextureId Texture
    {
        get
        {
            var step = (int)(Environment.TickCount64 / StepMilliseconds % Dots);
            return _steps[step] ??= draw(step);
        }
    }

    private RenderTextureId draw(int step)
    {
        using var picture = new SKBitmap(new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(picture);
        canvas.Clear();
        using var paint = new SKPaint { IsAntialias = true };
        for (var dot = 0; dot < Dots; dot++)
        {
            var behind = (step - dot + Dots) % Dots; // 0: the brightest, at the front
            paint.Color = new SKColor(0x5a, 0x34, 0x1c, (byte)(230 - behind * 26));
            var (sin, cos) = MathF.SinCos(dot * MathF.Tau / Dots - MathF.PI / 2);
            canvas.DrawCircle(Side / 2f + cos * Side * 0.16f, Side / 2f + sin * Side * 0.16f, Side * 0.036f, paint);
        }
        canvas.Flush();
        return DonPartIcons.Upload(application, picture);
    }
}
