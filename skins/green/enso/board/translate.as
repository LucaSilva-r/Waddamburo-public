// A lane's board (lane_obi.lm, ai_lane_obi.lm): the course, the options' icons, the score, the combo and the drum's lights.
// From traces of the game.
(function() {
    // The three gauge movies differ in their authored clear line (60/70/80%); the board only shows the course's icon.
    var COURSES = { easy: "easy", normal: "normal", hard: "hard", oni: "mania", ura: "extreme" };
    // The counter takes a hit's points as its popup fades, 30 frames on (traced session36: 478-510 ms for every hit; the
    // arcade videos too). This runs after a frame's clips have moved: a call here shows its first step in the next one.
    var LAG = 29;
    var hearing = false, tick = 0, queued = 0, scores = [], comboTold = false;

    // 1 none, 2 (up to x2), 3 (to x3), 4: Green has art for three speeds.
    function speedIcon(speed) { return speed <= 1 ? 1 : speed <= 2 ? 2 : speed <= 3 ? 3 : 4; }

    function hear() {
        // A lower score (a restart, a jump back) shows at once.
        Wd.on("play.score", function(score) {
            if (score <= queued) {
                scores = [];
                Wd.call("SetScore", score);
            } else scores.push({ due: tick + LAG, score: score });
            queued = score;
        });
        Wd.on("play.combo", function(combo) {
            comboTold = true;
            Wd.call("SetComboCount", combo);
        });
        // Told at every judged note, changed or not (a miss on a combo of 0).
        Wd.on("note.judged", function() {
            if (!comboTold) Wd.call("SetComboCount", Wd.get("play.combo"));
            comboTold = false;
        });
        Wd.on("drum.hit", function(side, part) {
            if (Wd.get("play.drumLightsOff") != true) Wd.call("SetTaikoHit", side + (part == "don" ? "_don" : "_katsu"));
        });
        _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
            tick++;
            while (scores.length > 0 && scores[0].due <= tick) Wd.call("SetScore", scores.shift().score);
        };
    }

    // Traced: 1 the left player, 2 the right one alone, 3 for two.
    Wd.on("screen.ready", function() {
        var side = Wd.get("player.side"), dan = Wd.has("dan.rank");
        Wd.call("SetEntryType", Wd.get("play.lanes") == 2 ? 3 : side + 1);
        if (Wd.get("play.gaugeShared") == true) Wd.call("SetWaiwai", true);
        Wd.call("SetPlaySide", side);
        Wd.call("SetCourse", dan ? "dani" : COURSES[Wd.get("play.course")]);
        if (dan) Wd.call("SetDani");
        Wd.call("SetSpeed", speedIcon(Wd.get("player.speed")));
        Wd.call("SetDoron", Wd.get("player.doron"));
        Wd.call("SetAbekobe", Wd.get("player.abekobe"));
        Wd.call("SetRandomLevel", Wd.get("player.random"));
        Wd.call("SetSeriousMode", Wd.get("player.shinuchi"));
        if (!hearing) hear();
        hearing = true;
    });
})();
