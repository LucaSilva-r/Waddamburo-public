// "1 Play / 4 Songs" beside the card reader's icon (numberofstage.nulm).
(function() {
    var started = false;
    _root._visible = false;
    Wd.on("screen.told", function() {
        var screen = Wd.get("screen.name"), songs = Wd.get("song.stages");
        _root._visible = Wd.has("card.ready") && songs > 0 && (screen == "title" || screen == "entry");
        if (!started && songs > 0) {
            started = true;
            _root.gotoAndPlay("main");
        }
        Nijiiro.write(_root.number_instance.text_oneplay, Nijiiro.word("attract_one_play"));
        Nijiiro.write(_root.number_instance.text_numofstage, Nijiiro.word("attract_numberofstage_pre", songs));
    });
})();
