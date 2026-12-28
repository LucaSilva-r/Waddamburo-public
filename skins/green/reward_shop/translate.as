// Don Medals and the reward shop (reward_shop.lm), both scenes: a credit's medals and rewards, shown by themselves, and the
// season's goods to buy for 100 seconds. From traces of the game.
(function() {
    var SECONDS = 100;
    // The movie's own sound numbers; the first argument is the player, both hear the same but for the costume change.
    var EFFECTS = {
        s0: "SE_COM#1", s1: "SE_COM#4", s2: "SE_COM#7", // don, ka, cancel
        s3: "SE_COM#13", // the last seconds
        s4: "SE_COM#19", s5: "SE_COM#20", // 1P's, 2P's costume change
        s8: "SE_GOHOBI#2", s9: "SE_GOHOBI#4", // the medal card in, the count
        s12: "SE_GOHOBI#9", s13: "SE_GOHOBI#10", s16: "SE_GOHOBI#13" // the shop opens, the slider, complete
    };
    var VOICES = {s0: "VO_GOHOBI#0", s2: "VO_GOHOBI#3", s3: "VO_GOHOBI#4", s5: "VO_GOHOBI#7"}; // reward time, the shop opens, buy it?, all bought
    // The fills the movie asks for by number, 1P's then 2P's.
    var PICTURES = {f6: ["detail_name_1p", "name"], f7: ["detail_name_2p", "name"], f8: ["detail_icon_1p", "icon"], f9: ["detail_icon_2p", "icon"],
        f10: ["detail_songname_1p", "title"], f11: ["detail_songname_2p", "title"]};

    var shop, playing;
    var ticks = -1, paused = false;       // the shop's time, once it runs
    var dressing = -1, dressed = [true, true]; // a costume being put on; each Don-chan wears its player's own look
    var spent = [0, 0], buyer, answerIn = -1, answer;
    var endIn = -1;

    function play(id) { if (id != undefined) Wd.request("sound.play", id); }
    function music(track) {
        if (track != playing) Wd.request("screen.music", track);
        playing = track;
    }
    function secondsLeft() { return Math.max(0, SECONDS - (ticks < 0 ? 0 : Math.floor(ticks / 60))); }
    function nothing() {}

    var asked = {
        IsReady: function() { return 1; },
        RequestSE: function(player, id) { play(EFFECTS["s" + id]); },
        RequestVO: function(player, id) { play(VOICES["s" + id]); },
        SetMotion: Green.motion,
        // The medals' last frame stays up for the two seconds the game took to go on; the shop just ends.
        NotifyEndSequence: function() { endIn = shop ? 0 : 120; },
        StartTimer: function() {
            ticks = 0;
            Wd.request("timer.run", true);
        },
        PauseTimer: function() {
            paused = true;
            Wd.request("timer.run", false);
        },
        ResumeTimer: function() {
            paused = false;
            Wd.request("timer.run", true);
        },
        GetSecTimer: secondsLeft,
        IsTimeup: function() { return ticks >= 0 && secondsLeft() <= 0; },
        UpdateFillrect: function(slot, type, id) {
            var picture = PICTURES["f" + slot];
            if (picture != undefined) Wd.request("shop.picture", picture[0], picture[1], type, id);
        },
        // The good under the cursor: a costume (3, 4, 5) is worn, alone; a song (1) or a drum sound (2) plays in the music's place. True: his
        // looks change, and the movie waits for FinishCostumeLoad.
        UpdatePreview: function(player, type, id) {
            music(type == 1 || type == 2 ? undefined : "JINGLE_GOHOBI");
            Wd.request("shop.preview", player + 1, type, id);
            var costume = type >= 3 && type <= 5;
            if (!costume && dressed[player]) return false;
            dressed[player] = !costume;
            dressing = player;
            return true;
        },
        SendShopServer: function(player, no) {
            buyer = player == 1 ? 1 : 0;
            Wd.request("shop.buy", buyer + 1, no);
        },
        IsReady_Gameover: function() { return false; },
        SetPlayerBasicData: nothing, ShopStart: nothing, GetPlayerInfo_Gameover: nothing, AllStopSoundCheck: nothing, Apply: nothing,
        SelectCommonSound: nothing, NotifyChangeCostumeEffect: nothing, SetIndicator: nothing
    };
    _global.Lumen = asked;

    // The medals: those at the opening (the movie shows them less what was spent), and spent so far.
    function medals(player) { Wd.call("UpdateMedal", Wd.get("shop.medals", player + 1), spent[player]); }

    Wd.on("shop.answer", function(left) {
        medals(buyer);
        answer = left == undefined ? 1 : 0; // ponytail: 1 for a refusal is assumed (the movie knows OK 0, NG, OFFLINE)
        answerIn = 1;
        if (left == undefined) return;
        spent[buyer] = Wd.get("shop.medals", buyer + 1) - left;
        medals(buyer);
        play("SE_GOHOBI#12");
        play("VO_GOHOBI#6");
        answerIn = 219; // the dialog closes once the voice is over
    });

    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (ticks >= 0 && !paused && Wd.get("timer.frozen") != true) ticks++;
        if (dressing >= 0) {
            Wd.call("FinishCostumeLoad", dressing);
            dressing = -1;
        }
        if (answerIn > 0 && --answerIn == 0) {
            play("SE_COM#29");
            Wd.request("shop.answered");
            Wd.call("ResponseServer", answer);
        }
        if (endIn >= 0 && endIn-- == 0) _global.isAllEnd = true;
    };

    function goods() {
        for (var i = 0; Wd.has("shop.goodNo", i); i++) {
            var no = Wd.get("shop.goodNo", i);
            Wd.call("PushGoods", no, Wd.get("shop.goodType", i), Wd.get("shop.goodId", i), Wd.get("shop.goodPrice", i));
            Wd.call("SetAcquiredGoods", no, Wd.get("shop.goodOwned", i * 2), Wd.get("shop.goodOwned", i * 2 + 1));
            if (!Wd.has("shop.goodGenre", i)) continue;
            Wd.call("SetGenreGoods", Wd.get("shop.goodGenre", i));
            Wd.call("SetStarGoods", Wd.get("shop.goodStars", i * 4), Wd.get("shop.goodStars", i * 4 + 1), Wd.get("shop.goodStars", i * 4 + 2),
                Wd.get("shop.goodStars", i * 4 + 3));
        }
    }

    // SetPlayerEnter picks the player the next calls are for.
    function player(d) {
        var joined = Wd.get("player.joined", d) == true, card = joined && Wd.has("shop.medals", d);
        Wd.call("SetPlayerEnter", d - 1, joined, card);
        if (!card) return;
        if (!shop) Wd.call("SetPlayerBonus", Wd.get("shop.bonusDay"), Wd.get("shop.bonusWeek"), Wd.get("shop.bonusMonth"));
        Wd.call("SetPlayerMedal", Wd.get("shop.medals", d), Wd.get("shop.medalCap"), 0, shop ? 0 : Wd.get("shop.medalsPaid"));
    }

    Wd.on("screen.ready", function() {
        shop = Wd.get("shop.open") == true;
        music(shop ? "JINGLE_GOHOBI" : "JINGLE_SOGO2");
        Wd.call("Settings", shop ? 1 : 0, Wd.get("shop.season"));
        Wd.call("Telop", Wd.get("shop.telop"));
        if (shop) goods();
        // An empty drum first (traced).
        var first = Wd.get("player.joined", 1) == true && Wd.get("player.joined", 2) != true ? 2 : 1;
        player(first);
        player(3 - first);
        for (var i = 0; Wd.has("shop.rewardType", i); i++) Wd.call("PushReward", Wd.get("shop.rewardType", i), Wd.get("shop.rewardId", i));
    });
})();
