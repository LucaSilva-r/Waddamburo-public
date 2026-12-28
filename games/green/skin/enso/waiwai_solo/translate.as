// Waiwai's solo lights (action_solo_above_lane.lm, action_solo_under_don.lm). One goes off when the solos end; a solo that
// hands to the other player's only lights the other side (traced).
(function() {
    var before;
    Wd.on("screen.ready", function() { Wd.call("SetDefaultPlay", true); });
    Wd.on("waiwai.sectionChanged", function(soloist) {
        if (before > 0 && !(soloist > 0)) Wd.call("SetLight", before - 1, false);
        if (soloist > 0) Wd.call("SetLight", soloist - 1, true);
        before = soloist;
    });
})();
