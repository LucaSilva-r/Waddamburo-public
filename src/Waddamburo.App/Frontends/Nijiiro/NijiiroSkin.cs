using Waddamburo.Formats.Package;
using Waddamburo.Game;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Frontends;

/// <summary>Nijiiro's frontend's skin: Waddamburo's, with Nijiiro's enso movies driven in gameplay.</summary>
internal sealed class NijiiroSkin : ISkin
{
    private readonly WaddamburoSkin _ours = new();

    public IGameplaySkin Gameplay { get; } = new NijiiroGameplaySkin();

    public ITransitionSkin Transitions { get; } = new LoadingTransitions();

    // Nijiiro's loading movies (NijiiroScreens): "in" plays to "stop" (covered), "out" to "end". loading_song carries the
    // song's title (song.title / song.subtitle as published on it); the black ones have no text fields, and their
    // text calls miss harmlessly.
    private sealed class LoadingTransitions : ITransitionSkin
    {
        private static readonly int TipStyle = LumenTextSurface.SettingsId(
            """{"fit":"squeeze","layers":[{"grow":4,"color":"#000000"},{"color":"#ffffff"}]}""");

        public void Cover(LumenPlayer movie, bool title, int side)
        {
            movie.GotoLabel("in", play: true);
            if (movie.Provided("dan.rank") is { Kind: LumenHostValueKind.Number } rank)
            {
                var level = (int)rank.AsNumber();
                movie.TryGotoLabel("dani_rank", level switch
                {
                    >= 6 and <= 10 => $"{11 - level}kyuu",
                    >= 11 and <= 24 => $"{level - 10}dan",
                    _ => "gaiden",
                }, play: false);
                movie.SetInstanceHidden("save_caution", true);
                return;
            }
            string text(string name) => movie.Provided(name) is { Kind: LumenHostValueKind.Text } value ? value.AsString() : "";
            movie.SetInstanceText("song_title_text", title ? text("song.title") : "");
            movie.SetInstanceText("song_sub_title_text", title ? text("song.subtitle") : "");
            movie.SetInstanceText("song_ruby_text", "");
            movie.SetInstanceHidden("description", true);
            movie.SetInstanceHidden("washhands", true);
            movie.SetInstanceHidden("tips_title_mc", true);
            if (movie.SetInstanceHidden("tips_mc", false))
            {
                var tips = NijiiroIndicators.Words?.Where(static pair => pair.Key.AsSpan() is ['t', 'i', 'p', 's', .. var number]
                    && !number.IsEmpty && !number.ContainsAnyExceptInRange('0', '9') && !string.IsNullOrWhiteSpace(pair.Value))
                    .Select(static pair => pair.Value).ToArray();
                var tip = tips is { Length: > 0 } ? tips[Random.Shared.Next(tips.Length)] : "";
                movie.SetClipLabel("tips_mc", "tips_text", tip, TipStyle);
            }
            movie.SetInstanceHidden("enso_skip_on", true);
        }

        // Played on to "out", not a seek of the whole movie: that builds its clips anew, and what Cover set on them is gone
        // (another dan's crest, the notices it hid).
        public void Reveal(LumenPlayer movie, bool title) => movie.TryGotoLabel("", "out", play: true);

        public bool TitleShown(LumenPlayer movie) => movie.CurrentFrame >= movie.Labels.GetValueOrDefault("stop");

        // Stopped on "stop" (closed); ours never stops elsewhere before "end".
        public bool Covered(LumenPlayer movie) => !movie.IsPlaying;
    }

    /// <summary>Our translator for one of the game's movies (skins/nijiiro/&lt;movie&gt;/translate.as): null when there is none.</summary>
    public Func<string, string?>? Translator { get; init; }

    public void Decoded(string archive, LumenMovieContent content, Action applyUpscales, Action<byte[]> made)
    {
        if (archive.EndsWith(".nulm", StringComparison.OrdinalIgnoreCase))
        {
            NijiiroGameplaySkin.Decoded(archive, content);
            if (Translator is not null && NijiiroGameplaySkin.TranslatorOf(archive) is { } movie && Translator(movie) is { } script)
                foreach (var (part, file) in new[] { (movie, script), ("shared", Translator("shared")!) }) // the last put in front runs first
                    content.Replace(MovieRescript.Translate(content.Definition, File.ReadAllText(file), $"{part}/translate.as"), content.Textures);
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
