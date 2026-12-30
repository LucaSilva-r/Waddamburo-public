using Waddamburo.Game.Flow;

namespace Waddamburo.App.Gameplay;

internal static class GameplayVisuals
{
    // Roles are already normalized across themed stages, player sides and courses.
    public static GameplayVisual ForRole(string role) => role switch
    {
        "bg_nomal" or "bg_fever" or "ai_enso_bg" => GameplayVisual.Background,
        "dodai" or "bg_dai" => GameplayVisual.Stage,
        "dance" => GameplayVisual.Dancers,
        "fever" => GameplayVisual.Crowd,
        "chibi" => GameplayVisual.Runners,
        "renda" or "renda_w_00" => GameplayVisual.RollDancers,
        "donbg" or "donbg_w_00" => GameplayVisual.CharacterBackdrop,
        "don3d" => GameplayVisual.Character,
        "action_gogotime" or "gogo_effect" => GameplayVisual.GoGo,
        "score_add_don_1p" => GameplayVisual.ScorePopups,
        "combo_bonus_don_1p" or "sinuchi_combo_bonus_don_1p" or "don_fukidashi" => GameplayVisual.Combo,
        "renda_num" => GameplayVisual.RollCount,
        "gage_fire_1p" => GameplayVisual.Gauge | GameplayVisual.GaugeFire,
        "gage_w_normal" => GameplayVisual.Gauge,
        _ when role.StartsWith("gage_don_1p_", StringComparison.Ordinal) => GameplayVisual.Gauge,
        "lane_obi" or "taiko" or "combo_number" or "score" or "course" or "option" => GameplayVisual.Board,
        "player_name" => GameplayVisual.Nameplate,
        "song_info" or "title_waiwai" => GameplayVisual.SongInfo,
        "action_result" => GameplayVisual.Banner,
        "cut_in" or "action_synchro_start" or "action_synchro_time" or "action_solo_above_lane"
            or "action_solo_under_don" or "clear_effects" => GameplayVisual.CutIns,
        _ => GameplayVisual.None,
    };
}
