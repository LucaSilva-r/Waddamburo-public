// The helping hand's window as the song opens, then its reminder (papamama.nulm), which goes round from "loop".
(function() {
    var before = 0;
    _root._visible = false;
    _root.window.window_title_mc.window_title_text.text = Nijiiro.word("enso_papamama_window_title");
    _root.window.window_text_mc.window_text.text = Nijiiro.word("enso_papamama_window_text");
    _root.text_mc.text_.text = Nijiiro.word("enso_papamama_text");
    Wd.on("player.support", function(on) {
        _root._visible = on == true;
        before = 0;
        if (on == true) _root.gotoAndPlay(1);
        else _root.stop();
    });
    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (_root._visible && _root._currentframe < before) _root.gotoAndPlay("loop");
        before = _root._currentframe;
    };
})();
