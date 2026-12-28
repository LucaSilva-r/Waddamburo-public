// The combo sign (combo_bonus_don_1p.lm and the like): it picks its label from the count. AI battle's has no callback.
(function() {
    Wd.on("combo.milestone", function(combo) { if (Wd.callable("SetComboBonus")) Wd.call("SetComboBonus", combo); });
})();
