// The song skip's panel (skip.nulm): in at the first rim hit (also when a wrong one starts the count over), out at none.
(function() {
    _root._visible = false;
    Wd.on("play.skipHits", function(hits) {
        if (hits == undefined) return;
        _root._visible = true;
        if (hits < 2) _root.skip_end.gotoAndPlay(hits == 0 ? "out" : "in");
        if (hits > 0) _root.skip_end.skip_end_panel.gotoAndPlay("count_" + Math.min(hits, 10));
        _root.skip_end.skip_end_panel.lang_skip_text.gotoAndStop(Nijiiro.language());
    });
})();
