// Nijiiro's song select, our own code on the installed movies (NijiiroSongSelectRewrite puts the game's forty small
// movies into the main one's clips and this script on its root). The boards' own timelines open and close them; where
// they stand comes from one number, the list's position, so any speed or way moves them along the same path
// (NijiiroList.layout). The songs come from the engine's library rows (Wd: rows.*, row.*).
// Times are in ticks, 60 a second (the game's own script counts 120).
// Keys: player 1 A (left ka), S (right ka), Z (don); player 2 D, F, C.
stop();

// Constants on _global: a class's methods don't see this script's own variables.
_global.LEFT = [65, 68];
_global.RIGHT = [83, 70];
_global.DON = [90, 67];
_global.SLOTS = 8;
_global.MOVE_TIME = 9; // one place, as the kanban's own slide
_global.MAX_STEP = 0.5; // places a tick, however far it is
_global.EASE = 5; // of a longer way, this part a tick
_global.OPEN_WAIT = 31; // from the last hit to the middle board opening
_global.OPEN_TIME = 15; // the board's opening
_global.SKIP_WINDOW = 4; // a second ka the same way this soon jumps
_global.SKIP_STEP = 7;
_global.SKIP_REST = 30; // the rim rests after a jump
// Into the folder animation: the boards leave three places outward, the farthest first; the list changes out of sight;
// they come back, the nearest first (the kanban's own timing).
_global.FOLD_OUT = 33;
_global.SWAP_TIME = 69;
_global.FOLD_IN = 83;
_global.FOLD_STAGGER = 4;
_global.FOLD_GLIDE = 13;
_global.FOLDER_TIME = 105;
// The frames a middle board goes away on, and comes in on once the list has changed, by its kind.
_global.LEAVE = {genre: 46, song: 151};
_global.ENTER = {genre: 220, song: 115};
_global.HOLD_WAIT = 18; // a rim held this long scrolls
_global.VOICE_WAIT = 60; // at rest before a folder's name is said
_global.ICON_TIME = 60;
_global.BACK_EVERY = 7; // places from one back board to the next
_global.SCAN_ROWS = 200; // rows read per window (rows.window's limit)
_global.COURSES = ["easy", "normal", "hard", "oni", "ura"];
_global.CROWNS = {clear: "clear", fullCombo: "fullcombo", dondaful: "perfect"};
// row.style (the engine's genre labels) in the movies' own.
_global.GENRES = {};
GENRES["J-POP"] = "pops";
GENRES["アニメ"] = "anime";
GENRES["ゲームミュージック"] = "game";
GENRES["童謡"] = "kids";
GENRES["ボーカロイド"] = "vocaloid";
GENRES["ナムコオリジナル"] = "namco";
GENRES["バラエティ"] = "variety";
GENRES["クラシック"] = "classic";
GENRES["最近あそんだ曲"] = "recent";
GENRES["お気に入り"] = "favorite";
GENRES["あそびかた説明"] = "howto";
GENRES["段位道場"] = "dani";
GENRES["むずかしさから曲をえらぶ"] = "sort_select";
// The installation's themed folders come under their own names (event1..15).
_global.styleNamed = function(label) {
    return label != undefined && String(label).indexOf("event") == 0 ? label : GENRES[label];
};
_global.MIXED = {custom: true, sort_select: true}; // their songs keep their own genre's colours
_global.VOICES = {pops: "pops", anime: "anime", game: "gamemusic", kids: "kids", vocaloid: "vocaloid", namco: "namcooriginal",
    variety: "variety", classic: "classic", recent: "recent", howto: "howtoplay", dani: "dani", sort_select: "muzukashisa",
    event1: "touhou", event2: "imas", event5: "ghibli", event6: "youkai", event7: "uuum"};
_global.ICONS = {time_new: "icon_new"};
_global.RANKS = ["none", "white", "bronze", "silver", "gold", "pink", "violet", "rainbow"];
_global.RANK_SCORES = [500000, 600000, 700000, 800000, 900000, 950000, 1000000];
_global.BOARD_COURSES = ["easy", "normal", "hard", "oni", "oniura"]; // as the records board spells them
_global.RANDOM_EVERY = 12;
_global.RANDOM_SPIN = 4; // ticks a drawn song shows
_global.RANDOM_TIME = 102;
_global.SORT_RANDOM_EVERY = 5; // the by-difficulty folder: random boards here, "choose again" ones on every second
_global.SORT_BACK_EVERY = 6;
_global.SORT_WAIT = 60; // the window takes no hit while it comes in
_global.SORT_END = 120; // the last choice shows, then the folder opens
_global.GUIDE_WAIT = 600; // without a hit, the guide grows to the middle
_global.STEP_WAIT = 30; // the time is up: before each step off a board that is no song
_global.HOME_MOTION = "result_clear_loop";

_global.wrap = function(i, n) { return ((i % n) + n) % n; };
// A text the movies keep three clips deep, each by the same name; the outer one's label is its outline's colour.
_global.write = function(board, name, text, label) {
    var clip = board[name];
    clip._visible = text != undefined && text != "";
    if (!clip._visible) return;
    clip.gotoAndStop(label);
    clip[name][name].text = text;
};

// ponytail: our runtime has no Array.splice, unshift or concat.
_global.insert = function(list, at, value) {
    for (var i = list.length; i > at; i--) list[i] = list[i - 1];
    list[at] = value;
};

// A number on clips n1_ins (the ones) up; the counter's label says how many show.
_global.count = function(clip, value) {
    var n = 0;
    do {
        clip["n" + (++n) + "_ins"].gotoAndStop("ns_0" + (value % 10));
        value = Math.floor(value / 10);
    } while (value > 0);
    clip.gotoAndStop("bs_" + n);
};

class NijiiroList {
    var sort; var order;
    var randomTicks; var drawn; var random; var expired; var expiredWait; var fetched;
    var root; var kanban; var state; var ticks; var entries; var cur; var open; var openTicks; var lastPos;
    // The position: boards stand at whole numbers without end, board n shows entry n + shift. pos goes after goal.
    var pos; var goal; var shift; var holds; var shows; var front; var crossed; var counted;
    var dragging; var velocity; var openAfter; var heldDir; var heldTicks; var skipAgain;
    var scanning; var scanNext; var scanWait; var rowCount; var rows; var pending; var moved; var said;
    var rest; var skipWay; var skipWait; var skipRest; var backdrop; var iconTicks; var iconStep; var previewing;

