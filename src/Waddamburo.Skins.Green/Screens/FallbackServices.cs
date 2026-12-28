
namespace Waddamburo.Skins.Green;

public sealed class TraceSoundController : ISongSelectSoundController
{
    public static TraceSoundController Instance { get; } = new();

    public void SelectCategoryVoice(string category, string? featureArt = null) =>
        Console.WriteLine($"Category voice requested for \"{category}\".");

    public void StopVoice() => Console.WriteLine("Lumen.StopVoice()");
}
