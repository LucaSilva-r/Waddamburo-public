// The points popup (score_add_don_1p.lm): one a hit. Create makes the popup, whose own code brings SetCount: it runs when
// a listener has ended, so the count is told by a second one.
(function() {
    Wd.on("score.added", function() { Wd.call("Create"); });
    Wd.on("score.added", function(points) { Wd.call("SetCount", points); });
})();
