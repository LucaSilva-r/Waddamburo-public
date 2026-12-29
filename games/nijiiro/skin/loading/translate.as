// The loading screens over the switch between two others (loading*.nulm): "in" plays to "stop" (closed), "out" to "end". The
// one before a song shows its title and a tip, a dan course's its crest; the black ones have no fields.
(function() {
    var TIPS = 24; // the word list's tips001 on; some releases have fewer

    // "song_title": the field song_title_text of the clip song_title_mc.
    function set(name, text) { Nijiiro.write(_root[name + "_mc"][name + "_text"], text); }
    function hide(name) { if (_root[name] != undefined) _root[name]._visible = false; }

    function tip() {
        for (var tries = 0; tries < 50; tries++) {
            var number = Math.floor(Math.random() * TIPS) + 1, text = Nijiiro.word("tips0" + (number < 10 ? "0" : "") + number);
            if (text.length > 0) return text;
        }
        return "";
    }

    Wd.on("transition.phase", function(phase) {
        if (phase == undefined) return;
        if (phase == "reveal") {
            // Played on, not a seek of the whole movie's clips: what was set on them below stays.
            _root.gotoAndPlay("out");
            return;
        }
        _root.gotoAndPlay("in");
        if (Wd.has("dan.rank")) {
            var rank = Wd.get("dan.rank");
            _root.dani_rank.gotoAndStop(rank >= 6 && rank <= 10 ? (11 - rank) + "kyuu" : rank >= 11 && rank <= 24 ? (rank - 10) + "dan" : "gaiden");
            hide("save_caution");
            return;
        }
        var title = Wd.get("transition.title") == true;
        set("song_title", title && Wd.has("song.title") ? Wd.get("song.title") : "");
        set("song_sub_title", title && Wd.has("song.subtitle") ? Wd.get("song.subtitle") : "");
        set("song_ruby", "");
        hide("description");
        hide("washhands");
        hide("tips_title_mc");
        hide("enso_skip_on");
        if (_root.tips_mc != undefined) {
            _root.tips_mc.tips_text._textStyle = "loading-tip";
            _root.tips_mc.tips_text.text = tip();
        }
    });
})();