    function NijiiroList(root) {
        this.root = root;
        this.kanban = root.main.kanban;
        this.state = "load";
        this.entries = [];
        this.cur = this.pos = this.goal = this.shift = this.front = this.crossed = 0;
        this.holds = [];
        this.shows = [];
        this.openTicks = this.velocity = this.heldDir = this.heldTicks = 0;
        this.lastPos = {};
        this.rest = this.iconTicks = this.iconStep = 0;
        this.skipWait = this.skipRest = 0;
        this.kanban._visible = false;
        this.kanban.gotoAndStop("wait");
        this.order = 0;
        this.sort = new NijiiroSort(root);
        this.scan();
    }

    // ---- The rows, read whole (a window at a time) after each change. ----

    function scan() {
        this.scanning = true;
        this.scanNext = 0;
        this.scanWait = 2; // the engine shows a change from its next publish
        this.rows = [];
        Wd.request("rows.window", 0, SCAN_ROWS);
    }

    function scanTick() {
        if (this.scanWait == undefined) return;
        if (this.scanWait > 0) {
            this.scanWait--;
            return;
        }
        var n = Wd.get("rows.count");
        if (n == undefined) return;
        var first = this.scanNext;
        if (first < n && Wd.get("row.kind", first) == undefined) {
            Wd.request("rows.window", first, SCAN_ROWS); // again: the first frames come before the engine takes requests
            return;
        }
        var end = Math.min(n, first + SCAN_ROWS);
        for (var r = first; r < end; r++) {
            var row = {kind: Wd.get("row.kind", r), depth: Wd.get("row.depth", r), opened: Wd.get("row.opened", r) == true,
                replaces: Wd.get("row.replacesList", r) == true, exits: Wd.get("row.exitsList", r) == true,
                rolls: Wd.get("row.rolls", r) == true, title: Wd.get("row.title", r), subtitle: Wd.get("row.subtitle", r), count: Wd.get("row.count", r)};
            row.style = styleNamed(Wd.get("row.style", r));
            row.genre = styleNamed(Wd.get("row.genre", r));
            if (row.style == undefined) row.style = "custom";
            if (row.kind == "song") {
                row.levels = String(Wd.get("row.levels", r)).split(",");
                row.branches = Wd.get("row.branches", r);
                row.icons = Wd.get("row.icons", r);
                row.crowns = [];
                row.scores = [];
                for (var p = 0; p < 2; p++) {
                    var won = Wd.get("row.crowns", r, p + 1);
                    var best = Wd.get("row.scores", r, p + 1);
                    row.crowns.push(won == undefined ? [] : String(won).split(","));
                    row.scores.push(best == undefined ? [] : String(best).split(","));
                }
            }
            this.rows[r] = row;
        }
        this.scanNext = end;
        if (end < n) {
            Wd.request("rows.window", end, SCAN_ROWS);
            this.scanWait = 1;
            return;
        }
        this.rowCount = n;
        this.scanning = false;
    }

    // The boards the rows make: a folder's own, or an open one's songs in its place with back boards among them.
    function build() {
        this.entries = [];
        for (var r = 0; r < this.rowCount; r++) {
            var row = this.rows[r];
            if (row.depth != 0 || row.kind == "back") continue;
            if (row.style == "sort_select" && !this.root.offersRandom()) continue;
            if ((row.style == "favorite" || row.style == "recent") && !(row.count > 0)) continue; // nothing to offer
            if (row.kind == "folder" && row.opened) this.pushFolder(r);
            else this.entries.push({kind: row.kind == "folder" ? "genre" : "song", row: r, folder: -1});
        }
    }

    // The by-difficulty folder's order: charts still without the crown asked for come first.
    function ordered(list) {
        if (this.order == 0) return list;
        var least = ["", "clear", "fullCombo", "dondaful"];
        var first = [];
        var rest = [];
        for (var i = 0; i < list.length; i++) {
            var won = this.rows[list[i]].crowns[this.sort.seat][this.sort.picks[0]];
            var has = 0;
            for (var c = 1; c < 4; c++) if (won == least[c]) has = c;
            (has < this.order ? first : rest).push(list[i]);
        }
        for (var k = 0; k < rest.length; k++) first.push(rest[k]);
        return first;
    }

    // A song's place holds its row; a back board -1, a random one -2, a "choose again" one -3.
    function pushFolder(folder) {
        var list = [];
        for (var r = folder + 1; r < this.rowCount && this.rows[r].depth > 0; r++)
            if (this.rows[r].depth == 1 && this.rows[r].kind != "back") list.push(r);
        var songs = list.length;
        var sorted = this.rows[folder].style == "sort_select";
        if (sorted) {
            list = this.ordered(list);
            for (var s = SORT_RANDOM_EVERY; s <= list.length; s += SORT_RANDOM_EVERY) insert(list, s - 1, s % (2 * SORT_RANDOM_EVERY) == 0 ? -3 : -2);
            if (songs < SORT_RANDOM_EVERY) list.push(-2);
        } else if (songs > 0 && this.rows[list[0]].kind == "song" && !this.rows[list[0]].rolls && this.root.offersRandom()) {
            for (var i = RANDOM_EVERY; i <= list.length; i += RANDOM_EVERY) insert(list, i - 1, -2);
            if (songs < RANDOM_EVERY) list.push(-2);
        }
        var every = sorted ? SORT_BACK_EVERY : BACK_EVERY;
        for (var k = every; k <= list.length; k += every) insert(list, k - 1, -1);
        if (sorted && songs < SORT_RANDOM_EVERY) list.push(-1);
        insert(list, 0, sorted ? -3 : -1);
        for (var pos = 0; pos < list.length; pos++) {
            var row = list[pos];
            var kind = row == -1 ? "back" : row == -2 ? "random" : row == -3 ? "reselect" : this.rows[row].kind == "folder" ? "genre" : "song";
            this.entries.push({kind: kind, row: row < 0 ? folder : row, folder: folder, pos: pos});
        }
    }

    // The board of a row; of an open folder: where the player left it, else its first song.
    function entryOf(row) {
        var pos = this.lastPos[this.rows[row].title];
        if (pos == undefined) pos = 1;
        var first = -1;
        for (var i = 0; i < this.entries.length; i++) {
            var e = this.entries[i];
            if ((e.kind == "song" || e.kind == "genre") && e.row == row) return i;
            if (e.folder != row) continue;
            if (first < 0 || e.pos <= pos) first = i;
        }
        return Math.max(0, first);
    }

    function entryAt(n) { return this.entries[wrap(n + this.shift, this.entries.length)]; }
    function centre() { return this.entries[this.cur]; }

    // ---- The boards. ----

