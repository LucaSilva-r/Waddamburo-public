using Waddamburo.App.Cli;

namespace Waddamburo.App.Tests;

public sealed class GameDataLayoutTests
{
    private const string Before = "/var/mobile/Containers/Data/Application/11111111-2222-3333-4444-555555555555";
    private const string Now = "/var/mobile/Containers/Data/Application/AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE";

    [Fact]
    public void AnIosUpdateKeepsTheLibraries()
    {
        var settings = $"language = en\nnijiiro_folder = {Before}/Documents/Nijiiro|/private{Before}/Documents/Nijiiro 2\nvolume = 1\n";
        Assert.Equal($"language = en\nnijiiro_folder = {Now}/Documents/Nijiiro|{Now}/Documents/Nijiiro 2\nvolume = 1\n",
            GameDataLayout.inContainer(settings, Now + "/Documents/Waddamburo"));
    }

    [Fact]
    public void ElsewhereTheSettingsStayAsTheyAre()
    {
        var settings = $"nijiiro_folder = {Before}/Documents/Nijiiro|/home/player/Nijiiro\n";
        Assert.Same(settings, GameDataLayout.inContainer(settings, "/home/player/USRDIR/waddamburo"));
    }
}
