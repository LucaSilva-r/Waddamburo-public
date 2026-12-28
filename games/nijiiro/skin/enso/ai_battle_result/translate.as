// AI battle's result over the lanes (ai_battle_result.nulm): a win or a loss has an entrance (preprocess_mc) before the banner
// that stays (postprocess_mc); a full combo's is in its banner.
(function() {
    var WIN_IN = 150, LOSE_IN = 120, LOSE = 400; // ticks: win_mc from start to end, lose_mc to loop, and the staying "lose", which hides at its end
    var before = _root.preprocess_mc, after = _root.postprocess_mc, banner, wait, oks = 0;
    _root._visible = false;

    function speak(clip, names) {
        for (var i = 0; i < names.length; i++) clip[names[i]].gotoAndStop(Nijiiro.language());
    }
    function stay() {
        before.gotoAndStop("init");
        after.gotoAndStop(banner);
        wait = undefined;
        if (banner == "lose") {
            // A switch between two frames: played, it runs back to its hidden one.
            after.lose_loop_mc.gotoAndStop("start");
            after.lose_loop_mc.lose_loop_center_mc.gotoAndPlay("start");
            speak(after.lose_loop_mc.lose_loop_center_mc.lose_tx, ["lose_tx_lang"]);
            wait = LOSE;
            return;
        }
        var clip = after[banner + "_loop_mc"];
        clip.gotoAndPlay(banner == "win" ? "loop" : "start");
        speak(clip, ["win_tx_01_lang", "win_tx_02_lang", "full_tx_01_lang", "full_tx_02_lang", "donfull_tx_01_lang", "donfull_tx_02_lang"]);
        _root[banner == "win" ? "kira_mc" : banner == "fullcombo" ? "kira_fullcombo_mc" : "kira_dondafull_mc"].gotoAndPlay("start");
    }
    Wd.on("ai.sectionEnded", function() { oks += Wd.get("ai.ok", 1); });
    Wd.on("ai.result", function(won, fullCombo) {
        banner = !fullCombo ? (won ? "win" : "lose") : oks == 0 ? "dondaful" : "fullcombo";
        var sound = { win: "song_win", lose: "song_lose", fullcombo: "fullcombo_c", dondaful: "dondafullcombo_c" }[banner];
        Wd.request("sound.play", "ai.se." + sound);
        Wd.request("sound.play", "ai.voice." + sound);
        _root._visible = true;
        if (fullCombo) {
            stay();
            return;
        }
        before.gotoAndStop(banner);
        var clip = before[banner + "_mc"];
        clip.gotoAndPlay("start");
        if (won) {
            speak(clip, ["win_tx_01_lang", "win_tx_02_lang", "win_gloss_lang"]);
            clip.win_gloss_lang["win_gloss_lang_" + Nijiiro.language()].gotoAndPlay("start");
        } else {
            clip.lose_kairo_l_mc.gotoAndPlay("start");
            clip.lose_kairo_r_mc.gotoAndPlay("start");
            clip.lose_center_mc.gotoAndPlay("start");
            speak(clip.lose_center_mc, ["lose_tx_lang"]);
        }
        wait = won ? WIN_IN : LOSE_IN;
    });
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (wait != undefined && wait-- <= 0) stay();
    };
})();
