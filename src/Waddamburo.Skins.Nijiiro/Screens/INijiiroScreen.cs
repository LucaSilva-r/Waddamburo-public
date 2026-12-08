using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro.Screens;

public enum NijiiroScreenId
{
    Title,
    Entry,
    SongSelect,
    Enso,
    Result,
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

    void Advance(LumenInputSnapshot input);
}
