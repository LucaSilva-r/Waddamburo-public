// Waiwai's results (waiwai_result.lm): the shared gauge, the duet percentage, a comment and the rare notes; the movie
// then plays by itself, asking for sounds and motions. From traces of the game.
(function() {
    var EFFECTS = { s2: 0, s3: 1, s4: 3, s5: 4, s6: 6, s8: 10, s9: 12, s10: 13, s11: 17, s12: 18 };
    var VOICES = { s1: 2, s2: 4, s6: 13 };
    // The comments: 70 sentences, 10 for a bad play, 30 for a fair one (normal and good) and 30 for an excellent one.
    // ponytail: where a rating starts (the movie words the gauge at 35 and 50) and how normal and good share theirs are guesses.
    var FIRST = [0, 10, 25, 40];
    var COUNT = [10, 15, 15, 30];
    var sentence = 0;

    function play(bank, cue) { if (cue != undefined) Wd.request("sound.play", bank + "#" + cue); }

    _global.Lumen = {
        PlaySE: function(id) { play("SE_WAIRSLT_COLLABO_00", EFFECTS["s" + id]); },
        PlayVO: function(id) { play("VO_WAIRSLT_COLLABO_00", id == 9 ? 14 + sentence : VOICES["s" + id]); }, // 9: the comment, read out
        SetMotion: Green.motion,
        AllFinish: function() { _global.isAllEnd = true; }
    };

    Wd.on("screen.ready", function() {
        var gauge = Wd.get("result.waiwaiGauge");
        var rating = gauge >= 50 ? 3 : gauge >= 35 ? 2 : gauge >= 20 ? 1 : 0;
        var comment = Math.floor(Math.random() * COUNT[rating]);
        sentence = FIRST[rating] + comment;
        Wd.request("result.comment", sentence);
        Wd.call("SetGaugeType", 1, gauge);
        Wd.call("SetDuetPercent", Wd.get("result.duet"));
        Wd.call("SetRevive", false);
        Wd.call("SetMsgType", rating, comment);
        Wd.call("SetMsgDisp", true);
        var notes = 0;
        while (Wd.has("result.rareHit", notes)) notes++;
        Wd.call("SetRareOnpNum", notes);
        for (var i = 0; i < notes; i++) Wd.call("SetHitRareOnp", i, Wd.get("result.rareHit", i));
    });
})();
