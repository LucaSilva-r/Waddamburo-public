// A dan course's card between songs (between.lm, traced session30): it opens at each song's start. The song's title is drawn
// into next_song_name by the engine.
(function() {
    var SOUNDS = { Start: "SE_GAME#17", Close: "SE_GAME#19", Open: "SE_GAME#20" };
    flash.external.ExternalInterface.call = function(name, movie, moment) {
        if (name == "CallSE") Wd.request("sound.play", SOUNDS[moment] != undefined ? SOUNDS[moment] : "SE_GAME#16");
    };
    Wd.on("dan.songStart", function() { _root.nextsong.gotoAndPlay("start"); });
})();
