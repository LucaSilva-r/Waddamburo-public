// AI battle's backdrop (ai_enso_bg.lm): the territory needle, the section's thirds and each section's end. Traced: it has a
// ChangeAIEmotion the game never calls (that is ai_hit_effect's).
(function() {
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.started", function() {
        Wd.call("AIEnsoBGInitialize", Wd.get("ai.sections"));
        Wd.call("StartReadyAction");
    });
    Wd.on("ai.counted", function() { Wd.call("UpdateTargetGaugeNum", Wd.get("ai.needle")); });
    Wd.on("ai.sectionCue", function(middle) { Wd.call(middle ? "OnSectionMiddle" : "OnSectionClosing"); });
    Wd.on("ai.sectionEnded", function(won) { Wd.call(won ? "StartSectionWin" : "StartSectionLose"); });
})();
