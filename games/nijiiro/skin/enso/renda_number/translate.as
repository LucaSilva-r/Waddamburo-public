// The roll counter's fan (renda_number.nulm): it opens at a roll's first hit and stays open until the roll ends, each hit
// popping its digits. A balloon's count takes its place.
(function() {
    var SETS = ["digit1", "digit10", "digit100"], LABELS = ["renda_hit_1", "renda_hit_10", "renda_hit_100"];
    var fan, shown = 0, leave;
    _root._visible = false;
    Wd.on("balloon.started", function() { _root._visible = false; });
    Wd.on("play.roll", function(hits) {
        if (!(hits > 0)) {
            if (shown > 0) fan.gotoAndPlay("out");
            shown = 0;
            return;
        }
        if (hits == shown) return;
        if (shown == 0) {
            var two = Wd.get("play.lanes") == 2;
            _root._visible = true;
            _root.gotoAndStop(two ? "duet" : "solo");
            fan = two ? _root.main_duet_mc : _root.main_solo_mc;
            fan.gotoAndStop("out");
            leave = fan._currentframe;
            fan.gotoAndPlay("hit");
        }
        shown = hits;
        var digits = String(Math.min(hits, 999)), number = fan.renda_num, set = digits.length - 1, i, j;
        number.gotoAndStop(LABELS[set]);
        number.text_renda.text = Nijiiro.word("renda");
        // Every length's digits are on stage; digit_0 is the ones.
        for (i = 0; i < 3; i++)
            for (j = 0; j <= i; j++) number[SETS[i] + "_" + j]._visible = i == set;
        for (i = 0; i <= set; i++) number[SETS[set] + "_" + i].gotoAndPlay("number_" + digits.charAt(set - i));
    });
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (shown > 0 && fan._currentframe >= leave - 1) fan.gotoAndStop(leave - 1);
    };
})();
