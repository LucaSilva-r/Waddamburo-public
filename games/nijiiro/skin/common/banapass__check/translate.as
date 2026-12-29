// The card reader's icon, on a cabinet's title and entry (banapass__check.nulm): whether it takes cards.
(function() {
    var shown;
    _root._visible = false;
    Wd.on("screen.told", function() {
        var screen = Wd.get("screen.name"), state = Wd.get("card.ready") ? "ok" : "ng";
        _root._visible = Wd.has("card.ready") && (screen == "title" || screen == "entry");
        if (state != shown) _root.gotoAndPlay(shown = state);
        Nijiiro.write(_root[state + "_instance"].text_message, Nijiiro.word(state.toUpperCase()) || state.toUpperCase());
    });
})();
