// The roll counter (renda_num.lm): it appears with the first hit and goes with RendaEnd; a roll without a hit never showed it.
(function() {
    var shown = 0;
    Wd.on("play.roll", function(hits) {
        if (hits == undefined) {
            if (shown > 0) Wd.call("RendaEnd");
            shown = 0;
        } else if (hits > 0 && hits != shown) {
            shown = hits;
            Wd.call("SetRendaCount", hits);
        }
    });
})();
