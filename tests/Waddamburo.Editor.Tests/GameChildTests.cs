namespace Waddamburo.Editor.Tests;

public sealed class GameChildTests
{
    [Fact]
    public void PreviewArgumentsPreservePathsAndMuteOnlyWhenRequested()
    {
        var args = GameChild.Arguments("Game data", "My Skin", 1234, true);
        Assert.Equal(["--game-data=Game data", "--skin-dev=My Skin", "--attach=1234", "--no-crash-screen", "--skin-muted"], args);
        Assert.DoesNotContain("--skin-muted", GameChild.Arguments("data", "skin", 1234, false));
    }
}
