using Waddamburo.App.Presentation;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;

namespace Waddamburo.App.Tests;

public sealed class TranslationPackTests
{
    [Theory]
    [InlineData(NutPixelFormat.Argb, 72)]
    [InlineData(NutPixelFormat.ArgbAlternate, 72)]
    [InlineData(NutPixelFormat.Bc1, 32)]
    [InlineData(NutPixelFormat.Bc3, 64)]
    public void OversizedArtworkUsesOriginalFormatDimensionsAndMipCount(NutPixelFormat format, int expectedLength)
    {
        // 5x3, 2x1, 1x1. Both BC formats need at least one complete block at every level.
        var texture = new NutTexture(0, 0, 0, (uint)expectedLength, 3, format, 5, 3, null, 0, 0, [], new byte[expectedLength]);
        byte[] pixels = new byte[20 * 12 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
            pixels[i + 3] = 255;
        }
        var payload = TranslationPack.EncodePayload(texture, new LumenTextureContent(0, 20, 12, [.. pixels]));
        Assert.Equal(expectedLength, payload.Length);
        int offset = 0;
        for (int level = 0; level < texture.MipCount; level++)
        {
            ushort w = (ushort)Math.Max(1, texture.Width >> level), h = (ushort)Math.Max(1, texture.Height >> level);
            var decoded = NutTextureDecoder.DecodeRgba8(texture with { Width = w, Height = h, Data = payload.AsMemory(offset) });
            for (int i = 0; i < decoded.Length; i += 4)
                Assert.Equal(new byte[] {255, 0, 0, 255}, decoded[i..(i+4)]);
            offset += format switch
            {
                NutPixelFormat.Bc1 => ((w+3)/4)*((h+3)/4)*8,
                NutPixelFormat.Bc3 => ((w+3)/4)*((h+3)/4)*16,
                _ => w*h*4
            };
        }
        Assert.Equal(payload.Length, offset);
    }
}
