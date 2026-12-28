// The dan course's crest (dani_enso_dani.nulm). It starts at fifth kyu: Green's ranks below have none.
Wd.on("screen.ready", function() {
    var CHALLENGE = 29, rank = Wd.get("dan.rank");
    _root.main.dani_mc.gotoAndStop(rank == CHALLENGE ? "gaiden" : rank >= 6 && rank <= 10 ? (11 - rank) + "kyuu"
        : rank >= 11 && rank <= 24 ? (rank - 10) + "dan" : "none");
});
