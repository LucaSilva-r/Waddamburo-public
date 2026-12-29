using System.Buffers.Binary;
using Waddamburo.Formats.Nut;
using Waddamburo.Game;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class AstcTests
{
    [Fact]
    public void ANutexbKeepsItsShapeWithAstcInIt()
    {
        const int Side = 128;
        // Two pictures: BC7 mode 6 blocks, all alike, the first ones of each named by their picture.
        var file = new byte[Side * Side * 2 + 0x40 + NutexbFile.FooterLength];
        file[0] = 1;
        file[Side * Side] = 2;
        var meta = file.AsSpan(file.Length - 0x2C);
        foreach (var (at, value) in (ReadOnlySpan<(int, uint)>)[(0, Side), (4, Side), (8, 1), (12, NutexbFile.FormatBc7), (20, 1), (28, 2), (32, Side * Side * 2)])
            BinaryPrimitives.WriteUInt32LittleEndian(meta[at..], value);
        " XET"u8.CopyTo(file.AsSpan(file.Length - 8));

        var made = NutexbFile.WithAstc(file, static (blocks, width, height) =>
        {
            var (astc, opacity) = (blocks.ToArray(), new byte[NutexbFile.OpacityLength(blocks.Length)]);
            astc[1] = 99;
            opacity[^1] = blocks.Span[0];
            return (astc, opacity);
        });

        var read = NutexbFile.Parse(made!);
        Assert.Equal((Side, Side, NutexbFile.FormatAstc, 2), (read.Width, read.Height, read.Format, read.Layers.Length));
        foreach (var layer in read.Layers)
        {
            Assert.Equal([(byte)(layer.Index + 1), 99], layer.Data[..2].ToArray());
            Assert.Equal(layer.Index + 1, layer.Opacity.Span[^1]);
        }
        Assert.Null(NutexbFile.WithAstc(made, static (_, _, _) => throw new InvalidOperationException())); // once
    }

    [Fact]
    public void AnUploadedPictureKeepsNoneOfItsFile()
    {
        byte[] file = new byte[64];
        var left = new LumenTextureContent(0, 4, 4, [.. file]) { Bc7 = file, Blocks = file, Opacity = file.AsMemory(60) }.WithoutPixels();
        Assert.True(left.Rgba8.IsEmpty);
        var memories = typeof(LumenTextureContent).GetProperties().Where(static one => one.PropertyType == typeof(ReadOnlyMemory<byte>)).ToArray();
        Assert.True(memories.Length >= 3);
        Assert.All(memories, one => Assert.Equal(default, (ReadOnlyMemory<byte>)one.GetValue(left)!));
    }

    [Fact]
    public void TheOpacityMapHidesWhatTheBlocksWould()
    {
        const int Side = 256;
        // The left half opaque, the rest clear.
        var opacity = new byte[NutexbFile.OpacityLength(Side * Side)];
        for (var block = 0; block < Side / 4 * (Side / 4); block++)
            opacity[block / 4] |= (byte)((block % (Side / 4) < Side / 8 ? 2 : 1) << block % 4 * 2);
        var pixels = new byte[Side * Side * 4];
        for (var at = 0; at < Side * Side; at++)
            pixels[at * 4 + 3] = (byte)(at % Side < Side / 2 ? 255 : 0);
        var (map, drawn) = (TextureCells.FromOpacity(opacity, Side, Side)!, TextureCells.FromRgba8(pixels, Side, Side)!);
        Assert.Equal(drawn.Visible, map.Visible);
        Assert.Equal(drawn.Solid, map.Solid);
    }
}
