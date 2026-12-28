// AI battle's score board (score_board.nulm): each side's counts this section.
(function() {
    var ROWS = [["number_ryo_mc", "ai.good"], ["number_ka_mc", "ai.ok"], ["number_huka_mc", "ai.bad"], ["number_renda_mc", "ai.rolls"]];
    var BOARDS = [_root.board_don_mc, _root.board_ai_mc];

    function show(clip, value) {
        if (value == undefined || clip.shown == value) return;
        clip.shown = value;
        var digits = String(Math.min(value, 9999));
        clip.gotoAndStop("fig_" + digits.length);
        for (var i = 0; i < digits.length; i++)
            clip["digit_" + i].gotoAndPlay("number_" + digits.charAt(digits.length - 1 - i));
    }
    Wd.on("screen.ready", function() {
        for (var i = 0; i < 2; i++) BOARDS[i].lang_label.gotoAndStop(Nijiiro.language());
    });
    Wd.on("ai.counted", function(side) {
        for (var i = 0; i < ROWS.length; i++) show(BOARDS[side - 1][ROWS[i][0]], Wd.get(ROWS[i][1], side));
    });
})();
