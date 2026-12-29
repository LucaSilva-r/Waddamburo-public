// The network icon over every screen (indicator/network_icon).
Wd.on("network.state", function(state) {
    if (state == undefined) return;
    var warning = state == "checking" || state == "noToken" || state == "unauthorized";
    Wd.call("SetType", state == "online" ? 0 : warning ? 1 : 2); // good, warning, disconnected
});