    function genre(slot) { return this.kanban["kanban_genre_" + (slot + 1)]; }
    function song(slot) { return this.kanban["kanban_song_" + (slot + 1)]; }
    function middle() { return wrap(this.goal, SLOTS); }

    function play(slot, label) {
        this.genre(slot).main.board.gotoAndPlay(label);
        this.song(slot).main.board.gotoAndPlay(label);
    }

    // Every board again where it is: the list, or what it says, changed.
    function dress() {
        Wd.request("tween.cut"); // their new art doesn't slide in from the old one's places
        for (var i = 0; i < SLOTS; i++) this.dressSlot(this.first() + i);
        this.layout();
        this.setBackdrop();
    }

    function dressSlot(n) {
        var slot = wrap(n, SLOTS);
        var e = this.entryAt(n);
        this.holds[slot] = n;
        this.shows[slot] = e.kind == "genre" ? "genre" : "song";
        if (e.kind == "genre") this.dressGenre(this.genre(slot).main.board, this.rows[e.row]);
        else this.dressSong(this.song(slot).main.board, e);
    }

    // The entry i comes under the middle board, which stays where it is.
    function jumpTo(i) {
        this.pos = this.crossed = this.goal;
        this.shift = i - this.goal;
        this.cur = i;
        this.dress();
    }

    function first() { return Math.floor(this.pos) - 3; }

    // The boards on their path, each a place apart from the next. One that leaves an end comes in at the other, out of
    // sight, as the next entry: no other board ever changes what it shows.
    function layout() {
        var count = this.entries.length;
        for (var i = 0; i < SLOTS; i++) {
            var n = this.first() + i;
            var slot = wrap(n, SLOTS);
            if (this.holds[slot] != n) {
                this.dressSlot(n);
                this.play(slot, "off");
            }
            var u = n - this.pos;
            // A short list shows each entry once, but for the board one step past an odd one's end.
            var shown = count >= SLOTS - 1 || (u >= -Math.ceil(count / 2) && u < count / 2);
            this.genre(slot)._visible = shown && this.shows[slot] == "genre";
            this.song(slot)._visible = shown && this.shows[slot] == "song";
            u += this.spread(u);
            var side = u < 0 ? -1 : 1;
            var x = Math.abs(u) <= 1 ? 50 * u : side * 10 + 40 * u;
            var y = Math.abs(u) <= 1 ? 255 * u : side * 120 + 135 * u;
            this.genre(slot)._x = this.song(slot)._x = x;
            this.genre(slot)._y = this.song(slot)._y = y;
        }
        // The board nearest the middle lies over the others.
        var near = wrap(Math.round(this.pos), SLOTS);
        if (near == this.front) return;
        this.genre(near).swapDepths(this.genre(this.front));
        this.song(near).swapDepths(this.song(this.front));
        this.front = near;
    }

    // How far a board is out of its place while a folder opens or closes.
    function spread(u) {
        if (u == 0 || (this.state != "open" && this.state != "close")) return 0;
        var far = Math.abs(u);
        var out = this.ticks < SWAP_TIME;
        var t = (this.ticks - (out ? FOLD_OUT + FOLD_STAGGER * (3 - far) : FOLD_IN + FOLD_STAGGER * (far - 1))) / FOLD_GLIDE;
        t = Math.max(0, Math.min(1, t));
        return (u < 0 ? -3 : 3) * (out ? t * t : (1 - t) * (1 - t));
    }

    function dressGenre(board, row) {
        var parts = ["character_l", "character_r", "board_pattern", "board_top", "board_center", "board_bottom"];
        for (var i = 0; i < parts.length; i++) board["instance_" + parts[i]].main.gotoAndStop(row.style);
        var named = row.style != "custom" && !row.replaces && row.style.indexOf("event") != 0;
        var title = named ? Wd.word("folder_" + row.style) : undefined;
        var intro = named ? Wd.word("folder_intro_" + row.style) : undefined;
        write(board, "text_kanban_title_genre", title == undefined ? row.title : title, row.style);
        write(board, "text_kanban_intro_genre", intro != undefined ? intro
            : row.replaces && row.subtitle != undefined ? row.subtitle.split("\n").join(" ") : row.subtitle, row.style); // (a library's: written for a narrow board)
    }

    // Inside a genre folder its songs take the folder's colour; where genres mix, their own.
    function styleOf(e) {
        if (e.kind == "back" || e.kind == "random") return e.kind;
        if (e.kind == "reselect") return "sort";
        var row = this.rows[e.row];
        var folder = e.folder >= 0 ? this.rows[e.folder].style : row.style;
        return (MIXED[folder] || folder == undefined) && row.genre != undefined ? row.genre : folder == "sort_select" ? "sort" : folder;
    }

    function dressSong(board, e) {
        var style = this.styleOf(e);
        this.dressBoard(board, e.kind == "song" ? this.rows[e.row] : undefined, style, style, e.kind);
    }

    // A song's board, or a back or random one (no row). As the random board draws, it shows songs on its own art.
    function dressBoard(board, row, art, style, kind) {
        var back = row == undefined;
        board.instance_board_top.main.gotoAndStop(art);
        board.instance_board_center.main.gotoAndStop(art);
        board.instance_board_bottom.main.gotoAndStop(art);
        board.top_white._visible = board.center_white._visible = board.bottom_white._visible = !back;
        write(board, "text_kanban_title_back", back ? Wd.word(kind == "random" ? "random_select" : kind == "reselect" ? "sort_reselect" : "select_back") : undefined, style);
        write(board, "text_kanban_title_song", back ? undefined : row.title, style);
        write(board, "text_song_title_sub", back ? undefined : row.subtitle, style);
        write(board, "text_song_title_ruby", undefined, style);
        this.dressCourses(board.song_kanban_info, back ? undefined : row);
        for (var p = 0; p < 2; p++) {
            var side = p + 1;
            var seat = this.root.playerAt(p);
            this.dressCrown(board["crown_" + side], back || seat < 0 ? [] : row.crowns[seat], seat);
            this.dressRank(board["rank_" + side], back || seat < 0 ? [] : row.scores[seat], seat);
            board["lock_normal_" + side].gotoAndStop("off");
            board["lock_small_" + side].gotoAndStop("off");
        }
        board.board_over_top.gotoAndStop("off");
        board.board_over_center.gotoAndStop("off");
        board.board_over_bottom.gotoAndStop("off");
        board.instance_balloon_info.main.gotoAndStop("off");
        this.dressIcon(board, back ? undefined : row);
    }

