// The fever background (bg_fever_*.lm): from the clear line on. Told at the first note, then as it changes.
(function() {
    var on;
    Wd.on("screen.ready", function() { on = undefined; });
    Wd.on("note.judged", function() {
        var now = Wd.get("play.gaugeCleared");
        if (now === on) return;
        on = now;
        if (Wd.callable("SetFever")) Wd.call("SetFever", now);
    });
})();
