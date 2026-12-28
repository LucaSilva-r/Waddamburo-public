// The fire of a full gauge (gage_fire_1p.lm), and out when it drops. Traced label jumps.
(function() {
    var burning = false;
    Wd.on("play.gaugeFull", function(full) {
        if ((full == true) == burning) return;
        burning = !burning;
        _root.gotoAndPlay(burning ? "fever_start" : "fever_end");
    });
})();
