// What several of Nijiiro's enso movies need alike, for their translators: runs before each of them. The game drove these
// movies from its program; none has a callback, so a translator plays their labels.
_global.Nijiiro = {
    // A text of the game's word list, its %s the number given.
    word: function(key, number) {
        var text = Wd.word(key);
        if (text == undefined) return "";
        return number == undefined ? text : text.split("%s").join(String(number));
    },

    // A field's text: there once its clip has played to it, its word once the game's list is read.
    write: function(field, text) { if (field != undefined && field.text != text) field.text = text; },

    // No link to the server (the network icon's cross).
    offline: function() {
        var state = Wd.get("network.state");
        return state != "none" && state != "online" && state != "checking" && state != "noToken" && state != "unauthorized";
    },

    // A dan requirement as the game words it: "34 or more", "Less than 8", "100% or higher".
    requirement: function(type, target) {
        var key = type == "soul_gauge" ? "requirement_soul_gauge_pre" : type == "bads" || type == "oks" ? "requirement_less_than_pre"
            : "requirement_or_higher_pre";
        return Nijiiro.word(key, target).split("%%").join("%");
    },

    // The movies' own words are pictures by language, a label for each.
    language: function() { return Wd.get("app.language") == "ja" ? "jpn" : "en_us"; },

    // The course's steps: where the combo counter first shows, turns silver, turns gold.
    comboSteps: function() {
        var course = Wd.get("play.course");
        return course == "easy" || course == "normal" ? [5, 10, 30] : course == "hard" ? [10, 30, 50] : [10, 50, 100];
    },

    // A counter with a set of digits for each length: digit1_1; digit10_1 (the ones), digit10_2; digit100_1 to 3.
    count: function(clip, value) {
        var digits = String(value), sets = ["digit1_", "digit10_", "digit100_"];
        for (var set = 0; set < 3; set++)
            for (var i = 1; i <= set + 1; i++) {
                var digit = clip[sets[set] + i];
                digit._visible = set + 1 == digits.length;
                if (digit._visible) digit.gotoAndPlay("number_" + digits.charAt(digits.length - i));
            }
    },

    // A long note's stage by its hits left: 5 untouched to 1 nearly burst.
    stage: function(left, hits) { return hits > 0 ? Math.min(Math.max(Math.ceil(5 * left / hits), 1), 5) : 5; }
};
