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
// A library's colour, on its folder and on its songs among a search's results (as on Green).
_global.SOURCES = {stock: "pops", nijiiro: "random", tja: "variety", osuLazer: "game", osuStable: "anime", wii: "vocaloid", wiiU: "howto"};
// The rainbow is only on song boards: elsewhere the white boards that have the rainbow backdrop.
_global.plain = function(style) { return style == "random" ? "event1" : style; };
_global.MIXED = {custom: true, sort_select: true}; // their songs keep their own genre's colours
_global.VOICES = {pops: "pops", anime: "anime", game: "gamemusic", kids: "kids", vocaloid: "vocaloid", namco: "namcooriginal",
    variety: "variety", classic: "classic", recent: "recent", howto: "howtoplay", dani: "dani", sort_select: "muzukashisa",
    event1: "touhou", event2: "imas", event5: "ghibli", event6: "youkai", event7: "uuum"};
_global.ICONS = {new: "icon_new", time_new: "icon_new", helping_hand: "icon_papamama"};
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
_global.JOIN_TIME = 96; // a cabinet's other player joined: this long to the entry
_global.STEP_WAIT = 30; // the time is up: before each step off a board that is no song
_global.HOME_MOTION = "result_clear_loop";
// Course select.
_global.PUSHES = 10; // past the last course: oni comes, then ura and oni by turns
_global.DECIDE_REST = 3;
_global.START_WAIT = 120; // from the chosen course's name at rest to the song
// AI battle: the last moments before the loading screen.
_global.AI_START_WAIT = 90;
_global.AI_SOUNDS = {_43: "ai_loading_running", _77: "ai_loading_finish"}; // by the frame of the loading words
_global.AI_MOODS = ["worst", "bad", "normal", "good", "best"];
_global.AI_MOTIONS = ["result_percious_loop", "result_failure_loop", "result_clear_loop", "balloon_loop", "select_loop"];
_global.CHEER_EVERY = 210; // at his best he cheers: at rest first, then the cheer
_global.CHEER_AT = 150;
_global.SECTION_CROWNS = ["none", "silver", "gold", "rainbow"];
_global.CROWN_BADGES = {clear: 1, fullCombo: 2, dondaful: 3};
// The option sheet's rows, as their words end.
_global.OPTIONS = ["speed", "doron", "abekobe", "random", "skip", "position", "voice", "neiro"];
_global.SKIP_ROW = 4;
_global.POSITION_ROW = 5;
_global.VOICE_ROW = 6;
_global.TONE_ROW = 7;
_global.SHEET_WAIT = 60; // the first row takes no hit while the sheet comes in
_global.TONE_WAIT = 12; // the drum sound chosen is heard, don and ka by turns
_global.TONE_EVERY = 30;
_global.TONES = ["taiko", "maturi", "inuneko", "wonderfultaiko", "drum", "tambourine", "wadadon", "clapping", "conga", "8bittaiko", "soya",
    "mekadon", "funassyi", "wrap", "isogai", "akemi", "synthdrum", "shuriken", "puchipuchi", "electric guitar"];
