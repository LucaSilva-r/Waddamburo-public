// AI battle's result over the lanes (battle_result.lm): a full combo has a label of its own.
(function() {
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.result", function(won, fullCombo) { Wd.call("StartAction", won, fullCombo); });
})();
