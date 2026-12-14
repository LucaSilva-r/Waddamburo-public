using Waddamburo.Game.Flow;

namespace Waddamburo.App.Gameplay;

internal static class GreenGameplayVisuals
{
    // Roles are already normalized across themed stages, player sides and courses.
    public static GreenVisual ForRole(string role) => role switch
    {
        "bg_nomal" or "bg_fever" or "ai_enso_bg" => GreenVisual.Background,
        "dodai" => GreenVisual.Stage,
        "dance" => GreenVisual.Dancers,
        "fever" => GreenVisual.Crowd,
        "chibi" => GreenVisual.Runners,
        "renda" or "renda_w_00" => GreenVisual.RollDancers,
        "donbg" or "donbg_w_00" => GreenVisual.CharacterBackdrop,
        "don3d" => GreenVisual.Character,
        "action_gogotime" => GreenVisual.GoGo,
        "score_add_don_1p" => GreenVisual.ScorePopups,
        "combo_bonus_don_1p" or "sinuchi_combo_bonus_don_1p" => GreenVisual.Combo,
        "renda_num" => GreenVisual.RollCount,
        "gage_fire_1p" => GreenVisual.Gauge | GreenVisual.GaugeFire,
        "gage_w_normal" => GreenVisual.Gauge,
        _ when role.StartsWith("gage_don_1p_", StringComparison.Ordinal) => GreenVisual.Gauge,
        "lane_obi" => GreenVisual.Board,
        "player_name" => GreenVisual.Nameplate,
        "song_info" or "title_waiwai" => GreenVisual.SongInfo,
        "action_result" => GreenVisual.Banner,
        "cut_in" or "action_synchro_start" or "action_synchro_time" or "action_solo_above_lane"
            or "action_solo_under_don" or "clear_effects" => GreenVisual.CutIns,
        _ => GreenVisual.None,
    };
}
