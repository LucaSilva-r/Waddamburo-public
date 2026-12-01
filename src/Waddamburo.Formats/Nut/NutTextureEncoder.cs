using System.Buffers.Binary;

namespace Waddamburo.Formats.Nut;

/// <summary>Encode one mip in the original NTP3 pixel format, without headers or alignment padding.</summary>
public static class NutTextureEncoder
{
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height, NutPixelFormat format)
    {
        if (width < 1 || height < 1 || rgba.Length != checked(width * height * 4))
            throw new ArgumentException("RGBA surface dimensions disagree.");
        if (format is NutPixelFormat.Argb or NutPixelFormat.ArgbAlternate)
        {
            var argb = new byte[rgba.Length];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                argb[i] = rgba[i + 3];
                rgba.Slice(i, 3).CopyTo(argb.AsSpan(i + 1));
            }
            return argb;
        }
        bool bc3 = format == NutPixelFormat.Bc3, bc2 = format == NutPixelFormat.Bc2;
        if (!bc3 && !bc2 && format != NutPixelFormat.Bc1) throw new ArgumentOutOfRangeException(nameof(format));
        int stride = bc3 || bc2 ? 16 : 8;
        var data = new byte[checked(((width + 3) / 4) * ((height + 3) / 4) * stride)];
        Span<int> colors = stackalloc int[16];
        Span<byte> alpha = stackalloc byte[16];
        int offset = 0;
        for (int y = 0; y < height; y += 4)
        for (int x = 0; x < width; x += 4)
        {
            for (int p = 0; p < 16; p++)
            {
                int i = 4 * (Math.Min(y + p / 4, height - 1) * width + Math.Min(x + p % 4, width - 1));
                colors[p] = rgba[i] << 16 | rgba[i + 1] << 8 | rgba[i + 2];
                alpha[p] = rgba[i + 3];
            }
            if (bc3) writeAlpha(alpha, data.AsSpan(offset, 8));
            if (bc2)
                for (int p = 0; p < 16; p++) // 4-bit alpha, rounded
                    data[offset + p / 2] |= (byte)((alpha[p] * 15 + 127) / 255 << (4 * (p & 1)));
            writeColor(colors, alpha, format == NutPixelFormat.Bc1 && alpha.ContainsAnyInRange((byte)0, (byte)127), data.AsSpan(offset + stride - 8, 8));
            offset += stride;
        }
        return data;
    }

    private static void writeAlpha(ReadOnlySpan<byte> values, Span<byte> block)
    {
        byte lo = 255, hi = 0;
        foreach (byte a in values) { lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
        Span<byte> palette = stackalloc byte[8];
        block[0] = palette[0] = hi;
        block[1] = palette[1] = lo;
        for (int i = 1; i <= 6; i++) palette[i + 1] = (byte)(((7 - i) * hi + i * lo) / 7);
        ulong indices = 0;
        for (int p = 0; p < 16; p++)
        {
            int best = 0;
            for (int i = 1; i < 8; i++)
                if (Math.Abs(values[p] - palette[i]) < Math.Abs(values[p] - palette[best])) best = i;
            indices |= (ulong)best << (3 * p);
        }
        for (int i = 0; i < 6; i++) block[2 + i] = (byte)(indices >> (8 * i));
    }

    private static int distance(int a, int b)
    {
        int r = (a >> 16) - (b >> 16), g = ((a >> 8) & 255) - ((b >> 8) & 255), blue = (a & 255) - (b & 255);
        return r*r + g*g + blue*blue;
    }

    private static ushort rgb565(int c) => (ushort)(((c >> 8) & 0xf800) | ((c >> 5) & 0x7e0) | ((c >> 3) & 31));

    private static int expand(int c)
    {
        int r = c >> 11, g = (c >> 5) & 63, b = c & 31;
        return ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
    }

    private static int mix(int a, int b, int weight, int divisor)
    {
        int rgb = 0;
        for (int shift = 0; shift <= 16; shift += 8)
            rgb |= ((((a >> shift) & 255) * weight + ((b >> shift) & 255) * (divisor - weight)) / divisor) << shift;
        return rgb;
    }

    private static void writeColor(ReadOnlySpan<int> colors, ReadOnlySpan<byte> alpha, bool transparent, Span<byte> block)
    {
        ushort a = 0, b = 0;
        int widest = -1;
        for (int i = 0; i < 16; i++)
        for (int j = i; j < 16; j++)
        {
            if (alpha[i] < (transparent ? 128 : 1) || alpha[j] < (transparent ? 128 : 1)) continue;
            int d = distance(colors[i], colors[j]);
            if (d <= widest) continue;
            widest = d;
            a = rgb565(colors[i]); b = rgb565(colors[j]);
        }
        if (transparent ? a > b : a < b) (a, b) = (b, a);
        BinaryPrimitives.WriteUInt16LittleEndian(block, a);
        BinaryPrimitives.WriteUInt16LittleEndian(block[2..], b);
        int n = transparent || a == b ? 3 : 4;
        Span<int> palette = stackalloc int[4];
        palette[0] = expand(a); palette[1] = expand(b);
        palette[2] = mix(palette[0], palette[1], n - 2, n - 1);
        palette[3] = mix(palette[0], palette[1], 1, 3);
        uint indices = 0;
        for (int p = 0; p < 16; p++)
        {
            int best = 0;
            for (int i = 1; i < n; i++)
                if (distance(colors[p], palette[i]) < distance(colors[p], palette[best])) best = i;
            if (transparent && alpha[p] < 128) best = 3;
            indices |= (uint)best << (2 * p);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(block[4..], indices);
    }
}
