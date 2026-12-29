using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro.Screens;

public enum NijiiroScreenId
{
    Title,
    Entry,
    SongSelect,
    Enso,
    Result,
    DaniSelect,
    /// <summary>AI battle's story and tutorial, before its Song Select.</summary>
    AiIntro,
}

public enum NijiiroInputAction
{
    Left,
    Right,
    Confirm,
    Cancel,
}

public interface INijiiroScreen
{
    NijiiroScreenId Id { get; }

    LumenScenePlayer Scene { get; }

    NijiiroScreenId? PendingTransition { get; }

    void HandleInput(NijiiroInputAction action);

    /// <summary>An input from a side's drum (0: 1P, 1: 2P); screens without sides take it as 1P's.</summary>
    void HandleInput(NijiiroInputAction action, int side) => HandleInput(action);

    void Advance(LumenInputSnapshot input);
}
