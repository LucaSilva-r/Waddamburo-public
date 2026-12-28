// The timer (indicator/time_counter): it counts by itself once started. From traces of the game.
(function() {
    var screen;

    function hideUnlessShown() {
        if (Wd.get("timer.shown") == false) Wd.call("SetVisible", false);
    }

    Wd.on("screen.ready", function() {
        screen = Wd.get("screen.name");
        Wd.call("SetMusicNum", 0);
        if (screen == "entry") {
            Wd.call("SetTime", 50);
            Wd.call("SetShadow", true);
        } else if (screen == "select") {
            Wd.call("SetTime", 100);
            // Which song comes next: art for 1 to 4, red for the last. Home's endless credit stays on 1.
            Wd.call("SetFinalStage", Wd.get("song.finalStage") == true);
            Wd.call("SetMusicNum", Wd.has("song.stage") ? Wd.get("song.stage") : 1);
            Wd.call("SetVisible", true);
        } else if (screen == "result") {
            // The reward shop, after the results.
            Wd.call("SetTime", 100);
            Wd.call("SetVisible", false); // fades in as it starts
        } else if (screen == undefined) Wd.call("SetShadow", true); // over a paused song
        hideUnlessShown();
    });
    Wd.on("timer.start", function(seconds) {
        if (screen == "result") Wd.call("Tween_FadeIn");
        else if (screen == undefined) Wd.call("SetVisible", true);
        if (Wd.get("timer.frozen") == true) {
            Wd.call("SetTime", seconds);
            Wd.call("Stop");
        } else Wd.call("Start", seconds, true);
        hideUnlessShown();
    });
    Wd.on("timer.stop", function() { Wd.call("Stop"); });
    Wd.on("timer.pause", function(on) { Wd.call(on ? "Pause" : "Resume"); });
})();
