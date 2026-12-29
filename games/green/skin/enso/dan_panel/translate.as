// A dan course's requirements (dani_enso.lm, traced session30): what each asks at every song, then the whole panel at
// each change.
(function() {
    // Its label table: 0 the lowest rank to 24 the highest; from 101 on it shows a challenge's plate.
    var CHALLENGE = 29, LEVEL_CHALLENGE = 101;
    var EXAMS = { soul_gauge: 0, goods: 1, oks: 2, bads: 3, combo: 4, hits: 5, score: 6, rolls: 7 };
    var ready = false, set = false, asked = false, moved = false;

    // Its one sound: a requirement can no longer be met.
    flash.external.ExternalInterface.call = function(name) { if (name == "CallSE") Wd.request("sound.play", "SE_GAME#16"); };

    function asks() { asked = true; }
    function moves() { moved = true; }
    Wd.on("dan.song", asks);
    Wd.on("dan.exam.type", asks);
    Wd.on("dan.exam.target", asks);
    Wd.on("dan.notesLeft", moves);
    Wd.on("dan.exam.value", moves);
    Wd.on("dan.exam.possible", moves);

    function tell() {
        var count = Wd.get("dan.exam.count"), i;
        if (asked)
            for (i = 0; i < count; i++) Wd.call("SetConditionType", i, EXAMS[Wd.get("dan.exam.type", i)], Wd.get("dan.exam.target", i));
        if (moved && Wd.has("dan.notesLeft")) {
            Wd.call("SetLeftNotes", Wd.get("dan.notesLeft"));
            for (i = 0; i < count; i++) {
                Wd.call("SetConditionValue", i, Wd.get("dan.exam.value", i));
                Wd.call("SetConditionValid", i, Wd.get("dan.exam.possible", i) ? 1 : 0);
            }
        }
        asked = moved = false;
    }

    // Its callbacks are there from its first frame on.
    Wd.on("screen.ready", function() {
        ready = Wd.has("dan.rank");
        set = false;
    });
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (!ready) return;
        if (!set) {
            var rank = Wd.get("dan.rank");
            Wd.call("SetChallengeLevel", rank == CHALLENGE ? LEVEL_CHALLENGE : rank);
            Wd.call("SetConditionNum", Wd.get("dan.exam.count"));
            set = asked = moved = true;
        }
        if (asked || moved) tell();
    };
})();
