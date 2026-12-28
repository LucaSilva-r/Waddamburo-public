// The combo on the drum (combo_number.nulm): from the course's first step on, silver and gold from the next two.
(function() {
    var CLIPS = ["mc_digit1", "mc_digit10", "mc_digit100", "mc_digit1000"];
    _root._visible = false;
    _root.text.text_combo.text = Nijiiro.word("combo");
    Wd.on("play.combo", function(combo) {
        var steps = Nijiiro.comboSteps(), i;
        _root._visible = combo >= steps[0];
        if (!_root._visible) return;
        var level = combo >= steps[2] ? "level3" : combo >= steps[1] ? "level2" : "level1", digits = String(combo);
        _root.combo_num.gotoAndStop(level);
        var number = _root.combo_num["combo_" + level];
        for (i = 0; i < 4; i++) number[CLIPS[i]]._visible = i == digits.length - 1;
        // digit_0 is the ones.
        for (i = 0; i < digits.length; i++)
            number[CLIPS[digits.length - 1]]["digit_" + i].gotoAndPlay("number_" + digits.charAt(digits.length - 1 - i));
    });
})();
