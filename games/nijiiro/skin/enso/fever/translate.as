// What comes out over the stage at a full gauge (fever_*.nulm).
(function() {
    var shown = false;
    Wd.on("play.gaugeFull", function(full) {
        if ((full == true) == shown) return;
        shown = !shown;
        _root.gotoAndPlay(shown ? "normal_fever" : "fever_normal");
    });
})();
