using System.Collections.Immutable;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>Converts a platform-neutral Lumen snapshot into SDL renderer commands.</summary>
public static class LumenRenderFrameAdapter
{
    public static RenderFrame Compose(
        LumenRenderSnapshot snapshot,
        RenderColor clearColor,
        Func<uint, RenderTextureId> resolveTexture,
        Func<LumenNativeSurfaceKey, RenderTextureId?>? resolveNativeSurface = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolveTexture);

        // Exact capacity: MoveToImmutable hands the array to the frame without a copy.
        var quads = ImmutableArray.CreateBuilder<RenderQuad>(snapshot.Count);
        append(snapshot, resolveTexture, resolveNativeSurface, quads);
        return new RenderFrame(
            clearColor,
            quads.Count == quads.Capacity ? quads.MoveToImmutable() : quads.ToImmutable(),
            (double)snapshot.StageWidth / snapshot.StageHeight);
    }

    /// <summary>The snapshot's quads appended to <paramref name="into"/> (a reused list: no array of their own).</summary>
    public static void ComposeInto(
        LumenRenderSnapshot snapshot,
        List<RenderQuad> into,
        Func<uint, RenderTextureId> resolveTexture,
        Func<LumenNativeSurfaceKey, RenderTextureId?>? resolveNativeSurface = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(resolveTexture);
        into.EnsureCapacity(into.Count + snapshot.Count);
        append(snapshot, resolveTexture, resolveNativeSurface, into);
    }

    /// <summary>Native surfaces that are pixel art: drawn with nearest sampling, as bilinear rounds their corners.</summary>
    public static Func<LumenNativeSurfaceKey, bool>? NearestSurfaces { get; set; }

    private static void append(LumenRenderSnapshot snapshot, Func<uint, RenderTextureId> resolveTexture,
        Func<LumenNativeSurfaceKey, RenderTextureId?>? resolveNativeSurface, ICollection<RenderQuad> into)
    {
        var inverseWidth = 1f / snapshot.StageWidth;
        var inverseHeight = 1f / snapshot.StageHeight;
        for (var index = 0; index < snapshot.Count; index++)
        {
            ref readonly var quad = ref snapshot[index];
            // Drawn fully transparent (a faded-out part): nothing to see, so not sent to the GPU. Mask shapes stencil and an
            // additive quad may still add its colour offset, so those always go.
            if (quad.MaskOperation == LumenRenderMaskOperation.Draw && quad.Blend != LumenRenderBlend.Add
                && quad.MultiplyColor.Alpha <= 0 && quad.AddColor.Alpha <= 0)
                continue;
            RenderTextureId? texture = quad.NativeSurface is { } surface
                ? (resolveNativeSurface ?? throw new InvalidOperationException(
                    $"Native Lumen surface '{surface}' has no platform resolver."))(surface)
                : resolveTexture(quad.TextureIndex);
            if (texture is null)
                continue;

            // Through the interface (a list or a builder): a method group passed as a delegate allocated one a call.
            into.Add(new RenderQuad(
                texture.Value,
                convert(quad.TopLeft, inverseWidth, inverseHeight),
                convert(quad.TopRight, inverseWidth, inverseHeight),
                convert(quad.BottomRight, inverseWidth, inverseHeight),
                convert(quad.BottomLeft, inverseWidth, inverseHeight),
                convert(quad.MultiplyColor),
                convert(quad.AddColor),
                convert(quad.Blend),
                quad.UseNearestSampling || quad.NativeSurface is { } pixelArt && NearestSurfaces?.Invoke(pixelArt) == true
                    ? RenderSampling.Nearest : RenderSampling.Linear,
                quad.MaskOperation switch
                {
                    LumenRenderMaskOperation.Draw => RenderMaskOperation.Draw,
                    LumenRenderMaskOperation.Push => RenderMaskOperation.Push,
                    LumenRenderMaskOperation.Pop => RenderMaskOperation.Pop,
                    _ => throw new ArgumentOutOfRangeException(nameof(snapshot)),
                }, quad.MaskDepth, quad.LumaKey)
            {
                Shader = quad.Shader,
            });
        }
    }

    private static RenderVertex convert(LumenRenderVertex vertex, float inverseWidth, float inverseHeight) =>
        new(vertex.X * inverseWidth, vertex.Y * inverseHeight, vertex.U, vertex.V);

    private static RenderColor convert(LumenRenderColor color) =>
        new(color.Red, color.Green, color.Blue, color.Alpha);

    private static RenderBlend convert(LumenRenderBlend blend) => blend switch
    {
        LumenRenderBlend.Normal => RenderBlend.Normal,
        LumenRenderBlend.Add => RenderBlend.Add,
        LumenRenderBlend.Screen => RenderBlend.Screen,
        LumenRenderBlend.Multiply => RenderBlend.Multiply,
        _ => throw new ArgumentOutOfRangeException(nameof(blend)),
    };
}
