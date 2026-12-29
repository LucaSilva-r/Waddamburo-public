// The roll's characters (renda_*.lm): one for each hit on a roll.
(function() {
    Wd.on("screen.ready", function() { if (Wd.callable("SetPlayerNum")) Wd.call("SetPlayerNum", 1); });
    Wd.on("roll.hit", function() { if (Wd.callable("Create")) Wd.call("Create"); });
})();
