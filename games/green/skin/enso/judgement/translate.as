// The judgement word over the target (lane_hit_effect.lm).
(function() {
    var WORDS = { good: "hit_ryo", ok: "hit_ka", bad: "hit_huka" };
    Wd.on("note.shown", function(result, big) { _root.gotoAndPlay(WORDS[result] + (big && result != "bad" ? "_big" : "")); });
})();
