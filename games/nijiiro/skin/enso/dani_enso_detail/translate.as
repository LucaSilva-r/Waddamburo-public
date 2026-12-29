// A dan course's requirements over its play (dani_enso_detail.nulm): a row each, with its name, what it asks for, a bar and a
// number. The gauge has a bar of its own (tamashii_gauge).
(function() {
    var ROWS = 3, WORDS = { goods: "ryo", oks: "ka", bads: "fuka", hits: "total_hit", rolls: "renda" };
    // A requirement counted song by song: its big bar has faded out, and the new song's in, from these frames on.
    var NEXT_SONG = { 2: 75, 3: 160 };
    var LAYERS = ["score_back_mc", "score_front_mc", "score_add_mc"];
    var song = 1, ended = [], changed = false;

    function read(i) {
        return { type: Wd.get("dan.exam.type", i), value: Wd.get("dan.exam.value", i), target: Wd.get("dan.exam.target", i),
            gold: Wd.get("dan.exam.gold", i), possible: Wd.get("dan.exam.possible", i) };
    }
    // Told before the next song's targets: the last one's numbers move to its small bar.
    Wd.on("dan.song", function(now) {
        if (now == undefined || now == song) return;
        song = now;
        for (var i = 0; i < Wd.get("dan.exam.count"); i++)
            if (Wd.get("dan.exam.perSong", i)) ended[i] = read(i);
        changed = true;
    });
    function change() { changed = true; }
    var STATES = ["screen.ready", "dan.exam.type", "dan.exam.target", "dan.exam.gold", "dan.exam.value", "dan.exam.possible"];
    for (var i = 0; i < STATES.length; i++) Wd.on(STATES[i], change);

    // A label already shown is left alone: its animation has run.
    function go(clip, label, play) {
        if (clip == undefined || clip.shown == label) return;
        clip.shown = label;
        if (play) clip.gotoAndPlay(label);
        else clip.gotoAndStop(label);
    }

    function draw(clip, exam) {
        // "Less than": bar and number are what is left of it, as on the game's results.
        var under = exam.type == "bads" || exam.type == "oks";
        var left = Math.min(Math.max(under ? exam.target - exam.value : exam.value, 0), 9999999);
        var percent = exam.target <= 0 ? 100 : Math.min(Math.floor(left * 100 / exam.target), 100); // a song can ask for 0
        // The colours of dani_result's script; up_95 is this movie's own, taken as "nearly".
        // ponytail: its max_soon and fail_soon warnings are not shown, nobody knows when they start.
        var state = !exam.possible ? "fail" : percent == 0 ? "empty"
            : under ? (percent < 30 ? "down_80" : exam.gold == 0 || exam.value < exam.gold ? "down_100" : "up_80")
            : exam.gold > 0 && exam.value >= exam.gold ? "max"
            : percent == 100 ? "up_100" : percent >= 80 ? "up_95" : percent >= 50 ? "up_80" : "up_50";
        var bar = clip.score_gauge_bar_mc, number = clip.score_gauge_num_mc, way = under ? "down" : "up";
        go(bar, state, true);
        go(number, state, true);
        go(bar.score_gauge_bar_type_mc, "type_" + way);
        go(bar.score_gauge_bar_type_mc["score_gauge_bar_" + way + "_mc"], "gauge_" + percent);
        // From the bar's left end, which is the seventh digit's place.
        var digits = String(left);
        for (var i = 0; i < LAYERS.length; i++)
            for (var place = 0; place < 7; place++) {
                var used = place < digits.length; // a digit jumps as it changes; "none" would run on into 0
                go(number[LAYERS[i]]["digit" + (7 - place)], used ? "num" + digits.charAt(place) : "none", used);
            }
        number.score_m_gauge_tx_fail.tx_fail.text = Nijiiro.word("dani_norma_fail");
    }

    _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
        if (!changed || !Wd.has("dan.exam.count")) return;
        changed = false;
        var rows = 0;
        for (var i = 0; i < Wd.get("dan.exam.count"); i++) {
            var exam = read(i), perSong = Wd.get("dan.exam.perSong", i);
            if (exam.type == "soul_gauge") continue;
            var row = _root.main["gage" + ++rows];
            go(row, perSong ? "01" : "all");
            var clip = perSong ? row.score_01_mc : row.score_all_mc;
            if (perSong && song == 1) go(clip, "1st");
            if (ended[i] != undefined) {
                draw(clip["score_gauge_s" + (song - 1) + "_mc"], ended[i]);
                ended[i] = undefined;
                go(clip, song == 2 ? "1st_end" : "2nd_end", true);
            }
            if (perSong && song > 1 && clip._currentframe <= NEXT_SONG[song]) {
                changed = true;
                continue;
            }
            row.txt_theme_name.tx_detail_label.text = Nijiiro.word("clear_theme_" + (WORDS[exam.type] || exam.type));
            clip.score_border_tx.tx_border.text = Nijiiro.requirement(exam.type, exam.target);
            draw(clip, exam);
        }
        while (rows < ROWS) go(_root.main["gage" + ++rows], "none");
    };
})();
