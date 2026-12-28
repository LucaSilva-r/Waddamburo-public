// The strip behind Don-chan (donbg_*.nulm) from the clear line on. Its "miss" looks, which dim it, the game does not use.
(function() {
    var shown = false;
    Wd.on("play.gaugeCleared", function(cleared) {
        if ((cleared == true) == shown) return;
        shown = !shown;
        _root.gotoAndPlay(shown ? "normal_fever" : "fever_normal");
    });
})();