    function dressCourses(info, row) {
        var oni = Wd.get("player.showOni", 1) == true || Wd.get("player.showOni", 2) == true;
        if (row == undefined) return info.gotoAndStop("none");
        var ura = oni && row.levels[4] != "" && row.levels[4] != undefined;
        if (ura) info.gotoAndPlay("ura");
        else info.gotoAndStop(oni ? "oni" : "default");
        for (var c = 0; c < COURSES.length; c++) {
            var course = info[COURSES[c]];
            if (course == undefined) continue;
            var stars = Number(row.levels[c]);
            course.gotoAndStop(stars > 0 ? "diff_" + Math.min(11, stars) : "none");
            course.branch.gotoAndStop((row.branches >> c) & 1 ? "on" : "off");
            if (course.support != undefined) course.support.gotoAndStop("off");
            course["text_course_" + COURSES[c]].text = Wd.word("course_" + (c == 3 ? "mania" : COURSES[c]));
        }
    }

    // The crown of the course the player plays, else of the hardest with one.
    function dressCrown(clip, won, seat) {
        var course = Wd.get("player.recordCourse", seat + 1);
        for (var c = 4; !won[course] && c >= 0; c--) course = c;
        var crown = CROWNS[won[course]];
        clip.gotoAndStop(crown == undefined ? "none" : crown);
        if (crown != undefined) clip[crown].gotoAndStop(COURSES[course]);
    }

    function dressRank(clip, scores, seat) {
        var course = Wd.get("player.recordCourse", seat + 1);
        for (var c = 4; !(scores[course] > 0) && c >= 0; c--) course = c;
        var rank = 0;
        while (rank < 7 && scores[course] > RANK_SCORES[rank] - 1) rank++; // (undefined >= n is true here)
        clip.gotoAndStop(RANKS[rank]);
        if (rank > 0) clip[RANKS[rank]].gotoAndStop(COURSES[course]);
    }

    function dressIcon(board, row) {
        var names = row == undefined || row.icons == undefined ? [] : String(row.icons).split(",");
        var icon = board.instance_icon;
        var name = names.length > 0 ? ICONS[names[this.iconStep % names.length]] : undefined;
        icon._visible = name != undefined;
        if (name != undefined) icon.main.icon.gotoAndStop(name);
    }

    // The folder's backdrop: the second copy takes the new one, the first fades off it.
    function setBackdrop() {
        var e = this.centre();
        var style = this.rows[e.folder >= 0 ? e.folder : e.row].style;
        if (style == "sort_select") style = "sort";
        if (style == this.backdrop) return;
        var top = this.root.main.bg_instance_1;
        var under = this.root.main.bg_instance_2;
        if (this.backdrop == undefined) {
            top.main.bg.gotoAndStop(style);
            under.main.bg.gotoAndStop(style);
            top.gotoAndStop("stay");
        } else {
            top.main.bg.gotoAndStop(this.backdrop);
            under.main.bg.gotoAndStop(style);
            top.gotoAndPlay("end");
        }
        this.backdrop = style;
    }

    // ---- The hits. ----

    function move(step) { this.aim(this.goal + step); }

    // The list is on its way to board n: the open one closes behind it.
    function aim(n) {
        this.quiet();
        if (this.open) this.play(this.middle(), "select_off");
        this.open = this.openAfter = false;
        this.goal = n;
        this.cur = wrap(n + this.shift, this.entries.length);
        this.moved = true;
        this.setBackdrop();
        this.state = "move";
        this.ticks = 0;
    }

    // One place takes the game's own slide; a longer way starts faster and eases into it.
    function glide() {
        var way = this.goal - this.pos;
        var far = Math.abs(way);
        var step = far <= 1 ? 1 / MOVE_TIME : Math.min(MAX_STEP, far / EASE);
        if (far - step < 0.001) this.pos = this.goal;
        else this.pos += way < 0 ? -step : step;
    }

    // The list moved by hand (a finger, a held rim), not toward a board.
    function drive(amount) {
        this.pos += amount;
        this.counted = true;
        var near = this.dragging ? Math.round(this.pos) : amount < 0 ? Math.floor(this.pos) : Math.ceil(this.pos);
        if (near != this.goal || this.state != "move") this.aim(near);
        this.ticks = 0;
    }

    // Scrolled by hand, every board that passes the middle is heard.
    function pass() {
        var near = Math.round(this.pos);
        if (near == this.crossed) return;
        this.crossed = near;
        if (this.counted) Wd.request("sound.play", "ui.ka", this.root.drum);
    }

    // ---- Mouse and touch (at home). ----

    function free() {
        return (this.state == "idle" || this.state == "move") && this.entries.length > 1 && Wd.get("timer.left") != 0
            && Wd.get("select.pointer") == true;
    }

    function grab() {
        this.dragging = true;
        this.velocity = 0;
    }

    function drag(places) {
        this.velocity = Math.max(-MAX_STEP, Math.min(MAX_STEP, places));
        this.drive(places);
    }

    // Let go: on with its speed, to the board where that runs out.
    function release() {
        this.dragging = false;
        this.aim(Math.round(this.pos + this.velocity * EASE));
    }

    function wheel(places) {
        this.counted = true;
        this.move(places);
    }

    // The middle board is chosen, another one comes to the middle and is chosen there.
    function tap(y) {
        var far = Math.abs(y);
        if (far < 200) return this.pos == this.goal ? this.decide() : undefined;
        var places = Math.max(1, Math.round((far - 120) / 135));
        this.wheel(y < 0 ? -places : places);
        this.openAfter = true;
    }

    function quiet() {
        this.rest = 0;
        this.said = false;
        if (this.previewing) Wd.request("song.stop");
    }

    function jump() {
        this.skipRest = SKIP_REST;
        this.skipWait = 0;
        this.skipAgain = false;
        Wd.request("sound.play", "se_senkyoku_v12a/skip_songs");
        this.root.don("combo");
        this.move(this.skipWay * SKIP_STEP);
    }

    function hit(left, right, don) {
        var held = Wd.get("select.held");
        if (held == undefined || this.entries.length < 2) held = 0;
        this.heldTicks = held != 0 && held == this.heldDir ? this.heldTicks + 1 : 0;
        this.heldDir = held;
        if (this.heldTicks >= HOLD_WAIT) {
            // A held key repeats: only the other way or a don ends the scroll.
            if (held < 0 ? !right && !don : !left && !don)
                return this.drive(held * Math.min(1 / 3, 1 / MOVE_TIME + (this.heldTicks - HOLD_WAIT) * 0.004));
            this.heldTicks = 0;
        }
        if (this.entries.length > 1 && (left || right)) {
            var way = left ? -1 : 1;
            this.counted = false;
            if (this.skipRest > 0 && way == this.skipWay) {
                this.skipAgain = true;
                return;
            }
            if (this.skipWait > 0 && way == this.skipWay) return this.jump();
            this.skipRest = 0;
            this.skipWay = way;
            this.skipWait = SKIP_WINDOW;
            Wd.request("sound.play", "ui.ka", this.root.drum);
            return this.move(way);
        }
        if (this.skipRest == 0 && this.skipAgain) return this.jump();
        if (don && this.pos == this.goal) this.decide();
    }

