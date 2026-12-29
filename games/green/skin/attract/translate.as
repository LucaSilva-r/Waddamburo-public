// The attract loop's screens (logo_namco, title, keikoku). They ask through ExternalInterface.call("Command", name, ...).
// From traces of the game.
(function() {
    var track;
    _global.Lumen = {}; // the title waits for its music only when there is one
    flash.external.ExternalInterface.call = function(command, name, value) {
        if (command != "Command") return;
        if (name == "End") _global.isAllEnd = true;
        else if (name == "AssignStream") track = value;
        else if (name == "IsReadyStream") return true;
        else if (name == "PlayStream" && track != undefined) Wd.request("screen.music", track, true);
        else if (name == "SEPlay" && value >= 0) Wd.request("sound.play", "SE_ATTRACT#" + value);
        else if (name == "VOPlay" && value >= 0) Wd.request("sound.play", "VO_ATTRACT#" + value);
        return 1;
    };
})();
