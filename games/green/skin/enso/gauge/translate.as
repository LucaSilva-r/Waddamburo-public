// The soul gauges (gage_don_1p_*.lm): 50 segments, told when their count moves, not at every change of the fill.
(function() {
    var segments = -1;
    Wd.on("play.gauge", function(gauge) {
        var filled = Math.floor(gauge * 50 + 0.000001);
        if (gauge == undefined || filled == segments) return;
        segments = filled;
        Wd.call("SetCurrentGauge", segments);
    });
})();
