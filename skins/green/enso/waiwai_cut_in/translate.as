// Waiwai's section cut-ins (cut_in.lm): the ending section's goes off, then the new one's comes on (traced).
(function() {
    var before;
    function show(soloist, on) {
        if (soloist == undefined) return;
        if (soloist == 0) Wd.call("SetCutinSynchro", on);
        else Wd.call("SetCutinSolo", soloist - 1, on);
    }
    Wd.on("waiwai.sectionChanged", function(soloist) {
        show(before, false);
        show(soloist, true);
        before = soloist;
    });
})();
