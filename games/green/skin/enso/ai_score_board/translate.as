// AI battle's score board (score_board.lm): each side's counts this section; side 1 is AI-don's box in its plate.
(function() {
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.counted", function(side) {
        Wd.call("SetPlayerSide", side - 1);
        Wd.call("UpdateValue", Wd.get("ai.good", side), Wd.get("ai.ok", side), Wd.get("ai.bad", side), Wd.get("ai.rolls", side));
    });
    Wd.on("ai.sectionEnded", function(won, last) { if (!last) Wd.call("Reset"); });
})();
