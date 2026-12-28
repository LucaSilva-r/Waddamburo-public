namespace Waddamburo.Skins.Green;

public interface ISongSelectSoundController
{
    /// <param name="category">The folder's name, whose genre voice it plays.</param>
    /// <param name="featureArt">The folder's Green feature art ("release:index"), whose voice it then plays.</param>
    void SelectCategoryVoice(string category, string? featureArt = null);

    void StopVoice();
}
