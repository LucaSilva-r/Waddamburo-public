// A dan course's results (dani_result.lm): the movie animates by itself once it has the course's numbers, asking for
// Don-chan's motions and for sounds, and ends with _global.isAllEnd. From traces of the game.
(function() {
    var COURSES = { easy: 0, normal: 1, hard: 2, oni: 3, ura: 4 };
    var EXAMS = { soul_gauge: 0, goods: 1, oks: 2, bads: 3, combo: 4, hits: 5, score: 6, rolls: 7 };
    var LEVELS = { failed: 0, red: 1, gold: 2 };
    // 2 and 26 (waiting for the player's don, and that don) are by their names: the traced players skipped past them.
    var EFFECTS = { s0: "SE_TOTAL#36", s1: "SE_TOTAL#38", s2: "SE_TOTAL#39", s3: "SE_TOTAL#40", s4: "SE_TOTAL#44", s5: "SE_TOTAL#45",
        s6: "SE_TOTAL#46", s7: "SE_TOTAL#47", s8: "SE_TOTAL#48", s9: "SE_TOTAL#50", s11: "SE_TOTAL#56", s25: "SE_TOTAL#82", s26: "SE_COM#0" };
    var VOICES = { s1: "VO_RESULT#21", s2: "VO_RESULT#22", s13: "VO_TOTAL#48" };

    function play(sound) { if (sound != undefined) Wd.request("sound.play", sound); }

    // Nothing is sent to a server here, so the movie's other calls (waiting for it, a new plate) need no answer.
    flash.external.ExternalInterface.call = Green.externalMotion;
    _global.LumenMethod = {
        SE_REQUEST: function(group, cue) { play(EFFECTS["s" + cue]); },
        VOICE_REQUEST: function(group, cue) { play(VOICES["s" + cue]); },
        IS_END_CHANGE_COSTUME: function() { return true; }
    };

    Wd.on("screen.ready", function() {
        var d = Wd.has("result.score", 2) ? 2 : 1;
        var played = Wd.get("dan.songsPlayed");
        Wd.call("SetPlayerEntry", 0);
        Wd.call("SetDaniCurrent", Wd.get("dan.level"));
        Wd.call("SetSongPlayCount", played);
        for (var i = 0; Wd.has("dan.songCourse", i); i++) {
            Wd.call("SetGenre", i, Wd.get("dan.songGenre", i));
            Wd.call("SetCourse", i, COURSES[Wd.get("dan.songCourse", i)]);
            Wd.call("SetStar", i, Wd.get("dan.songStars", i));
        }
        for (var s = 0; Wd.has("dan.songCourse", s); s++) {
            var counted = Wd.has("dan.songGood", s);
            Wd.call("SetRyo", s, counted ? Wd.get("dan.songGood", s) : 0);
            Wd.call("SetKa", s, counted ? Wd.get("dan.songOk", s) : 0);
            Wd.call("SetFuka", s, counted ? Wd.get("dan.songBad", s) : 0);
            Wd.call("SetRenda", s, counted ? Wd.get("dan.songRolls", s) : 0);
        }
        Wd.call("SetScore", Wd.get("result.score", d));
        Wd.call("SetCombo", Wd.get("result.maxCombo", d));
        Wd.call("SetBeats", Wd.get("result.good", d) + Wd.get("result.ok", d) + Wd.get("result.rolls", d));
        Wd.call("SetGauge", Math.floor(Wd.get("result.gauge", d) * 50 + 0.000001));
        Wd.call("SetDaniLevel", Wd.get("dan.rank") + 1);
        Wd.call("SetMedleyCourse", 3);
        // Three places: the missed ones first. A requirement of each song's own is shown as the songs' together.
        var shown = 0;
        for (; shown < 3 && Wd.has("dan.exam.order", shown); shown++) {
            var exam = Wd.get("dan.exam.order", shown);
            Wd.call("SetAchieveType", shown, EXAMS[Wd.get("dan.exam.type", exam)]);
            Wd.call("SetAchieveSuccess", shown, Wd.get("dan.exam.sum", exam));
            Wd.call("SetAchieve", shown, Wd.get("dan.exam.value", exam));
        }
        Wd.call("SetAchieveCount", shown);
        Wd.call("SetLevelUp", false);
        Wd.call("SetDaniPlate", false);
        Wd.call("SetResultLevel", LEVELS[Wd.get("dan.passed")]);
        Green.nameBoard(d, 0, "main/name_board");
    });
})();
