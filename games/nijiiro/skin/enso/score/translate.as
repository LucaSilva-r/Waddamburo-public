// The score (score.nulm): its digits, the glow of a new best, the score rank's emblem, and the points dropping onto it.
(function() {
    var RANKS = [500000, 600000, 700000, 800000, 900000, 950000, 1000000];
    var DROP_TICKS = 32; // a drop's length to its stop
    var MOVING = ["add_score_l_mc", "add_score_r_1p_mc", "add_score_r_2p_mc"];
    var side = "1p", source = _root.add_score_l_mc, rank = 0, drops = 0, i;

    _root.gotoAndStop("solo");
    for (i = 0; i < MOVING.length; i++) _root[MOVING[i]]._visible = false;
    for (i = 1; i <= 7; i++) _root.score["digit" + i].light._visible = false; // the game lights them for a counted-up score only

    Wd.on("screen.ready", function() {
        var two = Wd.get("play.lanes") == 2, lower = two && Wd.get("play.lane") == 1;
        side = lower ? "2p" : "1p";
        source = lower ? _root.add_score_r_2p_mc : _root.add_score_l_mc;
        _root.gotoAndStop(!two ? "solo" : lower ? "duet_player2" : "duet_player1");
    });

    Wd.on("play.score", function(score) {
        if (score == undefined) return;
        var glows = Wd.has("play.best") && Wd.get("play.best") > 0 && score > Wd.get("play.best"), now = 0, left = score;
        _root.score.high_score_bg._visible = _root.score.kirakira._visible = glows;
        // The emblem slides in and leaves by itself. ponytail: not in a dan course, whose score is several songs'.
        while (now < RANKS.length && score >= RANKS[now]) now++;
        if (now > rank && !Wd.has("dan.rank")) {
            var emblem = _root["scorerank_" + side];
            emblem.gotoAndPlay("in");
            emblem.scorerank_panel.gotoAndStop("rank_" + now);
        }
        rank = now;
        // digit1 is the ones.
        for (var i = 1; i <= 7; i++) {
            _root.score["digit" + i].gotoAndPlay(i > 1 && left == 0 ? "none" : "number_" + left % 10);
            left = Math.floor(left / 10);
        }
    });

    // Each hit's points on a copy of the drop's clip, over the ones still falling.
    Wd.on("score.added", function(points) {
        var name = "drop" + drops, drop, plus = false, age = 0;
        source.duplicateMovieClip(name, 1000 + drops++);
        drop = _root[name];
        drop._x = source._x;
        drop._y = source._y;
        drop._visible = true;
        for (var i = 1; i <= 6; i++) {
            drop["digit" + i].gotoAndStop(i == 1 || points > 0 ? "number_" + points % 10 : plus ? "none" : "plus");
            if (i > 1 && points == 0) plus = true;
            points = Math.floor(points / 10);
        }
        drop.gotoAndPlay("score");
        drop.onEnterFrame = function() { if (++age >= DROP_TICKS) this.removeMovieClip(); };
    });
})();
