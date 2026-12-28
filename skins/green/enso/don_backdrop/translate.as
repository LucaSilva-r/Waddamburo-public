// Don-chan's backdrop (donbg_*.lm): a hit or a miss at every note, and its fever look from the clear line on. A skin may
// lack either.
(function() {
    var cleared;
    Wd.on("screen.ready", function() { cleared = undefined; });
    Wd.on("note.judged", function(result) {
        if (Wd.callable("SetHit")) Wd.call("SetHit", result != "bad");
        var now = Wd.get("play.gaugeCleared");
        if (now === cleared) return;
        cleared = now;
        if (Wd.callable("SetFever")) Wd.call("SetFever", now);
    });
})();
