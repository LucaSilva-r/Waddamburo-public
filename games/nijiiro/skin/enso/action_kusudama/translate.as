// The kusudama (action_kusudama.nulm): one ball, which two drums share. Its burst and its miss play in clips of their own,
// the main one waiting on them; it is empty again on the burst's frame 71, or the miss's 151.
(function() {
    var main = _root.main, hits = 0, left = 0, stage = -1, closing;

    // The ball's stage as the game counts it: 5 untouched, 0 for the last hits.
    function cracks(count) { return Math.min(5, Math.floor(count / Math.max(1, Math.floor(hits / 6)))); }
    // Katsu-chan's place in the ball, off until two drums share it.
    function katsu(clip) { if (Wd.get("play.kusudamaPlayers") > 1) clip.don_player2.gotoAndStop("enable"); }

    function hear(d) {
        Wd.on("kusudama.started", function(needed) {
            if (hits == 0) {
                main.gotoAndPlay("start");
                main.rendas_text.renda_lang.gotoAndStop(Nijiiro.language());
                katsu(main);
                stage = -1;
                left = 0;
            }
            closing = undefined;
            hits = Math.max(hits, needed);
        }, d);
        Wd.on("play.kusudama", function(count) {
            if (!(count > 0) || count == left) return;
            left = count;
            hits = Math.max(hits, count);
            // A hit only cracks it further, a stage at a time: its opening plays on under the hits.
            if (stage != cracks(count)) main.kusudama_hit.gotoAndPlay("geki_0" + (stage = cracks(count)));
            Nijiiro.count(main.renda_counter, count);
        }, d);
        Wd.on("kusudama.ended", function(popped) {
            if (hits == 0) return; // the other drum's end came first
            // ponytail: always the big burst; when the game takes success_low is untraced.
            main.gotoAndPlay(popped ? "success_high" : "miss");
            closing = popped ? main.kusudama_success_high : main.kusudama_miss;
            closing.gotoAndPlay(popped ? "start" : "geki_0" + cracks(left));
            closing.last = popped ? 70 : 151;
            katsu(closing);
            hits = left = 0;
        }, d);
    }
    hear(1);
    hear(2);
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (closing == undefined || closing._currentframe < closing.last) return;
        closing = undefined;
        main.gotoAndStop("init");
    };
})();
