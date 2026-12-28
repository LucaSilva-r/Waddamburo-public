// "Level Up" and "Level Down" over the lane as a check changes the route (branch_effect.nulm). The first route told is where
// the song starts.
(function() {
    var ROUTES = { normal: 0, expert: 1, master: 2 }, route, unwritten = false;
    _root.gotoAndStop("wait");

    // The words are in a clip without a name (a timeline's clips are from depth -16384 up), which its label places anew:
    // there from its first tick on.
    function write(clip, key) {
        for (var depth = -16384; depth < -16364; depth++) {
            var words = clip.getInstanceAtDepth(depth)[clip._name + "_text"];
            if (words != undefined) words.text = Nijiiro.word(key);
        }
    }
    Wd.on("play.branch", function(name) {
        var next = ROUTES[name];
        if (next != undefined && route != undefined && next != route) {
            _root.gotoAndPlay(next > route ? "level_up" : "level_down");
            unwritten = true;
        }
        route = next;
    });
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (!unwritten) return;
        unwritten = false;
        write(_root.level_up, "bunki_up");
        write(_root.level_down, "bunki_down");
    };
})();
