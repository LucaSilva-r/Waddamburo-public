// The revival drum roll (retry_game.lm): told how many hits it asks for, the movie counts them itself, says when they are
// reached and ends with _global.isAllEnd. From traces of the game.
(function() {
    // ponytail: the game sent 7, 100 and 40 across three traced revivals with no visible rule.
    var NORMA = 40;

    flash.external.ExternalInterface.call = function(name, player, once, loop) {
        if (name == "SetDonCameraSuccess") Wd.request("revival.won");
        else Green.externalMotion(name, player, once, loop);
    };
    _global.LumenMethod = {
        SE_REQUEST: function(group, cue) {
            if (group == 1 && cue == 100) Wd.request("sound.play", "ui.don"); // the player's hit
            else if (group == 0 && cue == 101) Wd.request("sound.play", "SE_COM#13"); // the seconds left
            else if (group == 0 && cue < 100) Wd.request("sound.play", "SE_REVIVAL#" + cue);
        },
        VOICE_REQUEST: function(group, cue) { if (group == 0) Wd.request("sound.play", "VO_REVIVAL#" + cue); },
        BGM_START: function() { Wd.request("screen.music", "JINGLE_RENDA"); },
        SOUND_STOP_ALL: function() { Wd.request("sound.stop"); }
    };

    // The right drum's revival was never seen: it is told the left one's.
    Wd.on("screen.ready", function() {
        // The pose Don-chan holds until the movie's first motion.
        for (var player = 0; player < 2; player++) Green.motion(player, 56, 56);
        Wd.call("SetPlayerStatus", true, false);
        Wd.call("SetNorma", NORMA);
        Wd.call("SetHandsColor", 0, 0xF8F0E0);
    });
})();
