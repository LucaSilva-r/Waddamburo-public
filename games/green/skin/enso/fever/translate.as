// The fever crowd (fever_*.lm): on a full gauge. Told at the first note, then as it changes.
(function() {
    var on;
    Wd.on("screen.ready", function() { on = undefined; });
    Wd.on("note.judged", function() {
        var now = Wd.get("play.gaugeFull");
        if (now === on) return;
        on = now;
        if (Wd.callable("SetFever")) Wd.call("SetFever", now);
    });
})();
