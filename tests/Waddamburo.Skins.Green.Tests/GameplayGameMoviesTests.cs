using Waddamburo.Game.Tests;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Gameplay;

namespace Waddamburo.Skins.Green.Tests;

/// <summary>The long notes' own calls, which stay in C# (the rest of the lane is told by its translators: LaneTranslatorTests).</summary>
public sealed class GameplayGameMoviesTests
{
    private readonly GameplayGameMovies _movies = new(TestMovies.RecordingMovie([]).Player, TestMovies.RecordingMovie([]).Player,
        TestMovies.RecordingMovie([]).Player);

    [Fact]
    public void TheGameRollsAreSizedSteppedAndStruckByTheirCallbacks()
    {
        var calls = new List<(string, double)>();
        var roll = TestMovies.RecordingMovie(calls).Player;
        _movies.Shown(roll);
        _movies.Sized(roll, 120);
        _movies.Stepped(roll);
        _movies.Struck(roll);
        Assert.Equal([("SetWidth", 120d), ("OnUpdate", double.NaN), ("HitAction", double.NaN)], calls);
    }
}
