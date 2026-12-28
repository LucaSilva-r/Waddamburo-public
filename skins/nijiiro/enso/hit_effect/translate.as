// Each judgement's burst and word at the hit circle (hit_effect.nulm): a copy of its clip each, over the ones still playing.
(function() {
    var FACES = { good: "ryo", ok: "ka", bad: "fuka" }, TICKS = 20; // the clip's length
    var made = 0;
    _root.origin.stop();
    _root.origin._visible = false;
    Wd.on("note.shown", function(result, big) {
        var name = "burst" + made, burst, age = 0;
        var face = FACES[result] + (big && result != "bad" ? "Big" : "");
        _root.origin.duplicateMovieClip(name, 1000 + made++);
        burst = _root[name];
        burst._x = _root.origin._x;
        burst._y = _root.origin._y;
        burst._visible = true;
        burst.gotoAndPlay(1);
        burst.base.gotoAndStop(face);
        burst.base[face].language.gotoAndStop(Nijiiro.language());
        burst.onEnterFrame = function() { if (++age >= TICKS) this.removeMovieClip(); };
    });
})();
