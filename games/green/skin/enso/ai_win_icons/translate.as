// AI battle's section win icons (section_win_icon.lm), and the battle's voice at its start and each section's end (traced: 3
// with a section won, 8 with one lost).
(function() {
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.started", function() {
        Wd.call("AIEnsoWinIconInitialize", Wd.get("ai.sections"));
        Wd.request("sound.play", "VO_AIBTL_ENSO#0");
    });
    Wd.on("ai.sectionEnded", function(won) {
        Wd.call("AIEnsoWinIconMove", won);
        Wd.request("sound.play", won ? "VO_AIBTL_ENSO#3" : "VO_AIBTL_ENSO#8");
    });
})();
