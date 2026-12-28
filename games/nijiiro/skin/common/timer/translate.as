// The game's clock counting a paused song back in (timer.nulm). One digit is enough: it starts at 3.
(function() {
    var clock = _root.timer_main_instance.time_count_instance;
    function show(seconds) {
        if (seconds == undefined) return;
        clock.shadow._visible = false;
        clock.counter_instance.gotoAndStop("num1_effect");
        clock.counter_instance.digit0.gotoAndStop("_" + seconds);
        clock.counter_instance.digit0_effect.body.gotoAndStop("_" + seconds);
        clock.counter_instance.digit0_effect.gotoAndPlay("start");
    }
    Wd.on("timer.start", show);
    Wd.on("timer.left", show);
})();
