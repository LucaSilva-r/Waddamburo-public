using System.Buffers.Binary;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Stock.Tests;

public sealed class FumenChartReaderTests
{
    // 256 is a plausible count (65536) read the wrong way round too: Nijiiro's uchubk did not load.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChartOf256MeasuresIsReadInItsOwnByteOrder(bool bigEndian)
    {
        const int measures = 256, header = 520, size = 64; // a measure without notes
        var data = new byte[header + measures * size];
        void put(int at, int value)
        {
            if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(at), value);
            else BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        }
        put(0x200, measures);
        for (var index = 0; index < measures; index++)
        {
            var at = header + index * size;
            put(at, BitConverter.SingleToInt32Bits(120));
            put(at + 4, BitConverter.SingleToInt32Bits(index * 2000f));
            data[at + 9] = 1; // its bar line shows
            for (var threshold = 0; threshold < 6; threshold++)
                put(at + 12 + 4 * threshold, -1);
        }
        var key = new ChartKey(new SongKey(SongSourceKind.Nijiiro, "test"), "oni");
        Assert.Equal(measures, FumenChartReader.Read(data, key, 1000, 1000).BarLines.Length);
    }
}
