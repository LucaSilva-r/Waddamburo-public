// The dancers (dancer_*.nulm and the themed troupes): three or one from the start, all five at the clear line. Each place
// holds the movie's versions stacked (Dancer1 on), of which one shows.
(function() {
    // The troupes whose places each show any one of their versions; in the others place n shows Dancer(n+1), their versions
    // being different dancers. Learnt from the game.
    var ANY = ["dancer_donko", "dancer_inu", "dancer_kame", "dancer_omen", "dancer_unagi", "dance_b_017"];
    var url = _root._url, troupe = url.substring(url.lastIndexOf("/") + 1, url.lastIndexOf(".")).toLowerCase();
    var places = [], out = 0, versions = 0, any = false, fewest, i;

    for (i = 0; i < ANY.length; i++) if (ANY[i] == troupe) any = true;
    fewest = any || troupe.indexOf("dancer_") == 0 ? 3 : 1;
    while (_root.pos0["Dancer" + (versions + 1)] != undefined) versions++;
    for (i = 0; i < 5; i++) {
        var place = _root["pos" + i], version = any ? Math.floor(Math.random() * versions) + 1 : i + 1;
        for (var n = 1; n <= versions; n++) place["Dancer" + n]._visible = n == version;
        place._visible = false;
        var dancer = place["Dancer" + version];
        dancer.gotoAndStop("dance");
        places.push({ place: place, dancer: dancer, start: dancer._currentframe, before: 0, leaving: false });
    }

    // One comes on at once with its "in" and leaves with its "out".
    function call(wanted) {
        var one;
        while (out < wanted) {
            one = places[out++];
            if (one.dancer == undefined) continue;
            one.place._visible = true;
            one.dancer.gotoAndPlay("in");
            one.before = 0;
            one.leaving = false;
        }
        while (out > wanted) {
            one = places[--out];
            if (one.dancer == undefined) continue;
            one.dancer.gotoAndPlay("out");
            one.leaving = true;
        }
    }
    function follow() {
        var share = Wd.get("play.gauge") / Wd.get("play.gaugeClearLine");
        if (!(share >= 0)) share = 0;
        call(Math.min(Math.floor(fewest + share * (fewest == 3 ? 2 : 4) + 0.000001), 5));
    }
    call(fewest);
    Wd.on("play.gauge", follow);

    // Its entrance over, or its loop starting over, a dancer falls in step with the centre one; one that has left is taken off.
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        var centre = places[0].dancer;
        for (var i = 0; i < 5; i++) {
            var one = places[i], dancer = one.dancer, frame;
            if (dancer == undefined || !one.place._visible) continue;
            frame = dancer._currentframe;
            if (one.leaving) {
                if (frame == dancer._totalframes) {
                    one.place._visible = false;
                    one.leaving = false;
                }
                continue;
            }
            var due = frame < one.before || one.before < one.start && frame >= one.start;
            one.before = frame;
            if (due && i > 0 && centre._currentframe >= one.start && centre._currentframe != frame)
                dancer.gotoAndPlay(one.before = centre._currentframe);
        }
    };
})();
