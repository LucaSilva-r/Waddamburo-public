// The combo sign (combo_bonus_don_1p.lm and the like): it picks its label from the count.
(function() {
    Wd.on("combo.milestone", function(combo) { Wd.call("SetComboBonus", combo); });
})();
