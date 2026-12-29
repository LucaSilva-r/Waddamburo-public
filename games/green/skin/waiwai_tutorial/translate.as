// Waiwai's how-to-play movie. It asks for sounds by its own numbers, says AllFinish at its end and asks itself whether its
// time is up. From traces of the game.
(function() {
    var tutorial = Green.tutorial();
    tutorial.AllFinish = function() { _global.isAllEnd = true; };
    tutorial.PlayVO = function(id) { if (id >= 0 && id <= 5) Wd.request("sound.play", "VO_WAIATTR#" + (id == 0 ? 0 : id + 1)); };
    tutorial.PlaySE = function(id) {
        if (id >= 0 && id <= 14) Wd.request("sound.play", "SE_WAITUTOR#" + (id < 9 ? id : id < 13 ? id + 1 : id == 13 ? 15 : 17));
    };
    Wd.on("screen.ready", function() { Wd.call("Start"); });
})();
