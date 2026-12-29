using System.Text;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Tests;

public sealed class NijiiroPreloadTests
{
    [Fact]
    public void AScriptsMoviesAreItsLongestNamesThatExist()
    {
        // LuaJIT keeps strings end to end: the length byte of the next one can look like a letter of this one.
        byte[] script = Encoding.Latin1.GetBytes("\x01lumen/a/titleElumen/a/title_bg\x05lumen/a/gone\0lumen/a/title");
        Assert.Equal(["a/title", "a/title_bg", "a/title"], NijiiroMovieSource.NamesIn(script, name => name is "a/title" or "a/title_bg"));
    }
}
