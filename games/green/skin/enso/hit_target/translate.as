// The lane's hit target (lane_hit.lm): its route and Go-Go colours, the drum's flash and the judged note's ring.
(function() {
    var ROUTES = { normal: 0, expert: 1, master: 2 }, RINGS = { good: "ryo", ok: "ka", bad: "huka" };
    var hearing = false, route, light;

    function flash(label) { _root.effect.gotoAndPlay(label); }

    function hear() {
        Wd.on("play.goGo", function(on) { if (on != undefined) Wd.call("SetGogo", on); });
        // The route a check picked at once; the first value is where the play starts.
        Wd.on("play.branch", function(name) {
            var next = ROUTES[name];
            if (next == route) return;
            if (next != undefined && route != undefined) Wd.call("SetBranch", next);
            route = next;
        });
        // Judged or not, the part struck.
        Wd.on("drum.hit", function(side, part) { flash(part == "don" ? "don_s" : "katsu_s"); });
        // Traced (session6/12/27): a press that judges a note turns the flash into the brighter don_hit/katsu_hit in the
        // same tick. ponytail: bads keep the plain flash (none traced); don_b/katsu_b unseen.
        Wd.on("note.shown", function(result, big, kind) {
            _root.hit_effect.gotoAndPlay((big ? "hit_dai_" : "hit_") + RINGS[result]);
            if (result == "bad") return;
            light = kind == "ka" ? "katsu_hit" : "don_hit";
            flash(light);
        });
        // A big note's other hand: its press flash gives way to the hit light again, so a two-hand hit stays lit as a hit.
        Wd.on("note.secondHand", function() { if (light != undefined) flash(light); });
    }

    // Traced: false for every chart without routes; true shows the normal route's lane.
    Wd.on("screen.ready", function() {
        Wd.call("SetBranchAvailable", Wd.has("play.branch"));
        if (!hearing) hear();
        hearing = true;
    });
})();
