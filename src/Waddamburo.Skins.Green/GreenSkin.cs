using Waddamburo.Formats.Package;
using Waddamburo.Game;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Screens;
using Waddamburo.Skins.Green.Art;
using Waddamburo.Skins.Green.Gameplay;
using Waddamburo.Skins.Green.Patching;

namespace Waddamburo.Skins.Green;

/// <summary>Taiko no Tatsujin Green's movies, art and Don-chan, from the user's install.</summary>
public sealed class GreenSkin : ISkin
{
    private readonly GreenGameplaySkin _gameplay = new();

    public IGameplaySkin Gameplay => _gameplay;

    /// <summary>Don-chan, Green's own: its gameplay lanes stand him on don3d (null: no Don data, no character).</summary>
    public Waddamburo.Skins.Green.Don.IDonPresentationController? Don { get => _gameplay.Don; set => _gameplay.Don = value; }

    public ITransitionSkin Transitions { get; } = new GreenTransitions();

    private sealed class GreenTransitions : ITransitionSkin
    {
        public bool Cover(LumenPlayer movie, bool title, int side) => GameIntermissions.Cover(movie, title, side);

        public void Reveal(LumenPlayer movie, bool title) => GameIntermissions.Reveal(movie, title);

        // The game's fade takes 1 s (traced): twice as fast here, on purpose (the user's choice, not the original's).
        public int Speed(SceneDefinition intermission) => ReferenceEquals(intermission, GreenScenes.Fade) ? 2 : 1;

        public void ShowTitle(LumenPlayer movie, Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey title) => GameIntermissions.ShowTitle(movie, title);

        public bool TitleShown(LumenPlayer movie) => GameIntermissions.TitleShown(movie);
    }

    /// <summary>A translation's replacements: the movies' textures and the nutdata ones the host draws (<see cref="NutData"/>).</summary>
    public GreenTextureOverrides? TextureOverrides
    {
        get;
        set
        {
            field = value;
            NutData.Overridden = value is null ? null
                : texture => Directory.Exists(value.DirectoryPath) ? value.Resolve(texture) : texture;
        }
    }

    /// <summary>Optional original archive beside an entry movie modified by an older menu patch.</summary>
    public string? EntryBackup { get; set; }

    /// <summary>Home entry on the installed timelines. Null keeps the installed script.</summary>
    public string? EntryScript { get; set; }

    public void Decoded(string archive, LumenMovieContent content, Action applyUpscales, Action<byte[]> made)
    {
        if (archive == "entry/packeddata.ddp" && EntryBackup is { } backup)
            EntryOnlinePatch.RestoreOriginal(content, backup);
        if (TextureOverrides is { } overrides && Directory.Exists(overrides.DirectoryPath))
            content.ReplaceTextures((texture, _) => overrides.Resolve(texture));
        // Pixel art: whole pixels, never the upscaler's guesses (cached ones included).
        if (PixelArt.IsArchive(archive))
        {
            PixelArt.Enlarge(content, made);
            return;
        }
        if (KadonNotePatch.AppliesTo(content))
        {
            // After the upscales: the purple copies are made from what the GPU would show (upscaled when on).
            applyUpscales();
            foreach (var pixels in KadonNotePatch.Apply(content))
                made(pixels);
            return;
        }
        // None of the movie's code at all: our script on its timelines (the genre art patch below still applies; the
        // patches that hook the movie's own code don't).
        var rewritten = GreenSongSelectRewrite.Apply(content);
        // Right-ka presses on a song with Oni and Ura switch to Ura (see SongSelectHostBinding's course restrictions).
        if (!rewritten)
            Patching.SongSelectCoursePatch.Apply(content);
        // The mode select's Online board.
        if (EntryScript is { } path && content.Name == "entry/entry.lm")
        {
            EntryOnlinePatch.Apply(content, artOnly: true);
            content.Replace(MovieRescript.Apply(content.Definition, File.ReadAllText(path), Path.GetFileName(path)), content.Textures);
        }
        else
            EntryOnlinePatch.Apply(content);
        // The layout check comes first: upscales change the texture sizes it matches by.
        var patching = SongSelectGenrePatch.AppliesTo(content);
        PixelArt.EnlargeSingle(content, made); // before the upscales, which then leave them be
        applyUpscales();
        if (!patching)
            return;
        // The genre patch decodes only the textures it recolours (song_select decoded whole was 343 MiB, 337 ms).
        var own = content.Textures.Length;
        SongSelectGenrePatch.Apply(content);
        Patching.SongSelectSpinePatch.Apply(content, includeScript: !rewritten);
        if (!rewritten)
            Patching.SongSelectRankingPatch.Apply(content);
        for (var index = own; index < content.Textures.Length; index++)
            if (System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(content.Textures[index].Rgba8) is { } pixels)
                made(pixels);
    }

    public bool IsPixelArt(string archive) => PixelArt.IsArchive(archive);

    public IEnumerable<SceneDefinition> OwnScenes =>
    [
        SystemIndicators.Definition(new SceneId("system-indicators")),
    ];

    public Func<LumenTextureContent, LumenTextureContent>? Upscaled { set => NutData.Cached = value; }
}
