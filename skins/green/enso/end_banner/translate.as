// The end banner (action_result.lm).
(function() {
    Wd.on("song.ended", function(cleared, fullCombo) { _root.gotoAndPlay(!cleared ? "fail" : fullCombo ? "fullcombo" : "success"); });
})();