    function decide() {
        var e = this.centre();
        var row = this.rows[e.row];
        this.skipWait = this.skipRest = 0;
        this.skipAgain = this.openAfter = false;
        if (e.kind == "random") return this.draw();
        if (e.kind == "reselect" || (e.kind == "genre" && row.style == "sort_select")) {
            this.quiet();
            this.state = "sort";
            return this.sort.start();
        }
        if (e.kind == "song") return this.root.songDecided(e, row);
        if (e.kind == "genre" && !row.replaces && !row.exits && !(row.count > 0)) return Wd.request("sound.play", "ui.error", this.root.drum);
        if (e.kind == "back") return this.close(e);
        this.quiet();
        Wd.request("sound.play", "ui.don", this.root.drum);
        this.root.don("full_combo");
        if (row.exits) {
            this.state = "left";
            return Wd.request("row.open", e.row);
        }
        this.fold("open");
        this.pending = {title: row.title};
        Wd.request("row.open", e.row);
        if (row.replaces) this.scanWait = undefined; // read once the engine has the other library's (rows.rebuilt)
        if (row.replaces) this.scanning = true;
        else this.scan();
    }

    // The course and stars are chosen: the folder is filled with them, and opens.
    function openSorted() {
        this.sort.chosen = false;
        var e = this.centre();
        var folder = e.kind == "reselect" ? e.folder : e.row;
        this.order = this.sort.picks[2];
        this.lastPos[this.rows[folder].title] = undefined;
        this.root.don("full_combo");
        this.fold("open");
        this.pending = {title: this.rows[folder].title};
        if (e.kind == "reselect") Wd.request("row.close", folder);
        Wd.request("stars.choose", this.sort.picks[0] * 10 + this.sort.picks[1]);
        Wd.request("row.open", folder);
        this.scan();
    }

    function close(e) {
        var folder = this.rows[e.folder];
        this.quiet();
        Wd.request("sound.play", "ui.cancel", this.root.drum);
        this.lastPos[folder.title] = e.pos;
        this.fold("close");
        this.pending = {title: folder.title};
        Wd.request("row.close", e.folder);
        this.scan();
    }

    function fold(state) {
        this.state = state;
        this.ticks = 0;
        // One not open yet opens first, under the same animation.
        if (!this.open) {
            this.play(this.middle(), "select_on");
            this.openTicks = 0;
        }
        if (this.openTicks >= OPEN_TIME) this.leave(0);
        this.open = false;
    }

    function leave(ticks) {
        var kind = this.shows[this.middle()];
        this[kind](this.middle()).main.board.gotoAndPlay(LEAVE[kind] + ticks);
    }

    // The list replaced by another library's (or this one's left).
    function rebuilt() {
        if (this.state == "open") this.pending = {};
        else this.state = "load";
        this.scan();
    }

    function place() {
        this.build();
        var row = this.pending.title == undefined ? undefined : this.rowNamed(this.pending.title);
        if (row == undefined) row = Math.max(0, Wd.get("selected.row"));
        // Nothing to return to: the first genre, as the game starts.
        if (row == 0 && this.state == "load")
            for (var r = 0; r < this.rowCount; r++) if (this.rows[r].depth == 0 && this.rows[r].style == "pops" && !this.rows[r].replaces) row = r;
        this.jumpTo(this.entryOf(row));
    }

    function rowNamed(title) {
        for (var r = 0; r < this.rowCount; r++) if (this.rows[r].depth == 0 && this.rows[r].title == title) return r;
        return undefined;
    }

    function rested() {
        this.play(this.middle(), "on");
        this.openTicks = OPEN_TIME;
        this.arrive();
        this.layout();
    }

    // The board in the middle is open: its song plays, or the menu's own music.
    function arrive() {
        this.open = true;
        this.state = "idle";
        var song = this.centre().kind == "song";
        Wd.request("select.row", this.centre().row);
        if (this.previewing && !song) Wd.request("song.stop", true); // the menu's own music again
        this.previewing = song;
    }

    function tick(left, right, don) {
        if (this.scanning) this.scanTick();
        this.ticks++;
        this.openTicks++;
        if (this.skipWait > 0) this.skipWait--;
        if (this.skipRest > 0) this.skipRest--;
        if (this.state == "load") {
            if (this.scanning) return;
            this.place();
            this.kanban._visible = true;
            this.play(this.middle(), "select_on");
            this.openTicks = 0;
            this.arrive();
            if (!this.moved) Wd.request("sound.play", "voice_senkuoku_v12a/senkyoku_loop");
            Wd.request("select.ready");
            return;
        }
        if (this.state == "open" || this.state == "close") {
            if (this.openTicks == OPEN_TIME && this.ticks <= OPEN_TIME) this.leave(this.ticks);
            if (this.ticks >= SWAP_TIME && this.pending != undefined) {
                // A list still being read: the boards wait out of sight.
                this.ticks = SWAP_TIME;
                if (this.scanning) return this.layout();
                this.place();
                this.pending = undefined;
                var kind = this.shows[this.middle()];
                this[kind](this.middle()).main.board.gotoAndPlay(ENTER[kind]);
            }
            if (this.ticks >= FOLDER_TIME) this.rested();
            else this.layout();
            return;
        }
        if (++this.iconTicks >= ICON_TIME) {
            this.iconTicks = 0;
            this.iconStep++;
            for (var i = 0; i < SLOTS; i++) {
                var e = this.entryAt(this.holds[i]);
                if (e.kind == "song") this.dressIcon(this.song(i).main.board, this.rows[e.row]);
            }
        }
        if (this.state == "move") {
            if (!this.dragging && this.heldTicks < HOLD_WAIT) this.glide();
            this.pass();
            this.layout();
            if (!this.dragging && this.pos == this.goal && (this.ticks >= OPEN_WAIT || this.openAfter)) {
                this.play(this.middle(), "select_on");
                this.openTicks = 0;
                this.counted = false;
                this.arrive();
                if (this.openAfter) return this.decide();
            }
        }
        if (this.state == "idle" && ++this.rest == VOICE_WAIT && this.moved && !this.said) {
            this.said = true;
            var voice = this.centre().kind == "genre" ? VOICES[this.rows[this.centre().row].style] : undefined;
            if (voice != undefined) Wd.request("sound.play", "voice_senkuoku_v12a/focus_" + voice + "_loop");
        }
        if (this.state == "random") return this.drawTick();
        if (this.state == "sort") {
            if (Wd.get("timer.left") == 0) this.sort.hide();
            else this.sort.tick(left, right, don);
            if (!this.sort.open) this.state = "idle";
            if (this.sort.chosen) this.openSorted();
            return;
        }
        if (this.state == "idle" && Wd.get("timer.left") == 0) return this.timeUp();
        if (!this.dragging) this.hit(left, right, don);
    }

