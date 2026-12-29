using Waddamburo.App.Frontends;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The art and text the movies show in their native fills: names, text fields and course labels the engine draws, and
/// <paramref name="game"/>'s own art (null: no game's). The frame asks <see cref="Resolve"/> for a fill's texture.
/// </summary>
internal sealed class NativeArt(SdlApplication application, string fontPath, IGameArt? game, bool asynchronous) : IDisposable
{
    private readonly TextFieldTextures _textFields = new(application, fontPath, asynchronous);
    private readonly NameTextTextures _nameTexts = new(application, fontPath);
    private readonly CourseLabelTextures _courseLabels = new(application, fontPath);

    /// <summary>The game's own art (null: none).</summary>
    public IGameArt? Game => game;

    // The game's art by key: each part parses its keys (strings) and the frame asks every frame. Text is drawn at the
    // window's scale, so it asks each time.
    // ponytail: never evicted; the parts keep their textures for good anyway.
    private readonly Dictionary<LumenNativeSurfaceKey, RenderTextureId> _art = [];

    /// <summary>A movie's text field (a <see cref="LumenTextSurface"/> key); null: not drawn yet, or it can't be.</summary>
    public RenderTextureId? ResolveText(LumenNativeSurfaceKey surface) => _textFields.Resolve(surface);

    public RenderTextureId? Resolve(LumenNativeSurfaceKey surface)
    {
        if (_art.TryGetValue(surface, out var known))
            return known;
        if (game?.Resolve(surface) is { } art)
            return _art[surface] = art;
        return _nameTexts.Resolve(surface) ?? _courseLabels.Resolve(surface);
    }

    public void Dispose()
    {
        _textFields.Dispose();
        _nameTexts.Dispose();
        _courseLabels.Dispose();
    }
}
