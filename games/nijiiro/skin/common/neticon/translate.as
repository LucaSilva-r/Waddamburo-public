// The network icon (neticon.nulm), none without a server.
(function() {
    var shown;
    _root._visible = false;
    Wd.on("screen.told", function() {
        var state = Wd.get("network.state");
        if (state == shown) return;
        shown = state;
        _root._visible = state != "none";
        if (state == "none") return;
        _root.allnet_icon_instance.gotoAndPlay(state == "online" ? "ok" : Nijiiro.offline() ? "ng" : "warning");
    });
})();
