// The lane's colours and its hit circle (lane_hit.nulm): the route, Go-Go time, the drum's flash, the judged note's ring.
(function() {
    var ROUTES = { normal: "normal", expert: "kurouto", master: "tatsujin" }, RINGS = { good: "ryo", ok: "ka", bad: "huka" };
    var route, goGo = false, light;

    function flash(label) { _root.effect.gotoAndPlay(label); }

    _root.hit_effect.gotoAndStop("hit_no");
    Wd.on("play.goGo", function(on) {
        if (on == undefined) _root.gogo.gotoAndStop("normal");
        else if (on != goGo) _root.gogo.gotoAndPlay(on ? "in" : "out");
        goGo = on == true;
    });
    // The first route told is where the song starts.
    Wd.on("play.branch", function(name) {
        var next = ROUTES[name];
        if (next == undefined) _root.branch.gotoAndStop("no_bunki");
        else if (next != route) {
            _root.branch.gotoAndPlay(route == undefined ? "normal_start" : route + "_" + next);
            // The game calls the middle route "pro" and the top one "expert".
            _root.branch.normal_moji.normal_text.text = Nijiiro.word("bunki_normal");
            _root.branch.pro_moji.pro_text.text = Nijiiro.word("bunki_pro");
            _root.branch.expert_moji.expert_text.text = Nijiiro.word("bunki_expert");
        }
        route = next;
    });
    // An empty hit lights the lane in the drum's colour, a hit note yellow; a big note's other hand keeps it so.
    Wd.on("drum.hit", function(side, part) { flash(part == "don" ? "don_s" : "katsu_s"); });
    Wd.on("note.shown", function(result, big, kind) {
        _root.hit_effect.gotoAndPlay((big ? "hit_dai_" : "hit_") + RINGS[result]);
        if (result == "bad") return;
        light = kind == "ka" ? "katsu_hit" : "don_hit";
        flash(light);
    });
    Wd.on("note.secondHand", function() { if (light != undefined) flash(light); });
})();
