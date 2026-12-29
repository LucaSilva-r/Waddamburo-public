using Waddamburo.App.Flow;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Tests;

public sealed partial class SkinScenesShippedTests
{
    // The app's state (AppState), told to a movie by change.
    [Fact]
    public void AMovieHearsWhatChangedSinceItWasLastTold()
    {
        var state = new AppState();
        var movie = assemble(Path.Combine(Movies(), "enso_system", "common", "lane_obi"));
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb), validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        LumenPlayer first = new(read.Value, 1280, 720), late = new(read.Value, 1280, 720);
        void tick(int credits, params LumenPlayer[] movies)
        {
            state.Begin();
            state.Set("credits.count", LumenHostValue.FromNumber(credits));
            state.Set("timer.left", LumenHostValue.FromNumber(9), always: true);
            foreach (var player in movies)
            {
                state.Tell(player, 0, state.Count);
                state.Told(player);
            }
        }
        tick(1, first);
        Assert.Equal(LumenHostValue.FromNumber(1), first.Provided("credits.count"));

        // Unchanged: another's word stands, except where the app always has the last one.
        first.Publish("credits.count", LumenHostValue.FromNumber(7));
        first.Publish("timer.left", LumenHostValue.FromNumber(7));
        tick(1, first, late);
        Assert.Equal(LumenHostValue.FromNumber(7), first.Provided("credits.count"));
        Assert.Equal(LumenHostValue.FromNumber(9), first.Provided("timer.left"));
        Assert.Equal(LumenHostValue.FromNumber(1), late.Provided("credits.count"));

        // A movie away for the tick of a change hears it when it is back.
        tick(2, first);
        tick(2, first, late);
        Assert.Equal(LumenHostValue.FromNumber(2), late.Provided("credits.count"));
    }
}
