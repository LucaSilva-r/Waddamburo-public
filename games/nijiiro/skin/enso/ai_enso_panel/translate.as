// Where AI battle's two Dons push each other (ai_enso_panel.nulm): their walk-in, the territory needle, each section's end,
// AI-Don's mood and the battle's end.
// ponytail: labels and their places are the movie's own, the lengths between them untraced.
(function() {
    var READY = 60, SECTION = 184; // the walk-in (don_ready to don_0), a section's show (mc_win_section's length), in ticks
    var LEAD = 9; // the needle's reach to each side: the labels count from 0
    var main = _root.mc_main, wait, shown, sections;

    // Each Don stands twice in the panel: where the needle has him, and in the section winner's attack.
    function attacking(won) {
        main.don_move_mc.mc_don_position._visible = won !== true;
        main.don_move_mc.mc_don_attack._visible = won === true;
        main.ai_don_move_mc.mc_aidon_position._visible = won !== false;
        main.ai_don_move_mc.mc_aidon_attack._visible = won === false;
    }
    // Each Don and the effects that move with it.
    function both(don, ai) {
        main.don_move_mc.gotoAndPlay(don);
        main.don_eff_move_mc.gotoAndPlay(don);
        main.ai_don_move_mc.gotoAndPlay(ai);
        main.ai_eff_move_mc.gotoAndPlay(ai);
    }
    function scenery(label, background) {
        main.gotoAndStop(label);
        main.mc_bg.gotoAndStop(background);
        shown = undefined;
    }
    attacking();
    Wd.on("ai.started", function() {
        sections = Wd.get("ai.sections");
        both("don_ready", "don_ready");
        main.mc_enso_effect.gotoAndPlay("ready_effect");
        wait = READY;
        Wd.request("sound.play", "ai.se.ready");
        Wd.request("sound.play", "ai.voice.ready");
    });

    // What Don-chan says at a section's end: that AI-Don, or both, need one more section, else how it went; nothing at the
    // last. Green's traced cues; Nijiiro's bank has no line for the player alone needing one more.
    function voice(won, ended) {
        var needed = Math.floor(sections / 2) + 1, player = needed, ai = needed;
        for (var i = 0; i < ended; i++)
            if (Wd.get("ai.won", i)) player--;
            else ai--;
        return ai == 1 ? (player == 1 ? "section_match" : "section_ai_reach") : won ? "section_win" : "section_lose";
    }
    Wd.on("ai.sectionEnded", function(won, last) {
        var needle = Wd.get("ai.needle") + LEAD;
        needle = won ? Math.max(needle, LEAD) : Math.min(needle, LEAD - 1);
        scenery(won ? "win_section" : "lose_section", won ? "win_ku_bg" : "lose_ku_bg");
        main[won ? "mc_win_section" : "mc_lose_section"].gotoAndPlay("start");
        main.section_win_effect_mc.gotoAndPlay("start");
        both(won ? "win_section" : "finish_section", won ? "finish_section" : "win_section");
        attacking(won);
        (won ? main.don_move_mc.mc_don_attack : main.ai_don_move_mc.mc_aidon_attack).gotoAndPlay("win_section_" + needle);
        wait = last ? undefined : SECTION;
        Wd.request("sound.play", won ? "ai.se.section_win" : "ai.se.section_lose");
        if (!last) Wd.request("sound.play", "ai.voice." + voice(won, Wd.get("ai.section") - 1));
    });
    Wd.on("ai.emotion", function(mood) {
        if (sections != undefined) main.ai_eff_move_mc.mc_emotion_icon.gotoAndPlay(mood == 4 ? "angry" : "init");
    });
    Wd.on("ai.result", function(won) {
        scenery(won ? "win_total" : "lose_total", won ? "win_btl_bg" : "lose_btl_bg");
        main[won ? "win_total_mc" : "lose_total_mc"].gotoAndPlay("start");
    });

    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (wait == undefined || wait-- > 0) return;
        wait = 0;
        var needle = Wd.get("ai.needle") + LEAD;
        if (needle == shown) return;
        if (shown == undefined) {
            scenery("enso", "enso_bg");
            attacking();
        }
        shown = needle;
        // Each place is a label to stop at: played on, the clip only stops in the middle.
        main.don_move_mc.gotoAndStop("don_" + needle);
        main.don_eff_move_mc.gotoAndStop("don_" + needle);
        main.ai_don_move_mc.gotoAndStop("don_" + needle);
        main.ai_eff_move_mc.gotoAndStop("don_" + needle);
        main.mc_enso_effect.gotoAndStop("1p_" + needle);
    };
})();
