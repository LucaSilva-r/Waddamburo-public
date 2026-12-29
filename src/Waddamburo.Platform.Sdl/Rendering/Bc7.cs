using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>BC7 texture blocks through the native waddamburo_texture library (bc7enc).</summary>
public static partial class Bc7
{
    private const uint AbiVersion = 0x00010001; // 1.1 added SVG drawing (SvgRaster)
    private const uint AstcAbiVersion = 0x00010002;

    private static readonly uint Version = probe();

    /// <summary>Whether the native library is present and speaks this ABI (a later 1.x still does).</summary>
    public static bool Available => Version >> 16 == AbiVersion >> 16 && Version >= AbiVersion;

    /// <summary>Whether it converts to ASTC (<see cref="ToAstc"/>).</summary>
    public static bool ConvertsToAstc => Available && Version >= AstcAbiVersion;

    /// <summary>BC7 blocks as ASTC 4x4 ones (the same size) and their opacity map: two bits per block, 1 all transparent, 2 all opaque.</summary>
    public static unsafe (byte[] Astc, byte[] Opacity) ToAstc(ReadOnlySpan<byte> blocks, int width, int height)
    {
        check(blocks.Length, width, height, 1);
        var (astc, opacity) = (new byte[blocks.Length], new byte[(blocks.Length / 16 + 3) / 4]);
        fixed (byte* source = blocks, target = astc, map = opacity)
            if (convert(source, (uint)width, (uint)height, target, map) != 0)
                throw new InvalidOperationException("The texture could not be converted to ASTC.");
        return (astc, opacity);
    }

    /// <summary>ASTC 4x4 blocks to RGBA8.</summary>
    public static unsafe byte[] DecodeAstc(ReadOnlySpan<byte> blocks, int width, int height)
    {
        check(blocks.Length, width, height, 1);
        var rgba = new byte[width * height * 4];
        fixed (byte* source = blocks, target = rgba)
            if (decodeAstc(source, (uint)width, (uint)height, target) != 0)
                throw new InvalidOperationException("The ASTC texture could not be decoded.");
        return rgba;
    }

    /// <summary>
    /// RGBA8 (sizes multiples of 4) to BC7 blocks, one byte per pixel. <paramref name="partitions"/>:
    /// 0 fastest, 16 (default) close to the best quality measured at a third of the speed.
    /// </summary>
    public static unsafe byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height, int partitions = 16)
    {
        check(rgba.Length, width, height, 4);
        var blocks = new byte[width * height];
        fixed (byte* source = rgba)
        fixed (byte* target = blocks)
            if (encode(source, (uint)width, (uint)height, (uint)partitions, target) != 0)
                throw new ArgumentException("BC7 encoding rejected the texture.");
        return blocks;
    }

    public static unsafe byte[] Decode(ReadOnlySpan<byte> blocks, int width, int height)
    {
        check(blocks.Length, width, height, 1);
        var rgba = new byte[width * height * 4];
        fixed (byte* source = blocks)
        fixed (byte* target = rgba)
            if (decode(source, (uint)width, (uint)height, target) != 0)
                throw new ArgumentException("BC7 decoding rejected the texture.");
        return rgba;
    }

    private static void check(int length, int width, int height, int bytesPerPixel)
    {
        if (width <= 0 || height <= 0 || width % 4 != 0 || height % 4 != 0 || length != width * height * bytesPerPixel)
            throw new ArgumentException($"BC7 needs sizes that are multiples of 4 and matching data ({width}x{height}).");
    }

    private static uint probe()
    {
        try
        {
            return version();
        }
        catch (DllNotFoundException)
        {
            return 0;
        }
        catch (EntryPointNotFoundException)
        {
            return 0;
        }
    }

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_get_abi_version")]
    private static partial uint version();

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_encode_bc7")]
    private static unsafe partial int encode(byte* rgba, uint width, uint height, uint partitions, byte* blocks);

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_decode_astc")]
    private static unsafe partial int decodeAstc(byte* blocks, uint width, uint height, byte* rgba);

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_bc7_to_astc")]
    private static unsafe partial int convert(byte* bc7, uint width, uint height, byte* astc, byte* opacity);

    [LibraryImport("waddamburo_texture", EntryPoint = "waddamburo_texture_decode_bc7")]
    private static unsafe partial int decode(byte* blocks, uint width, uint height, byte* rgba);
}
