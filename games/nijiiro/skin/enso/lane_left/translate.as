// The panel left of the lane (lane_left.nulm): one drum's, each of two, the dan dojo's.
(function() {
    _root.gotoAndStop("solo");
    Wd.on("screen.ready", function() {
        _root.gotoAndStop(Wd.has("dan.rank") ? "dani" : Wd.get("play.lanes") != 2 ? "solo" : Wd.get("play.lane") == 1 ? "duet2p" : "duet1p");
    });
})();
