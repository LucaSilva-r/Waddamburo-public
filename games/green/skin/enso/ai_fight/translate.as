// Where AI battle's two Dons fight (ai_hit_effect.lm): the territory needle, each section's end and AI-don's mood. Traced: its
// OnSectionMiddle and OnSectionClosing are never called (they are ai_enso_bg's).
(function() {
    var started = false;
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.started", function() {
        started = true;
        Wd.call("AIEnsoBGInitialize", Wd.get("ai.sections"));
        Wd.call("StartReadyAction");
    });
    Wd.on("ai.counted", function() { Wd.call("UpdateTargetGaugeNum", Wd.get("ai.needle")); });
    Wd.on("ai.sectionEnded", function(won) { Wd.call(won ? "StartSectionWin" : "StartSectionLose"); });
    Wd.on("ai.emotion", function(mood) { if (started) Wd.call("ChangeAIEmotion", mood); });
})();
