using System.Runtime.CompilerServices;

namespace Waddamburo.Formats.Nut;

/// <summary>What a BC7 picture's blocks show, from their end points alone (nothing is decoded).</summary>
public static class Bc7Opacity
{
    public const byte Empty = 1, Opaque = 2;

    /// <summary>Two bits per block, as <see cref="NutexbLayer.Opacity"/>. A pass over the whole picture: for the thread that loads it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static byte[] Map(ReadOnlySpan<byte> blocks)
    {
        var map = new byte[NutexbFile.OpacityLength(blocks.Length)];
        for (var index = 0; index < blocks.Length / 16; index++)
            map[index / 4] |= (byte)(Of(blocks.Slice(index * 16, 16)) << index % 4 * 2);
        return map;
    }

    /// <summary>One block: anything not surely transparent or opaque is 0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static byte Of(ReadOnlySpan<byte> block)
    {
        ulong low = BitConverter.ToUInt64(block), high = BitConverter.ToUInt64(block[8..]);
        switch (System.Numerics.BitOperations.TrailingZeroCount(block[0]))
        {
            case 0 or 1 or 2 or 3: // no alpha
                return Opaque;
            case 4 when take(low, 5, 2) == 0: // (else alpha is swapped with a colour)
                return ends(take(low, 38, 6), take(low, 44, 6), 63);
            case 5 when take(low, 6, 2) == 0:
                return ends(take(low, 50, 8), take(low, 58, 6) | take(high, 0, 2) << 6, 255);
            case 6:
                return ends(take(low, 49, 7) << 1 | take(low, 63, 1), take(low, 56, 7) << 1 | take(high, 0, 1), 255);
            case 7:
                return (byte)(ends(take(high, 10, 5) << 1 | take(high, 30, 1), take(high, 15, 5) << 1 | take(high, 31, 1), 63)
                    & ends(take(high, 20, 5) << 1 | take(high, 32, 1), take(high, 25, 5) << 1 | take(high, 33, 1), 63));
            default:
                return 0;
        }

        static uint take(ulong bits, int at, int count) => (uint)(bits >> at) & ((1u << count) - 1);
        static byte ends(uint first, uint second, uint full) =>
            first == 0 && second == 0 ? Empty : first == full && second == full ? Opaque : (byte)0;
    }
}
