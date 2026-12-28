// AI battle's section timer (section_timer.nulm): how far into the section, with this section's name at the bar's start and
// the next one's at its end, as in the game's own tutorial.
(function() {
    function name(section) { return section > Wd.get("ai.sections") ? "" : Nijiiro.word("ai_section_" + section); }
    function show() {
        var section = Wd.get("ai.section"), clip = _root.section_mc;
        clip.gotoAndPlay(section == 3 && Wd.get("ai.sections") == 3 ? "sec_3_end" : "sec_" + section);
        clip.section_tx_01_mc.section_text.text = name(section);
        clip.section_tx_02_mc.section_text.text = name(section + 1);
    }
    Wd.on("ai.started", show);
    Wd.on("ai.sectionEnded", function(won, last) { if (!last) show(); });
    Wd.on("ai.progress", function(percent) {
        if (percent != undefined) _root.progressbar_mc.gotoAndStop("num_" + Math.floor(percent / 2));
    });
})();
