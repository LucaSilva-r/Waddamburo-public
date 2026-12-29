// AI battle's row of section icons (section_result_icon.nulm): the one being played, who won the others.
(function() {
    var row = _root.mc_main.result_mc;
    _root.Main_collabo._visible = false;

    function icon(section, label) { row["section_" + section + "_icon_mc"].gotoAndPlay(label); }
    Wd.on("ai.started", function() {
        row.gotoAndStop("section_num_" + Wd.get("ai.sections"));
        icon(1, "now_in");
    });
    Wd.on("ai.sectionEnded", function(won, last) {
        var next = last ? Wd.get("ai.sections") + 1 : Wd.get("ai.section");
        icon(next - 1, won ? "win" : "lose");
        _root.mc_main[won ? "win_mc" : "lose_mc"].gotoAndPlay(won ? "win_effect_start" : "lose_effect_start");
        if (!last) icon(next, "now_in");
    });
})();