    // The time ran out: a folder opens, a song is taken; whatever is neither is stepped over.
    function timeUp() {
        if (!this.expired) Wd.request("sound.play", "se_common_v12a/don_big");
        this.expired = true;
        if (++this.expiredWait < STEP_WAIT) return;
        this.expiredWait = 0;
        var e = this.centre();
        if (e.kind == "song" || e.kind == "random" || (e.kind == "genre" && this.rows[e.row].count > 0)) return this.decide();
        this.move(1);
    }

    // ---- The random board: songs flash by, one is drawn. ----

    function draw() {
        var folder = this.centre().folder;
        this.random = [[], [], []];
        var seat = this.root.playerAt(this.root.drum == 2 ? 1 : 0);
        var course = Wd.get("player.recordCourse", seat + 1);
        for (var i = 0; i < this.entries.length; i++) {
            var e = this.entries[i];
            if (e.kind != "song" || e.folder != folder) continue;
            var won = this.rows[e.row].crowns[seat][course];
            this.random[!won ? 0 : won == "clear" ? 1 : 2].push(i);
        }
        this.state = "random";
        this.randomTicks = 0;
        this.drawn = undefined;
        this.quiet();
        Wd.request("song.stop");
        Wd.request("sound.play", "se_senkyoku_v12a/random_lotter_loop");
        this.song(this.middle()).main.board.instance_board_center.main.gotoAndStop("random_lot");
    }

    function anyOf(groups) {
        var all = [];
        for (var g = 0; g < groups.length; g++)
            for (var i = 0; i < groups[g].length; i++) all.push(groups[g][i]);
        return all[Math.floor(Math.random() * all.length)];
    }

    // Of ten draws six are a song not cleared, three one without a full combo, one another; an empty group gives its share up.
    function drawGroup() {
        var shares = [60, 30, 10];
        var total = 0;
        for (var g = 0; g < 3; g++) if (this.random[g].length > 0) total += shares[g];
        var at = Math.random() * total;
        for (var k = 0; k < 3; k++) {
            if (this.random[k].length == 0) continue;
            if (at < shares[k]) return this.random[k];
            at -= shares[k];
        }
        return this.random[0];
    }

    function drawTick() {
        var board = this.song(this.middle()).main.board;
        this.randomTicks++;
        if (this.randomTicks < RANDOM_TIME) {
            if (this.randomTicks % RANDOM_SPIN == 0)
                this.dressBoard(board, this.rows[this.entries[this.anyOf(this.random)].row], "random_lot", "random", "random");
            return;
        }
        if (this.randomTicks == RANDOM_TIME) {
            this.drawn = this.anyOf([this.drawGroup()]);
            this.jumpTo(this.drawn);
            Wd.request("sound.play", "se_senkyoku_v12a/random_stop");
            Wd.request("select.row", this.centre().row);
        }
        if (this.randomTicks < RANDOM_TIME + 30) return;
        this.state = "idle";
        this.previewing = true;
        this.root.songDecided(this.centre(), this.rows[this.centre().row]);
    }

    function back() {
        if (this.state == "sort") return this.sort.cancel();
        if (this.state != "idle") return;
        var e = this.centre();
        if (e.folder < 0) {
            if (Wd.request("select.title")) Wd.request("sound.play", "ui.cancel", this.root.drum);
            return;
        }
        this.close(e);
    }
}

// ---- "Select by difficulty": a course, its stars, then the order, one row each. ----

class NijiiroSort {
    var root; var clip; var rows; var seat; var picks; var at; var open; var chosen; var wait; var ending; var songs;

    function NijiiroSort(root) {
        this.root = root;
        this.clip = root.main.dummy_select_sort_window;
        var m = this.clip.main_instance;
        this.rows = [m.select_diff_instance, m.select_star_instance, m.select_order_instance];
        this.clip.gotoAndStop("wait");
        this.open = this.chosen = false;
    }

    function start() {
        this.seat = this.root.playerAt(this.root.drum == 2 ? 1 : 0);
        if (this.picks == undefined) {
            // ponytail: the course and stars played last; the game keeps the last choice with the account.
            var last = Wd.get("stars.last", this.seat + 1);
            this.picks = last == undefined ? [0, 0, 0] : [Math.floor(last / 10), last % 10, 0];
        }
        this.picks[0] = Math.min(this.picks[0], this.most(0));
        var m = this.clip.main_instance;
        m.board_genre_title_instance.board_genre_title_instance.text = Wd.word("folder_sort_select");
        m.board_songs_num_instance.board_songs_num_instance.text = Wd.word("sort_window_songs");
        var guide = m.dummy_control_guide;
        guide.gotoAndStop("default");
        guide.main.gotoAndStop("s_menfuchi_kp");
        guide.main.select_instance.text_guide_instance.text_guide.text = Wd.word("select");
        guide.main.decide_instance.text_guide_instance.text_guide.text = Wd.word("decide");
        var heads = ["sort_window_diff", "sort_window_star", "sort_window_order"];
        for (var i = 0; i < 3; i++) {
            this.rows[i].tx_header_instance.tx_name.text = Wd.word(heads[i]);
            this.rows[i].cursor_instance.gotoAndStop("off");
            this.rows[i].left_arrow_instance.gotoAndStop("on");
            this.rows[i].right_arrow_instance.gotoAndStop("on");
            this.show(i);
        }
        this.rows[0].cursor_instance.gotoAndPlay("on");
        this.at = 0;
        this.wait = SORT_WAIT;
        this.ending = undefined;
        this.open = true;
        this.chosen = false;
        this.clip._visible = true;
        this.clip.gotoAndPlay("in");
        Wd.request("sound.play", "voice_senkuoku_v12a/select_muzukashisa");
        Wd.request("sound.play", "ui.don", this.root.drum);
    }

