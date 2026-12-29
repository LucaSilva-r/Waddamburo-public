// The splash at each Go-Go start (gogo_effect.nulm): its six jets from their first frame.
(function() {
    _root.gotoAndStop("wait");
    Wd.on("play.goGo", function(on) {
        if (on != true) return;
        _root.gotoAndPlay("splash");
        for (var i = 1; i <= 6; i++) _root.splash["splash" + i].gotoAndPlay(1);
    });
})();
