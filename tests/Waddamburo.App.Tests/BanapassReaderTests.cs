using Waddamburo.App.Online;
using Xunit;

namespace Waddamburo.App.Tests;

public sealed class BanapassReaderTests
{
    // Vectors from research/banapassport/aic.py (the decoder proven on a real card); the first is a synthetic card.
    [Theory]
    [InlineData("f6eac705b10a581803211d42fd081e14", "01234567890123456789")]
    [InlineData("000102030405060708090a0b0c0d0e0f", "d652935a7bc550f8c8ed")]
    [InlineData("ffeeddccbbaa99887766554433221100", "9ed34b586893d4cfc204")]
    public void Unscrambles_S_PAD0(string block, string expected) =>
        Assert.Equal(expected, BanapassReader.Unscramble(Convert.FromHexString(block)));

    [Fact]
    public void Only_digits_are_an_access_code()
    {
        Assert.Equal("01234567890123456789", BanapassReader.DecodeAccessCode(Convert.FromHexString("f6eac705b10a581803211d42fd081e14")));
        Assert.Null(BanapassReader.DecodeAccessCode(Convert.FromHexString("000102030405060708090a0b0c0d0e0f")));
    }

    [Fact]
    public void FelicaAccessCodeIsIdmInDecimal()
    {
        Assert.Equal("00080000000000000001", BanapassReader.FelicaAccessCode(Convert.FromHexString("0000000000000001")));
        Assert.Equal("00086744073709551615", BanapassReader.FelicaAccessCode(Convert.FromHexString("ffffffffffffffff")));
    }
}
