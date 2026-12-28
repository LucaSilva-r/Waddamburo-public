using Waddamburo.Formats.Package;
using Waddamburo.Game;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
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
    public Waddamburo.Game.Don.IDonPresentationController? Don { get => _gameplay.Don; set => _gameplay.Don = value; }

    public ITransitionSkin Transitions { get; } = new GreenTransitions();

    private sealed class GreenTransitions : ITransitionSkin
    {
        // The game's fade takes 1 s (traced): twice as fast here, on purpose (the user's choice, not the original's).
        public int Speed(SceneDefinition intermission) => ReferenceEquals(intermission, GreenScenes.Fade) ? 2 : 1;

        // Drawn by the engine; ours read song.title.
        public void ShowTitle(LumenPlayer movie, Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey title)
        {
            if (!movie.UsesProvider || movie.Translated) movie.SetNativeFill(ITransitionSkin.TitleClip, title);
        }
    }

    /// <summary>A translation's replacements: the movies' textures and the nutdata ones the host draws (<see cref="NutData"/>).</summary>
    public TextureOverrides? TextureOverrides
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

    /// <summary>Our entry script for the installed timelines (Green only; null on other frontends).</summary>
    public string? EntryScript { get; set; }

    /// <summary>Our translator for a screen of the game's (skins/green/&lt;screen&gt;/translate.as): null when there is none.</summary>
    public Func<string, string?>? Translator { get; set; }

    // The game's movies told and answered by a translator of ours, their own code whole: movie -> its folder.
    private static readonly Dictionary<string, string> Translated = new(StringComparer.Ordinal)
    {
        ["network_icon/network_icon.lm"] = "network_icon",
        ["msg_banapass/msg_banapass.lm"] = "msg_banapass",
        ["msg_coins/msg_coins.lm"] = "msg_coins",
        ["indicator/indicator.lm"] = "indicator",
        ["player_name/player_name.lm"] = "player_name",
        ["time_counter/time_counter.lm"] = "time_counter",
        ["over_msg/over_msg.lm"] = "over_msg",
        ["ai_rank_panel/ai_rank_panel.lm"] = "ai_rank_panel",
        ["ai_rankup_todo/ai_rankup_todo.lm"] = "ai_rankup_todo",
        ["tension/tension.lm"] = "tension",
        ["kidou/kidou.lm"] = "boot",
        ["logo_namco/logo_namco.lm"] = "attract",
        ["title/title.lm"] = "attract",
        ["keikoku/keikoku.lm"] = "attract",
        ["tutorial/tutorial.lm"] = "tutorial",
        ["waiwai_tutorial/waiwai_tutorial.lm"] = "waiwai_tutorial",
        ["result/result.lm"] = "result",
        ["result_normal/result_normal.lm"] = "result",
        ["result_section/result_section.lm"] = "result_section",
        ["result_bg/result_bg.lm"] = "result_bg",
        ["remind/remind.lm"] = "remind",
        ["rankup/rankup.lm"] = "rankup",
        ["reward/reward.lm"] = "reward",
        ["dani_result/dani_result.lm"] = "dani_result",
        ["waiwai_result/waiwai_result.lm"] = "waiwai_result",
        ["retry_game/retry_game.lm"] = "retry_game",
        ["dani_select/dani_select.lm"] = "dani_select",
        ["reward_shop/reward_shop.lm"] = "reward_shop",
        ["shop_gameover/shop_gameover.lm"] = "gameover",
        ["dani_gameover/dani_gameover.lm"] = "gameover",
        ["scene_change_rainbow/scene_change_rainbow.lm"] = "intermission",
        ["scene_change_fade/scene_change_fade.lm"] = "intermission",
        ["scene_change_dani1/scene_change_dani1.lm"] = "intermission",
        ["scene_change_dani2/scene_change_dani2.lm"] = "intermission",
        ["shutter/shutter.lm"] = "intermission",
        ["dani_shutter/dani_shutter.lm"] = "intermission",
    };

    // The gameplay lanes' the same way, by role: every character's, side's and mode's variant of a movie is told alike.
    private static readonly Dictionary<string, string> TranslatedLane = new(StringComparer.Ordinal)
    {
        ["lane_obi"] = "enso/board",
        ["gage_don_1p_easy"] = "enso/gauge",
        ["gage_don_1p_normal"] = "enso/gauge",
        ["gage_don_1p_hard"] = "enso/gauge",
        ["gage_don_1p_dani"] = "enso/gauge",
        ["gage_fire_1p"] = "enso/gauge_fire",
        ["score_add_don_1p"] = "enso/score_add",
        ["combo_bonus_don_1p"] = "enso/combo_bonus",
        ["sinuchi_combo_bonus_don_1p"] = "enso/combo_bonus",
        ["action_gogotime"] = "enso/gogo_splash",
        ["action_result"] = "enso/end_banner",
        ["lane_hit"] = "enso/hit_target",
        ["lane_hit_effect"] = "enso/judgement",
        ["fukidashi_level_1p"] = "enso/route_bubble",
        ["renda_num"] = "enso/roll_count",
        ["action_fusen_1p"] = "enso/balloon",
        ["action_kusudama"] = "enso/kusudama",
        ["dani_enso"] = "enso/dan_panel",
        ["between"] = "enso/dan_card",
        ["song_info"] = "enso/song_info",
        ["ai_enso_bg"] = "enso/ai_backdrop",
        ["ai_hit_effect"] = "enso/ai_fight",
        ["time"] = "enso/ai_timer",
        ["score_board"] = "enso/ai_score_board",
        ["section_win_icon"] = "enso/ai_win_icons",
        ["battle_result"] = "enso/ai_result",
        ["chibi"] = "enso/runners",
        ["donbg"] = "enso/don_backdrop",
        ["dance"] = "enso/dancers",
        ["bg_fever"] = "enso/fever_backdrop",
        ["fever"] = "enso/fever",
        ["renda"] = "enso/roll_dancers",
        ["renda_w_00"] = "enso/roll_dancers",
        ["gage_w_normal"] = "enso/waiwai_gauge",
        ["donbg_w_00"] = "enso/waiwai_backdrop",
        ["cut_in"] = "enso/waiwai_cut_in",
        ["action_solo_above_lane"] = "enso/waiwai_solo",
        ["action_solo_under_don"] = "enso/waiwai_solo",
        ["clear_effects"] = "enso/waiwai_clear",
    };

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
        GreenSongSelectRewrite.Apply(content);
        // AI battle's how-to-play has the normal one's name.
        var screen = archive == "ghost/tutorial/packeddata.ddp" ? "ai_tutorial"
            : Translated.GetValueOrDefault(content.Name) ?? TranslatedLane.GetValueOrDefault(GameplaySceneComposition.Role(Path.GetFileNameWithoutExtension(content.Name)));
        if (screen is not null)
            foreach (var part in new[] { screen, "shared" }) // the last put in front runs first
                if (Translator?.Invoke(part) is { } translator)
                    content.Replace(MovieRescript.Translate(content.Definition, File.ReadAllText(translator), $"{part}/translate.as"), content.Textures);
        // The mode select's Online board.
        if (EntryScript is { } path && content.Name == "entry/entry.lm")
        {
            EntryOnlinePatch.Apply(content);
            content.Replace(MovieRescript.Apply(content.Definition, File.ReadAllText(path), Path.GetFileName(path)), content.Textures);
        }
        // The layout check comes first: upscales change the texture sizes it matches by.
        var patching = SongSelectGenrePatch.AppliesTo(content);
        PixelArt.EnlargeSingle(content, made); // before the upscales, which then leave them be
        applyUpscales();
        if (!patching)
            return;
        // The genre patch decodes only the textures it recolours (song_select decoded whole was 343 MiB, 337 ms).
        var own = content.Textures.Length;
        SongSelectGenrePatch.Apply(content);
        Patching.SongSelectSpinePatch.Apply(content);
        for (var index = own; index < content.Textures.Length; index++)
            if (System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(content.Textures[index].Rgba8) is { } pixels)
                made(pixels);
    }

    public bool IsPixelArt(string archive) => PixelArt.IsArchive(archive);

    private static readonly string[] Indicators = ["network_icon", "msg_banapass", "msg_coins"];

    public IEnumerable<SceneDefinition> OwnScenes =>
    [
        .. GreenScenes.Initial([GreenScenes.Results, GreenScenes.WaiwaiResults]),
        GreenScenes.SongSelectScene([0]),
        GreenScenes.SongSelectScene([0, 1], waiwai: true),
        GreenScenes.SongSelectScene([0], aiBattle: true),
        GreenScenes.Rainbow, GreenScenes.Shutter, GreenScenes.Fade,
        new SceneDefinition(SceneDefinition.CurrentVersion, new SceneId("system-indicators"), Indicators
            .Select(static name => new SceneLayerDefinition("indicator/packeddata.ddp", $"{name}/{name}.lm", LumenMatrix.Identity, LayerRoles.SystemIndicators))),
    ];

    public Func<LumenTextureContent, LumenTextureContent>? Upscaled { set => NutData.Cached = value; }
}
