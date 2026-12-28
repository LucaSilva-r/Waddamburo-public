// The end of a credit (shop_gameover.lm, and a dan course's dani_gameover.lm). To a guest the movie recommends a card
// first. From traces of the game.
(function() {
    var asked = false;
    var ready = false;

    // SetPlayerBasicData(player, joined, has a card)
    function tellPlayers() {
        if (asked && ready)
            for (var d = 1; d <= 2; d++)
                Wd.call("SetPlayerBasicData", d - 1, Wd.get("player.joined", d) == true, Wd.get("player.guest", d) == false);
    }

    function voice(group, cue) { if (group == 0 && cue == 100) Wd.request("sound.play", "VO_GAMEOVER#0"); }

    _global.Lumen = {
        GetPlayerInfo_Gameover: function() { asked = true; tellPlayers(); },
        IsReady_Gameover: function() { return Wd.get("gameover.waiting") ? 0 : 1; },
        LumenTerminate_Gameover: function() { _global.isAllEnd = true; },
        RequestBGMGOver: function() { Wd.request("screen.music", "JINGLE_GOVER", true); },
        RequestSE: function(group, cue) { if (group == 0 && cue == 100) Wd.request("sound.play", "SE_GAMEOVER#0"); },
        RequestVoice: voice,
        RequestVO: voice
    };

    Wd.on("screen.ready", function() {
        ready = true;
        // After the medal screen no card is recommended, and its music goes on.
        if (!Wd.get("gameover.waiting")) Wd.request("screen.music", "JINGLE_CARDRECOM");
        tellPlayers();
    });
})();
