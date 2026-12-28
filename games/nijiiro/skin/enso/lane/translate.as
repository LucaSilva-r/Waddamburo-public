// The lane's background (lane.nulm): one drum's, or each of two; AI-don's lane has its own.
(function() {
    _root.gotoAndStop("solo");
    Wd.on("screen.ready", function() {
        _root.gotoAndStop(Wd.get("play.gaugeShared") == true ? "ai" : Wd.get("play.lanes") != 2 ? "solo"
            : Wd.get("play.lane") == 1 ? "duet2p" : "duet1p");
    });
})();