    // The last choice of a row.
    function most(row) {
        if (row == 1) return 9;
        if (row == 2) return 3;
        return Wd.get("player.showOni", 1) == true || Wd.get("player.showOni", 2) == true ? 4 : 2;
    }

    function show(i) {
        var row = this.rows[i];
        var pick = this.picks[i];
        row.tx_item_01_instance._visible = i != 0;
        row.tx_item_02_instance._visible = row.diff_mark_instance._visible = i == 0;
        if (i == 0) {
            row.diff_mark_instance.gotoAndStop(BOARD_COURSES[pick]);
            row.tx_item_02_instance.tx_name.text = Wd.word("course_" + (pick > 2 ? "mania" : COURSES[pick]));
        } else {
            row.tx_item_01_instance.tx_name.text = Wd.word(i == 1 ? "sort_window_star_" + (pick + 1)
                : "sort_window_order_" + ["default", "unclear", "unfullcombo", "undondaful"][pick]);
        }
        var songs = Wd.get("stars.songs", this.picks[0] * 10 + this.picks[1]);
        this.songs = songs == undefined ? 0 : songs;
        var counter = this.clip.main_instance.num_song;
        var digits = String(this.songs);
        counter.gotoAndStop("n_digit_" + digits.length);
        for (var d = 1; d <= digits.length; d++) counter["n" + d + "_ins"].gotoAndStop("n_" + digits.charAt(digits.length - d));
    }

    function tick(left, right, don) {
        if (this.wait > 0) {
            this.wait--;
            return;
        }
        if (this.ending != undefined) {
            if (--this.ending > 0) return;
            this.clip.gotoAndPlay("out");
            this.open = false;
            this.chosen = true;
            return;
        }
        if (don) {
            if (this.at == 1 && this.songs == 0) return Wd.request("sound.play", "ui.error", this.root.drum);
            Wd.request("sound.play", "ui.don", this.root.drum);
            this.rows[this.at].cursor_instance.gotoAndStop("off");
            if (++this.at < 3) this.rows[this.at].cursor_instance.gotoAndPlay("on");
            else this.ending = SORT_END;
            return;
        }
        if (!left && !right) return;
        this.picks[this.at] = Math.max(0, Math.min(this.most(this.at), this.picks[this.at] + (left ? -1 : 1)));
        this.show(this.at);
        this.rows[this.at][left ? "left_arrow_instance" : "right_arrow_instance"].gotoAndPlay("select");
        Wd.request("sound.play", "ui.ka", this.root.drum);
    }

    function hide() {
        this.clip.gotoAndStop("wait");
        this.open = this.chosen = false;
    }

    // Home only: a row back, or out of the window. The original has no way back.
    function cancel() {
        if (this.wait > 0 || this.ending != undefined || Wd.get("app.arcade") == true) return;
        Wd.request("sound.play", "ui.cancel", this.root.drum);
        this.rows[this.at].cursor_instance.gotoAndStop("off");
        if (this.at > 0) return this.rows[--this.at].cursor_instance.gotoAndPlay("on");
        this.clip.gotoAndPlay("out");
        this.open = false;
    }
}

// ---- The screen around the list. ----

var held = [0, 0];
var drum; // the drum a sound is for: undefined with one player (centred)
var guideTicks = 0;
var guideOpen = false;
var second;
var mode;

this.joined = function(p) { return Wd.get("player.joined", p + 1) != false; };
this.pressed = function(p, codes, bit) {
    var down = Key.isDown(codes[p]);
    var was = (this.held[p] & bit) != 0;
    this.held[p] = down ? this.held[p] | bit : this.held[p] & ~bit;
    return down && !was;
};
// Whose drum a side of the screen shows: a lone player is on the left whichever they play; -1 nobody's.
this.playerAt = function(side) {
    if (this.joined(0) && this.joined(1)) return side;
    return side == 1 ? -1 : this.joined(0) ? 0 : 1;
};
// The side the last hit came from.
this.don = function(motion) { Wd.request("don.motion", motion, HOME_MOTION, this.drum == 2 ? 2 : 1); };
// With an account, and at home for everyone.
this.offersRandom = function() {
    return Wd.get("song.stages") == undefined || Wd.get("player.record", 0, 1) != undefined || Wd.get("player.record", 0, 2) != undefined;
};
// ponytail: the course select is the next step; a song only answers for now.
this.songDecided = function(e, row) { Wd.request("sound.play", "ui.error", this.drum); };

// The two sides' own parts, again when somebody joins.
var seated;
this.seats = function() {
    var now = this.joined(0) + "," + this.joined(1);
    if (now == this.seated) return false;
    this.seated = now;
    this.drum = undefined;
    var m = this.main;
    for (var p = 0; p < 2; p++) {
        var side = p + 1;
        var here = this.playerAt(p) >= 0;
        m["don_" + side + "p"]._visible = here;
        m["plate_" + side + "p_instance"]._visible = here;
        if (here) Wd.request("don.motion", undefined, HOME_MOTION, side);
        var invite = m["credit_side_instance_" + side];
        invite._visible = !here && (Wd.get("song.stages") == undefined || Wd.get("song.stage") < 2);
        invite.gotoAndPlay("main");
        this.dressRecord(m["playerinfo_instance_" + side], p);
    }
    return true;
};

this.setUp = function() {
    var m = this.main;
    // Later screens' parts, shown by their own steps.
    m.course_select._visible = m.option._visible = m.shop._visible = false;
    m.dummy_option_icon_1p._visible = m.dummy_option_icon_2p._visible = false;
    m.event1p._visible = m.event2p._visible = false;
    var songs = m.song_of_number_instance;
    songs._visible = Wd.get("song.stages") != undefined;
    songs.main.number_of_songs.text_total_songs.text = fill("attract_numberofstage_pre", Wd.get("song.stages"));
    songs.main.number_of_songs.text_current_songs.text = fill("attract_numberofsong_pre", Wd.get("song.stage"));
    var guide = m.control_guide_instance;
    guide.gotoAndPlay("start");
    guide.main.gotoAndStop("default");
    guide.main.large_base.text_title.text_title.text = Wd.word("guide_title");
    guide.main.taiko_small.all.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_small.decide.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_large.decide.guide_text_instance.text_guide.text = Wd.word("decide");
};
_global.fill = function(word, value) { return String(Wd.word(word)).split("%s").join(value); };