_global.SPEED_ICONS = ["1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "1.7", "1.8", "1.9", "2", "2.5", "3", "3.5", "4"]; // from the second speed

_global.wrap = function(i, n) { return ((i % n) + n) % n; };
// A text the movies keep three clips deep, each by the same name; the outer one's label is its outline's colour.
_global.write = function(board, name, text, label) {
    var clip = board[name];
    clip._visible = text != undefined && text != "";
    if (!clip._visible) return;
    clip.gotoAndStop(label);
    clip[name][name].text = text;
};

// Whether a song has a course below Extreme.
_global.easier = function(row) { return row.levels[0] > 0 || row.levels[1] > 0 || row.levels[2] > 0; };
_global.PAGE = 4; // an osu! set's charts on a page
_global.PAGE_FADE = 6;
_global.BOARDS = 3; // online, a cursor's board as the engine counts them: back, options, drum sound, then the courses
_global.isSet = function(row) { return String(row.source).indexOf("osu") == 0; };
// The charts of the osu! set under the cursor (chart.*); undefined for a song with courses.
_global.readCharts = function(row) {
    var count = Wd.get("chart.count");
    if (!isSet(row) || !(count > 0)) return undefined;
    var charts = [];
    for (var k = 0; k < count; k++)
        charts.push({name: Wd.get("chart.name", k), stars: Wd.get("chart.stars", k), crowns: [Wd.get("chart.crown", k, 1), Wd.get("chart.crown", k, 2)]});
    return charts;
};

// Which of a row's arrows a point is on: -1, 1, or 0 for neither.
_global.arrowOf = function(left, right, x, y) { return left.hitTest(x, y) ? -1 : right.hitTest(x, y) ? 1 : 0; };

// ponytail: our runtime has no Array.splice, unshift or concat.
_global.insert = function(list, at, value) {
    for (var i = list.length; i > at; i--) list[i] = list[i - 1];
    list[at] = value;
};

// A timeline played, and whether it has come to rest since: on the same frame two ticks running.
_global.run = function(clip, label) {
    clip.gotoAndPlay(label);
    clip.seen = undefined;
};
_global.still = function(clip) {
    var rests = clip.seen == clip._currentframe;
    clip.seen = clip._currentframe;
    return rests;
};
_global.rankOf = function(score) {
    var rank = 0;
    while (rank < 7 && score > RANK_SCORES[rank] - 1) rank++; // (undefined >= n is true here)
    return rank;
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
    var sort; var order; var setRow; // (the osu! set whose charts the open board still waits for)
    var randomTicks; var drawn; var random; var expired; var expiredWait; var fetched;
    var root; var kanban; var state; var ticks; var entries; var cur; var open; var openTicks; var lastPos;
    // The position: boards stand at whole numbers without end, board n shows entry n + shift. pos goes after goal.
    var pos; var goal; var shift; var holds; var shows; var front; var crossed; var counted;
    var dragging; var velocity; var openAfter; var heldDir; var heldTicks; var skipAgain;
    var scanning; var scanNext; var scanWait; var rowCount; var rows; var pending; var moved; var said;
    var asked; var searched; var rest; var skipWay; var skipWait; var skipRest; var backdrop; var iconTicks; var iconStep; var previewing; var picked;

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
                rolls: Wd.get("row.rolls", r) == true, title: Wd.get("row.title", r), subtitle: Wd.get("row.subtitle", r),
                swaps: Wd.get("row.subtitleFirst", r) == true, count: Wd.get("row.count", r)};
            row.label = Wd.get("row.style", r);
            row.source = Wd.get("row.source", r);
            row.style = styleNamed(row.label);
            row.genre = styleNamed(Wd.get("row.genre", r));
            if (row.style == undefined) row.style = "custom";
            if (row.kind == "song") {
                row.levels = String(Wd.get("row.levels", r)).split(",");
                row.branches = Wd.get("row.branches", r);
                row.icons = Wd.get("row.icons", r);
                if (this.root.ai && row.icons != undefined) // (no helping hand against him)
                    row.icons = row.icons == "helping_hand" ? undefined : row.icons.split(",helping_hand").join("");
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
        var draws = Wd.get("song.randomUsed") != true;
        if (sorted) {
            list = this.ordered(list);
            for (var s = SORT_RANDOM_EVERY; s <= list.length; s += SORT_RANDOM_EVERY) insert(list, s - 1, s % (2 * SORT_RANDOM_EVERY) == 0 || !draws ? -3 : -2);
            if (songs < SORT_RANDOM_EVERY) list.push(draws ? -2 : -3);
        } else if (draws && songs > 0 && this.rows[list[0]].kind == "song" && !this.rows[list[0]].rolls && this.root.offersRandom()) {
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
        this.face(slot, label == "on" || label == "select_on");
    }

    // Some songs show their subtitle in their title's place until their board opens.
    function face(slot, opened) {
        var e = this.entryAt(this.holds[slot]);
        if (e.kind != "song" || !this.rows[e.row].swaps) return;
        this.titles(this.song(slot).main.board, this.rows[e.row], plain(this.styleOf(e)), !opened);
    }

    function titles(board, row, style, swapped) {
        var sub = row.subtitle == undefined ? undefined : row.subtitle.split("\n").join(" ");
        if (sub == undefined) swapped = false;
        write(board, "text_kanban_title_song", swapped ? sub : row.title, style);
        write(board, "text_song_title_sub", swapped ? row.title : sub, style);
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
        this.shows[slot] = e.kind == "genre" && this.libraryStyle(e) != "random" ? "genre" : "song";
        if (this.shows[slot] == "genre") this.dressGenre(this.genre(slot).main.board, this.rows[e.row]);
        else this.dressSong(this.song(slot).main.board, e);
    }

    // The entry i comes under the middle board, which stays where it is.
    function jumpTo(i) {
        this.pos = this.crossed = this.goal;
        this.shift = i - this.goal;
        this.cur = i;
        this.dress();
        this.face(this.middle(), true); // it is open, or opens as it comes in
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

    // The colour of a folder that is a whole library, by its source.
    function libraryStyle(e) {
        var row = this.rows[e.row];
        return e.kind == "genre" && row.replaces ? SOURCES[row.source] : undefined;
    }

    function dressGenre(board, row) {
        var parts = ["character_l", "character_r", "board_pattern", "board_top", "board_center", "board_bottom"];
        var style = row.replaces && SOURCES[row.source] != undefined ? SOURCES[row.source] : row.style;
        for (var i = 0; i < parts.length; i++) board["instance_" + parts[i]].main.gotoAndStop(i < 2 ? row.style : style);
        if (this.root.ai) board.instance_character_l._visible = board.instance_character_r._visible = false; // (AI-Don stands there)
        var named = row.style != "custom" && !row.replaces && row.style.indexOf("event") != 0;
        var title = named ? Wd.word("folder_" + row.style) : undefined;
        var intro = named ? Wd.word("folder_intro_" + row.style) : undefined;
        write(board, "text_kanban_title_genre", title == undefined ? row.title : title, style);
        write(board, "text_kanban_intro_genre", intro != undefined ? intro
            : row.replaces && row.subtitle != undefined ? row.subtitle.split("\n").join(" ") : row.subtitle, style); // (a library's: written for a narrow board)
    }

    // Inside a genre folder its songs take the folder's colour; where genres mix, their own.
    function styleOf(e) {
        if (e.kind == "back" || e.kind == "random") return e.kind;
        if (e.kind == "reselect") return "sort";
        var row = this.rows[e.row];
        // Songs with another style than their folder's are a search's results.
        if (e.kind == "genre") return this.libraryStyle(e);
        if (e.folder >= 0 && row.label != this.rows[e.folder].label && SOURCES[row.source] != undefined) return SOURCES[row.source];
        var folder = e.folder >= 0 ? this.rows[e.folder].style : row.style;
        return (MIXED[folder] || folder == undefined) && row.genre != undefined ? row.genre : folder == "sort_select" ? "sort" : folder;
    }

    function dressSong(board, e) {
        var style = this.styleOf(e);
        var row = e.kind == "song" || e.kind == "genre" ? this.rows[e.row] : undefined;
        this.dressBoard(board, row, style, row == undefined ? style : plain(style), e.kind);
    }

    // A song's board, or a back or random one (no row). As the random board draws, it shows songs on its own art. A
    // library's folder comes here for its colour (dressSlot), without courses and crowns.
    function dressBoard(board, row, art, style, kind) {
        var back = row == undefined;
        var bare = back || kind == "genre";
        board.instance_board_top.main.gotoAndStop(art);
        board.instance_board_center.main.gotoAndStop(art);
        board.instance_board_bottom.main.gotoAndStop(art);
        board.top_white._visible = board.center_white._visible = board.bottom_white._visible = !back;
        write(board, "text_kanban_title_back", back ? Wd.word(kind == "random" ? "random_select" : kind == "reselect" ? "sort_reselect" : "select_back") : undefined, style);
        if (back) {
            write(board, "text_kanban_title_song", undefined, style);
            write(board, "text_song_title_sub", undefined, style);
        } else this.titles(board, row, style, row.swaps && kind == "song");
        write(board, "text_song_title_ruby", undefined, style);
        this.dressCourses(board.song_kanban_info, bare ? undefined : row);
        for (var p = 0; p < 2; p++) {
            var side = p + 1;
            var seat = this.root.playerAt(p);
            this.dressCrown(board["crown_" + side], bare || seat < 0 ? [] : row.crowns[seat], p);
            this.dressRank(board["rank_" + side], bare || seat < 0 ? [] : row.scores[seat], p);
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
        for (var i = 0; i < 3; i++) if (info["set_oni" + i] != undefined) info["set_oni" + i]._visible = false;
        if (row == undefined) return info.gotoAndStop("none");
        if (isSet(row)) return this.dressSet(info, row);
        var oni = this.root.oni() || !easier(row);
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

    // An osu! set's first charts, each on a copy of the oni box. The engine tells the charts of the song under its
    // cursor only, so the boxes stay empty until the board is open (tick).
    function dressSet(info, row) {
        var charts = row == this.rows[Wd.get("selected.row")] ? readCharts(row) : undefined;
        if (charts == undefined) return info.gotoAndStop("none");
        info.gotoAndStop("oni");
        for (var c = 0; c < PAGE; c++) {
            var box = info.oni;
            if (c < 3) {
                var place = info[COURSES[c]];
                place.gotoAndStop("none");
                box = info["set_oni" + c];
                if (box == undefined) box = info.oni.duplicateMovieClip("set_oni" + c, 200 + c);
                box._x = place._x;
                box._y = info.oni._y;
                box._visible = true;
            }
            var chart = charts[c];
            box.gotoAndStop(chart == undefined ? "none" : "diff_" + Math.min(11, chart.stars));
            box.branch.gotoAndStop("off");
            box.text_course_oni.text = chart == undefined ? "" : chart.name;
        }
    }

    // The crown of the course the player plays, else of the hardest with one.
    function dressCrown(clip, won, side) {
        var course = Wd.get("player.recordCourse", side + 1);
        for (var c = 4; !won[course] && c >= 0; c--) course = c;
        var crown = CROWNS[won[course]];
        clip.gotoAndStop(crown == undefined ? "none" : crown);
        if (crown != undefined) clip[crown].gotoAndStop(COURSES[course]);
    }

    function dressRank(clip, scores, side) {
        var course = Wd.get("player.recordCourse", side + 1);
        for (var c = 4; !(scores[course] > 0) && c >= 0; c--) course = c;
        var rank = rankOf(scores[course]);
        clip.gotoAndStop(RANKS[rank]);
        if (rank > 0) clip[RANKS[rank]].gotoAndStop(COURSES[course]);
    }

    function dressIcon(board, row) {
        var names = row == undefined || row.icons == undefined ? [] : String(row.icons).split(",");
        var icon = board.instance_icon;
        var name = names.length > 0 ? ICONS[names[this.iconStep % names.length]] : undefined;
        icon._visible = name != undefined;
        if (name == undefined) return;
        icon.main.icon.gotoAndStop(name);
        icon.main.icon.papamama.gotoAndStop(Wd.get("app.language") == "ja" ? "jpn" : "en_us");
    }

    // The folder's backdrop: the second copy takes the new one, the first fades off it.
    function setBackdrop() {
        if (this.root.ai) return; // (one room for all)
        var e = this.centre();
        var style = this.libraryStyle(e);
        style = style != undefined ? plain(style) : this.rows[e.folder >= 0 ? e.folder : e.row].style;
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
        if (far < 200) return this.hit(false, false, true);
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
        if (Wd.get("app.arcade") == true) this.leap(this.skipWay, SKIP_STEP);
        else this.move(this.skipWay * SKIP_STEP);
    }

    // A cabinet's jump is one slide: the boards say what is around the new place, and move by one. During another
    // slide that one starts over.
    function leap(way, step) {
        var on = this.pos == this.goal ? way : 0;
        this.shift += way * step - on;
        this.aim(this.goal + on);
        this.pos = this.goal - way;
        this.dress();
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
            // A cabinet's list takes one place a slide: a hit during it counts toward a jump only.
            if (this.pos != this.goal && Wd.get("app.arcade") == true) return;
            Wd.request("sound.play", "ui.ka", this.root.drum);
            return this.move(way);
        }
        if (this.skipRest == 0 && this.skipAgain) return this.jump();
        if (!don || this.pos != this.goal) return;
        // At rest but not open yet: it opens first (tick), so that the engine's cursor is on it too.
        if (this.state == "move") this.openAfter = true;
        else this.decide();
    }

    // silent: the search that opens its folder has had its don.
    function decide(silent) {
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
        if (e.kind == "song") {
            Wd.request("sound.play", "ui.don", this.root.drum);
            if (this.asks(false)) return;
            return this.pick();
        }
        if (e.kind == "genre" && !row.replaces && !row.exits && !(row.count > 0)) return Wd.request("sound.play", "ui.error", this.root.drum);
        if (e.kind == "back") return this.close(e);
        this.quiet();
        if (!silent) Wd.request("sound.play", "ui.don", this.root.drum);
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
        Wd.request("stars.choose", this.sort.picks[0] * 10 + this.sort.picks[1], this.sort.picks[2], this.sort.seat + 1);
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

    // The list replaced by another library's (or this one's left), or with a search's folder in it, to open at once.
    function rebuilt(search) {
        this.searched = search == true;
        if (this.searched) {
            this.pending = undefined;
            this.dragging = this.openAfter = false;
            this.heldTicks = 0;
            this.moved = true;
            this.sort.hide();
            this.root.guide(true); // it had grown over the list while the search was typed
            if (this.root.courses.state != "closed") this.root.courses.leave();
            if (this.state == "return") return; // read once the list is back (tick)
            this.state = "load";
        } else if (this.state == "open") this.pending = {};
        else this.state = "load";
        this.scan();
    }

    function place() {
        this.build();
        var row = this.pending.title == undefined ? undefined : this.rowNamed(this.pending.title);
        if (row == undefined) row = Math.max(0, Wd.get("selected.row"));
        // Nothing to return to: the first genre, as the game starts.
        if (row == 0 && this.state == "load" && !this.searched)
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
        this.setRow = song && isSet(this.rows[this.centre().row]) ? this.centre().row : undefined;
        Wd.request("select.row", this.centre().row);
        if (this.previewing && !song) Wd.request("song.stop", true); // the menu's own music again
        this.previewing = song;
    }

    function tick(left, right, don) {
        if (this.scanning) this.scanTick();
        if (this.setRow != undefined && this.setRow == Wd.get("selected.row")) {
            if (this.open && !this.scanning && this.setRow == this.centre().row)
                this.dressCourses(this.song(this.middle()).main.board.song_kanban_info, this.rows[this.setRow]);
            this.setRow = undefined;
        }
        this.ticks++;
        this.openTicks++;
        if (this.skipWait > 0) this.skipWait--;
        if (this.skipRest > 0) this.skipRest--;
        if (this.state == "courses" || this.state == "asking") return;
        if (this.state == "picked") {
            if (!still(this.song(this.middle()).main.board)) return;
            this.state = "courses";
            return this.root.courses.open(this.centre(), this.rows[this.centre().row], this.expired, this.picked);
        }
        if (this.state == "return") {
            if (!still(this.root.main)) return;
            this.root.main.course_select._visible = this.root.main.option._visible = false;
            this.state = "idle";
            if (this.searched) {
                this.state = "load";
                this.scan();
            }
        }
        if (this.state == "load") {
            if (this.scanning) return;
            this.place();
            this.kanban._visible = true;
            this.play(this.middle(), "select_on");
            this.openTicks = 0;
            this.arrive();
            if (!this.moved) Wd.request("sound.play", "voice_senkuoku_v12a/senkyoku_loop");
            Wd.request("select.ready");
            if (!this.searched) return;
            this.searched = false;
            var found = this.rows[this.centre().row];
            this.lastPos[found.title] = undefined; // the same search again starts on its first song too
            if (this.centre().kind == "genre" && found.count > 0) this.decide(true);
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
            if (this.timeIsUp()) this.sort.hide();
            else this.sort.tick(left, right, don);
            if (!this.sort.open) this.state = "idle";
            if (this.sort.chosen) this.openSorted();
            return;
        }
        if (this.state == "idle" && this.timeIsUp()) return this.timeUp();
        // Online, the other player's song: straight to its courses.
        if (this.state == "idle" && Wd.get("select.forced") == true) return this.centre().kind == "song" ? this.pick() : this.decide(true);
        if (!this.dragging && !this.expired) this.hit(left, right, don);
    }

    function timeIsUp() { return this.expired || Wd.get("timer.left") == 0; }

    // The time ran out: a folder opens, a song is taken; whatever is neither is stepped over.
    function timeUp() {
        if (!this.expired) {
            Wd.request("sound.play", "se_common_v12a/don_big");
            Wd.request("select.extend", "list"); // the clock stands at 30 until the courses
        }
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
        var side = this.root.drum == 2 ? 1 : 0;
        var seat = this.root.playerAt(side);
        var course = Wd.get("player.recordCourse", side + 1);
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
        if (!this.asks(true)) this.pick(true);
    }

    // Online, the chooser is asked about the song first; yes brings the other player to its courses too.
    function asks(drawn) {
        if (Wd.get("select.asks") != true || !Wd.request("select.propose")) return false;
        this.asked = drawn;
        this.state = "asking";
        return true;
    }

    function answered(yes) {
        if (this.state != "asking") return;
        this.state = "idle";
        if (yes) this.pick(this.asked);
    }

    // The song in the middle is taken: its board flashes, then the courses come.
    function pick(drawn) {
        this.picked = drawn == true;
        this.state = "picked";
        this.root.don("full_combo");
        run(this.song(this.middle()).main.board, "song_decide");
    }

    // From the courses.
    function comeBack() {
        this.kanban.gotoAndStop("wait");
        this.dress();
        this.play(this.middle(), "on");
        this.rest = 0;
        this.expired = false;
        this.state = "return";
    }

    // The course the open by-difficulty folder is of, for one of its songs.
    function sortedCourse(e) {
        return e.folder >= 0 && this.rows[e.folder].style == "sort_select" && this.sort.picks != undefined ? this.sort.picks[0] : undefined;
    }

    function back() {
        if (this.state == "courses") return this.root.courses.cancel();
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
            // What the account chose last, on any day; before a choice, the course and stars played last.
            var last = Wd.get("stars.choice", this.seat + 1);
            var order = last == undefined ? 0 : Wd.get("stars.choiceOrder", this.seat + 1);
            if (last == undefined) last = Wd.get("stars.last", this.seat + 1);
            this.picks = last == undefined ? [0, 0, 0] : [Math.floor(last / 10), last % 10, order];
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
        return this.root.oni() ? 4 : 2;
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
            if (this.at >= 1 && this.songs == 0) return Wd.request("sound.play", "ui.error", this.root.drum);
            Wd.request("sound.play", "ui.don", this.root.drum);
            this.rows[this.at].cursor_instance.gotoAndStop("off");
            if (++this.at < 3) this.rows[this.at].cursor_instance.gotoAndPlay("on");
            else this.ending = SORT_END;
            return;
        }
        if (left || right) this.change(left);
    }

    function change(left) {
        this.picks[this.at] = Math.max(0, Math.min(this.most(this.at), this.picks[this.at] + (left ? -1 : 1)));
        this.show(this.at);
        // (The movie names its arrows the wrong way round.)
        this.rows[this.at][left ? "right_arrow_instance" : "left_arrow_instance"].gotoAndPlay("select");
        Wd.request("sound.play", "ui.ka", this.root.drum);
    }

    function hide() {
        this.clip.gotoAndStop("wait");
        this.open = this.chosen = false;
    }

    // A row's arrows step it, the row itself is chosen (one the cursor isn't on gets it first), beside the window is Back.
    function tap(x, y) {
        if (this.wait > 0 || this.ending != undefined) return;
        if (!this.clip.main_instance.hitTest(x, y)) {
            this.at = 0; // out of the window from any row
            return this.cancel();
        }
        for (var i = 0; i < 3; i++) {
            var row = this.rows[i];
            if (!row.hitTest(x, y)) continue;
            var other = i != this.at;
            if (other) {
                this.rows[this.at].cursor_instance.gotoAndStop("off");
                this.at = i;
                row.cursor_instance.gotoAndPlay("on");
            }
            var way = arrowOf(row.right_arrow_instance, row.left_arrow_instance, x, y);
            if (way != 0) return this.change(way < 0);
            if (!other) return this.tick(false, false, true);
            return Wd.request("sound.play", "ui.ka", this.root.drum);
        }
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

// ---- Course select: back, options, then the courses, each side of the screen its own cursor. ----

class NijiiroCourses {
    // state: closed, in (the boards slide in), cursor (the cursors do), choose, reveal (the oni board comes or turns),
    // decided, started. Places: 0 back, 1 options, 2 to 4 easy to hard, 5 oni or ura.
    var root; var clip; var board; var sheets; var state; var ticks; var e; var row; var drawn;
    var at; var done; var pushes; var rest; var turner; var extended;
    var late; // the list's time ran out: no way back
    var bare; // this screen's did, over the options: the courses alone are left
    var showsOni; var showsUra;
    // An osu! set lists its charts (all Extreme) instead, four a page: row is then the page, as a song of four courses.
    var charts; var page; var chosen; var turning;
    // Online: the other player's cursor as last shown, whether it is on this page, their course; and this player's as told.
    var seen; var here; var theirs; var told;

    function NijiiroCourses(root) {
        this.root = root;
        this.clip = root.main.course_select;
        this.board = this.clip.main.board;
        this.sheets = [new NijiiroSheet(root, 0), new NijiiroSheet(root, 1)];
        this.state = "closed";
        this.at = [0, 0];
        this.done = [false, false];
        this.turner = -1;
        this.clip._visible = root.main.option._visible = false;
        this.board.enemy_instance._visible = this.board.player_instance._visible = false;
        this.board.aprilfool_1p_instance._visible = this.board.aprilfool_2p_instance._visible = false;
    }

    function open(e, row, late, drawn) {
        this.e = e;
        this.row = row;
        this.late = late == true;
        this.drawn = drawn == true;
        this.bare = this.extended = false;
        this.rest = 0;
        this.turner = -1;
        this.done = [false, false];
        this.pushes = [0, 0];
        var sorted = this.root.list.sortedCourse(e);
        // A song without an easier course shows its last one at once.
        this.showsOni = this.root.oni() || !easier(row);
        this.showsUra = row.levels[4] > 0 && this.showsOni && (sorted == 4 || !(row.levels[3] > 0));
        this.charts = readCharts(row);
        this.chosen = [];
        this.seen = this.theirs = undefined;
        this.here = false;
        if (this.charts != undefined) {
            this.page = 0;
            for (var p = 1; p >= 0; p--) {
                var chart = this.root.joined(p) ? Wd.get("player.lastChart", p + 1) : undefined;
                if (chart != undefined) this.page = Math.floor(chart / PAGE);
            }
            this.showsOni = true;
            this.showsUra = false;
            sorted = undefined;
            this.fillPage();
        }
        this.dress();
        for (var side = 0; side < 2; side++) this.seat(side, sorted);
        this.clip._visible = this.root.main.option._visible = true;
        this.root.main.control_guide_instance._visible = false;
        run(this.root.main, "change_courseselect");
        Wd.request("sound.play", "voice_senkuoku_v12a/select_song");
        var left = Wd.get("timer.left");
        if (left != undefined && (left < 30 || this.late)) Wd.request("select.extend", "course");
        this.state = "in";
    }

    // Where a side's cursor starts: the sorted folder's course, else the one played last; back on a credit's first song.
    function seat(side, sorted) {
        var p = this.root.playerAt(side);
        var last = p < 0 || (Wd.get("song.stages") != undefined && Wd.get("song.stage") < 2) ? undefined : Wd.get("player.lastCourse", p + 1);
        if (sorted != undefined) last = Math.min(3, sorted);
        if (this.charts != undefined) {
            var chart = Wd.get("player.lastChart", p + 1);
            last = p >= 0 && chart != undefined && Math.floor(chart / PAGE) == this.page ? chart % PAGE : undefined;
        }
        this.at[side] = last != undefined && this.has(last + 2) ? last + 2 : this.has(0) ? 0 : this.step(0, 1);
        this.show(side);
        this.mark(side);
        var n = side + 1;
        this.board["player_cursor_" + n].cursor.gotoAndStop("in");
        this.board["course_frame_" + n].frame.gotoAndStop("in");
        this.board["panel_frame_" + n].frame.gotoAndStop("in");
    }

    function fillPage() {
        var from = this.row;
        this.row = {title: from.title, subtitle: from.subtitle, levels: ["", "", "", "", ""], names: [], crowns: [[], []], scores: [[], []]};
        for (var c = 0; c < PAGE; c++) {
            var chart = this.charts[this.page * PAGE + c];
            if (chart == undefined) break;
            this.row.levels[c] = chart.stars;
            this.row.names[c] = chart.name;
            this.row.crowns[0][c] = chart.crowns[0];
            this.row.crowns[1][c] = chart.crowns[1];
        }
    }

    // The next page of charts or the one before, round the ends; the boards fade over (turned at the darkest).
    function turnPage(side, way) {
        this.turning = {side: side, way: way, ticks: 0};
        this.state = "page";
    }

    function turnTick() {
        var t = ++this.turning.ticks;
        for (var c = 1; c <= PAGE; c++) this.board["instance_board_" + c]._alpha = 100 * Math.abs(PAGE_FADE - t) / PAGE_FADE;
        if (t == PAGE_FADE) {
            var pages = Math.ceil(this.charts.length / PAGE);
            this.page = (this.page + this.turning.way + pages) % pages;
            this.fillPage();
            this.dressBoards();
            for (var side = 0; side < 2; side++) {
                if (this.at[side] >= 2 && !this.done[side]) {
                    if (side == this.turning.side) this.at[side] = this.turning.way > 0 ? this.step(1, 1) : this.step(6, -1);
                    else if (!this.has(this.at[side])) this.at[side] = this.step(this.at[side], -1);
                }
            }
            this.show(0);
            this.show(1);
        }
        if (t == 2 * PAGE_FADE) this.state = "choose";
    }

    // Somebody joined while the courses are open.
    function joined() {
        if (this.state == "closed" || this.state == "decided" || this.state == "started") return;
        this.dress();
        for (var side = 0; side < 2; side++) if (!this.done[side]) this.seat(side);
        this.enter();
    }

    function has(place) {
        if (place == 0) return !this.late && !this.bare;
        if (place == 1) return !this.bare && this.root.offersRandom();
        if (place < 5) return this.row.levels[place - 2] > 0;
        return this.showsOni && (this.row.levels[3] > 0 || this.row.levels[4] > 0);
    }

    function step(from, way) {
        for (var place = from + way; place >= 0 && place <= 5; place += way) if (this.has(place)) return place;
        return from;
    }

    // The course a side stands on (0 easy to 4 ura); undefined on back and options.
    function course(side) {
        if (this.remote(side) && this.theirs != undefined) return this.theirs;
        var place = this.at[side];
        return place < 2 ? undefined : place == 5 && this.showsUra ? 4 : place - 2;
    }

    // ---- The boards. ----

    function dress() {
        var b = this.board;
        b.instance_backboard.main.gotoAndStop(plain(this.root.list.styleOf(this.e)));
        b.text_title_song.text_title_song.text = this.row.title;
        b.text_song_title_sub.text_song_title_sub.text = this.row.subtitle == undefined ? "" : this.row.subtitle;
        b.instance_return_board.gotoAndStop("return");
        b.instance_option_board.gotoAndStop("option");
        this.dressSides();
        b.instance_guide._visible = false;
        this.dressBoards();
    }

    function dressBoards() {
        var b = this.board;
        var pages = this.charts == undefined ? 1 : Math.ceil(this.charts.length / PAGE);
        b.text_song_title_ruby.text_song_title_ruby.text = pages > 1 ? (this.page + 1) + " / " + pages : "";
        for (var i = 0; i < PAGE; i++) b["instance_board_" + (i + 1)]._visible = this.charts == undefined || this.row.levels[i] > 0;
        for (var c = 0; c < 3; c++) {
            var one = b["instance_board_" + (c + 1)];
            one.gotoAndStop("normal");
            this.dressCourse(one.main, c, "");
        }
        this.dressHelp();
        b.instance_board_4.gotoAndStop("oni");
        this.turned(this.showsOni ? this.showsUra ? "course_ura" : "course_oni" : "off", false);
    }

    function dressSides() {
        var option = this.board.instance_option_board.option_main;
        this.board.instance_return_board.return_main.gotoAndStop(this.has(0) ? "on" : "off");
        option.gotoAndStop(this.has(1) ? "on" : "off");
        option._visible = this.root.offersRandom();
    }

    // The fourth board at one of its labels; both its faces are dressed, as a turn shows them together.
    function turned(label, plays) {
        var oni = this.board.instance_board_4.oni_main;
        if (plays) run(oni, label);
        else oni.gotoAndStop(label);
        this.dressCourse(oni.board_oni, 3, "_oni");
        this.dressCourse(oni.board_ura, 4, "_ura");
        oni.ura_popup.gotoAndStop("none");
    }

    function dressCourse(clip, c, face) {
        var stars = Number(this.row.levels[c]);
        clip.gotoAndStop(stars > 0 ? "diff_" + Math.min(11, stars) : "none");
        clip.diff_background.gotoAndStop(this.charts != undefined ? "oni" : COURSES[c]);
        clip["text_course_title" + face].text_course_title.text = this.charts != undefined ? this.row.names[c]
            : Wd.word("course_" + (c == 3 ? "mania" : COURSES[c]));
        var branch = clip["branch" + face];
        branch.gotoAndStop((this.row.branches >> c) & 1 ? "branch" : "none");
        branch.text_course_branch.text_course_branch.text = Wd.word("courseselect_branch");
        clip.support.gotoAndStop("none");
        clip.instance_icon.main.board_com_icon_mc.com_select.gotoAndStop("none");
        for (var side = 0; side < 2; side++) {
            var p = this.root.playerAt(side);
            var crown = p < 0 ? undefined : CROWN_BADGES[this.row.crowns[p][c]];
            // The ranks on the course the player's records are of; oni's and ura's are one.
            var rank = p >= 0 && Math.min(3, c) == Wd.get("player.recordCourse", side + 1) ? rankOf(this.row.scores[p][c]) : 0;
            var crowns = clip["crown_" + (side + 1) + "p"];
            var ranks = clip["rank_" + (side + 1) + "p"];
            crowns._visible = crown != undefined; // (without one no empty socket either)
            ranks._visible = rank > 0;
            if (crowns._visible) crowns.gotoAndStop("badge_crown_" + crown);
            if (ranks._visible) ranks.gotoAndStop("badge_rank_" + rank);
        }
    }

    // The helping hand on Easy: for one player, whose other drum isn't the song skip.
    function dressHelp() {
        var p = this.root.playerAt(0);
        var support = this.board.instance_board_1.main.support;
        var on = this.root.playerAt(1) < 0 && Wd.get("song.helpingHand") == true && Wd.get("player.songSkip", p + 1) != true;
        support.gotoAndStop(on ? "support" : "none");
        if (!on) return;
        support.papamama.gotoAndStop(Wd.get("app.language") == "ja" ? "jpn" : "en_us");
        support.text_course_support.text_course_support.text = Wd.word("courseselect_support");
    }

    // ---- The cursors, their frames, and the course's name behind each Don-chan. ----

    function show(side) {
        var n = side + 1;
        var place = this.at[side];
        var cursor = this.board["player_cursor_" + n];
        var frame = this.board["course_frame_" + n];
        var panel = this.board["panel_frame_" + n];
        cursor._visible = frame._visible = panel._visible = this.root.playerAt(side) >= 0 && this.turner != side
            && (this.remote(side) ? this.here : this.charts == undefined || !this.done[side] || Math.floor(this.chosen[side] / PAGE) == this.page); // (decided on another page)
        cursor.gotoAndStop((this.root.playerAt(1) >= 0 && this.at[0] == this.at[1] && (this.here || this.root.partner() < 0) ? "pos_" : "pos_center_") + (place + 1));
        cursor.cursor.player_icon.gotoAndStop(n + "p");
        panel.gotoAndStop(place == 0 ? "back" : place == 1 ? "option" : "none");
        frame.gotoAndStop(place > 1 ? "pos_" + (place - 1) : "none");
    }

    function mark(side) {
        var clip = this.board["instance_mark_" + (side + 1) + "p"];
        clip._visible = this.root.playerAt(side) >= 0 && (!this.remote(side) || this.seen != undefined);
        var course = this.course(side);
        var label = course == undefined ? "none" : "course_" + (this.charts != undefined ? 4 : course + 1);
        clip.main.gotoAndPlay("start");
        clip.main.mark_course.gotoAndStop(label);
        clip.main.mark_course_white.gotoAndStop(label);
        clip.main.mark_course_white_2.gotoAndStop(label);
    }

    function frames(label) {
        for (var n = 1; n <= 2; n++) {
            this.board["panel_frame_" + n].frame.gotoAndPlay(label);
            this.board["course_frame_" + n].frame.gotoAndPlay(label);
        }
    }

    function enter() {
        run(this.board.player_cursor_1.cursor, "in");
        run(this.board.player_cursor_2.cursor, "in");
        this.frames("in");
        this.state = "cursor";
    }

    // ---- Playing it. ----

    function tick(hits) {
        if (this.root.partner() >= 0) {
            this.tell();
            this.watch();
        }
        if (this.state == "closed" || this.state == "started") return;
        if (this.state == "in") {
            if (!still(this.root.main)) return;
            var guide = this.board.instance_guide;
            guide._visible = true;
            guide.gotoAndPlay("fadein");
            guide.main.gotoAndStop("s_menfuchi_kr");
            guide.main.select_instance.text_guide_instance.text_guide.text = Wd.word("select");
            guide.main.decide_instance.text_guide_instance.text_guide.text = Wd.word("decide");
            return this.enter();
        }
        if (this.state == "cursor") {
            if (!still(this.board.player_cursor_1.cursor)) return;
            this.frames("select");
            this.state = "choose";
            return;
        }
        if (this.state == "decided") return this.starting();
        for (var s = 0; s < 2; s++) {
            var busy = this.sheets[s].state != "closed";
            if (busy) this.sheets[s].tick(hits[s]);
            if (busy && this.sheets[s].saved) {
                this.sheets[s].saved = false;
                this.root.dressOptions(s);
                this.dressHelp();
            }
            hits[s].taken = busy;
        }
        if (this.state == "page") return this.turnTick();
        if (this.state == "reveal") {
            if (still(this.board.instance_board_4.oni_main)) this.revealed();
            return;
        }
        var left = Wd.get("timer.left");
        if (left == 0 && !this.extended) return this.expire();
        if (left > 0) this.extended = false;
        if (this.rest > 0) {
            this.rest--;
            return;
        }
        for (var side = 0; side < 2; side++) {
            var hit = hits[side];
            if (this.state != "choose" || this.done[side] || hit.taken || this.root.playerAt(side) < 0) continue;
            if (hit.don) {
                Wd.request("sound.play", "ui.don", this.root.drumOf(side));
                this.rest = DECIDE_REST;
                this.choose(side);
            } else if (hit.left != hit.right) this.move(side, hit.left ? -1 : 1);
        }
    }

    // ---- Online: the other player's cursor on the same song (select.partner*), and this one's for them. ----

    function remote(side) { return this.root.partner() == side; }

    // The side of who plays here (of two, the first who hasn't chosen).
    function mine() { return this.root.partner() >= 0 ? 1 - this.root.partner() : this.done[0] ? 1 : 0; }

    function tell() {
        var side = this.mine();
        var key;
        if (this.state != "closed" && this.state != "in") key = [this.at[side], this.page, this.done[side]].join();
        if (key == this.told) return;
        this.told = key;
        if (key == undefined) return Wd.request("select.hover");
        Wd.request("select.hover", this.at[side] < 2 ? this.at[side] : this.at[side] - 2 + BOARDS, this.charts == undefined ? 0 : this.page,
            this.done[side], side + 1);
    }

    function watch() {
        if (this.state != "choose" && this.state != "decided" && this.state != "started") return;
        var side = this.root.partner();
        var course = Wd.get("select.partnerCourse"); // decided
        var chart = this.charts == undefined ? undefined : Wd.get("select.partnerChart");
        var board = Wd.get("select.partnerBoard");
        var place;
        if (course != undefined) place = 2 + (chart != undefined ? chart % PAGE : Math.min(3, course));
        else if (board != undefined) place = board < BOARDS ? Math.min(1, board) : board - BOARDS + 2;
        var page = chart != undefined ? Math.floor(chart / PAGE) : Wd.get("select.partnerPage");
        var done = place != undefined && (course != undefined || Wd.get("select.partnerDecided") == true);
        var key = place == undefined ? undefined : [place, page, done, course, this.page].join();
        if (key == this.seen) return;
        // They called oni up: it shows here too.
        if (place == 5 && !this.showsOni && this.state == "choose" && this.turns()) return this.call(side);
        var was = this.done[side];
        var moved = this.seen == undefined || place != this.at[side] || course != this.theirs;
        this.seen = key;
        this.theirs = course;
        this.here = place != undefined && (this.charts == undefined || page == undefined || page == this.page);
        this.done[side] = done;
        if (place != undefined) this.at[side] = place;
        this.show(0);
        this.show(1);
        if (done && !was) {
            this.mark(side);
            this.decide(side);
            Wd.request("don.motion", undefined, "entry_select_loop_p" + (side + 1), side + 1);
        } else if (was && !done) this.undecide(side);
        else if (moved) this.mark(side);
    }

    function undecide(side) {
        this.done[side] = false;
        this.board["course_frame_" + (side + 1)].frame.gotoAndPlay("select");
        this.show(side);
        this.mark(side);
        this.root.rest(side + 1);
    }

    // ---- Mouse and touch: a tap on a board chooses it; for two players the first who hasn't yet. ----

    function tap(x, y) {
        if (this.state != "choose" || this.rest > 0) return;
        for (var s = 0; s < 2; s++) if (this.sheets[s].state != "closed") return this.sheets[s].tap(x, y);
        var side = this.mine();
        if (this.done[side]) return;
        for (var place = 0; place <= 5; place++) {
            var clip = this.board[["instance_return_board", "instance_option_board"][place]];
            if (place > 1) clip = this.board["instance_board_" + (place - 1)];
            if (!this.has(place) || !clip.hitTest(x, y)) continue;
            if (place != this.at[side]) {
                this.at[side] = place;
                this.show(0);
                this.show(1);
                this.mark(side);
            }
            Wd.request("sound.play", "ui.don", this.root.drumOf(side));
            this.rest = DECIDE_REST;
            return this.choose(side);
        }
    }

    // Swept aside or wheeled: another page of an osu! set, or the oni board called up or turned over.
    function sweep(way) {
        if (this.state != "choose" || this.sheets[0].state != "closed" || this.sheets[1].state != "closed") return;
        var side = this.mine();
        var paged = this.charts != undefined && this.charts.length > PAGE;
        if (!paged && !this.turns()) return;
        Wd.request("sound.play", "ui.ka", this.root.drumOf(side));
        if (paged) this.turnPage(side, way);
        else this.call(side);
    }

    // Whether there is more behind the last board: oni not shown yet, or a song with oni and ura.
    function turns() {
        var levels = this.row.levels;
        return this.charts == undefined && (this.showsOni ? levels[3] > 0 && levels[4] > 0 : levels[3] > 0 || levels[4] > 0);
    }

    function call(side) {
        if (!this.showsOni) this.reveal(side, "oni_in", "appear_oni");
        else this.reveal(side, this.showsUra ? "change_oni" : "change_ura", "appear_ura");
    }

    function move(side, way) {
        Wd.request("sound.play", "ui.ka", this.root.drumOf(side));
        if (way < 0) this.pushes[side] = 0;
        var pages = this.charts != undefined && this.charts.length > PAGE;
        if (pages && way < 0 && this.page > 0 && this.at[side] == 2) return this.turnPage(side, way);
        var to = this.step(this.at[side], way);
        if (to != this.at[side]) {
            this.at[side] = to;
            this.board["player_cursor_" + (side + 1)].cursor.gotoAndPlay("move");
            this.show(0);
            this.show(1);
            return this.mark(side);
        }
        if (pages && way > 0) return this.turnPage(side, way);
        if (way > 0 && ++this.pushes[side] >= PUSHES && this.turns()) this.call(side);
    }

    // Pushed past the end long enough: the oni board comes, or turns over. Its cursor waits out of sight.
    // One song breaks up as it turns to ura.
    function reveal(side, label, sound) {
        this.pushes = [0, 0];
        this.showsUra = label == "change_ura";
        this.showsOni = this.root.unlocked = true;
        this.turner = side;
        this.show(side);
        var glitch = this.showsUra && Wd.get("song.uraGlitch") == true ? "_ymkk" : "";
        this.turned(label + glitch, true);
        Wd.request("sound.play", "se_senkyoku_v12a/" + sound + glitch);
        this.state = "reveal";
    }

    function revealed() {
        this.at[this.turner] = 5;
        this.turner = -1;
        this.state = "choose";
        for (var side = 0; side < 2; side++) {
            this.show(side);
            if (this.at[side] == 5 && !this.done[side]) this.mark(side);
        }
    }

    function choose(side) {
        if (this.at[side] == 0) return this.back();
        if (this.at[side] == 1) return this.sheets[side].open();
        if (this.charts != undefined) this.chosen[side] = this.page * PAGE + this.course(side);
        this.decide(side);
        for (var other = 0; other < 2; other++)
            if (this.root.playerAt(other) >= 0 && !this.done[other] && !this.remote(other))
                return Wd.request("don.motion", undefined, "entry_select_loop_p" + (side + 1), side + 1);
        this.confirm();
    }

    function decide(side) {
        this.done[side] = true;
        this.board["course_frame_" + (side + 1)].frame.gotoAndPlay("choose");
        run(this.board["instance_mark_" + (side + 1) + "p"].main, "course_decide_start");
    }

    // Everybody has a course.
    function confirm() {
        for (var side = 0; side < 2; side++) {
            var p = this.root.playerAt(side);
            if (p < 0 || this.remote(side)) continue; // (the other player's game sends theirs)
            this.decide(side);
            Wd.request("sound.play", "voice_senkuoku_v12a/select_difficulty_" + (this.root.ai ? "ai_" : "") + this.root.letter(side));
            if (this.root.ai) for (var n = 1; n <= 2; n++) Wd.request("don.motion", "entry_select_loop_p2", undefined, n);
            else Wd.request("don.motion", "select_out_p" + (side + 1), undefined, side + 1); // (he stays as it ends)
            if (this.charts != undefined) Wd.request("select.chart", this.chosen[side], p + 1);
            else Wd.request("select.course", COURSES[this.course(side)], p + 1);
        }
        this.state = "decided";
        this.ticks = 0;
    }

    function starting() {
        if (this.ticks == 0 && !still(this.board["instance_mark_" + (this.remote(0) ? 2 : 1) + "p"].main)) return;
        if (++this.ticks < (this.root.ai ? AI_START_WAIT : START_WAIT)) return;
        if (this.root.ai && !this.root.loaded(this.ticks == AI_START_WAIT)) return;
        this.state = "started";
        if (this.drawn) Wd.request("select.state", "randomUsed", true, 0);
        if (Wd.request("song.start")) return;
        Wd.request("sound.play", "ui.error", this.root.drum);
        this.root.dressAi();
        if (Wd.get("select.forced") != true) return this.back();
        this.state = "choose";
        this.undecide(this.mine());
    }

    function back() {
        // The other player's song: there is no list to go to, back leaves the room (the engine asks first).
        if (Wd.get("select.forced") == true) return Wd.request("select.title");
        run(this.root.main, "change_songselect");
        for (var side = 1; side <= 2; side++) this.root.rest(side);
        var left = Wd.get("timer.left");
        if (left != undefined && left < 30) Wd.request("select.extend", "course");
        this.root.main.control_guide_instance._visible = true;
        this.state = "closed";
        this.root.list.comeBack();
    }

    // The list was replaced under the courses.
    function leave() {
        this.sheets[0].reset();
        this.sheets[1].reset();
        this.back();
    }

    // Home: out of the options first, then of the courses.
    function cancel() {
        // Online, chosen and waiting for the other player: the choice is taken back.
        if (this.state == "started" && Wd.request("select.unpick")) {
            Wd.request("sound.play", "ui.cancel", this.root.drum);
            this.state = "choose";
            return this.undecide(this.mine());
        }
        if (this.state != "choose" || Wd.get("app.arcade") == true) return;
        Wd.request("sound.play", "ui.cancel", this.root.drum);
        var sheet = this.sheets[this.root.drum == 2 ? 1 : 0];
        if (sheet.state != "closed") sheet.close();
        else this.back();
    }

    // The time ran out. Over the options: ten seconds more, with nothing but the courses. Else what the cursors are on.
    function expire() {
        Wd.request("sound.play", "se_common_v12a/don_big");
        this.extended = true;
        var options = false;
        var leaves = false;
        for (var s = 0; s < 2; s++) {
            if (this.root.playerAt(s) < 0 || this.done[s]) continue;
            options = options || this.at[s] == 1 || this.sheets[s].state != "closed";
            leaves = leaves || this.at[s] == 0;
        }
        if (options) {
            this.bare = true;
            this.dressSides();
            Wd.request("select.extend", "options");
        } else if (leaves) return this.back();
        for (var side = 0; side < 2; side++) {
            if (this.root.playerAt(side) < 0 || this.done[side]) continue;
            if (!options) {
                this.choose(side);
                continue;
            }
            if (this.sheets[side].state != "closed") this.sheets[side].close();
            this.at[side] = this.step(1, 1);
        }
        if (!options) return;
        for (var n = 0; n < 2; n++) {
            this.show(n);
            if (!this.done[n]) this.mark(n);
        }
    }
}

// ---- The option sheet of a side: a row after the other, kept once the last is done. ----

class NijiiroSheet {
    var root; var side; var player; var board; var at; var state; var ticks; var picks; var place; var boxed; var tones; var saved;
    var skip; var position;

    function NijiiroSheet(root, side) {
        this.root = root;
        this.side = side;
        this.board = root.main.option.main[side == 0 ? "board_left" : "board_right"];
        this.reset();
    }

    function reset() {
        this.state = "closed";
        this.saved = false;
        this.board.gotoAndStop("in");
        this.board._visible = false;
    }

    function open() {
        var p = this.root.playerAt(this.side);
        this.player = p + 1;
        var b = this.board.board;
        var alone = this.root.playerAt(1) < 0;
        this.tones = [];
        for (var t = 0; t < Wd.get("tone.count"); t++) if (Wd.get("tone.available", t, this.player) != false) this.tones.push(t);
        var tone = 0;
        for (var i = 0; i < this.tones.length; i++) if (this.tones[i] == Wd.get("player.tone", this.player)) tone = i;
        this.place = this.number("player.notePosition");
        this.picks = [this.number("player.speedIndex"), this.flag("player.doron"), this.flag("player.abekobe"), this.number("player.random"),
            this.flag("player.songSkip"), this.place != 0 ? 1 : 0, this.flag("player.voiceOff"), tone];
        b.text_option_title.text_option_title.text = Wd.word("option_title");
        b.player_icon.gotoAndStop(this.side == 0 ? "1p" : "2p");
        b.player_icon_base.gotoAndStop(this.side == 0 ? "1p" : "2p");
        // Each half has both halves' windows: its own beside it.
        var own = this.side == 0 ? "l" : "r";
        b.position_left._visible = b.position_right._visible = b.skip_left._visible = b.skip_right._visible = false;
        b.onp_position_l_mc._visible = b.onp_position_r_mc._visible = b.enso_skip_l_mc._visible = b.enso_skip_r_mc._visible = false;
        this.skip = b["enso_skip_" + own + "_mc"];
        this.position = b["onp_position_" + own + "_mc"];
        this.skip.enso_skip_text.enso_skip_text.text = Wd.word("option_enso_skip_window");
        this.position["onp_position_text_" + own].close_text.close_text.text = Wd.word("option_position_window");
        for (var r = 0; r < OPTIONS.length; r++) {
            var row = this.row(r);
            row.gotoAndStop(r == SKIP_ROW && !alone ? "grayout" : "default");
            row.text_option_name.text_option_name.text = Wd.word("option_" + OPTIONS[r]);
            this.light(r, false);
            this.show(r);
        }
        this.boxed = false;
        this.saved = false;
        this.at = 0;
        this.light(0, true);
        this.ticks = 0;
        this.state = "open";
        this.board._visible = true;
        run(this.board, "in");
        Wd.request("sound.play", "voice_senkuoku_v12a/select_option_" + this.root.letter(this.side));
    }

    function number(name) { return Number(Wd.get(name, this.player)) || 0; }
    function flag(name) { return Wd.get(name, this.player) == true ? 1 : 0; }
    function row(r) { return this.board.board["selector_" + (r + 1)]; }
    function choices(r) { return r == 0 ? 15 : r == 3 ? 3 : r == TONE_ROW ? this.tones.length : 2; }

    function light(r, on) {
        var row = this.row(r);
        row.select_cursor.gotoAndStop(on ? "on" : "off");
        row.arrow_left.gotoAndStop(on ? "on" : "off");
        row.arrow_right.gotoAndStop(on ? "on" : "off");
    }

    function show(r) {
        var pick = this.picks[r];
        var word = r == 0 ? "option_speed_0" + (pick < 9 ? "0" : "") + (pick + 1)
            : r == 3 ? ["option_no", "option_kimagure", "option_detarame"][pick]
            : r == VOICE_ROW ? ["option_yes", "option_no"][pick]
            : r == TONE_ROW ? "neiro_" + TONES[this.tones[pick]] : pick == 1 ? "option_on" : "option_off";
        this.row(r).text_item_name.text_item_name.text = Wd.word(word);
        this.row(r).option_select_change_mc.gotoAndStop(pick == 0 ? "default" : "change");
    }

    // The note position's window: five places either way.
    function showPlace() {
        var select = this.position.onp_position_select;
        select.gotoAndStop(this.place == 0 ? "0" : (this.place < 0 ? "left" : "right") + Math.abs(this.place));
        var n = this.place + 6;
        select.text_onp_position.text_position.text = Wd.word("option_position_0" + (n < 10 ? "0" : "") + n);
    }

    function tick(hit) {
        if (this.state == "out") {
            if (still(this.board)) this.reset();
            return;
        }
        this.ticks++;
        if (this.at == 0 && this.ticks < SHEET_WAIT) return;
        if (this.at == TONE_ROW && this.ticks >= TONE_WAIT && (this.ticks - TONE_WAIT) % TONE_EVERY == 0)
            Wd.request("sound.play", "se_neiro_" + (this.tones[this.picks[TONE_ROW]] < 10 ? "0" : "") + this.tones[this.picks[TONE_ROW]] + "_v12a/"
                + ((this.ticks - TONE_WAIT) / TONE_EVERY % 2 == 0 ? "don_c" : "katsu_c"));
        if (hit.don) {
            Wd.request("sound.play", "ui.don", this.root.drumOf(this.side));
            return this.next();
        }
        if (hit.left != hit.right) this.change(hit.left ? -1 : 1);
    }

    // Arrows step a row, the row itself is chosen (one the cursor isn't on gets it first), beside the sheet it is kept.
    function tap(x, y) {
        if (this.state != "open" || (this.at == 0 && this.ticks < SHEET_WAIT)) return;
        var drum = this.root.drumOf(this.side);
        if (this.boxed) {
            var select = this.position.onp_position_select;
            var step = arrowOf(select.option_select_arrow_left, select.option_select_arrow_right, x, y);
            if (step != 0) return this.change(step);
        }
        for (var r = 0; r < OPTIONS.length; r++) {
            var row = this.row(r);
            if (!row.hitTest(x, y)) continue;
            if (r == SKIP_ROW && this.root.playerAt(1) >= 0) return;
            var other = r != this.at;
            if (other) this.turnTo(r);
            var way = this.boxed ? 0 : arrowOf(row.arrow_left, row.arrow_right, x, y);
            if (way != 0) return this.change(way);
            Wd.request("sound.play", other ? "ui.ka" : "ui.don", drum);
            if (!other) this.next();
            return;
        }
        if (this.board.board.hitTest(x, y)) return;
        Wd.request("sound.play", "ui.don", drum);
        this.turnTo(OPTIONS.length);
    }

    function change(way) {
        Wd.request("sound.play", "ui.ka", this.root.drumOf(this.side));
        if (this.boxed) {
            this.place = Math.max(-5, Math.min(5, this.place + way));
            this.showPlace();
            this.position.onp_position_select["option_select_arrow_" + (way < 0 ? "left" : "right")].gotoAndPlay("select");
            return;
        }
        this.picks[this.at] = wrap(this.picks[this.at] + way, this.choices(this.at));
        this.show(this.at);
        this.row(this.at)[way < 0 ? "arrow_left" : "arrow_right"].gotoAndPlay("select");
        if (this.at == SKIP_ROW) this.skip.gotoAndPlay(this.picks[SKIP_ROW] == 1 ? "skip_on" : "skip_off");
    }

    function next() {
        if (this.at == POSITION_ROW && this.picks[POSITION_ROW] == 1 && !this.boxed) {
            this.boxed = true;
            this.position.gotoAndPlay("open");
            return this.showPlace();
        }
        this.turnTo(this.at + 1 == SKIP_ROW && this.root.playerAt(1) >= 0 ? this.at + 2 : this.at + 1);
    }

    // On to a row; past the last one the choices are kept.
    function turnTo(r) {
        if (this.at == POSITION_ROW) this.position.gotoAndStop("on"); // (its first frame shows nothing)
        this.boxed = false;
        this.light(this.at, false);
        if (this.at == SKIP_ROW) {
            if (this.picks[SKIP_ROW] == 1) this.skip.gotoAndPlay("skip_off");
            else this.skip.gotoAndStop("skip_on");
        }
        this.at = r;
        this.ticks = 0;
        if (this.at >= OPTIONS.length) {
            this.save();
            return this.close();
        }
        this.light(this.at, true);
        if (this.at == SKIP_ROW) {
            this.skip._visible = true;
            if (this.picks[SKIP_ROW] == 1) this.skip.gotoAndPlay("skip_on");
            else this.skip.gotoAndStop("skip_on");
        }
        if (this.at == POSITION_ROW) {
            this.position._visible = true;
            this.position.gotoAndPlay("on");
        }
    }

    function save() {
        var keys = ["speed", "doron", "abekobe", "random", "skip", "position", "voiceOff"];
        for (var r = 0; r < keys.length; r++)
            Wd.request("options.set", keys[r], r == POSITION_ROW ? this.picks[r] * this.place : this.picks[r], this.player);
        if (this.tones.length > 0) Wd.request("tone.choose", this.tones[this.picks[TONE_ROW]], this.player, false);
        this.saved = true;
    }

    function close() {
        this.state = "out";
        run(this.board, "out");
    }
}

// ---- The screen around the list. ----

var held = [0, 0];
var drum; // the drum a sound is for: undefined with one player (centred)
var guideTicks = 0;
var guideOpen = false;
var guided = false;
var second;
var mode;
var touched = false; // a mouse or a finger, as good as a hit for the guide

this.joined = function(p) { return Wd.get("player.joined", p + 1) != false; };
this.pressed = function(p, codes, bit) {
    var down = Key.isDown(codes[p]);
    var was = (this.held[p] & bit) != 0;
    this.held[p] = down ? this.held[p] | bit : this.held[p] & ~bit;
    return down && !was;
};
// The drum the other player of an online room is shown on; -1 without one. Nobody here plays it.
this.partner = function() {
    var there = Wd.get("select.partner");
    return there == undefined || this.joined(there - 1) ? -1 : there - 1;
};
// Whose drum a side of the screen shows: a lone player is on the left whichever they play; -1 nobody's.
this.playerAt = function(side) {
    if (this.joined(0) && this.joined(1) || this.partner() >= 0) return side;
    return side == 1 ? -1 : this.joined(0) ? 0 : 1;
};
// The side the last hit came from.
this.don = function(motion) { Wd.request("don.motion", motion, HOME_MOTION, this.drum == 2 ? 2 : 1); };
// With an account, and at home for everyone.
this.offersRandom = function() {
    return Wd.get("song.stages") == undefined || Wd.get("player.record", 0, 1) != undefined || Wd.get("player.record", 0, 2) != undefined;
};
// Oni and ura show: to who may see them at once, and to all once somebody has called oni up.
var unlocked = false;
this.oni = function() { return this.unlocked || Wd.get("player.showOni", 1) == true || Wd.get("player.showOni", 2) == true; };
// What a side's sounds and voices are for: with one player neither drum's (centred).
this.drumOf = function(side) { return this.playerAt(1) < 0 ? undefined : side + 1; };
this.letter = function(side) { return this.playerAt(1) < 0 ? "c" : side == 0 ? "l" : "r"; };

// A side's Don-chan at rest; AI-Don by his mood.
this.rest = function(side) {
    Wd.request("don.motion", undefined, side == 2 && this.ai ? AI_MOTIONS[Wd.get("ai.mood") - 1] : HOME_MOTION, side);
};

var cheerTicks = 0;
this.cheer = function() {
    if (!this.ai || Wd.get("ai.mood") != AI_MOODS.length) return;
    this.cheerTicks = (this.cheerTicks + 1) % CHEER_EVERY;
    if (this.cheerTicks == CHEER_AT) Wd.request("don.motion", undefined, "full_combo", 2);
    else if (this.cheerTicks == 0) this.rest(2);
};

// The two sides' own parts, again when somebody joins.
var seated;
this.seats = function() {
    var now = this.joined(0) + "," + this.joined(1) + "," + this.partner();
    if (now == this.seated) return false;
    this.seated = now;
    this.drum = undefined;
    var m = this.main;
    for (var p = 0; p < 2; p++) {
        var side = p + 1;
        var here = this.playerAt(p) >= 0 || this.ai; // (AI-Don's side)
        m["don_" + side + "p"]._visible = here;
        m["plate_" + side + "p_instance"]._visible = here;
        if (here) this.rest(side);
        var invite = m["credit_side_instance_" + side];
        invite._visible = !here && !this.ai && (Wd.get("song.stages") == undefined || Wd.get("song.stage") < 2);
        invite.gotoAndPlay("main");
        this.dressRecord(m["playerinfo_instance_" + side], p);
        this.dressOptions(p);
    }
    return true;
};

this.setUp = function() {
    var m = this.main;
    m.shop._visible = m.event1p._visible = m.event2p._visible = m.event_totalwins_instance._visible = false;
    this.dressAi();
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
    board._visible = p >= 0 && p != this.partner() && Wd.get("player.record", 0, side + 1) != undefined;
    if (!board._visible) return;
    var info = board.main_instance;
    info.gotoAndStop("default");
    info.shows = undefined;
    var totals = info.player_board_instance;
    totals.bg_instance.gotoAndStop(BOARD_COURSES[Wd.get("player.recordCourse", side + 1)]);
    var clips = ["crown_instance_1", "crown_instance_2", "crown_instance_3", "iki_instance_1", "iki_instance_2", "iki_instance_3",
        "miyabi_instance_1", "miyabi_instance_2", "miyabi_instance_3", "kiwami_instance"];
    for (var i = 0; i < clips.length; i++) count(totals["num_" + clips[i]], Wd.get("player.record", i, side + 1));
    info.token_instance._visible = info.token_event_instance._visible = false;
    info.bestscore_instance.text_score_title.text = Wd.word("playerboard_scoretitle");
    info.bestscore_instance._visible = false;
};

// In the open by-difficulty folder the board turns to that course and star: its songs, and the player's crowns on them.
this.turnRecords = function() {
    var e = this.list.state == "load" ? undefined : this.list.centre();
    var course = e == undefined ? undefined : this.list.sortedCourse(e);
    var shows = course == undefined ? undefined : course * 10 + this.list.sort.picks[1];
    if (shows != undefined && this.list.scanning) return; // other songs are on their way
    for (var side = 0; side < 2; side++) {
        var board = this.main["playerinfo_instance_" + (side + 1)];
        var info = board.main_instance;
        if (!board._visible || this.ai || info.shows == shows) continue;
        info.gotoAndPlay(shows == undefined ? "defalut_open" : "diff_open"); // (the movie's spelling)
        info.shows = shows;
        if (shows != undefined) this.dressSorted(info.player_board_diff_instance, this.playerAt(side), e.folder, course);
    }
};
this.dressSorted = function(board, p, folder, course) {
    var songs = 0;
    var won = [0, 0, 0]; // cleared, full combo, all good: each counts in those before it
    var rows = this.list.rows;
    for (var r = folder + 1; r < this.list.rowCount && rows[r].depth > 0; r++) {
        if (rows[r].depth != 1 || rows[r].kind != "song") continue;
        songs++;
        var crown = rows[r].crowns[p][course];
        if (crown == "clear" || crown == "fullCombo" || crown == "dondaful") won[0]++;
        if (crown == "fullCombo" || crown == "dondaful") won[1]++;
        if (crown == "dondaful") won[2]++;
    }
    var star = this.list.sort.picks[1] + 1;
    board.bg_instance.gotoAndStop(BOARD_COURSES[course]);
    board.num_star_instance.gotoAndStop(star < 10 ? "ns_0" + star : "ns_10");
    for (var i = 0; i < 3; i++) {
        count(board["num_crown_instance_" + (i + 1)], won[i]);
        count(board["max_crown_instance_" + (i + 1)], songs);
    }
};

// ---- AI battle: AI-Don across the room, the player's wins, and the way into the battle. ----

var ai;
this.dressAi = function() {
    if (!this.ai) return;
    var m = this.main;
    var plate = m.plate_2p_instance.main;
    plate.gotoAndStop("ai");
    plate.plate_player_no._visible = false;
    plate.text_name.text = Wd.word("ai_result_rival_name_default");
    var mood = m.tension_instance.main;
    var name = AI_MOODS[Wd.get("ai.mood") - 1];
    mood.gotoAndStop(name);
    mood.text_tension_name.text_tension_name.text = Wd.word("ai_song_select_tension_name");
    mood.text_tension.text_tension.text = Wd.word("ai_song_select_tension_" + name);
    var words = m.derivation_instance.main;
    words.gotoAndStop(1);
    m.derivation_instance._visible = false;
    this.dressWins();
};
this.dressWins = function() {
    var panel = this.main.totalwins_instance;
    var left = Wd.get("ai.toReward");
    panel._visible = left != undefined;
    if (left == undefined) return;
    panel.main.gotoAndStop(left > 0 ? "normal" : "max");
    digits(panel.main.num_total_wins, Math.min(999999, Wd.get("ai.wins")), "s_0", "n_");
    digits(panel.main.num_next_reward, Math.min(9999, left), "n_0", "n_");
    panel.main.text_total_wins.text_total_wins.text = Wd.word("ai_song_select_total_wins");
    panel.main.text_next_reward.text_next_reward.text = Wd.word("ai_song_select_need_wins");
};
_global.digits = function(clip, value, zero, prefix) {
    var shown = String(value);
    clip.gotoAndStop("n_digit_" + shown.length);
    for (var i = 0; i < shown.length; i++) {
        var digit = shown.charAt(shown.length - 1 - i);
        clip["n" + (i + 1) + "_ins"].gotoAndStop(digit == "0" ? zero : prefix + digit);
    }
};
// The player's best on each section of the song shown, on that course.
this.showSections = function(row, course) {
    var clip = this.main.playerinfo_instance_1.main_instance.crown_section;
    var best;
    var count = row == undefined || Wd.get("selected.row") != this.list.centre().row ? 0 : Wd.get("chart.count");
    for (var i = 0; i < count; i++) if (Wd.get("chart.course", i) == COURSES[course]) best = Wd.get("chart.sections", i);
    clip._visible = best != undefined;
    if (best == undefined) return;
    var crowns = best.split(",");
    clip.gotoAndStop(crowns.length < 5 ? "section_3" : "section_5");
    clip.section_bg.gotoAndStop(BOARD_COURSES[course]);
    clip.section_bg_3.gotoAndStop(BOARD_COURSES[course]);
    clip.section_bg_5.gotoAndStop(BOARD_COURSES[course]);
    for (var s = 0; s < crowns.length; s++) {
        var section = clip["crown_section_" + (s + 1)];
        section.text_section_name.text_section_name.text = Wd.word("ai_song_select_section_" + (s + 1));
        section.crown_level.gotoAndStop(SECTION_CROWNS[Number(crowns[s])]);
    }
};
// The loading words between the choice and the song: true once they are through.
this.loaded = function(first) {
    var words = this.main.derivation_instance.main;
    if (first) {
        this.main.derivation_instance._visible = true;
        words.txt_loading.txt_derivation.text = Wd.word("ai_song_select_derivation_loading");
        words.txt_start.txt_derivation.text = Wd.word("ai_song_select_derivation_start");
        run(words, "init");
        this.main.don_1p.gotoAndPlay("don_effect");
        this.main.don_2p.gotoAndPlay("aidon_effect");
        for (var side = 1; side <= 2; side++) Wd.request("don.motion", undefined, "balloon_loop", side);
        return false;
    }
    var sound = AI_SOUNDS["_" + words._currentframe];
    if (sound != undefined && words.seen != words._currentframe) Wd.request("sound.play", "se_senkyoku_v12a/" + sound);
    return still(words);
};

// The options a side plays with, by its plate; the right side's from the other end.
this.dressOptions = function(side) {
    var clip = this.main["dummy_option_icon_" + (side + 1) + "p"];
    var p = this.playerAt(side) + 1;
    clip._visible = p > 0;
    if (p == 0) return;
    clip.gotoAndStop("menu");
    var icons = [];
    var speed = Wd.get("player.speedIndex", p);
    var random = Wd.get("player.random", p);
    if (speed > 0) icons.push("speedx" + SPEED_ICONS[speed - 1]);
    if (Wd.get("player.doron", p) == true) icons.push("doron");
    if (Wd.get("player.abekobe", p) == true) icons.push("abekobe");
    if (random > 0) icons.push(random == 1 ? "kimagure" : "detarame");
    if (Number(Wd.get("player.notePosition", p)) != 0) icons.push("note_pos");
    for (var i = 0; i < 5; i++) clip.option["option" + (side == 0 ? i : 4 - i)].gotoAndStop(i < icons.length ? icons[i] : "none");
};

// The best score of the song under the cursor, on the course chosen, else the one the player plays (oni and ura by turns).
this.showBest = function() {
    var courses = this.list.state == "courses";
    var e = courses || this.list.state == "idle" || this.list.state == "picked" ? this.list.centre() : undefined;
    for (var side = 0; side < 2; side++) {
        var best = this.main["playerinfo_instance_" + (side + 1)].main_instance.bestscore_instance;
        var p = this.playerAt(side);
        if (this.ai && side == 1) continue;
        best._visible = p >= 0 && e != undefined && e.kind == "song" && !(courses && this.courses.charts != undefined); // (a set's charts: no scores of each)
        if (!best._visible) {
            if (this.ai) this.showSections();
            continue;
        }
        var row = this.list.rows[e.row];
        var course = Wd.get("player.recordCourse", side + 1);
        if (courses && this.courses.course(side) != undefined) course = this.courses.course(side);
        else if (course == 3 && row.levels[4] > 0 && Math.floor(this.list.rest / 90) % 2 == 1) course = 4;
        best.score_icon_instance.gotoAndStop(BOARD_COURSES[course]);
        count(best.score_instance, Number(row.scores[p][course]) > 0 ? Number(row.scores[p][course]) : 0);
        if (this.ai) this.showSections(row, course);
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

// Nobody hits: the guide grows to the middle, and goes back at the next hit. On a cabinet only before the first one.
this.guide = function(hit) {
    this.guideTicks = hit ? 0 : this.guideTicks + 1;
    if (hit) this.guided = Wd.get("app.arcade") == true;
    else if (this.guided) return;
    if (this.guideOpen ? !hit : this.guideTicks != GUIDE_WAIT) return;
    this.guideOpen = !hit;
    this.main.control_guide_instance.main.gotoAndPlay(hit ? "to_default" : "to_center");
};

this.onEnterFrame = function() {
    if (this.list == undefined) {
        // The rows and the players come with the engine's first word.
        if (Wd.get("song.stage") == undefined) return;
        Wd.request("drum.sounds", false);
        this.ai = this.main.tension_instance != undefined;
        this.seats();
        this.setUp();
        this.courses = new NijiiroCourses(this);
        this.list = new NijiiroList(this);
        return;
    }
    if (this.joinTicks > 0) {
        if (--this.joinTicks == 0) Wd.request("select.join", this.joining);
        return;
    }
    if (this.joining != undefined) return; // (the entry takes over)
    // The boards show both players' crowns; a list being swapped is dressed when it is there.
    if (this.seats() && !this.list.scanning) {
        if (this.list.state == "idle" || this.list.state == "move") this.list.dress();
        this.courses.joined();
    }
    var hits = [{}, {}];
    var left = false;
    var right = false;
    var don = false;
    for (var p = 0; p < 2; p++) {
        var l = this.pressed(p, LEFT, 1);
        var r = this.pressed(p, RIGHT, 2);
        var d = this.pressed(p, DON, 4);
        if (!this.joined(p)) {
            // At home the free drum's player says who they are on the entry, then the songs are back.
            if (Wd.get("app.arcade") == true) {
                // A cabinet's joins with a don, once it is paid for.
                if (d && this.main["credit_side_instance_" + (p + 1)]._visible && !(Wd.get("credits.toJoin") > 0)
                    && this.list.state != "picked" && this.courses.state != "decided" && this.courses.state != "started") {
                    Wd.request("sound.play", "se_common_v12a/don_" + (p == 0 ? "l" : "r"));
                    Wd.request("sound.play", "se_common_v12a/entry_2p_add");
                    this.joining = p + 1;
                    this.joinTicks = JOIN_TIME;
                    return;
                }
            } else if ((l || r || d) && this.main.credit_side_instance_2._visible && Wd.get("song.stages") == undefined && this.list.state != "picked")
                Wd.request("select.join", p + 1);
            continue;
        }
        hits[this.playerAt(1) >= 0 ? p : 0] = {left: l, right: r, don: d};
        left = left || l;
        right = right || r;
        don = don || d;
        if ((l || r || d) && this.playerAt(1) >= 0) this.drum = p + 1;
    }
    if (this.courses.state != "decided" && this.courses.state != "started") { // (they stop with the choice)
        this.clock();
        this.cheer();
    }
    this.invite();
    var there = this.partner();
    if (there >= 0) {
        var options = [Wd.get("player.speedIndex", there + 1), Wd.get("player.doron", there + 1), Wd.get("player.abekobe", there + 1),
            Wd.get("player.random", there + 1), Wd.get("player.notePosition", there + 1)].join();
        if (options != this.theirOptions) this.dressOptions(there);
        this.theirOptions = options;
    }
    var wasOpen = this.guideOpen;
    this.guide(left || right || don || this.touched || this.list.state == "courses" || (this.list.state == "move" && this.list.ticks == 0));
    this.touched = false;
    if (wasOpen && Wd.get("app.arcade") == true) { // (a cabinet's hit sends it back and does nothing else)
        hits = [{}, {}];
        left = right = don = false;
    }
    this.courses.tick(hits);
    this.list.tick(left && !right, right && !left, don);
    this.turnRecords();
    this.showBest();
    var mode = this.list.state == "idle" || this.list.state == "move" ? "list" : this.list.state;
    if (mode != this.mode) Wd.request("select.state", "mode", mode, 0); // (in the list a held key doesn't repeat)
    this.mode = mode;
};
_global.SS = this;
Wd.on("rows.rebuilt", function(replace, search) { SS.list.rebuilt(search); });
Wd.on("select.back", function() { SS.list.back(); });
Wd.on("select.answer", function(yes) { SS.list.answered(yes); });

// The list under a mouse or a finger: it follows the pull, a tap chooses, the wheel steps. The courses and the
// windows take taps, the courses a sweep too.
var pointer = new Object();
pointer.panel = function() {
    var state = SS.list == undefined || Wd.get("select.pointer") != true || Wd.get("timer.left") == 0 ? undefined : SS.list.state;
    return state == "courses" ? SS.courses : state == "sort" ? SS.list.sort : undefined;
};
pointer.onMouseDown = function() {
    SS.touched = true;
    this.pressed = this.panel();
    this.startX = SS._xmouse;
    this.startY = SS._ymouse;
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
    SS.touched = true;
    var down = this.down;
    this.down = false;
    if (this.pressed != undefined && this.pressed == this.panel()) {
        var across = SS._xmouse - this.startX;
        if (this.pressed == SS.courses && Math.abs(across) > 80) return SS.courses.sweep(across < 0 ? 1 : -1);
        if (Math.abs(across) < 15 && Math.abs(SS._ymouse - this.startY) < 15) this.pressed.tap(SS._xmouse, SS._ymouse);
        return;
    }
    if (!down) return;
    if (this.pulled) SS.list.release();
    else if (SS.list.free() && Math.abs(this.x) < 560) SS.list.tap(this.y);
};
pointer.onMouseLeave = function() {
    if (this.down && this.pulled) SS.list.release();
    this.down = false;
    this.pressed = undefined;
};
pointer.onMouseWheel = function(delta) {
    SS.touched = true;
    if (delta != 0 && this.panel() == SS.courses && SS.courses != undefined) return SS.courses.sweep(delta < 0 ? 1 : -1);
    if (delta != 0 && !this.down && SS.list != undefined && SS.list.free()) SS.list.wheel(delta < 0 ? 1 : -1);
};
Mouse.addListener(pointer);
