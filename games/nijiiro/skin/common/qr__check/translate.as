// The QR camera's icon on a cabinet (qr__check.nulm). ponytail: no QR camera yet, so it says so.
(function() {
    var started = false;
    _root._visible = false;
    Wd.on("screen.told", function() {
        var screen = Wd.get("screen.name");
        _root._visible = Wd.has("card.ready") && (screen == "title" || screen == "entry" || screen == "select");
        if (!started) _root.gotoAndPlay("ng");
        started = true;
        Nijiiro.write(_root.ng_instance.text_message, Nijiiro.word("NG") || "NG");
    });
})();
