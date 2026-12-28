// The splash at each Go-Go start (action_gogotime.lm; two players load none).
(function() {
    Wd.on("play.goGo", function(on) { if (on == true) _root.gotoAndPlay("splash"); });
})();
