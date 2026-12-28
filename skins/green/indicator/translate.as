// The drums' legend at the bottom (indicator/indicator): what each player's drum does now.
(function() {
    Wd.on("screen.ready", function() {
        var select = Wd.get("screen.name") == "select";
        Wd.call("SetScene", select ? 2 : 1);
        for (var player = 0; player < 2; player++) Wd.call("SetType", player, 0);
        if (select) Wd.call("SetType", 0, 2); // on right away (traced)
        for (var drum = 1; drum <= 2; drum++) listen(drum);
    });
    function listen(drum) {
        Wd.on("player.legend", function(legend) { if (legend != undefined) Wd.call("SetType", drum - 1, legend); }, drum);
    }
})();
