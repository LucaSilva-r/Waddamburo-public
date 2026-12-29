// The dan dojo's soul gauge (tamashii_gauge.nulm): 50 lamps, a glow as each lights, and the line the course asks for.
(function() {
    var bar = _root.gauge_mc, shown = 0;

    function fill(gauge) {
        if (gauge == undefined) return;
        var filled = Math.floor(gauge * 50 + 0.000001);
        if (filled == shown) return;
        bar.gauge_lamp_mc.gotoAndStop("gage_" + filled);
        for (var i = shown + 1; i <= filled; i++) bar["glow_" + i].gotoAndPlay("start");
        shown = filled;
    }
    Wd.on("screen.ready", function() {
        _root.gotoAndStop("dani_enso");
        bar = _root.gauge_mc;
        if (Wd.has("dan.gauge")) {
            var target = Wd.get("dan.gauge");
            bar.gotoAndStop("border_" + Math.floor((target + 1) / 2));
            bar.gauge_border.tx_tamashii.tx_tamashii.text = Nijiiro.word("clear_theme_soul_gauge");
            bar.gauge_border.tx_border.text = Nijiiro.requirement("soul_gauge", target);
        }
        shown = 0;
        fill(Wd.get("play.gauge"));
    });
    Wd.on("play.gauge", fill);
})();