this.dressRecord = function(board, side) {
    var p = this.playerAt(side);
    board._visible = p >= 0 && Wd.get("player.record", 0, side + 1) != undefined;
    if (!board._visible) return;
    var info = board.main_instance;
    info.gotoAndStop("default");
    var totals = info.player_board_instance;
    totals.bg_instance.gotoAndStop(BOARD_COURSES[Wd.get("player.recordCourse", side + 1)]);
    var clips = ["crown_instance_1", "crown_instance_2", "crown_instance_3", "iki_instance_1", "iki_instance_2", "iki_instance_3",
        "miyabi_instance_1", "miyabi_instance_2", "miyabi_instance_3", "kiwami_instance"];
    for (var i = 0; i < clips.length; i++) count(totals["num_" + clips[i]], Wd.get("player.record", i, side + 1));
    info.token_instance._visible = info.token_event_instance._visible = false;
    info.bestscore_instance.text_score_title.text = Wd.word("playerboard_scoretitle");
    info.bestscore_instance._visible = false;
};

// The best score of the song under the cursor, on the course the player plays (oni and ura by turns).
this.showBest = function() {
    var e = this.list.state == "idle" ? this.list.centre() : undefined;
    for (var side = 0; side < 2; side++) {
        var best = this.main["playerinfo_instance_" + (side + 1)].main_instance.bestscore_instance;
        var p = this.playerAt(side);
        best._visible = p >= 0 && e != undefined && e.kind == "song";
        if (!best._visible) continue;
        var row = this.list.rows[e.row];
        var course = Wd.get("player.recordCourse", side + 1);
        if (course == 3 && row.levels[4] > 0 && Math.floor(this.list.rest / 90) % 2 == 1) course = 4;
        best.score_icon_instance.gotoAndStop(BOARD_COURSES[course]);
        count(best.score_instance, Number(row.scores[p][course]) > 0 ? Number(row.scores[p][course]) : 0);
    }
};

this.clock = function() {
    var timer = this.main.timer_instance;
    var left = Wd.get("timer.left");
    timer._visible = Wd.get("timer.shown") != false && left != undefined;
    if (!timer._visible || left == this.second) return;
    this.second = left;
    var digits = timer.timer_main_instance.time_count_instance.counter_instance;
    timer.timer_main_instance.time_count_instance.shadow._visible = false;
    digits.gotoAndStop(left > 99 ? "num3" : left > 9 ? "num2" : "num1_effect");
    for (var i = 0; i < 3; i++) digits["digit" + i].gotoAndStop("_" + (Math.floor(left / Math.pow(10, i)) % 10));
    if (left < 10) {
        digits.digit0_effect.body.gotoAndStop("_" + left);
        digits.digit0_effect.gotoAndPlay("start");
        if (left > 0) Wd.request("sound.play", "se_common_v12a/timer_count");
    }
    if (left == 30 || left == 10 || left == 5)
        Wd.request("sound.play", "voice_common_v12a/timer_" + (left == 5 ? "05" : left) + "sec");
};

this.invite = function() {
    for (var side = 1; side <= 2; side++) {
        var credit = this.main["credit_side_instance_" + side];
        if (!credit._visible) continue;
        var all = credit.attract_credit_instance.credit_all_instance;
        var missing = Wd.get("credits.toJoin");
        all.text_player_instance.text_player.text = Wd.word("credit_play_2p");
        all.text_credit_instance.text_credit.text = Wd.get("credits.freePlay") != false ? Wd.word("credit_freeplay")
            : missing > 0 ? fill("credit_rest", missing) : Wd.word("credit_start");
    }
};

// Nobody hits: the guide grows to the middle, and goes back at the next hit.
this.guide = function(hit) {
    this.guideTicks = hit ? 0 : this.guideTicks + 1;
    if (this.guideOpen ? !hit : this.guideTicks != GUIDE_WAIT) return;
    this.guideOpen = !hit;
    this.main.control_guide_instance.main.gotoAndPlay(hit ? "to_default" : "to_center");
};

this.onEnterFrame = function() {
    if (this.list == undefined) {
        // The rows and the players come with the engine's first word.
        if (Wd.get("song.stage") == undefined) return;
        Wd.request("drum.sounds", false);
        this.seats();
        this.setUp();
        this.list = new NijiiroList(this);
        return;
    }
    // The boards show both players' crowns; a list being swapped is dressed when it is there.
    if (this.seats() && !this.list.scanning && (this.list.state == "idle" || this.list.state == "move")) this.list.dress();
    var left = false;
    var right = false;
    var don = false;
    for (var p = 0; p < 2; p++) {
        var l = this.pressed(p, LEFT, 1);
        var r = this.pressed(p, RIGHT, 2);
        var d = this.pressed(p, DON, 4);
        if (!this.joined(p)) continue;
        left = left || l;
        right = right || r;
        don = don || d;
        if ((l || r || d) && this.playerAt(1) >= 0) this.drum = p + 1;
    }
    this.clock();
    this.invite();
    this.guide(left || right || don || (this.list.state == "move" && this.list.ticks == 0));
    this.list.tick(left && !right, right && !left, don);
    this.showBest();
    var mode = this.list.state == "idle" || this.list.state == "move" ? "list" : this.list.state;
    if (mode != this.mode) Wd.request("select.state", "mode", mode, 0); // (in the list a held key doesn't repeat)
    this.mode = mode;
};
_global.SS = this;
Wd.on("rows.rebuilt", function() { SS.list.rebuilt(); });
Wd.on("select.back", function() { SS.list.back(); });

// The list under a mouse or a finger: it follows the pull, a tap chooses, the wheel steps.
var pointer = new Object();
pointer.onMouseDown = function() {
    this.down = SS.list != undefined && SS.list.free();
    this.y = SS.main._ymouse;
    this.x = SS.main._xmouse;
    this.pulled = false;
};
pointer.onMouseMove = function() {
    if (!this.down) return;
    if (!SS.list.free()) return this.onMouseLeave();
    var way = this.y - SS.main._ymouse;
    if (way == 0 || (!this.pulled && Math.abs(way) < 15)) return;
    if (!this.pulled) SS.list.grab();
    this.pulled = true;
    this.y = SS.main._ymouse;
    SS.list.drag(way / 135);
};
pointer.onMouseUp = function() {
    var down = this.down;
    this.down = false;
    if (!down) return;
    if (this.pulled) SS.list.release();
    else if (SS.list.free() && Math.abs(this.x) < 560) SS.list.tap(this.y);
};
pointer.onMouseLeave = function() {
    if (this.down && this.pulled) SS.list.release();
    this.down = false;
};
pointer.onMouseWheel = function(delta) {
    if (delta != 0 && !this.down && SS.list != undefined && SS.list.free()) SS.list.wheel(delta < 0 ? 1 : -1);
};
Mouse.addListener(pointer);
