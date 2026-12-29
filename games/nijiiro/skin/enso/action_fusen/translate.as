// The balloon over Don-chan (action_fusen.nulm): it fills a stage at a time, its bubble counts the hits left. The lane keeps
// it up while its burst or its miss plays.
(function() {
    var MISSES = ["", "geki01_miss", "geki02_miss", "geki_03_miss", "geki04_miss", "geki05_miss"];
    var hits = 0, before = 0;
    _root.main.don.gotoAndStop("solo");
    Wd.on("balloon.started", function(needed) {
        hits = needed;
        before = 0;
        _root.main.gotoAndPlay("start");
        _root.main.don.gotoAndStop(Wd.get("play.lanes") != 2 ? "solo" : Wd.get("play.lane") == 1 ? "duet_player2" : "duet_player1");
    });
    Wd.on("play.balloon", function(left) {
        if (!(left > 0) || left == before) return;
        _root.main.fusen.gotoAndPlay("geki_0" + Nijiiro.stage(left, hits));
        if (before > 0) _root.main.fukidashi.gotoAndPlay("geki_hit");
        Nijiiro.count(_root.main.fukidashi, left);
        before = left;
    });
    Wd.on("balloon.ended", function(popped) {
        _root.main.gotoAndPlay(popped ? "break" : "miss");
        if (popped) _root.main.breakfusen.gotoAndPlay("breakstart");
        else _root.main.missfusen.gotoAndPlay(MISSES[Nijiiro.stage(before, hits)]);
        before = 0;
    });
})();
