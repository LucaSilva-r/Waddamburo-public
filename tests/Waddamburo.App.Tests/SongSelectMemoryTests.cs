using Waddamburo.App.Flow.SongSelect;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;

namespace Waddamburo.App.Tests;

public sealed class SongSelectMemoryTests
{
    [Fact]
    public void ASearchLastsThroughItsSongsAndNoFurther()
    {
        var memory = new SongSelectMemory(null!, static () => new ArcadeSettings());
        var search = new SongSearchResults("tokyo", []);
        memory.Search = search;
        foreach (var scene in new[] { FlowScenes.SongSelect, FlowScenes.Gameplay, FlowScenes.Result, FlowScenes.SongSelect })
        {
            memory.Entered(scene);
            Assert.Same(search, memory.Search);
        }
        foreach (var scene in new[] { FlowScenes.Entry, FlowScenes.GameOver, FlowScenes.Online })
        {
            memory.Search = search;
            memory.Entered(scene);
            Assert.Null(memory.Search);
        }
    }
}
