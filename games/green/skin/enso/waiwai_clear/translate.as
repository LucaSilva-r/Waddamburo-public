// Waiwai's clear effect (clear_effects.lm): the voltage reached the norm.
(function() {
    Wd.on("waiwai.normaReached", function() { Wd.call("Voltage_ReachNorm"); });
})();
