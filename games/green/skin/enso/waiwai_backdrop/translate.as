// Waiwai's backdrop (donbg_w_*.lm): it grows with the voltage, once it knows the norms.
(function() {
    var LEVEL_UP = 3000; // traced
    var ready = false;
    Wd.on("screen.ready", function() {
        Wd.call("SetWaiwaiVoltageLevelupNorma", LEVEL_UP, Wd.get("play.voltageNorma"));
        ready = true;
    });
    Wd.on("play.voltage", function(voltage) { if (ready) Wd.call("SetWaiwaiVoltage", voltage); });
})();
