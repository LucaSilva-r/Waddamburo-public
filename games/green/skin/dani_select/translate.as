// The dan dojo's course list (dani_select.lm): a board to go back, then the series' courses. From traces of the game.
(function() {
    var BACK = 30; // DaniInfo's: 0 the lowest rank to 24 the highest, 29 a challenge, 30 the way back
    // current = every rank open: the movie hides the top ranks until the one below is passed, a rule of
    // Sorairo's that this game does not keep.
    var EVERY_RANK_OPEN = 25;
    var COURSES = { easy: 0, normal: 1, hard: 2, oni: 3, ura: 4 };
    var EXAMS = { soul_gauge: 0, goods: 1, oks: 2, bads: 3, combo: 4, hits: 5, score: 6, rolls: 7 };
    var MEDALS = { failed: 1, red: 2, gold: 3 }; // 1 has no art
    var BANKS = { b5: "VO_SELECT", b6: "SE_SELECT" };
    var DRUM = { s0: "SE_COM#0", s1: "SE_COM#3", s2: "SE_COM#6" }; // don, ka, the start

    var told = false, keysOf = 0, picked;

    function yes() { return true; }
    function nothing() {}

    _global.Lumen = {
        InitData: yes,
        // Asked each frame until the courses are here; by then the movie has its callbacks.
        IsInitWait: function() {
            if (!told && Wd.has("dojo.count")) tell();
            return told;
        },
        IsReady: yes,
        // ponytail: no countdown here yet (the movie asks for 100 s); add it with the arcade series.
        StartTimer: nothing, StopTimer: nothing, ResumeTimer: nothing,
        GetTimeSec: function() { return 100; },
        IsTimeup: function() { return false; },
        SetIndicator: nothing, NotifyDaniSelect: nothing, NotifyConfirm: nothing,
        RequestFillrect: function(slot, song) { Wd.request("dojo.title", "fillrect_" + slot, song); },
        RequestSE: function(bank, cue) { if (BANKS["b" + bank] != undefined) Wd.request("sound.play", BANKS["b" + bank] + "#" + cue); },
        RequestTaikoSE: function(player, kind) { if (DRUM["s" + kind] != undefined) Wd.request("sound.play", DRUM["s" + kind]); },
        // ponytail: RequestSE_Play reads a course's name aloud (traced bank 83, ids 9-11): silent for now.
        RequestSE_Play: nothing, RequestSE_Stop: nothing,
        SetMotion: Green.motion,
        SetSelectedInfo: function(board) {
            picked = board;
            return true;
        },
        LumenTerminate: function() {
            if (picked > 0) Wd.request("dojo.pick", picked - 1);
            else Wd.request("dojo.pick");
            return true;
        }
    };

    // The movie's keys listen to the left drum alone, whoever plays: they are given to the player's own.
    // Its key manager may come after the courses.
    function assignKeys() {
        var keys = _global.CppConnection.key;
        if (keysOf == 0 || keys.AssignPlayer == undefined) return;
        keys.AssignPlayer(keysOf);
        keys.ReleasePlayer(0);
        keysOf = 0;
    }
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = assignKeys;

    function tell() {
        told = true;
        // The boards recycle: stopping puts each back on its slot, a 125 px jump with new content.
        var boards = _global.BoardContainer.prototype;
        boards.resetOwn = boards.ResetBoards;
        boards.ResetBoards = function() {
            this.resetOwn();
            Wd.request("tween.cut");
        };

        var count = Wd.get("dojo.count"), first = 0;
        while (first < count && !Wd.get("dojo.open", first)) first++;
        var side = Wd.get("player.joined", 2) == true && Wd.get("player.joined", 1) != true ? 1 : 0;
        Wd.call("SetPlayer", side, first < count ? first + 1 : 1, EVERY_RANK_OPEN);
        keysOf = side;
        assignKeys();

        Wd.call("AssignDani", BACK);
        Wd.call("SetDaniStatus", true, 0, 0);
        var song = 0, exam = 0;
        for (var i = 0; i < count; i++) {
            Wd.call("AssignDani", Wd.get("dojo.rank", i));
            Wd.call("SetDaniStatus", Wd.get("dojo.open", i), Wd.get("dojo.notes", i), Wd.has("dojo.medal", i) ? MEDALS[Wd.get("dojo.medal", i)] : 0);
            if (Wd.has("dojo.challenge", i)) Wd.call("SetChallengeID", Wd.get("dojo.challenge", i));
            for (; Wd.get("dojo.songOf", song) == i; song++)
                Wd.call("AssignMusic", song, Wd.get("dojo.songGenre", song), COURSES[Wd.get("dojo.songCourse", song)], Wd.get("dojo.songStars", song));
            for (; Wd.get("dojo.examOf", exam) == i; exam++)
                Wd.call("AssignCondition", EXAMS[Wd.get("dojo.examType", exam)], Wd.get("dojo.examTarget", exam));
        }
    }
})();
