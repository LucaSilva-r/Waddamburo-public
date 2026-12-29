using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Frontends;

/// <summary>A game's own art outside its movies, shown in their native fills (<see cref="Presentation.NativeArt"/>).</summary>
internal interface IGameArt
{
    /// <summary>The texture of one of this art's keys; null: not its key, or not in the player's data.</summary>
    RenderTextureId? Resolve(LumenNativeSurfaceKey surface);

    /// <summary>The surface is pixel art: drawn without filtering.</summary>
    bool IsPixelArt(LumenNativeSurfaceKey surface);

    /// <summary>How many costumes the game has in a set (0 kigurumi, 1 head, 2 body).</summary>
    int CostumeCount(int type);

    /// <summary>A costume's picture, centred.</summary>
    LumenNativeSurfaceKey CostumePicture(int type, int id);

    /// <summary>The boot's music credit pages.</summary>
    int CopyrightPages { get; }

    /// <summary>Whether the player's data has a feature folder art ("release:index").</summary>
    bool HasFeatureBoard(string art);
}
