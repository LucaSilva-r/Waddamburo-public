// Green's results (result.lm) and AI battle's (result_normal.lm), as their own scripts expect to be driven: they
// animate by themselves once they have each player's numbers, asking for Don-chan's motions and for sounds.
// Everything here was seen in traces of the game unless it says otherwise.
(function() {
    var ai = false;
    var played = [];

    var COURSES = { easy: 0, normal: 1, hard: 2, oni: 3, ura: 4 };

    flash.external.ExternalInterface.call = Green.externalMotion;

    // Sounds come as (group, cue): group 1 or 2 is that player's, 0 both's.
    _global.LumenMethod = {
        VOICE_REQUEST: function(group, cue) {
            // The right player's voices are Katsu-chan's, one after Don-chan's. (2, the new best, by its place among them.)
            if (group > 0 && cue >= 1 && cue <= 8) Wd.request("sound.play", "VO_RESULT#" + (cue * 2 + group - 2));
            else if (group == 0 && (cue == 9 || cue == 10)) Wd.request("sound.play", "VO_RESULT#" + (cue + 8));
        },
        SE_REQUEST: function(group, cue) {
            var sound = "SE_RESULT#";
            if (ai && group == 1) sound = "SE_AIBTL_RSLT#" + (cue + 7);
            // The counting: three a sound, for a lone player, the left and the right one. (3 was never heard.)
            else if (group > 0 && cue >= 0 && cue <= 5 && cue != 3) sound += cue * 3 + (played.length == 2 ? group : 0);
            else if (group == 0 && cue == 6) sound += applause();
            else if (group == 0 && (cue == 7 || cue == 8)) sound += cue + 17; // 8: the ranking's panel
            else return;
            Wd.request("sound.play", sound);
        },
        NotifyCloseNormalResult: function() { Wd.request("result.continue"); }
    };

    // Two players: applause when either cleared, else the lone player's failure.
    function applause() {
        var cleared = false;
        var full = false;
        for (var i = 0; i < played.length; i++) {
            if (Wd.get("result.cleared", played[i])) cleared = true;
            if (Wd.get("result.fullCombo", played[i])) full = true;
        }
        if (!cleared) return 20;
        return full || played.length == 2 ? 22 : 18;
    }

    // 0 failed, 1 nearly (half the clear line or more), 2 cleared, 3 a full gauge.
    function level(d) {
        var gauge = Wd.get("result.gauge", d);
        if (Wd.get("result.cleared", d)) return gauge >= 1 ? 3 : 2;
        return gauge * 2 >= Wd.get("result.gaugeClearLine", d) - 0.000001 ? 1 : 0;
    }

    function tellPlay(d) {
        var p = d - 1;
        Wd.call("SetCourse", p, COURSES[Wd.get("result.course", d)]);
        Wd.call("SetScore", p, Wd.get("result.score", d));
        Wd.call("SetBestScore", p, Wd.has("result.best", d) ? Wd.get("result.best", d) : -10); // -10: a guest
        Wd.call("SetRyo", p, Wd.get("result.good", d));
        Wd.call("SetKa", p, Wd.get("result.ok", d));
        Wd.call("SetFuka", p, Wd.get("result.bad", d));
        Wd.call("SetCombo", p, Wd.get("result.maxCombo", d));
        Wd.call("SetRenda", p, Wd.get("result.rolls", d));
        Wd.call("SetGauge", p, Math.round(Wd.get("result.gauge", d) * 50));
        Wd.call("SetResultLevel", p, level(d));
        Wd.call("SetFullCombo", p, Wd.get("result.fullCombo", d) ? 1 : 0);
        // The movie has art for x2 to x4: each stands for the speeds up to it.
        Wd.call("SetOptionSpeed", p, Math.min(4, Math.max(1, Math.ceil(Wd.get("player.speed", d)))));
        Wd.call("SetOptionDoron", p, Wd.get("player.doron", d));
        Wd.call("SetOptionAbekobe", p, Wd.get("player.abekobe", d));
        Wd.call("SetOptionRandomLevel", p, Wd.get("player.random", d));
        Wd.call("SetOptionShinuchi", p, Wd.get("player.shinuchi", d));
        if (ai) {
            Wd.call("SetFullComboType", 0);
            Wd.call("SetSupportFlag", false);
        }
        // A guest's results have no ranking. A free place is sent as 0 and no name.
        if (!Wd.has("result.rankIn", d)) return;
        for (var rank = 0; rank < 3; rank++) {
            var taken = Wd.has("result.rankName", rank, d);
            Wd.call("SetRanking", p, rank, taken ? Wd.get("result.rankScore", rank, d) : 0, taken ? Wd.get("result.rankName", rank, d) : "");
        }
        Wd.call("SetRankIn", p, Wd.get("result.rankIn", d));
    }

    // What the credit does next, said at the end: 2 the revival, 1 another chance (one of two failed the first song).
    function endMessage() {
        if (Wd.get("result.next") == "revival") return 2;
        return Wd.get("app.arcade") && Wd.get("result.next") == "song" && Wd.get("song.stage") == 1 && played.length == 2
            && Wd.get("result.cleared", 1) != Wd.get("result.cleared", 2) ? 1 : 0;
    }

    Wd.on("screen.ready", function() {
        ai = Wd.get("result.mode") == "ai";
        played = [];
        for (var d = 1; d <= 2; d++) if (Wd.has("result.score", d)) played.push(d);
        if (!ai) Wd.call("SetRunMode", 0);
        Wd.call("SetSongPlayCount", Wd.get("song.stage"));
        Wd.call("SetPlayerStatus", played[0] == 1, played[played.length - 1] == 2);
        if (!ai) Wd.call("SetEndMessage", endMessage());
        for (var i = 0; i < played.length; i++) tellPlay(played[i]);
        for (var b = 0; b < played.length; b++) Green.nameBoard(played[b], b, "board" + (b + 1) + "p/name_board");
    });
})();
