// Don-chan's bubble at a combo (don_fukidashi.nulm): the ones his voice calls. Each side has a clip.
(function() {
    var bubble = _root.main_1p;
    _root.main_2p._visible = false;
    Wd.on("screen.ready", function() {
        var lower = Wd.get("play.lanes") == 2 && Wd.get("play.lane") == 1;
        _root.main_1p._visible = !lower;
        _root.main_2p._visible = lower;
        bubble = lower ? _root.main_2p : _root.main_1p;
    });
    Wd.on("play.combo", function(combo) {
        var course = Wd.get("play.course"), early = course != "oni" && course != "ura";
        if (!(combo > 0) || combo > 5000 || !(combo == 50 || combo % 100 == 0 || early && (combo == 10 || combo == 30))) return;
        bubble.combo_num.gotoAndStop("combo" + combo);
        bubble.combo_num.text_mc.text_combo.text = Nijiiro.word("combo_fukidasi");
        bubble.gotoAndPlay("start");
    });
})();
