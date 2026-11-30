using Waddamburo.Formats.Nut;

namespace Waddamburo.Formats.Tests;

public sealed class NutTextureEncoderTests
{
    [Theory]
    [InlineData(NutPixelFormat.Bc1, 16)]
    [InlineData(NutPixelFormat.Bc3, 32)]
    [InlineData(NutPixelFormat.Argb, 60)]
    [InlineData(NutPixelFormat.ArgbAlternate, 60)]
    public void KeepsPartialEdgeBlocksAndAlpha(NutPixelFormat format, int length)
    {
        byte[] rgba = new byte[5 * 3 * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 255;
            rgba[i+3] = i % 8 == 0 ? (byte)255 : (byte)0;
        }
        var bytes = NutTextureEncoder.Encode(rgba, 5, 3, format);
        Assert.Equal(length, bytes.Length);
        if (format is NutPixelFormat.Argb or NutPixelFormat.ArgbAlternate)
        {
            Assert.Equal(new byte[] {255,255,0,0,0,255,0,0}, bytes[..8]);
            return;
        }
        var pixels = format == NutPixelFormat.Bc3 ? BlockCompressionDecoder.DecodeBc3(bytes, 5, 3)
            : BlockCompressionDecoder.DecodeBc1(bytes, 5, 3);
        for (int i = 0; i < rgba.Length; i += 4)
        {
            Assert.Equal(rgba[i+3], pixels[i+3]);
            if (rgba[i+3] != 0) Assert.Equal(rgba[i..(i+4)], pixels[i..(i+4)]);
        }
    }
}
