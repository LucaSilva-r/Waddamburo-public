// The card prompt of the attract loop and the entry (indicator/msg_banapass). Home has no card reader, and the entry's
// buttons stand there.
(function() {
    var shown;
    Wd.on("screen.told", function() {
        var screen = Wd.get("screen.name");
        if (screen == shown) return;
        shown = screen;
        _root._visible = Wd.get("app.arcade") && (screen == "attract" || screen == "title" || screen == "entry");
        Wd.call("SetScene", screen == "entry" ? 1 : 0);
        Wd.call("SetOnline", screen == "boot" ? 0 : 1);
        Wd.call("SetCamera", 0);
        Wd.call("SetBncoin", 0); // White has none
        Wd.call("SetBurst", false, 0);
    });
})();
