// The kusudama (action_kusudama.lm): one ball, whose quota both drums add to and both count down.
(function() {
    var HIGH = 0, MISS = 2;

    function hear(d) {
        var count = 0; // as the movie has it from this drum: AddNorma told it, so only a change is sent
        Wd.on("kusudama.started", function(hits, goGo) {
            Wd.call("AddNorma", hits);
            Wd.call("SetGogoTime", goGo);
            count = hits;
        }, d);
        Wd.on("play.kusudama", function(left) {
            if (left == undefined) count = 0;
            else if (left > 0 && left != count) {
                count = left;
                Wd.call("SetCount", left);
            }
        }, d);
        Wd.on("kusudama.ended", function(popped) { Wd.call("EndResult", popped ? HIGH : MISS); }, d);
    }
    hear(1);
    hear(2);

    // Traced: once a player, whose number is how many are on this ball.
    Wd.on("screen.ready", function() {
        var players = Wd.get("play.kusudamaPlayers");
        for (var i = 0; i < Wd.get("play.lanes"); i++) {
            Wd.call("SetPlayerNum", players);
            Wd.call("SetWaiWai", Wd.has("play.voltageNorma"));
        }
    });
})();
