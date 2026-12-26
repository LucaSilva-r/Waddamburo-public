using Waddamburo.Game.SongSelect;

namespace Waddamburo.Game.Tests;

public sealed class DifficultyChoicesTests
{
    [Fact]
    public void EachAccountsChoiceIsReadBack()
    {
        var path = Path.Combine(Path.GetTempPath(), $"difficulty-{Guid.NewGuid():N}.txt");
        try
        {
            var choices = new DifficultyChoices(path);
            Assert.Null(choices.Of(7));
            choices.Keep(7, 38, 2);
            choices.Keep(0, 4);
            choices.Keep(7, 25); // Green's: no order of its own
            File.AppendAllLines(path, ["broken", "9\t50\t0", "9\t1\t4"]);

            var read = new DifficultyChoices(path);
            Assert.Equal((25, 2), read.Of(7));
            Assert.Equal((4, 0), read.Of(0));
            Assert.Null(read.Of(9));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
