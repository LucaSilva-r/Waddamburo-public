using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

public enum SongSelectSoundRequestKind
{
    Effect,
    SystemEffect,
    PlayerEffect,
    LoopVoice,
    /// <summary>The tone board's preview: (bank, tone); the bank is the movie's own SoundDef id (7-9 = C/L/R).</summary>
    TonePreview,
}

public readonly record struct SongSelectSoundRequest(
    SongSelectSoundRequestKind Kind,
    System.Collections.Immutable.ImmutableArray<LumenHostValue> Arguments);


public interface ISongSelectSoundController
{
    void RequestSound(SongSelectSoundRequest request);

    /// <param name="category">The folder's name, whose genre voice it plays.</param>
    /// <param name="featureArt">The folder's Green feature art ("release:index"), whose voice it then plays.</param>
    void SelectCategoryVoice(string category, string? featureArt = null);

    void StopVoice();
}
