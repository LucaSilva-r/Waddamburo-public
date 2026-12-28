// The soul gauge (tamashii_gage.nulm, AI battle's ai_tamashii_gauge.nulm): a bar for each kind of clear line and each side,
// 50 segments, a glow as each fills, fire and rainbow when full. AI battle's has the left side's bars only, and no entrance.
(function() {
    var bar, shown = -1, full = false;

    function fill(gauge) {
        var filled = Math.floor(gauge * 50 + 0.000001);
        if (bar == undefined || gauge == undefined || filled == shown) return;
        bar.clear_text.text.text = Nijiiro.word("clear");
        bar.gotoAndStop("gage_" + filled);
        for (var i = Math.max(shown, 0) + 1; i <= filled; i++) bar["glow_" + i].gotoAndPlay("start");
        shown = filled;
    }
    function burn(on) {
        if (bar == undefined || (on == true) == full) return;
        full = !full;
        bar.fire.gotoAndPlay(full ? "fever_start" : "fever_end");
        bar.rainbow.gotoAndPlay(full ? "fever_start" : "fever_end");
    }
    Wd.on("screen.ready", function() {
        var course = Wd.get("play.course"), sides = _root.main_easy_2p != undefined;
        var label = (course == "easy" || course == "normal" ? course : "hard") + (sides && Wd.get("play.lane") == 1 ? "_2p" : "_1p");
        if (sides) _root.gotoAndPlay(label);
        else _root.gotoAndStop(label);
        bar = _root["main_" + label];
        shown = -1;
        fill(Wd.get("play.gauge"));
        burn(Wd.get("play.gaugeFull"));
    });
    Wd.on("play.gauge", fill);
    Wd.on("play.gaugeFull", burn);
})();
