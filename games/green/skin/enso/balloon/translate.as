// The balloon over Don-chan (action_fusen_1p.lm).
(function() {
    // Its opening timeline makes the number's clip two frames after 'start': it is played on before the count is set
    // (play.balloon, right after), which only draws on a clip that is there.
    Wd.on("balloon.started", function() {
        Wd.call("Reset");
        Wd.call("SetGekiRendaCount", 0);
        _root.nextFrame();
        _root.nextFrame();
        _root.play();
    });
    // Hits left; the burst itself is told by balloon.ended, never as 0.
    Wd.on("play.balloon", function(left) { if (left > 0) Wd.call("SetGekiRendaCount", left); });
    Wd.on("balloon.ended", function(popped) { Wd.call("GekiRendaEnd", popped ? 0 : 1); });
})();
