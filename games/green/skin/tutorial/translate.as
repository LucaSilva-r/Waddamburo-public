// The how-to-play movie (tutorial.lm): it runs itself (ten scenes, five rim hits skip) and ends with _global.isAllEnd.
// From traces of the game.
(function() {
    var kusudama = false; // hit already
    // SE_REQUEST's ids: the movie's SE_DON, SE_KATSU, SE_SIDEBODY, CLEAR, BALOON, KUSUDAMA, BURN (3 and 6 follow the pattern).
    var EFFECTS = ["SE_COM#0", "SE_COM#3", "SE_HOWTOPLAY#0", "SE_HOWTOPLAY#1", "SE_HOWTOPLAY#2", "SE_HOWTOPLAY#3", "SE_HOWTOPLAY#4"];

    _global.LumenMethod = {
        SE_REQUEST: function(group, id) { if (EFFECTS[id] != undefined) Wd.request("sound.play", EFFECTS[id]); },
        VOICE_REQUEST: function(group, id) { if (id > 0) Wd.request("sound.play", "VO_HOWTOPLAY#" + (id - 1)); },
        NOTIFY_EXIT: function() {}
    };

    function don(once, loop) { Wd.request("don.motion", once, loop, 1); }

    // Don-chan stands in the lane's marker, or in the balloons' larger one.
    function lane() { Wd.request("don.stand", "don1p", "gameplay"); }

    // ponytail: only the left Don-chan (the traced one player); a right drum's tutorial is untraced.
    flash.external.ExternalInterface.call = function(name, player, trigger) {
        if (name != "DonTrig") return;
        if (trigger == 17) { // a balloon hit
            Wd.request("don.stand", "don1pM", "balloon");
            don("don_balloon_loop", "don_balloon_nobeat");
        }
        else if (trigger == 18) don("don_balloon_success", "don_balloon_nobeat");
        else if (trigger == 20) don("don_balloon_failure", undefined);
        else if (trigger == 21) { // a kusudama hit
            Wd.request("don.stand", "don1pM", "kusudama");
            don(kusudama ? "don_kusu1P_loop" : "don_kusu1P_in", "don_kusu1P_nobeat");
            kusudama = true;
        }
        else if (trigger == 23) { // it opens
            kusudama = false;
            lane();
            don(undefined, "don_normal");
        }
    };

    Wd.on("screen.ready", function() {
        lane();
        don(undefined, "don_normal");
        Wd.call("SetPlayerStatus", Wd.get("player.joined", 1), Wd.get("player.joined", 2));
        Wd.request("sound.play", "VO_HOWTOPLAY#0"); // the game's own, as the movie loads
    });
})();
