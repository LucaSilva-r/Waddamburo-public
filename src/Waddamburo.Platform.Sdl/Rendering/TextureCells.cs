namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Which cells of a texture are fully transparent or fully opaque: big quads are drawn without the pixels that show
/// nothing (<see cref="QuadTrimmer"/>). At most 64 columns, so a row is one word.
/// </summary>
internal sealed class TextureCells
{
    private const byte Empty = 1, Opaque = 2;
    private const int BlocksPerCell = 8; // 32 pixels

    /// <summary>Smaller textures are not worth it.</summary>
    public const int MinimumSide = 128;

    public int Columns { get; }
    public int Rows { get; }
    /// <summary>A cell's size in UVs (the last column and row may reach past 1).</summary>
    public float CellU { get; }
    public float CellV { get; }
    /// <summary>A bit per column: something shows there.</summary>
    public ulong[] Visible { get; }
    /// <summary>A bit per column: nothing under it shows.</summary>
    public ulong[] Solid { get; }

    // blocks: Empty, Opaque or 0 (mixed) per 4x4 pixels.
    private TextureCells(byte[] blocks, int width, int height)
    {
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var side = Math.Max(BlocksPerCell, Math.Max((across + 63) / 64, (down + 63) / 64));
        (Columns, Rows) = ((across + side - 1) / side, (down + side - 1) / side);
        (CellU, CellV) = (side * 4f / width, side * 4f / height);
        (Visible, Solid) = (new ulong[Rows], new ulong[Rows]);
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
            {
                // With a block around it: linear filtering reads past the cell's edge.
                byte all = Empty | Opaque;
                for (var y = Math.Max(0, row * side - 1); y < Math.Min(down, (row + 1) * side + 1) && all != 0; y++)
                    for (var x = Math.Max(0, column * side - 1); x < Math.Min(across, (column + 1) * side + 1); x++)
                        all &= blocks[y * across + x];
                if ((all & Empty) == 0) Visible[row] |= 1ul << column;
                if ((all & Opaque) != 0) Solid[row] |= 1ul << column;
            }
    }

    /// <summary>Null when it would trim and hide nothing.</summary>
    private static TextureCells? create(byte[] blocks, int width, int height)
    {
        var cells = new TextureCells(blocks, width, height);
        var full = cells.Columns == 64 ? ulong.MaxValue : (1ul << cells.Columns) - 1;
        return cells.Visible.All(row => row == full) && cells.Solid.All(static row => row == 0) ? null : cells;
    }

    public static TextureCells? FromRgba8(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < MinimumSide || height < MinimumSide) return null;
        var blocks = new byte[(width + 3) / 4 * ((height + 3) / 4)];
        Array.Fill(blocks, (byte)(Empty | Opaque));
        var across = (width + 3) / 4;
        for (var y = 0; y < height; y++)
        {
            var row = pixels.Slice(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
                blocks[y / 4 * across + x / 4] &= row[x * 4 + 3] switch { 0 => Empty, 255 => Opaque, _ => 0 };
        }
        return create(blocks, width, height);
    }

    public static TextureCells? FromBlocks(TextureBlockFormat format, ReadOnlySpan<byte> data, int width, int height)
    {
        if (width < MinimumSide || height < MinimumSide) return null;
        var size = format == TextureBlockFormat.Bc1 ? 8 : 16;
        var blocks = new byte[width / 4 * (height / 4)];
        for (var index = 0; index < blocks.Length; index++)
        {
            var block = data.Slice(index * size, size);
            blocks[index] = format switch
            {
                TextureBlockFormat.Bc1 => bc1(block),
                TextureBlockFormat.Bc3 => bc3(block),
                _ => Bc7Alpha(block),
            };
        }
        return create(blocks, width, height);
    }

    /// <summary>From the opacity map ASTC art carries: two bits per block, 1 transparent, 2 opaque.</summary>
    public static TextureCells? FromOpacity(ReadOnlySpan<byte> opacity, int width, int height)
    {
        if (width < MinimumSide || height < MinimumSide) return null;
        var blocks = new byte[width / 4 * (height / 4)];
        for (var index = 0; index < blocks.Length; index++)
            blocks[index] = (byte)(opacity[index / 4] >> index % 4 * 2 & 3);
        return create(blocks, width, height);
    }

    private static byte bc1(ReadOnlySpan<byte> block)
    {
        if (BitConverter.ToUInt16(block) > BitConverter.ToUInt16(block[2..]))
            return Opaque;
        // Three colours and transparent (index 3).
        var indices = BitConverter.ToUInt32(block[4..]);
        var clear = indices & (indices >> 1) & 0x55555555;
        return clear == 0x55555555 ? Empty : clear == 0 ? Opaque : (byte)0;
    }

    private static byte bc3(ReadOnlySpan<byte> block)
    {
        var (first, second) = (block[0], block[1]);
        var indices = BitConverter.ToUInt64(block) >> 16;
        byte all = Empty | Opaque;
        for (var pixel = 0; pixel < 16 && all != 0; pixel++, indices >>= 3)
        {
            var index = (int)(indices & 7);
            // Between two equal ends is that end; 6 and 7 are 0 and 255 when the first is not the larger.
            var alpha = index == 0 ? first : index == 1 ? second
                : first <= second && index >= 6 ? (byte)(index == 6 ? 0 : 255) : first == second ? first : (byte)128;
            all &= alpha switch { 0 => Empty, 255 => Opaque, _ => 0 };
        }
        return all;
    }

    /// <summary>A BC7 block's alpha from its end points alone: anything not surely transparent or opaque is mixed.</summary>
    internal static byte Bc7Alpha(ReadOnlySpan<byte> block)
    {
        var bits = new UInt128(BitConverter.ToUInt64(block[8..]), BitConverter.ToUInt64(block));
        uint take(int at, int count) => (uint)(bits >> at) & ((1u << count) - 1);
        var mode = System.Numerics.BitOperations.TrailingZeroCount(block[0]);
        switch (mode)
        {
            case 0 or 1 or 2 or 3: // no alpha
                return Opaque;
            case 4 when take(5, 2) == 0: // (else alpha is swapped with a colour)
                return ends(take(38, 6), take(44, 6), 63);
            case 5 when take(6, 2) == 0:
                return ends(take(50, 8), take(58, 8), 255);
            case 6:
                return ends(take(49, 7) << 1 | take(63, 1), take(56, 7) << 1 | take(64, 1), 255);
            case 7:
                var (a, b) = (ends(take(74, 5) << 1 | take(94, 1), take(79, 5) << 1 | take(95, 1), 63),
                    ends(take(84, 5) << 1 | take(96, 1), take(89, 5) << 1 | take(97, 1), 63));
                return (byte)(a & b);
            default:
                return 0;
        }

        static byte ends(uint first, uint second, uint full) =>
            first == 0 && second == 0 ? Empty : first == full && second == full ? Opaque : (byte)0;
    }
}
