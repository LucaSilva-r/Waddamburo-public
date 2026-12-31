using Waddamburo.Game.Gameplay;

namespace Waddamburo.Game.Tests;

public sealed class PlayChoicesTests
{
    [Fact]
    public void EachAccountsOptionsAreReadBackPerFrontend()
    {
        var path = Path.Combine(Path.GetTempPath(), $"options-{Guid.NewGuid():N}.txt");
        try
        {
            var choices = new PlayChoices(path);
            Assert.Null(choices.Of(7, "nijiiro"));
            choices.Keep(7, "nijiiro", default, 0); // nothing chosen: nothing to keep
            Assert.False(File.Exists(path));
            var chosen = new TaikoPlayOptions(false, 11, true, false, TaikoRandom.Detarame) { NotePosition = -3, SongSkip = true, VoiceOff = true };
            choices.Keep(7, "nijiiro", chosen, 4);
            choices.Keep(7, "green", new(true, 1, false, true, TaikoRandom.Kimagure), 0);
            choices.Keep(8, "nijiiro", chosen, 1);
            choices.Keep(8, "nijiiro", default, 0); // all turned off again
            File.AppendAllLines(path, ["broken", "9\tnijiiro\t0\t9\t0\t0\t0", "9\tnijiiro\t0\t0\tx\t0\t0"]);

            var read = new PlayChoices(path);
            Assert.Equal((chosen, 4), read.Of(7, "nijiiro"));
            Assert.Equal((new TaikoPlayOptions(true, 1, false, true, TaikoRandom.Kimagure), 0), read.Of(7, "green"));
            Assert.Equal((default(TaikoPlayOptions), 0), read.Of(8, "nijiiro"));
            Assert.Null(read.Of(9, "nijiiro"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
