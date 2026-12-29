// A player's first AI battle: its story, then its how-to-play movie. They are told to start every frame; the second only
// sets _global.isAllTutorialEnd and never asks for the time, so it is closed here. From traces of the game.
(function() {
    var tutorial = Green.tutorial();
    Wd.on("screen.ready", function() {
        Wd.call("SetPlayerJoin", Wd.get("player.joined", 1), Wd.get("player.joined", 2));
        Wd.call("Start");
        _root.createEmptyMovieClip("translatorStart", 99998).onEnterFrame = function() {
            Wd.call("Start");
            if (_global.isAllTutorialEnd || tutorial.IsTimeup()) _global.isAllEnd = true;
        };
    });
})();
