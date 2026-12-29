// Don-chan's bubble at a route change (fukidashi_level_1p.lm): which way it went (traced: the same tick).
(function() {
    var ROUTES = { normal: 0, expert: 1, master: 2 }, route;
    Wd.on("play.branch", function(name) {
        var next = ROUTES[name];
        if (next == route) return;
        if (next != undefined && route != undefined) _root.gotoAndPlay(next > route ? "level_up" : "level_down");
        route = next;
    });
})();
