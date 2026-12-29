using Waddamburo.Game;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Frontends;

/// <summary>Nijiiro's frontend's skin: Waddamburo's, with Nijiiro's enso movies driven in gameplay.</summary>
internal sealed class NijiiroSkin : ISkin
{
    private readonly WaddamburoSkin _ours = new();

    public IGameplaySkin Gameplay { get; } = new NijiiroGameplaySkin();

    public ITransitionSkin Transitions { get; } = new LoadingTransitions();

    // Nijiiro's loading movies (NijiiroScreens; driven by games/nijiiro/skin/loading): closed from "stop" on, where they wait.
    private sealed class LoadingTransitions : ITransitionSkin
    {
        public bool TitleShown(LumenPlayer movie) => movie.CurrentFrame >= movie.Labels.GetValueOrDefault("stop");

        // Stopped on "stop" (closed); ours never stops elsewhere before "end".
        public bool Covered(LumenPlayer movie) => !movie.IsPlaying;
    }

    public void Decoded(string archive, LumenMovieContent content, Action applyUpscales, Action<byte[]> made)
    {
        if (archive.EndsWith(".nulm", StringComparison.OrdinalIgnoreCase))
        {
            NijiiroGameplaySkin.Decoded(archive, content);
            NijiiroPixelArt.Mark(archive, content);
            applyUpscales();
        }
        else
            _ours.Decoded(archive, content, applyUpscales, made);
    }

    public bool IsPixelArt(string archive) => false;

    public IEnumerable<SceneDefinition> OwnScenes => [];

    public Func<LumenTextureContent, LumenTextureContent>? Upscaled { set { } }
}
