// The credit line at the bottom (credit.nulm): free play, or the credits put in.
// ponytail: none in gameplay (the game's own placement there is not traced), nor over the online lobby's own bottom line.
(function() {
    var started = false;
    Wd.on("screen.told", function() {
        var screen = Wd.get("screen.name"), text = Wd.get("credits.freePlay") ? Nijiiro.word("credit_freeplay") : Nijiiro.word("credit_coin", Wd.get("credits.count"));
        // (At home the entry's fourth mode board stands there.)
        _root._visible = screen != "play" && screen != "boot" && screen != "online" && !(screen == "entry" && !Wd.get("app.arcade"));
        if (!started) {
            started = true;
            _root.attract_credit_instance.gotoAndPlay("main"); // it slides in once
        }
        Nijiiro.write(_root.attract_credit_instance.credit_text_instance.credit_center_text_instance.text_credit, text);
    });
})();
