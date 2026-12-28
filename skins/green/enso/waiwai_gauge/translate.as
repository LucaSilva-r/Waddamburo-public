// Waiwai's one gauge (gage_w_normal.lm): both players' voltage in 50 segments.
(function() {
    Wd.on("play.voltage", function(voltage) { if (voltage != undefined) Wd.call("SetCurrentGauge", Math.floor(voltage / 200)); });
})();
