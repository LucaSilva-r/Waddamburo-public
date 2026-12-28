// The dancers (dance_*.lm): one, plus one per quarter of the clear line reached (traced; the movie caps it).
(function() {
    Wd.on("note.judged", function() {
        if (Wd.callable("SetDancerNum"))
            Wd.call("SetDancerNum", 1 + Math.floor(Wd.get("play.gauge") * 4 / Wd.get("play.gaugeClearLine") + 0.000001));
    });
})();
