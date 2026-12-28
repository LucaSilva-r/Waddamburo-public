// Green's song select, our own code on the installed song_select.lm (MovieRescript: the movie's code is off, its
// timelines and their stop()/FinishTween()/Startup() calls stay; the small classes below take those calls).
// The list (13 boards on the movie's move labels, folders opening in place) and the course select, both players.
// Behaviour follows the movie's own code: see research/song-select-map.md (private) for the map. The songs come from
// the engine's library rows (Wd: rows.*, row.*), so a folder holds any number of songs; library folders (a folder of
// folders) swap the whole list for their own.
// Keys as the movie polls them: player 1 A (left ka), S (right ka), Z (don); player 2 D, F, C.

// Constants on _global: a class's methods don't see this script's own variables.
_global.LEFT = [65, 68];
_global.RIGHT = [83, 70];
_global.DON = [90, 67];
_global.PAGE_KEYS = [33, 34]; // Page Up, Page Down
// The course effect's pages per course index: 0-3 top faces, 4-7 their ura (back) faces.
_global.PAGES = ["easy", "normal", "hard", "mania", "easy", "normal", "hard", "extreme"];
_global.RANK_PAGES = ["easy", "normal", "hard", "mania", "mania_ura"];
_global.SETTINGS = 3; // boards before the courses: back, play options, drum sound
_global.SETTING_SHIFT = 12; // a cursor on a settings board sits this far left of it
_global.MOVE_TIME = 5; // frames a cursor takes to the next board
_global.BUMP_WAIT = 5; // frames a right ka at the end holds the cursor
_global.SECRET_PRESSES = 10; // right ka at the end that open oni, then switch ura
_global.COURSE_FADE = 10;
_global.COURSE_TITLE_HOLD = 30;
_global.BOARD_FADE = 20; // frames the oni board fades in
_global.SESSION_NAMES = ["真打", "音符のはやさ", "ドロン", "あべこべ", "ランダム"];
_global.SESSION_ITEMS = [["しない", "する_真打"], ["ふつう", "ばいそく", "さんばい", "よんばい"], ["しない", "する_ドロン"],
    ["しない", "する_あべこべ"], ["しない", "きまぐれ", "でたらめ"]];
_global.SESSION_FRAMES = ["4項", "4項", "3項", "2項", "1項"]; // the panel's frame by 5 - row count
// The song the course select is for: stars per course index (ura in 7, 0 = none). Set when a song is decided.
_global.SONG = {stars: []};
_global.PAGE_SIZE = 4; // charts a page of an osu! set's course select shows (one per course board)
// The page arrows: each triangle's middle from the row's, and their size (percent of the list's).
_global.ARROW_GAP = 239;
_global.ARROW_SCALE = 70;
// The page's charts on the four boards (no ura faces).
_global.pageStars = function() {
    for (var c = 0; c < 8; c++) {
        var chart = SONG.page * PAGE_SIZE + c;
        SONG.stars[c] = c < PAGE_SIZE && chart < SONG.charts.length ? SONG.charts[chart] : 0;
    }
};
// The charts of the song under the cursor (chart.*): their stars (1-10), and whether they list instead of the
// courses (a song whose charts share a course: an osu! set's difficulties, all oni).
_global.readCharts = function() {
    var set = {paged: false, stars: []};
    var count = Wd.get("chart.count");
    var seen = {};
    for (var k = 0; k < count; k++) {
        var course = Wd.get("chart.course", k);
        if (seen[course]) set.paged = true;
        seen[course] = true;
        set.stars.push(Math.max(1, Math.min(10, Math.round(Number(Wd.get("chart.stars", k))))));
    }
    return set;
};
// One chart's crowns in drawCrowns' shape (per drum, wins by course), at the course its board draws.
_global.chartWins = function(chart, course) {
    var wins = [[], []];
    for (var p = 0; p < 2; p++) wins[p][course] = Wd.get("chart.crown", chart, p + 1);
    return wins;
};
_global.OPTION_KEYS = ["shinuchi", "speed", "doron", "abekobe", "random"];
_global.OPTION_VOICES = ["shinuchi", "speed", "doron", "abekobe", "kimagure"];
// The course a course index plays (select.course): 0-3 top faces, 7 ura.
_global.COURSES = ["easy", "normal", "hard", "oni", "easy", "normal", "hard", "ura"];
// AI battle support-level mapping per course (0 easy .. 3 oni) and offered count (0..3).
_global.SUPPORT_BASE = [0, 4, 8, 12];
_global.SUPPORT_LOCAL = [[0, 0, 0, 0], [1, 0, 0, 0], [2, 1, 0, 0], [3, 2, 1, 0]];
_global.SUPPORT_LV = [[0, 0, 0, 0], [-2, 0, 0, 0], [-3, -2, 0, 0], [-3, -2, -1, 0]];

// A spine shows the hardest cleared course. The detail and course boards show
// that course's own crown. Green uses gold for both kinds of full combo.
_global.crownLabel = function(wins, course) {
    if (wins == undefined) return "none";
    var spine = course < 0;
    if (spine) {
        course = 4;
        while (course >= 0 && !wins[course]) course--;
    }
    var win = wins[course];
    if (!win) return "none";
    var metal = win == "clear" ? "silver" : "gold";
    return spine ? metal + "_" + PAGES[course == 4 ? 7 : course] : metal;
};

_global.drawCrowns = function(clip, crowns, course) {
    var left = Wd.get("player.joined", 1) == true;
    var right = Wd.get("player.joined", 2) == true;
    clip.gotoAndStop(left && right ? "duet" : "solo");
    // The spine's solo frame retains both duet anchors. Keep their original
    // positions across redraws so either drum can occupy the midpoint alone.
    if (course < 0) {
        if (clip.crownSlots == undefined) clip.crownSlots = [clip.player0._x, clip.player1._x];
        var slots = clip.crownSlots;
        var middle = (slots[0] + slots[1]) / 2;
        clip.player0._x = left && !right ? middle : slots[0];
        clip.player1._x = right && !left ? middle : slots[1];
    }
    for (var p = 0; p < 2; p++) {
        var label = crowns == undefined ? "none" : crownLabel(crowns[p], course);
        var icon = clip["player" + p];
        icon._visible = (p == 0 ? left : right) && (course >= 0 || label != "none");
        if (icon._visible) icon.gotoAndStop(label);
    }
};

// The spine also has two labels that the wide detail clip does not.
_global.songBadges = function(row) {
    var labels = Wd.get("row.icons", row);
    var rank = Wd.get("row.songRank", row);
    var branches = Wd.get("row.branches", row);
    if (labels == undefined && rank == undefined && branches == undefined) return undefined;
    var badges = {rank:rank, branches:branches, spine:[], detail:[]};
    if (labels == undefined) return badges;
    var icons = String(labels).split(",");
    for (var i = 0; i < icons.length; i++) {
        var label = icons[i];
        if (!label || label == "none" || label == "new" || label == "helping_hand") continue; // (the last two: Nijiiro's boards)
        badges.spine.push(label);
        if (label != "feature" && label != "entry2players") badges.detail.push(label);
    }
    return badges;
};

_global.branchMark = function(effect, badges, course, stars) {
    if (stars > 0 && badges != undefined && (badges.branches & (1 << course)) != 0)
        effect.gotoAndPlay("分岐");
    else effect.gotoAndStop("なし");
};

_global.showBadge = function(clip, labels, index) {
    clip._visible = labels != undefined && labels.length > 0;
    if (clip._visible) clip.gotoAndStop(labels[index % labels.length]);
};

// The list: its 13 board clips, left to right, the centre in the middle.
_global.SLOTS = ["musicBoard_left6_", "musicBoard_left5_", "musicBoard_left4_", "musicBoard_left3_", "musicBoard_left2_",
    "musicBoard_left1_", "musicBoard_center_", "musicBoard_right1_", "musicBoard_right2_", "musicBoard_right3_",
    "musicBoard_right4_", "musicBoard_right5_", "musicBoard_right6_"];
_global.CENTER = 6;
_global.LIST_STEP_TICKS = 5; // minimum spacing of consecutive Ka moves
_global.LIST_INPUT_TICKS = 15; // includes the hit tick
_global.PAGE_STEPS = 10; // boards a Page Up/Down skips inside a folder
_global.PAGE_FOLDER_STEPS = 3; // and among the folders
_global.BACK_INTERVAL = 15; // a back board after every this many songs in a folder (and at both ends)
_global.FADE_TIME = 8; // frames a folder's boards fade in or out
_global.DETAIL_FADE = 5; // frames the song detail fades in
_global.BG_FADE = 15; // frames the background cross-fades to a new genre
_global.SWAP_DISTANCE = 600; // clear the title tab before changing artwork
_global.SWAP_TIME = 14; // frames a board drops or rises when a library swaps the list
_global.SWAP_STAGGER = 2; // frames between neighbouring boards' drops
_global.SCAN_ROWS = 200; // rows read per window (rows.window's limit)
_global.EVENT_STYLE = "イベント"; // feature art or a generated folder name
// The by-difficulty folder and its scene. A pick is an index of the engine's stars.songs: course * 10 + ★ - 1.
_global.STAR_STYLE = "むずかしさから曲をえらぶ";
_global.STAR_PAGES = ["easy", "normal", "hard", "mania"];
_global.STAR_MOST = [5, 7, 8, 10]; // the ★ scale's end per course
_global.STAR_PICK = "★の数をえらんでね";
_global.STAR_CONFIRM = "このむずかしさでいいカッ？";
_global.STAR_LOCK = 30; // frames a new step ignores a don
_global.STAR_WAIT = 4; // frames a move holds the next one
_global.STAR_AUTO = 60; // the same once the time is up
_global.STAR_BACK = -1; // board types: back, 0-3 the courses, then the two boards that decide at once
_global.STAR_RECOMMENDED = 4;
_global.STAR_LAST = 5;
// Each visible board has its own scoped native fills. Use just the first
// of the movie's ten feature slots, including after a timeline resets them.
_global.featureSlot = function(clip, part) {
    var prefix = "feature_board_" + part + "_0";
    for (var i = 0; i < 10; i++) clip[prefix + i]._visible = i == 0;
};
// The folder art with its name baked in (the game's genres); any other style gets its name drawn by the engine.
_global.STOCK_STYLES = ["あそびかた説明", "J-POP", "アニメ", "ボーカロイド", "童謡", "バラエティ", "クラシック",
    "ゲームミュージック", "ナムコオリジナル", "おすすめ", "お気に入り", "最近あそんだ曲", "段位道場", "段位道場＿選択不可",
    "日替わり道場", "日替わり道場＿選択不可", "目指せ合格！！太鼓塾", "むずかしさから曲をえらぶ", "特訓モード説明",
    "通常とワイワイ移動", "ワイワイあそびかた"];
// A board's open-folder pieces (base_.folder_ left_ / center_ / right_), as the movie lays them out.
_global.FOLDER_RATIO = 52 / 651; // the centre piece's width per _xscale
_global.FOLDER_SIDE_X = [11, 87];
_global.FOLDER_CENTER_X = 49;
_global.FOLDER_CENTER_SCALE = 651;
_global.FOLDER_BORDER_SCALE = 100 / (52 / 651);
_global.FOLDER_SIDE_SCALE = 76 / (52 / 651);
_global.SIDE_LABELS_OPEN = ["init", "open02", "open03", "open04", "open05", "open06"];
_global.SIDE_LABELS_CLOSE = ["init", "close02", "close03", "close04", "close05", "close06"];
// A folder side's edge for its end board d from the centre slot (as the side's rest levels place it: the box
// edge at 378 for the centre, then the board's spacing; level 5, 878, at most).
_global.sideEdge = function(d) {
    if (d < 0) d = 0;
    return Math.min(878, d >= 250 ? 228 + d : 378 + 100 * d / 250);
};

_global.wrap = function(i, n) { return ((i % n) + n) % n; };
_global.hasGenreArt = function(style) {
    for (var i = 0; i < STOCK_STYLES.length; i++) if (STOCK_STYLES[i] == style) return true;
    return false;
};

// ---- Folders in a colour of their own (row.style "#rrggbb"): J-POP's flat art turned to that colour (shaders/recolour),
// its baked names and pictures hidden under the folder's. ----
_global.BAKED = -16384; // timeline depths count from here (Flash)
_global.PATTERN_ALPHA = 50;
_global.ownColour = function(style) { return style.charAt(0) == "#"; };
_global.artOf = function(style) { return ownColour(style) ? "J-POP" : style; };

_global.tint = function(clip, style) {
    if (!ownColour(style)) {
        if (clip._shader != "") clip._shader = "";
        return;
    }
    var rgb = parseInt(style.substr(1), 16);
    clip.setShaderParam(0, (rgb >> 16 & 255) / 255, (rgb >> 8 & 255) / 255, (rgb & 255) / 255, 1);
    clip._shader = "recolour";
};

// A clip of nothing but folder art at a style's frame.
_global.paintArt = function(clip, style) {
    clip.gotoAndStop(artOf(style));
    tint(clip, style);
};

// The picture baked at a depth of a clip's frame, or in its place the fill of that name.
_global.ownPicture = function(clip, depth, own, fill) {
    var baked = clip.getInstanceAtDepth(BAKED + depth);
    baked._visible = !own;
    var mine = clip[fill];
    if (own && mine == undefined) mine = clip.createEmptyMovieClip(fill, clip.getNextHighestDepth());
    mine._visible = own;
    if (!own) return;
    mine._x = baked._x;
    mine._y = baked._y;
};

// ponytail: our runtime has no Array.slice.
_global.copy = function(list) {
    var out = [];
    for (var i = 0; i < list.length; i++) out.push(list[i]);
    return out;
};

// The Don timeline for the panel's height (its rows: five options, the tones' four)
// lifts only the owner and returns with the panel on every exit.
_global.slidePanel = function(panel, opening) {
    panel.busy = true;
    if (panel.mascot != undefined) {
        // Cue the model motion when the installed timeline asks for it.
        panel.mascot.SetUpMotion = function() { this.raised = true; };
        panel.mascot.SetDownMotion = function() { this.raised = false; };
        panel.mascot.gotoAndPlay("option" + panel.lift + (opening ? "_up" : "_down"));
    }
    panel.gotoAndPlay(opening ? "slidein" : "slideout");
};

class GreenSongSelect extends MovieClip {
    var partner; var countdownReady; var backLocked; var settingsLocked; var expiring; var decisionWait;
    var held; var cursor; var state; var cursorState; var moving; var from; var bumpWait; var presses;
    var chartPick; var arrowHome; var arrowsOn;
    var maniaOpen; var unlocked; var rowBusy; var trigger; var switching; var fade; var started;
    var mode; var list; var ranks; var chosen; var courseFade; var titleHold; var confirmTicks; var announceList;
    var remoteKey; var remoteTurned; var hoverKey; var remoteOptions;
    var supportCourse; var supportLevel; var ai;

    var pageHeld;
    var toolbar; var songFocused; var stars; var drums; var sent;

    function updateToolbar() {
        var l = this.list;
        this.songFocused = this.mode == "course" || (this.mode == "list" && !l.scanning &&
            (l.ls == "idle" || l.ls == "landing") && l.entries.length > 0 && l.centre().kind == "song"
            && !l.mReplace[l.centre().row] && !l.mExit[l.centre().row] && !l.mRolls[l.centre().row]);
        var right = Wd.get("select.toolbar");
        if (!right) {
            if (this.toolbar != undefined) this.toolbar._visible = false;
            return;
        }
        if (this.toolbar == undefined) {
            this.toolbar = this.createEmptyMovieClip("songTools", 12000);
            var actions = ["scores.show", "search.open", "favourite.toggle", "notices.open", "app.back"];
            this.toolbar.actions = actions;
            for (var i = 0; i < actions.length; i++)
                this.toolbar.createEmptyMovieClip("songTool_" + actions[i], i + 1);
            this.toolbar._y = -320;
        }
        // The buttons the engine allows now, packed from the right (no scores in an online room or two-player).
        var bar = this.toolbar;
        bar.shown = [];
        for (var k = 0; k < bar.actions.length; k++) {
            var button = bar["songTool_" + bar.actions[k]];
            button._visible = bar.actions[k] != "scores.show" || Wd.get("allow.scores") == true;
            if (!button._visible) continue;
            button._x = -40 - 80 * bar.shown.length;
            bar.shown.push(bar.actions[k]);
        }
        bar._visible = true;
        bar._x = right - 640;
    }

    function toolAt() {
        var bar = this.toolbar;
        if (bar == undefined || !bar._visible || !Wd.get("select.toolbar")) return undefined;
        var i = Math.floor(-bar._xmouse / 80);
        if (i < 0 || i >= bar.shown.length) return undefined;
        var action = bar.shown[i];
        if ((action == "scores.show" || action == "favourite.toggle") && !this.songFocused) return undefined;
        if (Math.abs(bar._ymouse) > 39) return undefined;
        return action;
    }

    function onEnterFrame() {
        this.step();
        this.report();
    }

    // What the engine follows of this screen (select.state: its Don-chans, name boards, option labels, buttons), sent
    // when it changes.
    function report() {
        if (this.sent == undefined) this.sent = {};
        this.send("mode", this.mode, 0);
        this.send("songFocused", this.songFocused == true, 0);
        for (var p = 0; p < 2; p++) {
            var open = this.state[p] == "session" || this.state[p] == "tone" ? this.state[p] : "";
            this.send("decided", this.cursorState[p] == "decided", p + 1);
            this.send("raised", this["don_" + (p + 1) + "p"].raised == true, p + 1);
            this.send("panel", open, p + 1);
            this.send("drawer", this.supportMenuFor(p).shown == true, p + 1);
            if (open != "") this.send("value", open == "tone" ? this["toneChange_" + (p + 1) + "p_"].tone
                : this["option_" + (p + 1) + "p_"].values[1], p + 1);
        }
    }

    function send(key, value, drum) {
        if (this.sent[key + drum] === value) return;
        this.sent[key + drum] = value;
        Wd.request("select.state", key, value, drum);
    }

    function step() {
        if (!this.started) {
            this.started = true;
            _global.SS = this;
            this.held = [0, 0];
            this.mode = "list";
            this.gotoAndStop("music");
            this.ai = this.modeTitle_ == undefined;
            this.list = new GreenListLogic(this);
            this.stars = new GreenStars(this);
            this.list.begin();
            this.ranks = new GreenRankings(this);
            this.announceList = true;
        } else if (this.announceList) {
            this.announceList = false;
            this.showDons();
            this.showMusicTitle();
            Wd.request("sound.play", "select.song");
        }
        if (!this.announceList) this.showPartner();
        // The engine plays a menu's drums on every hit; the game only where one does something, so we play them.
        if (!this.drums) this.drums = Wd.request("drum.sounds", false);
        if (this.mode == "list") {
            var left = false;
            var right = false;
            var don = false;
            for (var q = 0; q < 2; q++) {
                var l = this.pressed(q, LEFT, 1);
                var r = this.pressed(q, RIGHT, 2);
                var d = this.pressed(q, DON, 4);
                if (!this.joined(q) || !(l || r || d)) continue;
                if (l) left = true;
                if (r) right = true;
                if (d) don = true;
                this.list.hitter = q;
            }
            var up = Key.isDown(PAGE_KEYS[0]);
            var down = Key.isDown(PAGE_KEYS[1]);
            if (up != down && !this.pageHeld && !left && !right && !don) this.list.page(up ? -1 : 1);
            this.pageHeld = up || down;
            this.list.tick(left, right, don);
            this.list.roll();
            this.ranks.browse(this.list);
            this.stars.browse(this.list);
            this.updateToolbar();
            return;
        }
        // Change root pages on the tick after the widening panel finishes.
        this.updateToolbar();
        if (this.mode == "stars") return this.stars.frame();
        if (this.mode == "confirm") {
            if (--this.confirmTicks == 0) this.beginSong();
            return;
        }
        if (this.mode == "listReady") return this.returnToList();
        if (this.mode == "courseClosing") {
            if (this.courseFade > 0) {
                this.courseFade--;
                this.courseSelect_._alpha = 100 * this.courseFade / COURSE_FADE;
            } else {
                this.mode = "panelClosing";
                this.gotoAndStop("trans_course");
                this.modeTitle_._visible = false;
                this.coursePanel_.gotoAndPlay("大クローズ");
            }
            return;
        }
        if (this.mode == "musicTitle" && this.aiBattle()) return this.musicTitleDone("fadeout");
        if (this.mode == "panelReady") return this.beginCourse();
        if (this.mode == "courseFade" || this.mode == "courseTitle" || this.mode == "courseHold" || this.mode == "course"
            || this.mode == "confirm" || this.mode == "starting")
            this.syncRemote();
        this.reportCursor();
        if (this.mode == "courseHold") {
            this.titleHold--;
            if (this.titleHold == 0) this.mode = "course";
            return;
        }
        if (this.mode == "courseFade") {
            this.courseFade++;
            this.courseSelect_._alpha = 100 * this.courseFade / COURSE_FADE;
            // AI battle has no course title either: straight to the choice.
            if (this.courseFade == COURSE_FADE && this.aiBattle()) this.mode = "course";
            else if (this.courseFade == COURSE_FADE) {
                this.mode = "courseTitle";
                this.courseSelect_.modeTitle_._visible = true;
                this.courseSelect_.modeTitle_.gotoAndPlay("fadein");
            }
        } else if (this.mode == "course") {
            this.courseFrame();
            this.placeArrows();
        }
        // ponytail: an osu! set's charts have no rankings here yet (they are per course).
        if (this.ranks.courseMode && !SONG.paged) this.ranks.show(0, 100 * this.courseFade / COURSE_FADE);
    }

    // The title normally starts the clock. A quick pick can interrupt that animation.
    function ready() {
        if (this.countdownReady) return;
        this.countdownReady = Wd.request("select.ready");
    }

    function openCourse(levels) {
        this.ready();
        var stars = [0, 0, 0, 0, 0, 0, 0, 0];
        var parts = String(levels).split(",");
        for (var i = 0; i < 4; i++) if (parts[i] != undefined && parts[i] != "") stars[i] = Number(parts[i]);
        if (parts[4] != undefined && parts[4] != "") stars[7] = Number(parts[4]);
        SONG.stars = stars;
        SONG.crowns = this.list.centre().crowns;
        SONG.badges = this.list.centre().badges;
        SONG.support = this.list.mSupport[this.list.centre().row];
        // A song whose charts share a course (an osu! set's difficulties, all oni) lists its charts instead: the four
        // boards show PAGE_SIZE at a time, named and starred, and the course row's ends turn the page.
        var set = readCharts();
        SONG.paged = set.paged;
        SONG.charts = set.stars;
        if (SONG.paged) {
            SONG.crowns = undefined;
            SONG.badges = undefined;
            SONG.support = undefined;
            SONG.page = this.lastPage();
            pageStars();
        }
        this.mode = "musicTitle";
        this.gotoAndStop("trans_course");
        // AI battle has no music title: the next tick hands off (the panel just placed runs its own
        // stop() first), as the movie's own script does.
        if (!this.aiBattle()) this.modeTitle_.gotoAndPlay("fadeout");
    }

    function showMusicTitle() {
        if (this.aiBattle()) return this.musicTitleDone("fadein");
        this.modeTitle_._visible = true;
        this.modeTitle_.gotoAndPlay("fadein");
    }

    // The by-difficulty folder was decided: its scene opens over the list, and closes back onto it.
    function openStars() {
        this.mode = "stars";
        this.ranks.hide();
        this.modeTitle_.gotoAndPlay("fadeout");
        this.stars.start();
    }

    function starsClosed() {
        this.mode = "list";
        this.showMusicTitle();
    }

    // The music title's fade finished (or there is none): the list's boards return, or the course panel opens.
    function musicTitleDone(label) {
        if (label == "fadein" && this.mode == "list") {
            this.ready();
            return this.list.returnBoards();
        }
        if (label != "fadeout" || this.mode != "musicTitle") return;
        this.modeTitle_._visible = false;
        this.mode = "panel";
        this.coursePanel_.gotoAndPlay("大オープン");
    }

    // Back from the course select: the list again, its boards coming back.
    function closeCourse() {
        this.pageArrows(false);
        Wd.request("sound.play", "ui.cancel");
        this.mode = "courseClosing";
        this.state = ["out", "out"];
        this.hideSupport();
        this.ranks.hide();
        this.courseSelect_.modeTitle_.gotoAndPlay("fadeout");
    }

    function returnToList() {
        this.mode = "list";
        this.gotoAndStop("music");
        // The list first: AI battle has no music title, so showing it returns the boards at once.
        this.list.back();
        this.showMusicTitle();
        Wd.request("sound.play", "select.song");
        this.refreshIcons();
    }

    // The back button (Backspace, a controller's B): out of the course select, else a step back in the list.
    function backPressed() {
        var seconds = Wd.get("timer.left");
        if (this.expiring || (seconds != undefined && seconds == 0)) return;
        if (this.mode == "stars") return this.stars.back();
        if (this.mode == "starting") {
            if (Wd.request("select.unpick")) this.unpick();
            return;
        }
        if (this.mode == "course") {
            for (var p = 0; p < 2; p++) {
                if (this.state[p] == "support") {
                    var menu = this.supportMenuFor(p);
                    // Home only: the original has no way back from the level choice, so arcade keeps it that way.
                    if (menu.busy || menu.phase != "select" || Wd.get("app.arcade") == true) return;
                    Wd.request("sound.play", "ui.cancel");
                    menu.cancel();
                    if (this.support_gray_filter != undefined) this.support_gray_filter.gotoAndStop("sleep");
                    this.state[p] = "course";
                    this.cursorState[p] = "undecided";
                    var cur = this.cursorClip(p);
                    cur._visible = true;
                    cur.gotoAndPlay(cur.type + "_undecided");
                    this.shapeCursors();
                    this.glow(p);
                    return;
                }
                if (this.state[p] != "session" && this.state[p] != "tone") continue;
                var panel = this[(this.state[p] == "session" ? "option_" : "toneChange_") + (p + 1) + "p_"];
                panel.cancelPending = true;
                return;
            }
            if (this.backLocked) return;
        }
        if (this.mode == "list" && (this.list.ls == "scroll" || this.list.ls == "landing")) this.list.settle(false);
        if (this.mode == "list") this.list.backPressed();
        else if (this.mode == "course" && (this.state[0] == "course" || this.state[1] == "course") && !this.leaveForced()) this.closeCourse();
    }

    // A drum's player is in (no session, a test start: both).
    function joined(p) { return Wd.get("player.joined", p + 1) != false; }

    // Online: the drum of the other player on this song's course select: their decided pick (select.partnerCourse), or
    // their cursor as they choose (select.partnerBoard, live).
    function remote(p) {
        return !this.joined(p) && Wd.get("select.partner") == p + 1
            && (Wd.get("select.partnerCourse") != undefined || Wd.get("select.partnerBoard") != undefined);
    }

    function remotePicked() { return Wd.get("select.partnerCourse") != undefined; }

    // The other player's page of an osu! set (undefined without one), and their board.
    function remotePage() {
        var chart = Wd.get("select.partnerChart");
        if (this.remotePicked()) return chart == undefined ? undefined : Math.floor(chart / PAGE_SIZE);
        return Wd.get("select.partnerPage");
    }
    function remoteBoard() {
        if (!this.remotePicked()) return Wd.get("select.partnerBoard");
        var chart = Wd.get("select.partnerChart");
        return SETTINGS + (SONG.paged && chart != undefined ? chart % PAGE_SIZE : Math.min(3, Wd.get("select.partnerCourse")));
    }

    // On an osu! set, their cursor is on this page (always so on a song).
    function remoteHere() {
        var page = this.remotePage();
        return !SONG.paged || page == undefined || page == SONG.page;
    }

    // Their cursor and glow show on their chart's page only.
    function showRemote() {
        for (var q = 0; q < 2; q++) {
            if (!this.remote(q)) continue;
            var here = this.remoteHere();
            this.cursorClip(q)._visible = here;
            this["courseBG_" + (q + 1) + "p_"]._visible = here && this.page(q) >= 0; // none over a settings board
        }
    }

    // Online, back from the other player's song leaves the room (the engine asks first): it has no list to go to.
    function leaveForced() {
        if (Wd.get("select.forced") != true) return false;
        Wd.request("select.title");
        return true;
    }

    // ghost_song_select (AI battle) is the one song select movie without a music title.
    // ponytail: told by the movie; a select.* state from the engine if another movie needs it.
    function aiBattle() { return this.ai == true; }

    function showDons() {
        for (var p = 0; p < 2; p++) {
            var mascot = this["don_" + (p + 1) + "p"];
            // AI battle frames in both, as ghost_song_select's own script: the other drum's Don is AI-don.
            mascot._visible = this.joined(p) || this.aiBattle();
            if (mascot._visible) mascot.gotoAndPlay("フレームイン");
        }
        this.partner = undefined;
    }

    // An online partner's Don comes in beside this game's player whenever they arrive.
    function showPartner() {
        var drum = Wd.get("select.partner");
        if (drum == this.partner) return;
        this.partner = drum;
        if (drum == undefined || this.joined(drum - 1) || this.aiBattle()) return;
        this["don_" + drum + "p"]._visible = true;
        this["don_" + drum + "p"].gotoAndPlay("フレームイン");
    }

    // The bottom bar shows committed choices, even after returning to the list.
    function refreshIcons() {
        for (var p = 0; p < 2; p++) {
            var d = p + 1;
            var bar = this.playerBoard_["icon_" + d + "p"];
            var joined = this.joined(p) || this.remote(p);
            this.playerBoard_["shinuchi_icon_" + d + "p"]._visible = joined && Wd.get("player.shinuchi", d) == true;
            var labels = [];
            var speed = Wd.get("player.speed", d);
            if (speed > 1) labels.push(SESSION_ITEMS[1][speed <= 2 ? 1 : speed <= 3 ? 2 : 3]);
            if (Wd.get("player.doron", d)) labels.push(SESSION_ITEMS[2][1]);
            if (Wd.get("player.abekobe", d)) labels.push(SESSION_ITEMS[3][1]);
            var random = Wd.get("player.random", d);
            if (random > 0) labels.push(SESSION_ITEMS[4][random]);
            bar._visible = joined && labels.length > 0;
            if (bar._visible) {
                bar.gotoAndStop("_" + labels.length);
                for (var i = 0; i < labels.length; i++) bar["item" + i].gotoAndStop(labels[i]);
            }
        }
    }

    function courseFrame() {
        // The oni board fading in, the cursors kept on their boards while the row slides.
        if (this.fade > 0) {
            this.fade--;
            this.courseSelect_.board_course3._alpha = (BOARD_FADE - this.fade) / BOARD_FADE * 100;
        }
        if (this.rowBusy && !this.switching) {
            for (var q = 0; q < 2; q++) this.cursorClip(q)._x = this.cursorX(this.cursor[q]);
        }
        if (this.switching && !this.boardsSwitching()) {
            this.switching = false;
            this.rowBusy = false;
        }
        var seconds = Wd.get("timer.left");
        if (seconds != undefined && seconds == 0) this.expiring = true;
        for (var p = 0; p < 2 && this.mode == "course"; p++) {
            if (this.decisionWait[p] > 0) this.decisionWait[p]--;
            if (this.state[p] == "extend" && this.moving[p] == 0) this.state[p] = "ready";
            // The drawer follows the cursor every frame, as the movie's own: off a course (or into the
            // options / tone panels) it slides out, even if it was still sliding in.
            if (this.hasSupport(p) && (this.state[p] == "course" || this.state[p] == "session" || this.state[p] == "tone"))
                this.supportMenuFor(p).preview(this.state[p] == "course" ? this.page(p) : -1, this.maniaOpen);
            if (this.state[p] == "supportDecide" && this.supportMenuFor(p).decideDone) {
                this.supportMenuFor(p).toLevelSelect(this.page(p));
                if (this.support_gray_filter != undefined) this.support_gray_filter.gotoAndPlay("start");
                if (Wd.request("select.extend", "support")) this.expiring = false;
                this.state[p] = "support";
            }
            this.player(p);
        }
        if (this.expiring && this.mode == "course") this.finishTimeout();
    }

    function timeoutPlayer(p) {
        var state = this.state[p];
        if (state == "session" || state == "tone") {
            var panel = this[(state == "session" ? "option_" : "toneChange_") + (p + 1) + "p_"];
            if (panel.busy) return;
            if (panel.closed) {
                this.panelClosed(p);
                this.bumpWait[p] = 1;
                return;
            }
            // Close without committing unfinished edits.
            slidePanel(panel, false);
            return;
        }
        if (state == "support") {
            var menu = this.supportMenuFor(p);
            if (menu.busy || menu.phase != "select") return;
            Wd.request("sound.play", "ui.don", p + 1);
            return this.decideSupport(p);
        }
        if (state != "course" || this.rowBusy) return;
        for (var q = 0; q < 2; q++) {
            if (this.state[q] == "course" && this.cursor[q] == 0) {
                Wd.request("sound.play", "ui.don", q + 1);
                this.expiring = false;
                return this.closeCourse();
            }
        }
        if (this.cursor[p] >= SETTINGS) {
            Wd.request("sound.play", "ui.don", p + 1);
            return this.decide(p);
        }
        this.settingsLocked = true;
        this.backLocked = true;
        for (var i = 0; i < SETTINGS; i++) this.board(i).shadow._visible = true;
        this.move(p, this.firstCourse());
        this.state[p] = "extend";
    }

    // Wait for both cursors, including a partner's confirmation animation.
    function finishTimeout() {
        var pending = false;
        for (var p = 0; p < 2; p++) {
            if (this.state[p] == "out") continue;
            if (this.decisionWait[p] > 0 || this.moving[p] > 0) return;
            if (this.state[p] == "ready") pending = true;
            else if (this.state[p] != "end") return;
        }
        if (!pending) return;
        Wd.request("select.extend", this.aiBattle() ? "aiOptions" : "options");
        this.expiring = false;
        for (var q = 0; q < 2; q++) if (this.state[q] == "ready") this.state[q] = "course";
    }

    function showOni() {
        return this.unlocked == true || Wd.get("player.showOni", 1) == true || Wd.get("player.showOni", 2) == true;
    }

    // The host owns elapsed time. Only an actual extension locks the Back board.
    function ensureCourseTime() {
        var seconds = Wd.get("timer.left");
        if (seconds != undefined && seconds < 30 && Wd.request("select.extend", "course")) this.backLocked = true;
    }

    function firstCourse() {
        for (var c = 0; c < 4; c++) if (this.hasChart(SETTINGS + c)) return SETTINGS + c;
        return SETTINGS;
    }

    // A course board with a chart on the face it shows (an ura-only song's oni board shows its ura).
    function hasChart(index) {
        return SONG.stars[index - SETTINGS + (this.board(index).face == "back" ? 4 : 0)] > 0;
    }

    // An osu! set played last opens on that chart's page (both drums share it: the first drum with one decides).
    function lastPage() {
        // Online, on the other player's set: the page of their chart.
        for (var q = 0; q < 2; q++) if (this.remote(q) && Wd.get("select.partnerChart") != undefined) return this.remotePage();
        for (var p = 0; p < 2; p++) {
            var chart = Wd.get("player.lastChart", p + 1);
            if (this.joined(p) && chart != undefined) return Math.floor(chart / PAGE_SIZE);
        }
        return 0;
    }

    // Where a drum's cursor starts: its last chart of this osu! set, or its last course; else the first board.
    function startBoard(p) {
        if (SONG.paged) {
            var chart = Wd.get("player.lastChart", p + 1);
            return chart != undefined && Math.floor(chart / PAGE_SIZE) == SONG.page ? SETTINGS + chart % PAGE_SIZE : this.firstCourse();
        }
        var last = Wd.get("player.lastCourse", p + 1);
        return last != undefined && last >= 0 && last <= (this.maniaOpen ? 3 : 2) && SONG.stars[last] > 0
            ? SETTINGS + last : this.firstCourse();
    }

    function beginCourse() {
        this.settingsLocked = false;
        this.expiring = false;
        this.decisionWait = [0, 0];
        this.supportCourse = [-1, -1];
        this.supportLevel = [0, 0];
        this.chartPick = [0, 0];
        Wd.request("sound.play", "select.course");
        this.ensureCourseTime();
        this.mode = "courseFade";
        this.ranks.hide();
        this.ranks.courseMode = true;
        this.courseFade = 0;
        this.cursor = [SETTINGS, SETTINGS];
        this.state = ["course", "course"]; // course, session, tone, end, out (not playing)
        this.cursorState = ["undecided", "undecided"];
        this.moving = [0, 0];
        this.from = [0, 0];
        this.bumpWait = [0, 0];
        this.presses = [0, 0];
        this.maniaOpen = this.showOni();
        for (var k = 0; k < 4; k++) if (SONG.stars[k] == 0) this.maniaOpen = true;
        if (SONG.paged) this.maniaOpen = true;
        this.rowBusy = false;
        this.switching = false;
        this.fade = 0;
        this.gotoAndStop("course");
        this.refreshIcons();
        // The list's and the by-difficulty scene's clips stay out of the course select.
        this.genreSelect_._visible = false;
        this.cursor_._visible = false;
        this.pageArrows(SONG.paged && SONG.charts.length > PAGE_SIZE);
        this.courseStar_._visible = false;
        this.coursestarView_._visible = false;
        this.scoreView_._visible = false;
        this.rankingView_._visible = false;
        if (this.support_gray_filter != undefined) this.support_gray_filter.gotoAndStop("sleep");
        var cs = this.courseSelect_;
        cs.gotoAndStop(this.maniaOpen ? "option_ok_mania_open_end" : "option_ok");
        cs._alpha = 0;
        cs.modeTitle_._visible = false;
        cs.announce_._visible = false;
        cs._visible = true;
        cs.board_setting0.gotoAndStop("back_to_musicselect");
        cs.board_setting1.gotoAndStop("session");
        cs.board_setting2.gotoAndStop("tone");
        for (var i = 0; i < 3; i++) {
            cs["board_setting" + i]._visible = true;
            cs["board_setting" + i].shadow._visible = i == 0 && this.backLocked == true;
        }
        this.oniBoards(cs);
        for (var c = 0; c < 4; c++) this.board(SETTINGS + c).dress(c);
        cs.board_course3._visible = this.maniaOpen && (!SONG.paged || SONG.stars[3] > 0);
        for (var p = 0; p < 2; p++) {
            if (!this.joined(p)) this.state[p] = "out";
            this.cursor[p] = this.startBoard(p);
            this.cursorClip(p)._visible = this.state[p] != "out";
            this.cursorClip(p).type = undefined;
            this.cursorClip(p).keep = false;
            this.cursorClip(p)._x = this.cursorX(this.cursor[p]);
            this["option_" + (p + 1) + "p_"].setup(p);
            this["toneChange_" + (p + 1) + "p_"].setup(p);
            if (this.supportMenuFor(p) != undefined) this.supportMenuFor(p).setup(p);
            if (this.state[p] == "out") this["courseBG_" + (p + 1) + "p_"]._visible = false;
            else this.glow(p);
        }
        this.shapeCursors();
        this.remoteKey = [undefined, undefined];
        this.remoteTurned = false;
        this.syncRemote();
    }

    // Online, the other player's decided course: their cursor stands decided on it. Their pick travels, so it can land
    // after the course select opened: this runs every course tick and places it once it is here (again if it changes).
    function syncRemote() {
        // Their options (the boards' icons) as they change them.
        var d = Wd.get("select.partner");
        var options = d == undefined ? "" : [Wd.get("player.speed", d), Wd.get("player.doron", d), Wd.get("player.abekobe", d),
            Wd.get("player.random", d), Wd.get("player.shinuchi", d)].join();
        if (options != this.remoteOptions) {
            this.remoteOptions = options;
            this.refreshIcons();
        }
        for (var q = 0; q < 2; q++) {
            if (this.joined(q)) continue;
            if (!this.remote(q)) {
                // They left the course select (took their pick back, went away): their cursor goes.
                if (this.remoteKey[q] == undefined) continue;
                this.remoteKey[q] = undefined;
                this.state[q] = "out";
                this.cursorState[q] = "undecided"; // their Don-chan lands (GreenSelectPanels)
                this.cursorClip(q)._visible = false;
                this["courseBG_" + (q + 1) + "p_"]._visible = false;
                this.shapeCursors();
                this.refreshIcons();
                continue;
            }
            var decided = this.remotePicked() || Wd.get("select.partnerDecided") == true;
            var key = Wd.get("select.partnerCourse") + ":" + Wd.get("select.partnerChart") + ":" + this.remoteBoard() + ":"
                + this.remotePage() + ":" + decided;
            if (this.remoteKey[q] != key) {
                var was = this.cursorState[q];
                this.remoteKey[q] = key;
                this.state[q] = "end"; // never this game's to drive
                this.cursorState[q] = decided ? "decided" : "undecided"; // first: the duet shape is for two undecided cursors
                this.cursor[q] = this.remoteBoard();
                var c = this.cursorClip(q);
                if (decided != (was == "decided")) c.type = undefined; // shapeCursors plays the new shape's animation
                c.keep = true;
                c._x = this.cursorX(this.cursor[q]);
                this.glow(q);
                if (decided) this["courseBG_" + (q + 1) + "p_"].decide();
                this.shapeCursors();
                this.refreshIcons(); // their board's icons come with them
            }
            // An osu! set opens on their chart's page (once: then the pages are this player's to turn).
            if (!this.remoteTurned && SONG.paged && Wd.get("select.partnerChart") != undefined && this.mode == "course"
                && this.moving[0] == 0 && this.moving[1] == 0) {
                this.remoteTurned = true;
                if (this.remotePage() != SONG.page) this.turnPage(1 - q, this.remotePage() - SONG.page);
            }
        }
        this.showRemote();
    }

    function supportMenuFor(p) { return this["support_menu_" + (p + 1) + "p"]; }
    function hasSupport(p) { return this.supportMenuFor(p) != undefined && SONG.support != undefined; }

    function hideSupport() {
        if (this.support_menu_1p != undefined) this.support_menu_1p.hide();
        if (this.support_menu_2p != undefined) this.support_menu_2p.hide();
        if (this.support_gray_filter != undefined) this.support_gray_filter.gotoAndStop("sleep");
    }

    function cursorClip(p) { return this.courseSelect_["cursor_" + (p + 1) + "p_"]; }

    function board(index) {
        if (index < SETTINGS) return this.courseSelect_["board_setting" + index];
        var c = index - SETTINGS;
        return SONG.paged && c < 3 ? this.courseSelect_["board_oni" + c] : this.courseSelect_["board_course" + c];
    }

    // An osu! set's charts are all oni: copies of the oni board stand in for the first three, shown only while a set is
    // paged. The board shown takes the timeline's depth, under the cursors; the hidden one waits above them (left
    // there after a set, the course boards covered the cursors on every later song).
    function oniBoards(cs) {
        for (var c = 0; c < 3; c++) {
            var course = cs["board_course" + c];
            var oni = cs["board_oni" + c];
            if (oni == undefined) oni = cs.board_course3.duplicateMovieClip("board_oni" + c, 300 + c);
            var shown = SONG.paged ? oni : course;
            var hidden = SONG.paged ? course : oni;
            if (shown.getDepth() > hidden.getDepth()) shown.swapDepths(hidden);
            oni._x = course._x;
            oni._y = course._y;
            oni._visible = SONG.paged;
            course._visible = !SONG.paged;
        }
    }

    function cursorX(index) { return this.board(index)._x - (index < SETTINGS ? SETTING_SHIFT : 0); }

    // The course index a cursor shows (0-7, ura 4-7), -1 on a settings board.
    function page(p) {
        var index = this.cursor[p];
        if (index < SETTINGS) return -1;
        var course = index - SETTINGS;
        return this.board(index).face == "back" ? course + 4 : course;
    }

    // The course glow behind a player's cursor (the movie's CourseEffect clip, ours below).
    function glow(p) {
        var pg = this.page(p);
        this["courseBG_" + (p + 1) + "p_"].select(SONG.paged && pg >= 0 ? 3 : pg);
    }

    // The half (duet) shape only while both players are undecided on the same board; the whole (solo) shape otherwise.
    // A decided cursor keeps its shape. The border is the settings one on a settings board.
    function shapeCursors() {
        // An online partner's decided cursor counts as undecided here: it stays, so it shares a board it is on.
        // Not on another page of an osu! set: the same board there is another chart.
        var shared = (this.cursorState[0] != "decided" || this.cursorClip(0).keep) && (this.cursorState[1] != "decided"
            || this.cursorClip(1).keep) && this.cursor[0] == this.cursor[1] && this.state[0] != "out" && this.state[1] != "out"
            && (!(this.cursorClip(0).keep || this.cursorClip(1).keep) || this.remoteHere());
        for (var p = 0; p < 2; p++) {
            var c = this.cursorClip(p);
            if (this.cursorState[p] == "decided" && c.keep) {
                var held = shared ? "duet" : "solo";
                if (c.type != held) {
                    c.type = held;
                    c.gotoAndPlay(held + "_decided");
                }
            } else if (this.cursorState[p] != "decided") {
                var type = shared ? "duet" : "solo";
                if (c.type != type) {
                    c.type = type;
                    c.gotoAndPlay(type + "_" + this.cursorState[p]);
                }
            }
            var border = c.type + (this.cursor[p] < SETTINGS ? "_option" : "_course");
            c.border.gotoAndStop(border);
            c.effect.body.gotoAndStop(border);
        }
    }

    // A key pressed this frame (not held from the last).
    function pressed(p, codes, bit) {
        var down = Key.isDown(codes[p]);
        var was = (this.held[p] & bit) != 0;
        this.held[p] = down ? this.held[p] | bit : this.held[p] & ~bit;
        return down && !was;
    }

    function player(p) {
        var left = this.pressed(p, LEFT, 1);
        var right = this.pressed(p, RIGHT, 2);
        var don = this.pressed(p, DON, 4);
        // Both ka at once is the movie's "double ka", which the course select ignores.
        if (left && right) {
            left = false;
            right = false;
        }
        if (this.moving[p] > 0) {
            this.moving[p]--;
            var t = 1 - this.moving[p] / MOVE_TIME;
            this.cursorClip(p)._x = this.from[p] + (this.cursorX(this.cursor[p]) - this.from[p]) * t;
            return;
        }
        if (this.bumpWait[p] > 0) {
            this.bumpWait[p]--;
            // The end holds the cursor, but its rims are all heard, however fast.
            if ((left || right) && this.state[p] == "course" && !this.expiring) Wd.request("sound.play", "ui.ka", p + 1);
            return;
        }
        if (this.expiring) return this.timeoutPlayer(p);
        if (this.state[p] == "session") return this.sessionInput(p, left, right, don);
        if (this.state[p] == "tone") return this.toneInput(p, left, right, don);
        if (this.state[p] == "support") return this.supportInput(p, left, right, don);
        if (this.state[p] != "course") return;
        if (this.rowBusy) {
            // So are the ones while the boards flip.
            if (this.switching && (left || right)) Wd.request("sound.play", "ui.ka", p + 1);
            return;
        }
        if (don || left || right) Wd.request("sound.play", don ? "ui.don" : "ui.ka", p + 1); // a rim at the end too
        if (don) this.decide(p);
        else if (left) this.moveLeft(p);
        else if (right) this.moveRight(p);
    }

    function courseTap(x, y) {
        if (this.expiring || this.rowBusy || Wd.get("timer.left") == 0) return;
        var p = this.state[0] == "out" || this.state[0] == "end" ? 1 : 0;
        if (this.moving[p] > 0 || this.bumpWait[p] > 0) return;
        if (this.state[p] == "session" || this.state[p] == "tone") {
            var local = x + (p == 0 ? 420 : -420);
            var panel = this[(this.state[p] == "session" ? "option_" : "toneChange_") + (p + 1) + "p_"];
            if (Math.abs(local) > 205 || y < 0) {
                // A tap out of the options keeps what they show (Back discards them); out of the tones it steps back.
                if (this.state[p] != "session") return this.backPressed();
                if (panel.busy || panel.closed || panel.cancelPending) return;
                Wd.request("sound.play", "ui.don", p + 1);
                return panel.focusRow(SESSION_NAMES.length);
            }
            if (panel.busy || panel.closed || panel.cancelPending) return;
            if (this.state[p] == "session") {
                var row = Math.floor((y - 85) / 50);
                if (row < 0 || row >= SESSION_NAMES.length) return;
                if (panel.row != row) panel.focusRow(row);
                var confirm = local >= 45 && local <= 140;
                this.sessionInput(p, local < 45, local > 140, confirm);
            } else {
                var choose = Math.abs(local) <= 60;
                this.toneInput(p, local < -60, local > 60, choose);
            }
            return;
        }
        if (this.state[p] == "support") return this.supportTap(p, x, y);
        if (this.state[p] != "course") return;
        var arrow = this.arrowAt(x, y);
        if (arrow != 0) {
            Wd.request("sound.play", "ui.ka", p + 1);
            return this.turnPage(p, arrow);
        }
        if (y > 200) return;
        for (var i = 0; i < SETTINGS + (this.maniaOpen ? 4 : 3); i++) {
            if (Math.abs(x - this.cursorX(i) - 48) > (i < SETTINGS ? 34 : 45)) continue;
            if (i < SETTINGS && (this.settingsLocked || (i == 0 && this.backLocked) || y > 60)) return;
            if (i >= SETTINGS && !this.hasChart(i)) return;
            if (i != 0) Wd.request("sound.play", "ui.don", p + 1);
            this.move(p, i);
            this.moving[p] = 0;
            this.cursorClip(p)._x = this.cursorX(i);
            return this.decide(p);
        }
    }

    function move(p, index) {
        this.from[p] = this.cursorClip(p)._x;
        this.cursor[p] = index;
        this.moving[p] = MOVE_TIME;
        this.shapeCursors();
        this.glow(p);
    }

    function moveLeft(p) {
        this.presses[p] = 0;
        var limit = this.settingsLocked ? SETTINGS : this.backLocked ? 1 : 0;
        if (SONG.paged && this.cursor[p] == SETTINGS && SONG.page > 0) return this.turnPage(p, -1);
        var index = this.cursor[p] - 1;
        while (index >= SETTINGS && !this.hasChart(index)) index--;
        if (index >= limit) this.move(p, index);
    }

    function moveRight(p) {
        var last = SETTINGS + (this.maniaOpen ? 3 : 2);
        var index = this.cursor[p] + 1;
        while (index >= SETTINGS && index <= last && !this.hasChart(index)) index++;
        if (index <= last) return this.move(p, index);
        if (SONG.paged) {
            if (SONG.charts.length > PAGE_SIZE) this.turnPage(p, 1);
            else this.bumpWait[p] = BUMP_WAIT;
            return;
        }
        // At the end: SECRET_PRESSES right ka open oni, then each further SECRET_PRESSES switch the ura boards.
        if (++this.presses[p] < SECRET_PRESSES) {
            this.bumpWait[p] = BUMP_WAIT;
            return;
        }
        if (!this.maniaOpen) this.openMania(p);
        else this.switchUra();
    }

    // Shared by both players: whoever opens oni opens it for the row.
    function openMania(p) {
        if (this.moving[0] > 0 || this.moving[1] > 0) return;
        this.presses = [0, 0];
        this.rowBusy = true;
        this.trigger = p;
        this.courseSelect_.gotoAndPlay("option_ok_mania_open");
        this["courseBG_" + (p + 1) + "p_"].openMania();
        Wd.request("sound.play", "select.oni");
    }

    // The row has slid (the course select's option_ok_mania_open_end): oni fades in, the opener's cursor moves onto it.
    function maniaOpened() {
        this.unlocked = true;
        this.maniaOpen = true;
        this.rowBusy = false;
        var oni = this.courseSelect_.board_course3;
        oni._alpha = 0;
        oni._visible = true;
        this.fade = BOARD_FADE;
        this.move(this.trigger, SETTINGS + 3);
    }

    function switchUra() {
        var any = false;
        for (var c = 0; c < 4; c++) {
            var b = this.courseSelect_["board_course" + c];
            if (!b.flip()) continue;
            any = true;
            for (var p = 0; p < 2; p++) if (this.cursorState[p] != "decided" && this.cursor[p] == SETTINGS + c) this.glow(p);
        }
        if (!any) return;
        this.presses = [0, 0];
        this.rowBusy = true;
        this.switching = true;
        Wd.request("sound.play", "select.ura");
    }

    // Another page of an osu! set's charts, with the ura flip's light sweep: the turner's cursor lands on its first
    // board (forward) or last (back); the other cursor stays on its board, or the last one the page fills.
    function turnPage(p, step) {
        if (this.moving[0] > 0 || this.moving[1] > 0) return;
        var pages = Math.ceil(SONG.charts.length / PAGE_SIZE);
        SONG.page = (SONG.page + step + pages) % pages; // past the last, the first: the arrows always lead somewhere
        pageStars();
        for (var c = 0; c < 4; c++) this.board(SETTINGS + c).turn();
        var last = SETTINGS;
        while (last < SETTINGS + 3 && SONG.stars[last + 1 - SETTINGS] > 0) last++;
        for (var q = 0; q < 2; q++) {
            if (this.cursorState[q] == "decided" || this.state[q] != "course" || this.cursor[q] < SETTINGS) continue;
            var to = q == p ? (step > 0 ? SETTINGS : last) : Math.min(this.cursor[q], last);
            if (to != this.cursor[q]) this.move(q, to);
            else this.glow(q);
        }
        this.showRemote();
        this.shapeCursors();
        this.presses = [0, 0];
        this.rowBusy = true;
        this.switching = true;
    }

    // The list's blue arrows (cursor_: both triangles in one clip) around the course row while a set has pages: a tap
    // on one turns the page. Their list place is kept and given back.
    function pageArrows(on) {
        var c = this.cursor_;
        if (this.arrowHome == undefined) this.arrowHome = {x: c._x, y: c._y, depth: c.getDepth()};
        if (!on) {
            if (this.arrowsOn) {
                c.swapDepths(this.arrowHome.depth);
                c._x = this.arrowHome.x;
                c._y = this.arrowHome.y;
                this.spreadArrows(235, 100);
                c.stop();
                c._visible = false;
            }
            this.arrowsOn = false;
            return;
        }
        var cs = this.courseSelect_;
        var first = cs.board_course0;
        // Centred on the row as drawn (the boards' art is wider than they look: measured on frames), the triangles
        // 60 down in the clip, level with the drums (beside the boards they would cover the tone board).
        c._x = cs._x + (first._x + cs.board_course3._x + 104) / 2 - 51 - 52;
        c._y = cs._y + first._y + 398;
        // The list's arrows sit under the course panel: above everything while the row shows.
        if (!this.arrowsOn) c.swapDepths(this.getNextHighestDepth());
        c._visible = true;
        c.gotoAndPlay(1);
        this.arrowsOn = true;
    }

    // Each course frame: the arrows hide while a player has options or tones open, and the clip's two triangles
    // (shapes, there a tick after it plays) are pulled out to the row's sides at a smaller size.
    function placeArrows() {
        if (!this.arrowsOn) return;
        var shown = true;
        for (var q = 0; q < 2; q++) if (this.state[q] == "session" || this.state[q] == "tone") shown = false;
        this.cursor_._visible = shown;
        this.spreadArrows(ARROW_GAP, ARROW_SCALE);
    }

    // The triangles sit symmetric about x 52 in the clip (at -183 and +287, full size in the list).
    function spreadArrows(gap, scale) {
        // Timeline depths count from -16384 (Flash).
        for (var d = -16384; d < -16364; d++) {
            var t = this.cursor_.getInstanceAtDepth(d);
            if (t == undefined) continue;
            t._x = t._x > 52 ? 52 + gap : 52 - gap;
            t._xscale = t._xscale < 0 ? -scale : scale;
            t._yscale = scale;
        }
    }

    // Which arrow a tap (main's coordinates) is on: -1 left, 1 right, 0 neither.
    function arrowAt(x, y) {
        if (!this.arrowsOn || !this.cursor_._visible || Math.abs(y - this.cursor_._y - 60) > 40) return 0;
        if (Math.abs(x - this.cursor_._x - 52 + ARROW_GAP) <= 40) return -1;
        if (Math.abs(x - this.cursor_._x - 52 - ARROW_GAP) <= 40) return 1;
        return 0;
    }

    function boardsSwitching() {
        for (var c = 0; c < 4; c++) if (this.board(SETTINGS + c).busy) return true;
        return false;
    }

    function decide(p) {
        var c = this.cursorClip(p);
        var index = this.cursor[p];
        if (index >= SETTINGS) {
            if (!this.hasChart(index)) return; // a board without a chart (nothing to play)
            var pg = this.page(p);
            // The chart itself: the other player may still turn the page.
            if (SONG.paged) this.chartPick[p] = SONG.page * PAGE_SIZE + pg;
            this.cursorState[p] = "decided";
            c.gotoAndPlay(c.type + "_decided");
            this.shapeCursors();
            this["courseBG_" + (p + 1) + "p_"].decide();
            if (this.hasSupport(p) && pg >= 0 && pg < 4) {
                this.state[p] = "supportDecide";
                this.supportMenuFor(p).decideCourse(pg, this.maniaOpen);
                return;
            }
            if (this.supportMenuFor(p) != undefined) this.supportMenuFor(p).hide();
            if (this.supportCourse != undefined) this.supportCourse[p] = -1;
            if (this.supportLevel != undefined) this.supportLevel[p] = 0;
            this.state[p] = "end";
            this.decisionWait[p] = 60;
            this.startWhenAllDecided();
            return;
        }
        if (index == 0 && this.leaveForced()) return;
        this.cursorState[p] = "secret_decided";
        c.gotoAndPlay(c.type + "_secret_decided");
        if (index == 0) return this.back();
        this.state[p] = index == 1 ? "session" : "tone";
        Wd.request("sound.play", index == 1 ? "select.options" : "select.tone", p + 1);
        var panel = this[(index == 1 ? "option_" : "toneChange_") + (p + 1) + "p_"];
        // AI battle's movie never lifts Don-chan for its panels.
        panel.lift = index == 1 ? SESSION_NAMES.length : 4;
        panel.mascot = this.aiBattle() ? undefined : this["don_" + (p + 1) + "p"];
        panel.open();
    }

    // Online, the decided pick taken back while it waited for the other player: the course select is this player's again.
    function unpick() {
        Wd.request("sound.play", "ui.cancel");
        this.mode = "course";
        this.pageArrows(SONG.paged && SONG.charts.length > PAGE_SIZE);
        for (var p = 0; p < 2; p++) {
            if (!this.joined(p)) continue;
            this.state[p] = "course";
            this.cursorState[p] = "undecided";
            this.decisionWait[p] = 0;
            var c = this.cursorClip(p);
            c._visible = true;
            c.type = undefined; // shapeCursors plays the undecided shape
            this.glow(p);
        }
        this.shapeCursors();
    }

    // Online: this player's course select cursor goes to the other player as it changes (select.hover).
    function reportCursor() {
        var p = this.joined(0) ? 0 : 1;
        var key = undefined;
        var m = this.mode;
        if (Wd.get("select.partner") != undefined && (m == "courseFade" || m == "courseTitle" || m == "courseHold"
            || m == "course" || m == "confirm" || m == "starting"))
            key = this.cursor[p] + ":" + (SONG.paged ? SONG.page : 0) + ":" + (this.state[p] == "end" || this.mode == "starting");
        if (key == this.hoverKey) return;
        this.hoverKey = key;
        if (key == undefined) Wd.request("select.hover");
        else Wd.request("select.hover", this.cursor[p], SONG.paged ? SONG.page : 0, this.state[p] == "end" || this.mode == "starting", p + 1);
    }

    // Every playing drum has its course: the song starts with them.
    function startWhenAllDecided() {
        for (var p = 0; p < 2; p++) if (this.state[p] != "end" && this.state[p] != "out") return;
        // The confirmation animation lasts 60 ticks including the final hit.
        this.mode = "confirm";
        this.confirmTicks = 59;
    }

    function beginSong() {
        this.mode = "starting";
        this.pageArrows(false);
        for (var q = 0; q < 2; q++) {
            if (this.state[q] != "end" || !this.joined(q)) continue;
            var course = this.supportCourse != undefined && this.supportCourse[q] >= 0 ? this.supportCourse[q] : this.page(q);
            if (SONG.paged) Wd.request("select.chart", this.chartPick[q], q + 1);
            else Wd.request("select.course", COURSES[course], q + 1);
            if (SONG.support != undefined) Wd.request("select.support", this.supportLevel != undefined ? this.supportLevel[q] : 0);
        }
        Wd.request("sound.play", "select.begin");
        Wd.request("song.start");
    }

    function supportInput(p, left, right, don) {
        var menu = this.supportMenuFor(p);
        if (menu.busy || menu.phase != "select") return;
        if (don) {
            Wd.request("sound.play", "ui.don", p + 1);
            return this.decideSupport(p);
        }
        // Every rim hit sounds, even at the ends (the movie's CursorToLeft/Right).
        if (left || right) Wd.request("sound.play", "ui.ka", p + 1);
        if (left && menu.move(-1)) this.syncSupportGlow(p);
        else if (right && menu.move(1)) this.syncSupportGlow(p);
    }

    // A tap on the support drawer: a level picks it, an arrow scrolls, anywhere else steps back.
    function supportTap(p, x, y) {
        var menu = this.supportMenuFor(p);
        if (menu.busy || menu.phase != "select") return;
        var hit = menu.hitAt(x + 640, y + 360);
        if (hit == undefined) return this.backPressed();
        if (hit == "left" || hit == "right") {
            var to = hit == "left" ? menu.topDraw - 1 : menu.topDraw + 4;
            if (menu.move(to - menu.selected)) {
                Wd.request("sound.play", "ui.ka", p + 1);
                this.syncSupportGlow(p);
            }
            return;
        }
        Wd.request("sound.play", "ui.don", p + 1);
        if (menu.topDraw + hit != menu.selected) {
            menu.move(menu.topDraw + hit - menu.selected);
            this.syncSupportGlow(p);
        }
        this.decideSupport(p);
    }

    function syncSupportGlow(p) {
        var entry = this.supportMenuFor(p).selectedEntry();
        if (entry != undefined) this["courseBG_" + (p + 1) + "p_"].select(entry.course);
    }

    function decideSupport(p) {
        var entry = this.supportMenuFor(p).selectedEntry();
        if (entry != undefined) {
            this.supportCourse[p] = entry.course;
            this.supportLevel[p] = entry.localLv;
            this["courseBG_" + (p + 1) + "p_"].select(entry.course);
            this["courseBG_" + (p + 1) + "p_"].decide();
        }
        this.state[p] = "end";
        this.decisionWait[p] = 60;
        this.startWhenAllDecided();
    }

    // The back board: both players go back to the list.
    function back() { this.closeCourse(); }

    // A panel slid out: its player's cursor is back on the boards.
    function panelClosed(p) {
        if (this.state[p] == "session") this.refreshIcons();
        this.state[p] = "course";
        this.cursorState[p] = "undecided";
        var c = this.cursorClip(p);
        c.gotoAndPlay(c.type + "_undecided");
    }

    // Finish a slide or value change before closing. Discard edits without
    // running the final confirmation that publishes them to the session.
    function cancelPanel(p, panel) {
        Wd.request("sound.play", "ui.cancel");
        panel.cancelPending = false;
        if (this.state[p] == "session") {
            panel.frame_["selected" + panel.row + "_"]._visible = false;
            panel.frame_["cursor" + panel.row + "_"]._visible = false;
            panel.frame_["cursor" + panel.row + "_"].stop();
        } else panel.frame_.cursor_._visible = false;
        slidePanel(panel, false);
    }

    function sessionInput(p, left, right, don) {
        var panel = this["option_" + (p + 1) + "p_"];
        if (panel.busy) return;
        if (panel.closed) return this.panelClosed(p);
        if (panel.cancelPending) return this.cancelPanel(p, panel);
        if (don || left || right) Wd.request("sound.play", don ? "ui.don" : "ui.ka", p + 1);
        if (don) panel.next();
        else if (left) panel.move(-1);
        else if (right) panel.move(1);
    }

    function toneInput(p, left, right, don) {
        var panel = this["toneChange_" + (p + 1) + "p_"];
        if (panel.busy) return;
        if (panel.closed) return this.panelClosed(p);
        if (panel.cancelPending) return this.cancelPanel(p, panel);
        // A rim sounds the tone it moves to (tone.preview) and no drum.
        if (don) {
            Wd.request("sound.play", "ui.don", p + 1);
            panel.decide();
        } else if (left) panel.move(-1);
        else if (right) panel.move(1);
    }

    // Timeline calls on the root clip: nothing to do.
    function Startup(label) {}
    function FinishTween(label) {}
}

// The panel above each drum rotates through the song's courses while browsing.
// In course select the two panels follow their own cursors.
class GreenRankings {
    var root; var age; var row; var courses; var ready; var shown; var pages; var courseMode;

    function GreenRankings(root) {
        this.root = root;
        this.hide();
    }

    function hide() {
        this.root.rankingView_._visible = false;
        this.row = undefined;
        this.courseMode = false;
        this.pages = [-1, -1];
        this.shown = [];
    }

    function browse(list) {
        if (list.ls != "idle" || list.centre().kind != "song" || list.mRolls[list.centre().row]) {
            if (this.row != undefined || this.courseMode) this.hide();
            return;
        }
        var r = list.centre().row;
        if (r != this.row || this.courseMode) {
            this.hide();
            this.row = r;
            var levels = String(list.mLevels[r]).split(",");
            this.courses = [];
            for (var c = 0; c < 5; c++) {
                if (Number(levels[c]) > 0 && (c < 3 || this.root.showOni())) this.courses.push(c);
            }
            this.age = 0;
            this.ready = false;
        }
        if (this.courses.length == 0) return;
        // A late result restarts the delay once, while the panel is still hidden.
        if (!this.ready && this.age <= 120) {
            for (var k = 0; k < this.courses.length; k++) {
                if (Wd.get("ranking.count", this.courses[k]) != undefined) {
                    this.ready = true;
                    this.age = 0;
                    break;
                }
            }
        }
        this.age++;
        if (this.age <= 120) return;
        var course = this.courses[Math.floor((this.age - 120) / 120) % this.courses.length];
        this.show(course, Math.min(100, (this.age - 120) * 10));
    }

    function show(course, alpha) {
        var view = this.root.rankingView_;
        view._visible = true;
        view._alpha = alpha;
        for (var p = 0; p < 2; p++) {
            var panel = view["rankingPanel_" + (p + 1) + "p_"];
            var c = this.courseMode ? this.root.page(p) : course;
            if (c == 7) c = 4;
            panel._visible = this.root.joined(p) && c >= 0;
            if (!panel._visible) continue;
            if (this.pages[p] != c) {
                panel.gotoAndStop(RANK_PAGES[c]);
                this.pages[p] = c;
                this.shown[p] = undefined;
            }
            var count = Wd.get("ranking.count", c);
            if (count == undefined) count = 0;
            if (count == this.shown[p]) continue;
            this.shown[p] = count;
            for (var i = 0; i < 3; i++) {
                var index = c * 3 + i;
                var prefix = "rank" + (i + 1);
                panel[prefix + "name"].text = i < count ? Wd.get("ranking.name", index) : "";
                this.number(panel[prefix + "score"], i < count ? Wd.get("ranking.score", index) : 0);
            }
        }
    }

    function number(clip, value) {
        for (var d = 0; d < 7; d++) {
            var digit = clip["digit" + d];
            digit._visible = d == 0 || value > 0;
            if (digit._visible) digit.gotoAndStop("_" + (value % 10));
            value = Math.floor(value / 10);
        }
    }
}

// The by-difficulty scene (courseStar_ over the list): a course board, its ★ count, then "this one?". The おすすめ and
// 前回 boards decide at once, after "whose?" when both players have one. The numbers beside it (coursestarView_) also
// show in the list while the cursor rests in the opened folder.
class GreenStars {
    var root; var phase; var lock; var wait; var tween; var step;
    var clip; var boards; var types; var at; var by; var outer; var baseY; var shown; var fade;
    var type; var course; var star; var filled; // the pick, kept for the next time; filled: what the folder lists
    var rest; var restAt; var fresh;
    var who; // the drum whose hit chose

    function GreenStars(root) {
        this.root = root;
        this.type = STAR_BACK;
        this.course = 0;
        this.star = 1;
        this.fade = 0;
        this.rest = 0;
    }

    function pick() { return this.course * 10 + this.star - 1; }
    function label() { return STAR_PAGES[this.course] + "_" + this.star; }
    function timeUp() { return Wd.get("timer.left") == 0; }

    // Songs of a course at a ★ (0: of every ★), or a drum's crowns among them.
    function count(name, drum, course, star) {
        var sum = 0;
        for (var s = star > 0 ? star : 1; s <= (star > 0 ? star : 10); s++) {
            var n = drum > 0 ? Wd.get(name, course * 10 + s - 1, drum) : Wd.get(name, course * 10 + s - 1);
            if (n > 0) sum += n;
        }
        return Math.min(999, sum);
    }

    // What a drum's おすすめ or 前回 board picks; undefined without one, or without songs there.
    function boardPick(p, type) {
        var index = this.root.joined(p) ? Wd.get(type == STAR_LAST ? "stars.last" : "stars.recommended", p + 1) : undefined;
        return index != undefined && Wd.get("stars.songs", index) > 0 ? index : undefined;
    }

    function valid(p, type) {
        if (type == STAR_BACK) return true;
        return type < STAR_RECOMMENDED ? this.count("stars.songs", 0, type, 0) > 0 : this.boardPick(p, type) != undefined;
    }

    function refuses(p) {
        if (this.tween != 0 || this.lock > 1 || this.wait > 1 || this.timeUp() || !this.root.joined(p)) return false;
        if (this.phase == "boards") return this.by < 0 && !this.valid(p, this.types[this.at]);
        return this.phase == "pick" && this.count("stars.songs", 0, this.course, this.shown) == 0;
    }

    // ---- The scene. ----

    function start() {
        var cs = this.root.courseStar_;
        cs._visible = true;
        cs.modeTitle_.gotoAndPlay("fadein");
        cs.backshadow_._alpha = 0;
        this.hideNumbers();
        this.recall();
        this.toCourses();
    }

    // The first time, the scene starts on what the account chose last, on any day (stars.choice).
    function recall() {
        for (var p = 0; p < 2 && this.filled == undefined; p++) {
            var kept = this.root.joined(p) ? Wd.get("stars.choice", p + 1) : undefined;
            if (kept == undefined) continue;
            this.type = this.course = Math.min(3, Math.floor(kept / 10)); // (Nijiiro's ura is on the oni board)
            this.star = Math.min(STAR_MOST[this.course], kept % 10 + 1);
            return;
        }
    }

    function hide() {
        this.root.courseStar_._visible = false;
        this.hideNumbers();
    }

    function voice(name) { if (!this.timeUp()) Wd.request("sound.play", name); }
    function tick(name) { Wd.request("sound.play", name, this.root.joined(0) ? 1 : 2); }

    function open() {
        var panel = this.root.courseStar_.backpanel_;
        panel._xscale = 40;
        panel._yscale = 20;
        this.clip._alpha = 0;
        this.tween = 1;
    }

    function leave() {
        var cs = this.root.courseStar_;
        cs.modeTitle_.gotoAndPlay("fadeout");
        cs.backpanel_._xscale = cs.backpanel_._yscale = 100;
        this.hideNumbers();
        this.phase = "closed";
        this.tween = -1;
    }

    function tweenTick() {
        var panel = this.root.courseStar_.backpanel_;
        var shadow = this.root.courseStar_.backshadow_;
        if (this.tween > 0) {
            panel._xscale = Math.min(100, panel._xscale + 5);
            panel._yscale = Math.min(100, panel._yscale + 5);
            shadow._alpha = Math.min(70, shadow._alpha + 5);
            this.clip._alpha = Math.min(100, this.clip._alpha + 4);
            if (panel._xscale < 100 || panel._yscale < 100) return;
            this.clip._alpha = 100;
            shadow._alpha = 70;
        } else {
            panel._xscale = Math.max(0, panel._xscale - 5);
            panel._yscale = Math.max(0, panel._yscale - 8);
            shadow._alpha = Math.max(0, shadow._alpha - 5);
            this.clip._alpha = Math.max(0, this.clip._alpha - 10);
            if (panel._xscale > 0 || panel._yscale > 0) return;
        }
        this.tween = 0;
    }

    // Each frame: one hit moves or decides, whoever's it is.
    function frame() {
        var hits = [];
        for (var p = 0; p < 2; p++) {
            var left = this.root.pressed(p, LEFT, 1);
            var right = this.root.pressed(p, RIGHT, 2);
            var don = this.root.pressed(p, DON, 4);
            hits[p] = !this.root.joined(p) || (left && right) ? 0 : don ? 2 : left ? -1 : right ? 1 : 0;
        }
        this.numbersTick();
        if (this.tween != 0) return this.tweenTick();
        if (this.phase == "closed") {
            this.root.courseStar_._visible = false;
            return this.root.starsClosed();
        }
        if (this.phase == "whichOpening" || this.phase == "whichClosing") return this.whichTween();
        if (this.lock > 0) this.lock--;
        if (this.phase == "confirm") this.bounce();
        if (this.wait > 0 && --this.wait > 0) return;
        if (this.by >= 0) return this.decided();
        if (this.timeUp()) return this.auto();
        for (var q = 0; q < 2; q++) {
            if (hits[q] == 2) {
                if (this.lock == 0) this.hit(q);
            } else if (hits[q] != 0 && this.move(hits[q])) Wd.request("sound.play", "ui.ka", q + 1);
            if (hits[q] != 0) return;
        }
    }

    function move(step) {
        if (this.phase == "pick") return this.showStar(this.shown + step);
        return this.select(this.at + step);
    }

    // The time is up: the boards right to the first that has songs (from the end, left), then yes to everything.
    function auto() {
        var ready = this.phase == "boards" ? this.at > 0 && (this.valid(0, this.types[this.at]) || this.valid(1, this.types[this.at]))
            : this.phase == "which" ? this.at != 1
            : this.phase == "confirm" || this.count("stars.songs", 0, this.course, this.shown) > 0;
        if (ready) {
            this.tick("ui.don");
            this.decide(this.phase == "boards" && !this.valid(0, this.types[this.at]) ? 1 : 0);
        } else if (this.move(this.phase == "which" ? -1 : this.step)) this.tick("ui.ka");
        else this.step = -this.step;
    }

    function decide(p) {
        if (this.phase == "pick") {
            if (this.count("stars.songs", 0, this.course, this.shown) > 0) this.toConfirm();
            return;
        }
        if (this.phase == "boards" && !this.valid(p, this.types[this.at])) return;
        this.by = p;
        this.holder().decided = false;
        this.boards[this.at].gotoAndPlay("decide");
    }

    // The clip whose boards are up: they tell it when their decide animation ends (BoardDecided).
    function holder() { return this.phase == "which" ? this.clip.whichdialog_ : this.clip; }

    function decided() {
        if (!this.holder().decided) return;
        var p = this.who = this.by;
        this.by = -1;
        if (this.phase == "which") {
            this.phase = "whichClosing";
            return;
        }
        if (this.phase == "confirm") {
            if (this.at == 1 || this.timeUp()) return this.leave();
            if (this.at == 2) return this.toCourses();
            return this.toPick();
        }
        var type = this.types[this.at];
        if (type == STAR_BACK) {
            this.type = type;
            return this.leave();
        }
        if (type < STAR_RECOMMENDED) {
            this.type = type;
            if (this.course != type) this.star = 1;
            this.course = type;
            this.root.courseStar_.gotoAndStop("star");
            this.clip = this.root.courseStar_.selectstar_;
            this.star = Math.max(1, Math.min(STAR_MOST[type], this.star));
            this.shown = this.star;
            this.step = 1;
            this.toPick();
            return this.open();
        }
        if (this.boardPick(0, type) != undefined && this.boardPick(1, type) != undefined) return this.openWhich();
        this.take(p, type);
    }

    // おすすめ or 前回: that player's course and ★, at once.
    function take(p, type) {
        var index = this.boardPick(p, type);
        this.type = type;
        this.course = Math.floor(index / 10);
        this.star = index % 10 + 1;
        this.leave();
    }

    // Moves the cursor to a board; false past the ends.
    function select(index) {
        if (index < 0 || index >= this.boards.length) return false;
        var board = this.boards[index];
        if (index != this.at) this.boards[this.at].gotoAndStop("normal");
        board.gotoAndPlay("select");
        if (this.phase != "boards") {
            board.arrows.arrowL._visible = index > 0;
            board.arrows.arrowR._visible = index < this.boards.length - 1;
            if (index != this.at) board.swapDepths(this.boards[this.at]);
        }
        this.at = index;
        this.wait = this.timeUp() ? STAR_AUTO : STAR_WAIT;
        if (this.phase == "boards") this.boardNumbers();
        return true;
    }

    // ---- Its steps. ----

    function toCourses() {
        var cs = this.root.courseStar_;
        cs.gotoAndStop("course");
        this.clip = cs.selection_;
        var oni = this.root.showOni();
        this.clip.gotoAndStop(oni ? "おに出現" : "通常");
        this.clip.whichdialog_._visible = false;
        this.boards = [this.clip.board_setting0];
        this.types = [STAR_BACK];
        for (var c = 0; c < (oni ? 4 : 3); c++) {
            this.boards.push(this.clip["board_course" + c]);
            this.types.push(c);
        }
        this.boards.push(this.clip.board_course_rec);
        this.types.push(STAR_RECOMMENDED);
        this.boards.push(this.clip.board_course_his);
        this.types.push(STAR_LAST);
        this.at = 0;
        for (var i = 0; i < this.boards.length; i++) {
            if (this.types[i] == this.type) this.at = i;
        }
        // The cursor's board goes straight to its highlight: a "normal" first would leave its stop() queued.
        for (var j = 0; j < this.boards.length; j++) if (j != this.at) this.boards[j].gotoAndStop("normal");
        this.clip.board_setting0.shadow._visible = false;
        this.phase = "boards";
        this.by = -1;
        this.step = 1;
        this.select(this.at);
        this.wait = 0;
        this.lock = STAR_LOCK;
        this.voice("select.stars");
        this.open();
    }

    function toPick() {
        this.clip.gotoAndStop(STAR_PICK);
        this.phase = "pick";
        this.by = -1;
        this.lock = STAR_LOCK;
        this.showStar(this.shown);
        this.voice("select.stars.pick");
    }

    function showStar(star) {
        if (star < 1 || star > STAR_MOST[this.course]) return false;
        this.shown = star;
        this.clip.stararrow.arrowL._visible = star > 1;
        this.clip.stararrow.arrowR._visible = star < STAR_MOST[this.course];
        this.clip.starpanel.gotoAndStop(STAR_PAGES[this.course] + "_" + star);
        this.clip.starpanel.nomusic._visible = this.count("stars.songs", 0, this.course, star) == 0;
        this.wait = this.timeUp() ? STAR_AUTO : STAR_WAIT;
        for (var p = 0; p < 2; p++) this.numbers(p, "なし", this.course, star);
        return true;
    }

    function toConfirm() {
        this.star = this.shown;
        this.clip.gotoAndStop(STAR_CONFIRM);
        this.boards = [this.clip.board_star, this.clip.board_decide, this.clip.board_course];
        this.boards[0].gotoAndStop("normal");
        this.boards[1].gotoAndStop("select");
        this.boards[2].gotoAndStop("normal");
        this.baseY = this.boards[0]._y;
        this.at = 1;
        this.phase = "confirm";
        this.lock = STAR_LOCK;
        this.wait = STAR_WAIT * (this.timeUp() ? 8 : 2);
        this.voice("select.stars.confirm");
    }

    // The confirm boards hop twice as they come, the second time lower.
    function bounce() {
        var t = this.lock / STAR_LOCK;
        var y = this.baseY - Math.abs(Math.sin(t * 2 * Math.PI)) * t * 40;
        for (var i = 0; i < 3; i++) this.boards[i]._y = y;
    }

    // "Whose?": 1P, back, 2P, over the course boards.
    function openWhich() {
        var dialog = this.clip.whichdialog_;
        this.outer = {boards: this.boards, at: this.at};
        this.boards = [dialog.board0, dialog.board1, dialog.board2];
        for (var i = 0; i < 3; i++) this.boards[i].gotoAndStop(i == 1 ? "select" : "normal");
        this.at = 1;
        dialog._xscale = 40;
        dialog._yscale = 20;
        dialog._alpha = 0;
        dialog._visible = true;
        this.phase = "whichOpening";
        this.lock = STAR_LOCK;
        this.voice("select.stars.player");
    }

    function whichTween() {
        var dialog = this.clip.whichdialog_;
        if (this.phase == "whichOpening") {
            if (this.lock > 0) this.lock--;
            dialog._xscale = Math.min(100, dialog._xscale + 8);
            dialog._yscale = Math.min(100, dialog._yscale + 8);
            dialog._alpha = Math.min(100, dialog._alpha + 8);
            if (dialog._yscale < 100) return;
            dialog._alpha = 100;
            this.phase = "which";
            this.select(1);
            return;
        }
        dialog._xscale = Math.max(0, dialog._xscale - 8);
        dialog._yscale = Math.max(0, dialog._yscale - 8);
        dialog._alpha = Math.max(0, dialog._alpha - 8);
        if (dialog._xscale > 0) return;
        dialog._visible = false;
        var player = this.at;
        this.boards = this.outer.boards;
        this.at = this.outer.at;
        this.phase = "boards";
        if (player != 1) return this.take(player == 0 ? 0 : 1, this.types[this.at]);
        this.select(this.at);
        this.wait = 0;
    }

    // The back button: one step back.
    function back() {
        if (this.tween != 0 || this.by >= 0 || this.phase == "closed" || this.phase == "whichOpening" || this.phase == "whichClosing") return;
        Wd.request("sound.play", "ui.cancel");
        if (this.phase == "boards") {
            this.type = STAR_BACK;
            this.leave();
        } else if (this.phase == "which") {
            this.select(1);
            this.phase = "whichClosing";
        } else if (this.phase == "pick") this.toCourses();
        else this.toPick();
    }

    // A tap or click decides the board under it; on the ★ count, its sides change it and its middle decides.
    function tap(x, y) {
        if (this.tween != 0 || this.by >= 0 || this.lock > 0 || this.timeUp()) return;
        if (this.phase == "pick") {
            if (Math.abs(x) > 150) {
                if (this.move(x < 0 ? -1 : 1)) this.tick("ui.ka");
                return;
            }
        } else if (this.phase == "boards" || this.phase == "which" || this.phase == "confirm") {
            var hit = -1;
            for (var i = 0; i < this.boards.length; i++) if (this.boards[i].hitTest(this.root._x + x, this.root._y + y)) hit = i;
            if (hit < 0) return;
            if (hit != this.at) this.select(hit);
        } else return;
        var p = this.root.joined(0) ? 0 : 1;
        if (this.phase == "boards" && !this.valid(p, this.types[this.at]) && this.root.joined(1)) p = 1;
        this.wait = 0;
        this.hit(p);
    }

    function hit(p) {
        if (this.refuses(p)) Wd.request("sound.play", "ui.error");
        else Wd.request("sound.play", "ui.don", p + 1);
        this.decide(p);
    }

    // ---- The numbers beside it, a panel per player. ----

    function hideNumbers() {
        this.root.coursestarView_._visible = false;
        this.rest = 0;
    }

    function fadeNumbers() {
        var view = this.root.coursestarView_;
        if (view._visible) return;
        view._alpha = 0;
        view._visible = true;
        this.fade = 0;
    }

    function numbersTick() {
        if (this.fade >= 10) return;
        this.fade++;
        this.root.coursestarView_._alpha = this.fade * 10;
    }

    function boardNumbers() {
        var type = this.types[this.at];
        if (type == STAR_BACK || (!this.valid(0, type) && !this.valid(1, type))) return this.hideNumbers();
        for (var p = 0; p < 2; p++) {
            var index = type < STAR_RECOMMENDED ? type * 10 : this.boardPick(p, type);
            if (type < STAR_RECOMMENDED) this.numbers(p, "なし", type, 0);
            else this.numbers(p, this.titleOf(type), Math.floor(index / 10), index == undefined ? undefined : index % 10 + 1);
        }
        this.fadeNumbers();
    }

    function titleOf(type) { return type == STAR_RECOMMENDED ? "おすすめ" : type == STAR_LAST ? "前回" : "なし"; }

    // A player's panel: the songs of a course at a ★ (0: all of them) and that player's crowns on them. A chosen course
    // needs score records; おすすめ and 前回 need that player's pick.
    function numbers(p, title, course, star) {
        var panel = this.root.coursestarView_["panel_" + (p + 1) + "p_"];
        panel._visible = this.root.joined(p) && (title == "なし" ? Wd.get("stars.clears", course * 10, p + 1) != undefined : star != undefined);
        if (!panel._visible) return;
        panel.gotoAndStop(1);
        panel.panel.gotoAndStop(p == 0 ? "_1P" : "_2P");
        panel.title.gotoAndStop(title);
        panel.courseicon.gotoAndStop(STAR_PAGES[course]);
        panel.staricon._visible = star > 0;
        this.digits(panel, "starnum", 2, star > 0 ? star : undefined);
        var songs = this.count("stars.songs", 0, course, star);
        this.digits(panel, "songnum", 3, songs);
        this.digits(panel, "goldnumall", 3, songs);
        this.digits(panel, "silvernumall", 3, songs);
        this.digits(panel, "goldnum", 3, this.count("stars.fullCombos", p + 1, course, star));
        this.digits(panel, "silvernum", 3, this.count("stars.clears", p + 1, course, star));
    }

    function digits(panel, name, places, value) {
        var unit = 1;
        for (var i = 0; i < places; i++) {
            var blank = value == undefined || (i > 0 && value < unit);
            panel[name + "x" + unit].gotoAndStop(blank ? "nothing" : "_" + Math.floor(value / unit) % 10);
            unit *= 10;
        }
    }

    // In the list: the cursor at rest in the opened folder brings them up after two seconds (on a back board only
    // where the folder has just opened).
    function browse(list) {
        if (list.ls == "fadein") this.fresh = true;
        else if (list.ls != "idle") this.fresh = false;
        var c = list.entries.length > 0 ? list.centre() : undefined;
        var here = list.ls == "idle" && !list.scanning && c.folder >= 0 && list.folderStyleOf(c) == STAR_STYLE
            && (c.kind == "song" || this.fresh);
        if (!here || this.restAt != list.cur) {
            if (this.rest > 0) this.hideNumbers();
            this.restAt = list.cur;
            this.rest = 0;
            if (!here) return;
        }
        this.rest++;
        if (this.rest == 121) {
            for (var p = 0; p < 2; p++) this.numbers(p, this.titleOf(this.type), this.course, this.star);
            this.fadeNumbers();
        }
        this.numbersTick();
    }
}

// The scene's clips that hold boards: a board's decide animation calls BoardDecided on them.
class GreenStarBoards extends MovieClip {
    var decided;
    function BoardDecided() { this.decided = true; }
    function Startup(label) {}
    function FinishTween(label) {}
}

// The list's logic (state kept here, not on the movie's clips, which the root's frames may make again).
class GreenListLogic {
    var proposed;
    var root; var ls; var scanning; var scanNext; var scanWait; var scanThen; var rowCount;
    var hitter = 0;
    var mKind; var mReplace; var mExit; var mDepth; var mOpen; var mCount; var mStyle; var mLevels; var mCrowns;
    var mBadges; var mSupport; var mRolls; var badgeTicks; var newRanks; var rankWait;
    var entries; var cur; var dir; var lib; var lastPos; var pending; var t; var nextStep;
    var dmy0; var home; var side0; var sideDone; var bgLabel; var bgFade; var detailFade;
    var hits; var inputTick; var timedOut; var autoWait;
    var sync; var crossing; var widened; var resumeFrame; var fresh;

    function GreenListLogic(root) {
        this.root = root;
        this.hits = [];
        this.inputTick = 0;
        this.lastPos = {};
        this.entries = [];
        this.cur = 0;
        this.ls = "wait";
        this.scanning = false;
        this.bgFade = 0;
        this.detailFade = 0;
    }

    function clip() { return this.root.genreSelect_; }
    function slot(i) { return this.root.genreSelect_[SLOTS[i]]; }

    function hideOtherLayers() {
        this.root.courseSelect_._visible = false;
        this.root.courseStar_._visible = false;
        this.root.coursestarView_._visible = false;
        this.root.scoreView_._visible = false;
        this.root.rankingView_._visible = false;
        this.root.backGround_behind_._visible = false;
        if (this.root.msg1st != undefined) {
            this.root.msg1st._visible = false;
            this.root.msg1st.stop();
        }
        this.root.hideSupport();
    }

    function begin() {
        var g = this.clip();
        g._visible = true;
        g.gotoAndStop("init");
        this.home = [];
        for (var i = 0; i < SLOTS.length; i++) this.home.push(this.slot(i)._x);
        g.dmyL1_._visible = false;
        g.dmyC_._visible = false;
        g.dmyR1_._visible = false;
        this.hideOtherLayers();
        for (var j = 0; j < SLOTS.length; j++) this.slot(j)._visible = false;
        this.hideCentre();
        this.scan("start");
    }

    // ---- The rows: read whole (a window at a time) after each change; boards and folders follow them. ----

    function scan(then) {
        this.dragging = false;
        if (this.ls == "scroll" || this.ls == "landing") {
            this.clip().stop();
            this.ls = "wait";
        }
        this.hits = [];
        this.scanning = true;
        this.scanThen = then;
        this.scanNext = 0;
        this.scanWait = 2; // the engine shows a change from its next publish
        this.mKind = []; this.mReplace = []; this.mExit = []; this.mDepth = []; this.mOpen = []; this.mCount = []; this.mStyle = []; this.mLevels = []; this.mCrowns = [];
        this.mBadges = []; this.mSupport = []; this.mRolls = [];
        Wd.request("rows.window", 0, SCAN_ROWS);
    }

    // ponytail: a whole read per change (rows / 200 frames, hidden under the folder animations); reading only the
    // changed folder's rows if a big library makes it slow.
    function scanTick() {
        if (this.scanWait > 0) {
            this.scanWait--;
            return false;
        }
        var n = Wd.get("rows.count");
        if (n == undefined) return false;
        var first = this.scanNext;
        if (first < n && Wd.get("row.kind", first) == undefined) {
            Wd.request("rows.window", first, SCAN_ROWS); // again: the first frames come before the engine takes requests
            return false;
        }
        var end = Math.min(n, first + SCAN_ROWS);
        for (var r = first; r < end; r++) {
            this.mKind[r] = Wd.get("row.kind", r);
            this.mReplace[r] = Wd.get("row.replacesList", r) == true;
            this.mExit[r] = Wd.get("row.exitsList", r) == true;
            this.mDepth[r] = Wd.get("row.depth", r);
            this.mOpen[r] = Wd.get("row.opened", r) == true;
            this.mCount[r] = Wd.get("row.count", r);
            this.mStyle[r] = Wd.get("row.style", r);
            this.mLevels[r] = Wd.get("row.levels", r);
            this.mRolls[r] = Wd.get("row.rolls", r) == true;
            if (this.mKind[r] == "song" && !this.mRolls[r]) {
                this.mBadges[r] = songBadges(r);
                this.mSupport[r] = Wd.get("row.support", r);
                for (var side = 0; side < 2; side++) {
                    var wins = Wd.get("row.crowns", r, side + 1);
                    if (wins == undefined) continue;
                    if (this.mCrowns[r] == undefined) this.mCrowns[r] = [];
                    this.mCrowns[r][side] = String(wins).split(",");
                }
            }
        }
        this.scanNext = end;
        if (end < n) {
            Wd.request("rows.window", end, SCAN_ROWS);
            this.scanWait = 1;
            return false;
        }
        this.rowCount = n;
        return true;
    }

    // The boards the rows make: each top row (or, in an open library, each of its rows) a genre board, an open
    // folder its songs with back boards between and around them.
    function build() {
        var n = this.rowCount;
        var e = [];
        this.lib = -1;
        for (var r = 0; r + 1 < n; r++) {
            if (this.mDepth[r] == 0 && this.mOpen[r] && this.mKind[r] == "folder" && this.mDepth[r + 1] == 1
                && this.mKind[r + 1] == "folder" && !this.mReplace[r + 1] && !this.mExit[r + 1]) {
                this.lib = r;
                break;
            }
        }
        var base = this.lib < 0 ? 0 : 1;
        var start = this.lib < 0 ? 0 : this.lib + 1;
        if (this.lib >= 0) e.push({kind: "top", row: this.lib, folder: -1});
        for (var k = start; k < n; k++) {
            if (this.mDepth[k] < base) break;
            if (this.mDepth[k] != base || this.mKind[k] == "back") continue;
            if (this.mKind[k] == "folder" && this.mOpen[k]) this.pushFolder(e, k, base);
            // The random song: an open folder of that one board, with no back boards to close it by.
            else if (this.mRolls[k]) e.push({kind: "song", row: k, folder: k, pos: 0, size: 1, rolls: true});
            else e.push({kind: this.mKind[k] == "folder" ? "genre" : "song", row: k, folder: -1});
        }
        this.entries = e;
    }

    function pushFolder(e, f, base) {
        var songs = [];
        for (var r = f + 1; r < this.rowCount && this.mDepth[r] > base; r++)
            if (this.mDepth[r] == base + 1 && this.mKind[r] != "back") songs.push(r);
        var rows = [-1];
        for (var i = 0; i < songs.length; i++) {
            if (i > 0 && i % BACK_INTERVAL == 0) rows.push(-1);
            rows.push(songs[i]);
        }
        rows.push(-1);
        for (var k = 0; k < rows.length; k++)
            e.push({kind: rows[k] < 0 ? "back" : "song", row: rows[k] < 0 ? f : rows[k], folder: f, pos: k, size: rows.length});
    }

    // The board showing a row (a song, a closed folder), else a board of the open folder it is.
    function entryOf(row) {
        for (var i = 0; i < this.entries.length; i++)
            if (this.entries[i].kind != "back" && this.entries[i].row == row) return i;
        for (var j = 0; j < this.entries.length; j++)
            if (this.entries[j].folder == row && this.entries[j].pos == this.reopenPos(row, this.entries[j].size)) return j;
        return 0;
    }

    function entry(k) { return this.entries[wrap(this.cur + k, this.entries.length)]; }
    function centre() { return this.entry(0); }

    function styleOf(e) {
        var row = e.kind == "back" ? e.folder : e.row;
        var style = e.kind == "top" ? undefined : this.mStyle[row];
        return style == undefined ? EVENT_STYLE : style;
    }

    // Open-folder frame, tab and backdrop follow the parent folder even when mixed-library songs
    // (such as Search results) colour their own boards by source.
    function folderStyleOf(e) {
        var row = e.folder != undefined && e.folder >= 0 ? e.folder : e.row;
        var style = e.kind == "top" ? undefined : this.mStyle[row];
        return style == undefined ? EVENT_STYLE : style;
    }

    function posKey(folder) { return this.lib + "/" + folder; }
    function reopenPos(folder, size) {
        var p = this.lastPos[this.posKey(folder)];
        return p == undefined || p >= size ? 0 : p; // the game opens a folder on its first back board
    }

    // ---- Drawing the boards. ----

    function dressSlots() {
        // The slots now represent different rows. Never tween their new art back from the old positions.
        Wd.request("tween.cut");
        var c = this.centre();
        this.badgeTicks = 0;
        this.newRanks = [];
        // Opening a folder places its boards one tick earlier in the fade.
        this.rankWait = this.ls == "open" ? 6 : 5;
        for (var i = 0; i < SLOTS.length; i++) {
            var b = this.slot(i);
            b._x = this.home[i];
            b._y = 0;
            b._alpha = 100;
            b._visible = true;
            var e = this.entry(i - CENTER);
            if (e.kind == "song") {
                e.crowns = this.mCrowns[e.row];
                e.badges = this.mBadges[e.row];
            }
            b.dress(e, i, this.styleOf(e), this.folderStyleOf(e), e.folder >= 0 && e.folder == c.folder);
            if (e.kind == "song") this.dressRank(b.accessory_.rank_, e);
        }
    }

    function dressRank(clip, e) {
        var rank = e.badges == undefined ? undefined : e.badges.rank;
        clip._visible = rank != undefined && rank >= 1 && rank <= 10;
        if (clip._visible && e.rankFrame > 1) clip.gotoAndPlay(e.rankFrame);
        else {
            clip.gotoAndStop("init");
            if (clip._visible) this.newRanks.push(clip);
        }
        if (clip._visible) clip.body_.gotoAndStop("_" + rank);
        e.rankFrame = undefined;
    }

    function dressAll(passing) {
        var keep = this.widened;
        this.widened = false;
        this.dressSlots();
        // A chained move needs the shifted spines and folder edges, but never rests on this row.
        if (!passing) this.showCentre(!keep);
        this.frameFolder();
        if (passing) return;
        this.headers();
        this.background();
    }

    // The open folder's frame around the centre, as far as its boards reach (5 at most each side).
    function frameFolder() {
        var c = this.centre();
        var f = this.clip().genreFolder_;
        if (c.folder < 0) {
            f._visible = false;
            return;
        }
        var style = this.folderStyleOf(c);
        f._visible = true;
        paintArt(f.center_, style);
        f.left_.rest(Math.min(c.pos, 5), style);
        f.right_.rest(Math.min(c.size - 1 - c.pos, 5), style);
    }

    function headers() { this.headersFor(this.centre()); }

    function headersFor(c) {
        var g = this.clip();
        var style = this.folderStyleOf(c);
        var inFolder = c.folder >= 0;
        g.genreName_._visible = !inFolder;
        g.tab_._visible = !inFolder;
        var own = ownColour(style);
        g.genreName_.gotoAndStop(artOf(style));
        ownPicture(g.genreName_, 0, own, "folder_name");
        paintArt(g.tab_, style);
        g.genreDetail_._visible = !inFolder && c.kind == "genre";
        g.genreDetail_.type_.gotoAndStop(artOf(style));
        ownPicture(g.genreDetail_.type_, 0, own, "folder_image");
        ownPicture(g.genreDetail_.type_, 1, own, "folder_text");
        // The by-difficulty folder holds its last pick only, so it shows no count.
        if (c.kind == "genre") this.songCount(g.genreDetail_.musicNumber_, this.isStars(c) ? undefined : this.mCount[c.row]);
        g.genreDetail_.jukuLevel_._alpha = 0;
        var tab = g.genreFolderTab;
        tab._visible = inFolder;
        tab.tab._visible = false;
        tab.name._visible = inFolder && !this.mRolls[c.folder];
        tab.name.gotoAndStop(artOf(style));
        ownPicture(tab.name, 0, own, "folder_name");
        if (inFolder && style == STAR_STYLE) {
            tab.name.gotoAndStop("難易度★");
            tab.name.sub.gotoAndStop(this.root.stars.label());
        }
        var folder = inFolder ? c.folder : c.row;
        if (own) {
            Wd.request("row.art", folder, "folder_name", "banner");
            Wd.request("row.art", folder, "folder_image", "image");
            Wd.request("row.art", folder, "folder_text", "description");
        }
        if (style == EVENT_STYLE && !this.mRolls[c.row]) {
            Wd.request("row.art", folder, "feature_board_yoko_00", "banner");
            Wd.request("row.art", folder, "feature_board_image_00", "image");
        }
    }

    function songCount(counter, count) {
        // The movie has layouts for up to three digits.
        counter._visible = count != undefined && count >= 0 && count <= 999;
        if (!counter._visible) return;
        counter.gotoAndStop(count >= 100 ? "num3" : count >= 10 ? "num2" : "num1");
        counter.digit0.gotoAndStop("_" + (count % 10));
        counter.digit1.gotoAndStop("_" + (Math.floor(count / 10) % 10));
        counter.digit2.gotoAndStop("_" + Math.floor(count / 100));
    }

    // The genre background behind the list, cross-fading to the centre's.
    function background() {
        var style = this.folderStyleOf(this.centre());
        if (style == "ワイワイあそびかた") style = "あそびかた説明";
        if (style == this.bgLabel) return;
        var top = this.root.backGround_;
        var behind = this.root.backGround_behind_;
        if (this.bgLabel == undefined) {
            paintArt(top.genre_, style);
            this.bgLabel = style;
            return;
        }
        paintArt(behind.genre_, style);
        behind._visible = true;
        this.bgLabel = style;
        this.bgFade = BG_FADE;
    }

    function backgroundTick() {
        if (this.bgFade <= 0) return;
        this.bgFade--;
        var top = this.root.backGround_;
        top._alpha = this.bgFade / BG_FADE * 100;
        if (this.bgFade > 0) return;
        paintArt(top.genre_, this.bgLabel);
        top._alpha = 100;
        this.root.backGround_behind_._visible = false;
    }

    // The centre widened: a song's on the list's expand_ board and the detail, a folder's on its own board.
    function showCentre(fade) {
        this.dressDetail(this.centre(), fade);
    }

    // The song detail (and the list's expand_ board) for a centre: fade, it fades in from nothing; else it is left
    // as a move's widening left it. moving: mid-move, where the widening plays on and the centre slot still holds the
    // board leaving.
    function dressDetail(c, fade, moving) {
        var g = this.clip();
        if (!moving) this.slot(CENTER).expand(true);
        var detail = g.musicDetail_;
        if (c.kind == "genre") {
            g.expand_._alpha = 0;
            detail._visible = false;
            return;
        }
        g.expand_._alpha = 100;
        if (fade && !moving) g.expand_.gotoAndStop("end");
        var song = c.kind == "song";
        g.expand_.song_name_center._visible = song;
        g.expand_.song_name_detail._visible = song;
        if (song && !moving) this.prepareCentre(c);
        detail._visible = true;
        // An osu! set's Oni copies (dressSetDetail) belong to no other row.
        for (var i = 0; i < 3; i++) detail["set_oni" + i]._visible = false;
        detail.easy._visible = detail.normal._visible = detail.hard._visible = true; // a set or a dan course hid them
        detail.mania.detail_label3._visible = false;
        this.detailWait = undefined;
        if (fade) {
            detail._alpha = 0;
            this.detailFade = DETAIL_FADE;
        }
        if (!song) {
            detail.gotoAndStop("もどるの挿絵");
            return;
        }
        if (this.mRolls[c.row]) {
            detail.gotoAndStop(this.root.showOni() ? "おに開放時" : "init");
            detail.mania._visible = this.root.showOni();
            showBadge(detail.icon, undefined, 0);
            return this.rollStars(c);
        }
        // chart.* follows the host's cursor, told with select.row: a tick late when the list just moved.
        this.detailWait = Wd.get("selected.row") == c.row ? undefined : c.row;
        var set = this.detailWait == undefined ? readCharts() : {paged: false};
        if (set.paged) return this.dressSetDetail(detail, set, c);
        var levels = String(this.mLevels[c.row]).split(",");
        // Only an ura chart (a TJA with just Edit): its column shows the ura, open.
        var uraOnly = !(Number(levels[3]) > 0) && Number(levels[4]) > 0;
        var oni = this.root.showOni() || uraOnly;
        detail.gotoAndStop(oni ? "おに開放時" : "init");
        var rows = [detail.easy, detail.normal, detail.hard];
        // A board without a chart on any course (a Dan Dojo series, a dan course: their songs carry them): no course columns.
        var dan = true;
        for (var k = 0; k < levels.length; k++) if (Number(levels[k]) > 0) dan = false;
        for (var i = 0; i < 3; i++) {
            rows[i]._visible = !dan;
            if (!dan) rows[i].show(Number(levels[i]), c, i);
        }
        detail.mania._visible = oni && !dan;
        if (oni && !dan) detail.mania.show(Number(levels[uraOnly ? 4 : 3]), c, uraOnly ? 4 : 3);
        showBadge(detail.icon, c.badges == undefined ? undefined : c.badges.detail, 0);
    }

    // The random song's board: other titles and stars on every frame, until the course select takes over.
    function roll() {
        if (this.scanning || this.entries.length == 0) return;
        for (var i = 0; i < SLOTS.length; i++) {
            var e = this.entry(i - CENTER);
            if (e.kind == "song" && this.mRolls[e.row]) Wd.request("row.art", e.row, "song_name" + i, "rollingSpine");
        }
        var c = this.centre();
        if (c.kind != "song" || !this.mRolls[c.row] || this.ls == "move" || this.ls == "scroll") return;
        this.prepareCentre(c);
        this.rollStars(c);
    }

    function rollStars(c) {
        var detail = this.clip().musicDetail_;
        var rows = [detail.easy, detail.normal, detail.hard, detail.mania];
        for (var i = 0; i < (this.root.showOni() ? 4 : 3); i++) rows[i].show(1 + Math.floor(Math.random() * 10), c, i);
    }

    // An osu! set's song box: its first four charts on Oni columns (copies of the oni one), named and starred.
    function dressSetDetail(detail, set, c) {
        detail.gotoAndStop("おに開放時");
        var rows = [detail.easy, detail.normal, detail.hard, detail.mania];
        for (var i = 0; i < 4; i++) {
            var column = detail.mania;
            if (i < 3) {
                rows[i]._visible = false;
                column = detail["set_oni" + i];
                if (column == undefined) column = detail.mania.duplicateMovieClip("set_oni" + i, 200 + i);
                column._x = rows[i]._x;
                column._y = detail.mania._y;
            }
            column._visible = i < set.stars.length;
            if (!column._visible) continue;
            column.show(set.stars[i], {crowns: chartWins(i, 3)}, 3);
            // The name over the column's baked おに (scaled from the board label, measured on frames).
            var name = "detail_label" + i;
            var label = column[name];
            if (label == undefined) {
                label = column.createEmptyMovieClip(name, 100);
                label._x = 16;
                label._y = 43;
                label._xscale = label._yscale = 76;
            }
            label._visible = true;
            Wd.request("chart.art", i, name, "detail");
        }
        showBadge(detail.icon, c.badges == undefined ? undefined : c.badges.detail, 0);
    }

    function rotateBadges() {
        this.badgeTicks++;
        if (this.badgeTicks % 60 != 0) return;
        var index = this.badgeTicks / 60;
        for (var i = 0; i < SLOTS.length; i++) {
            var badges = this.entry(i - CENTER).badges;
            if (badges == undefined) continue;
            if (i == CENTER) {
                if (badges.detail.length > 1) showBadge(this.clip().musicDetail_.icon, badges.detail, index);
            } else if (badges.spine.length > 1) showBadge(this.slot(i).accessory_.icon_, badges.spine, index);
        }
    }

    function hideCentre() {
        var g = this.clip();
        g.expand_._alpha = 0;
        g.musicDetail_._visible = false;
        this.detailFade = 0;
    }

    function detailTick() {
        if (this.detailFade <= 0) return;
        this.detailFade--;
        this.clip().musicDetail_._alpha = (DETAIL_FADE - this.detailFade) / DETAIL_FADE * 100;
    }

    function cursorShown(on) {
        var c = this.root.cursor_;
        if (on && !c._visible) c.gotoAndPlay(1);
        if (!on) c.stop();
        c._visible = on;
    }

    // ---- Each frame. ----

    function tick(left, right, don) {
        if (this.detailWait != undefined && Wd.get("selected.row") == this.detailWait) {
            var waited = this.detailWait;
            this.detailWait = undefined;
            var set = readCharts();
            if (set.paged && this.centre().row == waited) this.dressSetDetail(this.clip().musicDetail_, set, this.centre());
        }
        // Resume after the slot reset's queued stop actions have run.
        if (this.resumeFrame != undefined) {
            this.slot(CENTER).base_.expand_.gotoAndPlay(this.resumeFrame);
            this.resumeFrame = undefined;
        }
        // Newly placed badges run their own stop action first. Start the shine
        // after the initial hold, without restarting badges carried across a move.
        if (this.rankWait > 0 && --this.rankWait == 0) {
            for (var k = 0; k < this.newRanks.length; k++) this.newRanks[k].gotoAndPlay("start");
        }
        this.backgroundTick();
        this.detailTick();
        if (this.scanning && this.scanTick()) {
            this.scanning = false;
            this.scanned();
        }
        var held = Wd.get("select.held");
        if (held == undefined || this.scanning) held = 0;
        this.heldTicks = held != 0 && held == this.heldDir ? this.heldTicks + 1 : 1;
        this.heldDir = held;
        // SDL repeats menu keys after 400 ms. Once a hold owns the scroll,
        // only a new direction or a don should interrupt it.
        if (this.heldTicks >= 18 && held < 0) left = false;
        if (this.heldTicks >= 18 && held > 0) right = false;
        if (!left && !right && !don && this.heldTicks >= 18 && this.ls == "idle") this.startScroll();
        if (this.ls == "scroll") {
            if (!left && !right && !don && Wd.get("timer.left") != 0 && Wd.get("select.pointer"))
                return this.scrollTick(this.heldTicks >= 18 ? held : 0);
            this.settle(false);
        }
        if (this.ls == "landing") {
            if (left || right || don) this.settle(false);
            else {
                if (this.holdTicks > 0 && --this.holdTicks == 0) this.clip().gotoAndPlay(this.expandLabel);
                return;
            }
        }
        if (this.ls == "move" || this.ls == "idle") {
            var seconds = Wd.get("timer.left");
            // An online guest goes to the host's song as if the time had run out, then picks a course.
            if ((seconds != undefined && seconds == 0) || Wd.get("select.forced") == true) {
                var ready = this.timedOut;
                this.timedOut = true;
                this.hits = [];
                if (this.ls == "move") return this.moveTick(false, false);
                if (this.autoWait > 0) this.autoWait--;
                else if (ready) this.pickOnTimeout();
                return;
            }
            this.timedOut = false;
            return this.browseInput(left, right, don);
        }
        if (this.ls == "open" || this.ls == "close") return this.followFolder();
        if (this.ls == "fadein" || this.ls == "fadeout") return this.fadeTick();
        if (this.ls == "decide" || this.ls == "cancel") return this.spreadTick();
        if (this.ls == "swap") return this.swapTick();
    }

    function isStars(c) { return c.kind == "genre" && this.styleOf(c) == STAR_STYLE; }

    // A folder with nothing in it and nothing else to do.
    function isEmpty(c) {
        return c.kind == "genre" && !this.mReplace[c.row] && !this.mExit[c.row] && !(this.mCount[c.row] > 0) && !this.isStars(c);
    }

    // Folders the game only has with a card (おすすめ: never). Guests see ours, but the time running out
    // must not take them somewhere the game could not.
    function needsCard(c) {
        if (Wd.get("select.forced") == true) return false;
        for (var p = 0; p < 2; p++) if (this.root.joined(p) && Wd.get("player.guest", p + 1) != true) return false;
        var style = this.styleOf(c);
        return style == STAR_STYLE || style == "おすすめ" || style == "お気に入り" || style == "最近あそんだ曲";
    }

    // Use normal board transitions, advancing right past Back, empty folders and those a guest lacks.
    function pickOnTimeout() {
        var c = this.centre();
        var pick = c.kind == "song" || (c.kind == "genre" && !this.needsCard(c)
            && (this.mExit[c.row] || this.mCount[c.row] > 0 || this.isStars(c)));
        Wd.request("sound.play", pick ? "ui.don" : "ui.ka", this.root.joined(0) ? 1 : 2);
        if (pick) this.decide();
        else this.startMove(1);
    }

    // One unit of phase is one authored slide. The two spines crossing the
    // middle travel farther than their neighbours, with the same ease-out.
    var heldScroll; // the direction a held key last scrolled in, until its release is handled
    var holdTicks; var expandLabel; var offset; var travel; var velocity; var dragging; var heldDir; var heldTicks; var openAfter;

    function startScroll() {
        if (this.ls == "scroll") return true;
        if ((this.ls != "idle" && this.ls != "landing") || this.scanning) return false;
        this.hits = [];
        this.ls = "scroll";
        // The song scrolled away from goes quiet, as on a hit; the one the list settles on plays.
        if (this.centre().kind != "genre") Wd.request("song.stop");
        this.offset = this.travel = this.velocity = this.heldScroll = 0;
        this.openAfter = false;
        this.widened = false;
        this.resumeFrame = undefined;
        this.clip().stop();
        this.hideCentre();
        this.cursorShown(false);
        var g = this.clip();
        g.genreDetail_._visible = g.genreName_._visible = g.tab_._visible = false;
        this.slot(CENTER).expand(false);
        return true;
    }

    function scrollBy(amount) {
        // Queue large pointer deltas. Even a flick shows every centre crossing.
        this.travel += amount;
    }

    function slidePhase(phase) {
        var t = Math.abs(phase);
        var progress = t * (2 - t);
        var step = phase < 0 ? -1 : 1;
        for (var i = 1; i < SLOTS.length - 1; i++) {
            var from = this.home[i];
            this.slot(i)._x = from + (this.home[i - step] - from) * progress;
        }
        // The outermost slots have no further neighbour.
        this.slot(0)._x = this.home[0] - step * 100 * progress;
        var last = SLOTS.length - 1;
        this.slot(last)._x = this.home[last] - step * 100 * progress;
    }

    function advanceScroll(amount) {
        if (this.offset == 0) {
            this.dir = amount < 0 ? -1 : 1;
            this.slot(CENTER + this.dir).icon(false);
            this.slot(CENTER).icon(true);
            this.syncStart();
        }
        this.offset += amount;
        if (this.offset == 0) {
            // Reversed back to the original row. Restore its folder edges and badges.
            this.dir = 0;
            this.shiftBoards(true);
        } else if (Math.abs(this.offset) >= 0.99999) {
            Wd.request("sound.play", "ui.ka", this.root.joined(0) ? 1 : 2);
            this.shiftBoards(true);
            this.offset = 0;
        } else {
            this.slidePhase(this.offset);
            this.syncTick();
        }
    }

    function settle(activate) {
        this.dragging = false;
        if (!activate) {
            this.heldTicks = 0;
            // Short of half way it goes back, unless it was already on its way to the next board.
            if (Math.abs(this.offset) < 0.293 && !(this.offset * this.travel > 0)) this.dir = 0;
            this.clip().stop();
            this.shiftBoards(false);
            this.ls = "idle";
            this.cursorShown(true);
            return;
        }
        // The row is already assigned. Resume at the movie's centre hold,
        // letting its callbacks time the art, widening and detail fade.
        var e = this.centre();
        this.preview(e);
        this.ls = "landing";
        this.expandLabel = this.dir < 0 ? "appear_mbs_left" : "appear_mbs_right";
        this.dir = 0;
        this.holdTicks = 6; // The arrival tick already held the centred spine once.
        this.cursorShown(true);
        // The stopped list still has the previous title's final transform.
        // Reveal a category only at appear_mbs, when its entrance starts.
        if (e.kind == "genre") this.clip().genreFolderTab._visible = false;
        else this.headers();
        this.frameFolder();
        this.prepareCentre(e);
    }

    // The fling's momentum would run out before the point where the next board takes over: the list would only slide
    // back, so it stops at the board it is on.
    function fallsShort() {
        var way = this.velocity < 0 ? -1 : 1;
        if (this.offset * way < 0) return false; // still coming up to a board
        var reach = (this.offset + this.travel) * way;
        for (var v = Math.abs(this.velocity); v > 0.025; v *= 0.84) reach += v;
        return reach < 0.293;
    }

    function scrollTick(direction) {
        if (direction != 0 && !this.dragging) {
            this.travel = this.velocity = 0;
            this.openAfter = false;
            var speed = Math.min(1 / 3, 0.125 + (this.heldTicks - 18) * 0.004);
            this.travel = direction * speed;
            this.heldScroll = direction;
        } else if (this.heldScroll) {
            // The key was let go: on to the next board that way, never back to the one just left (nor past a centred one).
            if (!this.dragging) {
                var goal = this.offset * this.heldScroll > 0 ? this.heldScroll : 0;
                this.travel = goal - this.offset;
            }
            this.heldScroll = 0;
        } else if (this.dragging) this.velocity *= 0.75;
        else if (this.velocity != 0) {
            if (this.fallsShort()) this.travel = this.velocity = 0;
            else if (Math.abs(this.velocity) > 0.025) {
                this.travel += this.velocity;
                this.velocity *= 0.84;
            }
        }

        var distance = Math.abs(this.travel);
        if (distance > 0.00001) {
            var sign = this.travel < 0 ? -1 : 1;
            var remaining = this.offset * sign < 0 ? Math.abs(this.offset) : 1 - Math.abs(this.offset);
            // A single wheel notch takes eight ticks. Longer queues shorten
            // the interval, but never skip the point where a spine centres.
            var limit = this.dragging || direction != 0 ? 1 / 3 : Math.min(1 / 3, Math.max(0.125, distance / 8));
            var step = sign * Math.min(distance, Math.min(remaining, limit));
            this.travel -= step;
            if (Math.abs(this.travel) < 0.00001) this.travel = 0;
            return this.advanceScroll(step);
        }
        if (this.dragging) return;
        var phase = Math.abs(this.offset);
        if (phase > 0) {
            // Half the visible distance on the quadratic is at 1 - sqrt(0.5).
            if (phase >= 0.293) return this.advanceScroll(this.dir * Math.min(0.125, 1 - phase));
            if (phase > 0.005) return this.advanceScroll(-this.offset * 0.5);
            this.advanceScroll(-this.offset);
        }
        this.settle(true);
    }

    function tapDecide() {
        var c = this.centre();
        if (this.isEmpty(c)) return Wd.request("sound.play", "ui.error");
        if (c.kind == "song" || c.kind == "genre") this.drum("ui.don");
        this.decide();
    }

    // The sound of the drum that hit last (a tap: the player's).
    function drum(name) {
        Wd.request("sound.play", name, (this.root.joined(this.hitter) ? this.hitter : 1 - this.hitter) + 1);
    }

    function tap(x) {
        if (this.ls != "idle" || this.scanning) return;
        if (Math.abs(x) < 200) return this.tapDecide();
        var steps = Math.floor((Math.abs(x) - 200) / 100) + 1;
        if (!this.startScroll()) return;
        this.travel = x < 0 ? -steps : steps;
        this.openAfter = true;
    }

    // Only the scrolling list buffers hits. A waiting Don belongs to the
    // incoming spine, so a later Ka must not skip past it.
    function browseInput(left, right, don) {
        this.inputTick++;
        while (this.hits.length && this.hits[0].expires <= this.inputTick) this.hits.shift();
        if (left || right || don) {
            var action = left && right ? "back" : don ? "decide" : left ? "left" : "right";
            this.hits.push({action:action, by:this.hitter, expires:this.inputTick + LIST_INPUT_TICKS});
        }
        var next = this.hits.length ? this.hits[0].action : undefined;
        if (this.ls == "move") {
            if (this.inputTick < this.nextStep || (next != "left" && next != "right")) return this.moveTick(false, false);
            this.hitter = this.hits.shift().by;
            this.drum("ui.ka");
            return this.moveTick(next == "left", next == "right");
        }
        this.rotateBadges();
        if (next == undefined) return;
        var by = this.hits.shift().by;
        if (by != undefined) this.hitter = by;
        if (next == "left" || next == "right") {
            this.drum("ui.ka");
            return this.startMove(next == "left" ? -1 : 1);
        }
        this.hits = [];
        if (next == "return") return this.root.backPressed(); // its locks (the time up) again
        if (next == "back") return this.closeFolder();
        this.tapDecide();
    }

    // A scan finished: what it was for goes on.
    function scanned() {
        var then = this.scanThen;
        var before = this.lib;
        this.build();
        if (this.entries.length == 0) return; // ponytail: no songs at all; the engine's notices say where songs go
        if (then == "start") {
            this.root.refreshIcons();
            var startFolder = Wd.get("select.startFolder");
            var startSong = Wd.get("select.startSong");
            if (startFolder != undefined && startSong != undefined && startSong >= 0) {
                this.lastPos[this.posKey(startFolder)] = 1 + startSong + Math.floor(startSong / BACK_INTERVAL);
            }
            this.cur = this.entryOf(Wd.get("selected.row"));
            this.dressAll();
            this.ls = "idle";
            this.cursorShown(true);
        } else if (then == "open") {
            if (this.lib != before) return this.swapStart(this.lib + 1);
            // Another open folder closed: the rows under it moved up, the engine's cursor with its folder.
            this.pending = Wd.get("selected.row");
            if (this.fresh) this.lastPos[this.posKey(this.pending)] = undefined;
            this.fresh = false;
            this.cur = this.entryOf(this.pending);
            if (this.t) this.openFrames();
            else this.ls = "decided"; // waits for the genre decide animation's end (genre_decide_end)
        } else if (then == "close") {
            if (this.lib != before) return this.swapStart(this.pending);
            this.cur = this.entryOf(this.pending);
            if (this.ls == "closing") return this.closed(); // the frame closed first
            // The outside spines ride in from the current edges, ending at their home positions.
            this.dressSlots();
            this.slot(CENTER).expand(true);
            this.side0 = [sideEdge(0), sideEdge(0)];
        } else if (then == "replace") {
            this.lastPos = {};
            this.pending = Wd.get("selected.row");
            if (this.t == SWAP_TIME + CENTER * SWAP_STAGGER) this.swapBoards();
        } else if (then == "rebuilt") {
            this.cur = this.entryOf(Wd.get("selected.row"));
            this.dressAll();
            this.ls = "idle";
        } else if (then == "openRow") {
            this.cur = this.entryOf(Wd.get("selected.row"));
            this.dressAll();
            this.ls = "idle";
            this.cursorShown(true);
            var target = this.centre();
            if (target.kind == "genre" && this.mCount[target.row] > 0) {
                this.lastPos[this.posKey(target.row)] = 1;
                this.decide();
            }
        }
    }

    // ---- Moving: the list clip's カーソル右/左 labels slide the dummies; the boards follow them. ----

    // The preview and ranking lookup of the board arrived at; on a close board Song Select's own music comes back.
    // (A folder's select.row waits for its board to widen.)
    function preview(e) {
        if (e.kind == "song") Wd.request("select.row", e.row);
        else if (e.kind != "genre") Wd.request("song.stop", true);
    }

    // Page Up/Down: the boards between are skipped and the last step slides. Inside a folder it stops at the folder's
    // first or last song; from there, or among the folders, a short skip that may leave.
    function page(d) {
        if (this.scanning || this.timedOut || Wd.get("timer.left") == 0) return;
        if (this.ls == "scroll" || this.ls == "landing") this.settle(false);
        if (this.ls == "move") this.shiftBoards(true);
        else if (this.ls != "idle") return;
        this.hits = [];
        var c = this.centre();
        var steps = c.folder < 0 ? 0 : Math.min(PAGE_STEPS, d < 0 ? c.pos - 1 : c.size - 2 - c.pos);
        if (steps <= 0) steps = Math.min(PAGE_FOLDER_STEPS, this.entries.length - 1);
        if (steps > 1) {
            this.dir = d * (steps - 1);
            this.shiftBoards(true);
            if (this.centre().folder != c.folder) this.headers();
        }
        this.drum("ui.ka");
        this.startMove(d);
    }

    function startMove(d) {
        // Start preview and ranking lookup on the hit, before the widening animation.
        this.preview(this.entry(d));
        this.dir = d;
        this.ls = "move";
        this.nextStep = this.inputTick + LIST_STEP_TICKS;
        this.cursorShown(false);
        this.clip().gotoAndPlay(d > 0 ? "カーソル右" : "カーソル左");
    }

    function moveTick(left, right) {
        this.follow();
        this.syncTick();
        // A rapid Ka can advance before the cursor reappears on the skip label.
        if (this.inputTick < this.nextStep) return;
        if (left && right) return;
        if (left || right) {
            this.shiftBoards(true);
            this.startMove(left ? -1 : 1);
        }
    }

    function follow() {
        var g = this.clip();
        var dL = g.dmyL1_._x - this.dmy0[0];
        var dC = g.dmyC_._x - this.dmy0[1];
        var dR = g.dmyR1_._x - this.dmy0[2];
        for (var i = 0; i < SLOTS.length; i++) {
            var d;
            if (this.dir > 0) d = i == CENTER ? dL : i == CENTER + 1 ? dC : dR;
            else d = i == CENTER ? dR : i == CENTER - 1 ? dC : dL;
            this.slot(i)._x = this.home[i] + d;
        }
    }

    // The board arriving in the centre widens: a folder's own box opens, a song's (or a back board's) on the list's
    // expand_ board.
    function widen(e, b) {
        var g = this.clip();
        this.widened = true;
        if (e.kind == "genre") {
            b.folderaccessory_.icon_._visible = false;
            b.accessory_._alpha = 0;
            b.fill._alpha = 0;
            b.base_.expand_._visible = true;
            b.base_.expand_.gotoAndPlay("start");
            return;
        }
        b.base_.expand_._visible = false;
        b.backword_._alpha = 0;
        b.base_.backboard_._alpha = 0;
        g.expand_._alpha = 100;
        g.expand_.gotoAndPlay("start");
        var song = e.kind == "song";
        g.expand_.song_name_center._visible = song;
        g.expand_.song_name_detail._visible = song;
    }

    // A move inside an open folder: each side of its frame keeps its edge just past the folder's end board (the
    // back board) as that board slides, closing on the centre box when it becomes the centre; leaving the folder,
    // its frame goes and each board shows its own piece of it.
    // At a boundary the end board bridges the variable gap to its neighbour.
    function syncStart() {
        var c = this.centre();
        var n = this.entry(this.dir);
        var f = this.clip().genreFolder_;
        this.sync = undefined;
        this.crossing = undefined;
        if (c.folder < 0 && n.folder < 0) return;
        if (n.folder != c.folder) {
            var entering = n.folder >= 0;
            this.crossing = {index: entering ? CENTER + this.dir : CENTER,
                inward: entering ? this.dir : -this.dir, entering: entering, step: -1};
            this.clip().genreFolderTab._visible = false;
            if (entering) return;
            f._visible = false;
            for (var i = 0; i < SLOTS.length; i++) {
                var e = this.entry(i - CENTER);
                if (e.folder == c.folder) this.slot(i).pieces(e, false);
            }
            this.bridgeFolder();
            return;
        }
        // The slots showing the folder's first and last boards (off the 13 slots: -1).
        var first = CENTER - c.pos;
        var last = CENTER + c.size - 1 - c.pos;
        this.sync = [first >= 0 ? first : -1, last < SLOTS.length ? last : -1];
    }

    function bridgeFolder() {
        var x = this.crossing;
        var end = this.slot(x.index);
        var gap = (this.slot(x.index + x.inward)._x - end._x) * x.inward - 100;
        // The back board widens by 150 on each side over eight ticks.
        if (x.entering && this.widened && x.step < 8) x.step++;
        var extra = 150 * Math.max(0, x.step) / 8;
        var f = end.base_.folder_;
        f.center_._xscale = (76 + gap + extra) / FOLDER_RATIO;
        f.center_._x = FOLDER_CENTER_X + x.inward * (12 + (gap - extra) / 2);
        if (x.inward > 0) f.left_._x = FOLDER_SIDE_X[0] - extra;
        else f.right_._x = FOLDER_SIDE_X[1] + extra;
        if (x.step >= 3) {
            var tab = this.clip().genreFolderTab;
            tab._visible = true;
            tab.tab._visible = true;
            paintArt(tab.tab, this.folderStyleOf(this.entry(this.dir)));
            if (x.tabY == undefined) {
                x.tabY = tab.tab._y;
                x.tabScale = tab.tab._yscale;
            }
            tab.tab._yscale = x.tabScale * (x.step - 2) / 6;
            tab.tab._y = x.tabY + (8 - x.step) * 10;
            tab.name._alpha = Math.max(0, x.step - 4) * 25;
        }
    }

    function syncTick() {
        if (this.crossing != undefined) return this.bridgeFolder();
        if (this.sync == undefined) return;
        var f = this.clip().genreFolder_;
        var sides = [f.left_, f.right_];
        var mid = this.home[CENTER];
        for (var s = 0; s < 2; s++) {
            var d = this.sync[s] < 0 ? 1000 : (s == 0 ? mid - this.slot(this.sync[s])._x : this.slot(this.sync[s])._x - mid);
            sides[s].setEdge(sideEdge(d));
        }
    }

    // The boards' contents step by one and go back to their places (where the move left the next ones).
    function shiftBoards(passing) {
        // A drag can cross into a folder or reverse out of a partial exit.
        // Restore its title with the frame, even while the pointer stays down.
        var crossed = this.ls == "scroll" && this.crossing != undefined;
        this.sync = undefined;
        if (this.crossing != undefined && this.crossing.tabY != undefined) {
            var tab = this.clip().genreFolderTab;
            tab.tab._y = this.crossing.tabY;
            tab.tab._yscale = this.crossing.tabScale;
            tab.tab._visible = false;
            tab.name._alpha = 100;
        }
        this.crossing = undefined;
        // The shine belongs to the song, including while its spine is in the centre.
        for (var i = 0; i < SLOTS.length; i++) {
            var old = this.entry(i - CENTER);
            if (old.badges != undefined && old.badges.rank > 0 && i - this.dir >= 0 && i - this.dir < SLOTS.length)
                old.rankFrame = this.slot(i).accessory_.rank_._currentframe;
        }
        this.cur = wrap(this.cur + this.dir, this.entries.length);
        this.dressAll(passing);
        if (passing && crossed && this.centre().folder >= 0) this.headers();
    }

    function finishMove() {
        // The list stops while the incoming folder is still widening. Continue
        // its playhead on the newly assigned centre slot.
        if (this.widened && this.entry(this.dir).kind == "genre")
            this.resumeFrame = this.slot(CENTER + this.dir).base_.expand_._currentframe;
        this.shiftBoards(false);
        this.ls = "idle";
        this.cursorShown(true);
    }

    function prepareCentre(coming) {
        if (coming.kind != "song") return;
        var rolls = this.mRolls[coming.row];
        Wd.request("row.art", coming.row, "song_name_center", rolls ? "rollingSpine" : "spine");
        Wd.request("row.art", coming.row, "song_name_detail", rolls ? "rollingBanner" : "banner");
    }

    function listStartup(label) {
        var g = this.clip();
        if (label == "カーソル右" || label == "カーソル左" || label == "曲決定" || label == "曲キャンセル") {
            // Cancel starts with the dummies apart. Measure from their resting
            // positions saved on the outward move.
            if (label == "曲キャンセル") return;
            this.dmy0 = [g.dmyL1_._x, g.dmyC_._x, g.dmyR1_._x];
            if (label == "曲決定") return;
            // The centre narrows back into a board; the one coming in will widen.
            this.hideCentre();
            this.slot(CENTER).expand(false);
            this.slot(CENTER + this.dir).icon(false);
            this.slot(CENTER).icon(true);
            this.syncStart();
        } else if (label == "skip_right" || label == "skip_left") {
            this.nextStep = this.inputTick;
            this.cursorShown(true);
            this.headersFor(this.entry(this.dir));
            if (this.crossing != undefined) this.clip().genreFolderTab._visible = false;
        } else if (label == "appear_mbs_right_before" || label == "appear_mbs_left_before") {
            this.prepareCentre(this.entry(this.dir));
        } else if (label == "appear_mbs_right" || label == "appear_mbs_left") {
            var next = this.entry(this.dir);
            if (this.ls == "landing") this.headers();
            if (next.kind == "genre") Wd.request("select.row", next.row);
            this.widen(next, this.slot(CENTER + this.dir));
        } else if (label == "appear_md_right" || label == "appear_md_left") {
            var shown = this.entry(this.dir);
            if (shown.kind != "genre") this.dressDetail(shown, true, true);
        }
    }

    function listFinish(label) {
        if (label == "right_stopped" || label == "left_stopped") {
            if (this.ls == "move") this.finishMove();
            else if (this.ls == "landing") {
                // No slot swap here. The board is already in its final slot
                // and its own widening timeline can finish in place.
                this.ls = "idle";
                this.widened = false;
                if (this.centre().kind != "genre") this.slot(CENTER).expand(true);
                this.background();
                if (this.openAfter && this.centre().kind == "genre")
                    this.hits.push({action:"tap", expires:this.inputTick + LIST_INPUT_TICKS});
            }
        } else if (label == "genre_decide_end") {
            if (this.ls == "genre") this.t = true;
            if (this.ls == "decided") this.openFrames();
        } else if (label == "genre_decide_finish_end") {
            if (this.ls == "exit") Wd.request("row.open", this.pending);
        } else if (label == "cancel_end") {
            this.clip().genreFolder_._visible = false;
            this.slot(CENTER)._visible = true;
            this.ls = "idle";
            this.cursorShown(true);
        } else if (label == "music_decide_end") {
            this.clip()._visible = false;
            if (this.mRolls[this.centre().row]) {
                // What it stopped on.
                Wd.request("row.art", this.centre().row, "song_name_detail", "banner");
                Wd.request("song.preview");
            }
            this.root.openCourse(this.mLevels[this.centre().row]);
        } else if (label == "music_cancel_end") {
            for (var i = 0; i < SLOTS.length; i++) this.slot(i)._x = this.home[i];
            this.ls = "idle";
            this.cursorShown(true);
        }
    }

    // ---- Deciding: a song goes to the course select, a folder opens, a back board closes its folder. ----

    function decide() {
        var c = this.centre();
        if (this.mReplace[c.row] && c.kind != "back") {
            if (Wd.request("row.open", c.row)) {
                this.cursorShown(false);
                this.swapStart(-1);
            }
            return;
        }
        if (this.mExit[c.row] && c.kind != "back") {
            this.cursorShown(false);
            this.pending = c.row;
            this.ls = "exit";
            if (c.folder >= 0) Wd.request("row.open", c.row);
            else this.clip().gotoAndPlay("ジャンル決定（終了）");
            return;
        }
        // Online, the chooser's song is asked about first: yes brings the other player to its course select with this one.
        if (c.kind == "song" && !this.proposed && Wd.get("select.asks") == true) {
            Wd.request("select.row", c.row);
            if (Wd.request("select.propose")) {
                this.ls = "asking";
                return;
            }
        }
        if (c.kind == "song") {
            this.ls = "decide";
            this.t = 0;
            this.detailFade = 0;
            this.cursorShown(false);
            Wd.request("select.row", c.row);
            this.clip().gotoAndPlay("曲決定");
            return;
        }
        if (c.kind == "back") return this.closeFolder();
        if (c.kind == "top") return this.leaveLibrary();
        if (this.isStars(c)) {
            this.ls = "stars";
            return this.root.openStars();
        }
        if (this.isEmpty(c)) return;
        this.openFolder(c);
    }

    // The answer to "Select this song?": yes decides it as usual, no leaves the cursor on it.
    function answered(yes) {
        if (this.ls != "asking") return;
        this.ls = "idle";
        this.hits = [];
        if (!yes) return;
        this.proposed = true;
        this.decide();
        this.proposed = false;
    }

    // The by-difficulty scene closed and the title is back: the folder opens on the pick's songs.
    function starsBack() {
        this.ls = "idle";
        this.hits = [];
        var stars = this.root.stars;
        var c = this.centre();
        if (stars.type == STAR_BACK || !Wd.request("stars.choose", stars.pick(), undefined, stars.who + 1)) return;
        this.fresh = stars.filled != stars.pick(); // other songs: not where the last ones were left
        stars.filled = stars.pick();
        // The decide's own sound: no drum was hit for it.
        Wd.request("sound.play", "ui.don", this.root.joined(0) ? 1 : 2);
        this.openFolder(c);
    }

    function openFolder(c) {
        this.cursorShown(false);
        this.pending = c.row;
        this.t = false;
        this.ls = "genre";
        this.folderCentre(c);
        Wd.request("select.row", c.row);
        Wd.request("row.open", c.row);
        this.scan("open");
        this.clip().gotoAndPlay("ジャンル決定（通常）");
    }

    // The folded frame carries the coloured tab through both title tweens.
    function folderCentre(c) {
        var f = this.clip().genreFolder_;
        var style = this.folderStyleOf(c);
        this.slot(CENTER)._visible = false;
        paintArt(f.center_, style);
        f.left_.rest(0, style);
        f.right_.rest(0, style);
        f._visible = true;
    }

    // The folder opened (rows read, the decide animation over): its frame opens and pushes the boards aside.
    function openFrames() {
        var c = this.centre();
        var f = this.clip().genreFolder_;
        var style = this.folderStyleOf(c);
        this.slot(CENTER)._visible = false;
        this.hideCentre();
        f._visible = true;
        paintArt(f.center_, style);
        this.ls = "open";
        this.sideDone = 0;
        this.side0 = [f.left_.edge(), f.right_.edge()];
        f.left_.open(Math.min(c.pos, 5), style);
        f.right_.open(Math.min(c.size - 1 - c.pos, 5), style);
    }

    // The boards beside an opening (closing) folder follow its frame's edges.
    function followFolder() {
        var f = this.clip().genreFolder_;
        var dl = this.side0[0] - f.left_.edge();
        var dr = f.right_.edge() - this.side0[1];
        for (var i = 0; i < SLOTS.length; i++) {
            if (i == CENTER) continue;
            this.slot(i)._x = this.home[i] + (i < CENTER ? dl : dr);
        }
    }

    function sideFinished(label) {
        this.sideDone++;
        if (this.sideDone < 2) return;
        if (this.ls == "open") this.opened();
        else if (this.ls == "close") {
            if (this.scanning) this.ls = "closing"; // scanned() closes once the rows are read
            else this.closed();
        }
    }

    function opened() {
        this.dressAll();
        var c = this.centre();
        if (c.kind == "song") Wd.request("select.row", c.row);
        for (var i = 0; i < SLOTS.length; i++) {
            if (this.entry(i - CENTER).folder == c.folder) this.slot(i)._alpha = 0;
        }
        this.clip().expand_._alpha = 0;
        // The illustration is already present beneath the fading boards when the frame opens.
        this.detailFade = 0;
        this.clip().musicDetail_._alpha = 100;
        // Let the opened folder settle before the automatic rim hit.
        if (this.timedOut) this.autoWait = 31;
        this.ls = "fadein";
        this.t = 0;
    }

    function fadeTick() {
        this.t++;
        var a = this.t / FADE_TIME * 100;
        if (this.ls == "fadeout") a = 100 - a;
        var c = this.centre();
        for (var i = 0; i < SLOTS.length; i++) {
            if (this.entry(i - CENTER).folder == c.folder) this.slot(i)._alpha = a;
        }
        this.clip().expand_._alpha = c.kind == "genre" ? 0 : a;
        if (this.ls == "fadeout") this.clip().musicDetail_._alpha = a;
        if (this.t < FADE_TIME) return;
        if (this.ls == "fadein") {
            this.ls = "idle";
            this.cursorShown(true);
            return;
        }
        this.closeFrames();
    }

    // Back board, double ka, the back button: the folder the centre is in fades out and closes.
    function closeFolder() {
        var c = this.centre();
        if (c.folder < 0 || this.mRolls[c.folder]) return;
        Wd.request("sound.play", "ui.cancel");
        this.cursorShown(false);
        this.lastPos[this.posKey(c.folder)] = c.pos;
        this.pending = c.folder;
        this.ls = "fadeout";
        this.t = 0;
    }

    function closeFrames() {
        var c = this.centre();
        var f = this.clip().genreFolder_;
        var style = this.folderStyleOf(c);
        this.ls = "close";
        this.sideDone = 0;
        this.side0 = [f.left_.edge(), f.right_.edge()];
        for (var i = 0; i < SLOTS.length; i++) {
            if (this.entry(i - CENTER).folder == c.folder) this.slot(i)._visible = false;
        }
        // Restore the centre border under the title while the provider refreshes the outside rows.
        var b = this.slot(CENTER);
        b.dress({kind:"genre", row:c.folder, folder:-1}, CENTER, style, style, false);
        b.expand(true);
        b._alpha = 100;
        b._visible = true;
        f.left_.close(Math.min(c.pos, 5), style);
        f.right_.close(Math.min(c.size - 1 - c.pos, 5), style);
        Wd.request("row.close", c.folder);
        this.scan("close");
    }

    function closed() {
        this.dressAll();
        this.clip().genreFolder_._visible = true;
        this.ls = "folderclose";
        this.clip().gotoAndPlay("フォルダを閉じる");
    }

    // ---- Libraries: their own list, the boards dropping away and the new ones rising. ----

    function leaveLibrary() {
        Wd.request("sound.play", "ui.cancel");
        this.cursorShown(false);
        this.ls = "wait";
        this.pending = this.lib;
        Wd.request("row.close", this.lib);
        this.scan("close");
    }

    var swapY;

    function swapStart(row) {
        this.ls = "swap";
        this.slot(CENTER)._visible = true;
        this.t = 0;
        this.pending = row;
        // A script transform permanently overrides a clip's timeline. Move the list
        // parent so the title, count and folder keep their authored tweens.
        this.swapY = this.clip()._y;
    }

    function swapBoards() {
        this.cur = this.entryOf(this.pending);
        this.dressAll();
    }

    function swapOffset(away, half) {
        var k;
        if (this.t <= half) k = (this.t - (CENTER - away) * SWAP_STAGGER) / SWAP_TIME;
        else k = 1 - (this.t - half - away * SWAP_STAGGER) / SWAP_TIME;
        k = Math.max(0, Math.min(1, k));
        return k * k * SWAP_DISTANCE;
    }

    // Drop: edges first; then the new boards rise, centre first.
    function swapTick() {
        var half = SWAP_TIME + CENTER * SWAP_STAGGER;
        // A large catalog may still be building when the last board leaves.
        if (this.t == half && this.pending < 0) return;
        this.t++;
        var offset = this.swapOffset(0, half);
        this.clip()._y = this.swapY + offset;
        for (var i = 0; i < SLOTS.length; i++) {
            var away = i < CENTER ? CENTER - i : i - CENTER;
            this.slot(i)._y = this.swapOffset(away, half) - offset;
        }
        if (this.t == half && this.pending >= 0) this.swapBoards();
        if (this.t < half * 2) return;
        this.ls = "idle";
        this.cursorShown(true);
    }

    // ---- The song decided and back. ----

    function spreadTick() {
        var g = this.clip();
        if (this.t < FADE_TIME) {
            this.t++;
            var a = this.t * 100 / FADE_TIME;
            if (this.ls == "decide") a = 100 - a;
            g.musicDetail_._alpha = a;
            g.genreFolderTab._alpha = a;
        }
        var dL = g.dmyL1_._x - this.dmy0[0];
        var dR = g.dmyR1_._x - this.dmy0[2];
        for (var i = 0; i < SLOTS.length; i++) {
            if (i == CENTER) continue;
            this.slot(i)._x = this.home[i] + (i < CENTER ? dL : dR);
        }
    }

    function back() {
        this.hideOtherLayers();
        this.bgLabel = undefined;
        var g = this.clip();
        g._visible = true;
        this.dressAll();
        this.ls = "returnTitle";
        for (var i = 0; i < SLOTS.length; i++) if (i != CENTER) this.slot(i)._visible = false;
        this.t = 0;
        this.detailFade = 0;
        g.musicDetail_._alpha = 0;
        g.genreFolderTab._alpha = 0;
    }

    function returnBoards() {
        if (this.ls == "stars") return this.starsBack();
        if (this.ls != "returnTitle") return;
        this.root.ensureCourseTime();
        this.timedOut = false;
        this.ls = "cancel";
        for (var i = 0; i < SLOTS.length; i++) if (i != CENTER) this.slot(i)._visible = true;
        this.clip().gotoAndPlay("曲キャンセル");
    }

    function backPressed() {
        // Back while the list still steps through queued hits (the drum's back trill): after them.
        if (this.ls == "move" || this.hits.length) {
            this.hits.push({action:"return", by:this.hitter, expires:this.inputTick + 60});
            return;
        }
        if (this.ls != "idle") return;
        if (this.centre().folder >= 0 && !this.mRolls[this.centre().folder]) return this.closeFolder();
        if (this.lib >= 0) return this.leaveLibrary();
        if (Wd.request("select.title")) Wd.request("sound.play", "ui.cancel");
    }

    function rebuilt(replace, openAfter) {
        this.root.stars.hide();
        if (this.root.mode != "list") {
            this.root.mode = "list";
            this.root.gotoAndStop("music");
            this.root.ranks.hide();
            this.root.pageArrows(false);
            this.root.state = ["out", "out"];
            this.root.ensureCourseTime();
            this.timedOut = false;
            // Straight from the course select (a search): the list as at rest, without its way back.
            this.hideOtherLayers();
            var g = this.clip();
            g._visible = true;
            g.gotoAndStop("init");
            for (var i = 0; i < SLOTS.length; i++) this.slot(i)._x = this.home[i];
            g.musicDetail_._alpha = g.genreFolderTab._alpha = 100;
            this.hideCentre();
            this.ls = "wait";
            this.root.showMusicTitle();
            this.root.refreshIcons();
        }
        if (openAfter) {
            this.clip().stop();
            if (this.swapY != undefined) this.clip()._y = this.swapY;
            this.clip().genreFolder_._visible = false;
            this.hideCentre();
            this.crossing = undefined;
            this.sync = undefined;
            this.pending = -1;
            this.ls = "wait";
            this.cursorShown(false);
            this.scan("openRow");
            return;
        }
        if (replace && this.ls != "swap") {
            this.cursorShown(false);
            this.swapStart(-1);
        }
        this.scan(replace ? "replace" : "rebuilt");
    }
}

// The list clip (genreSelect_): its timeline's calls go to the list's logic.
class GreenList extends MovieClip {
    function FeatureNameYokoSet() { featureSlot(this.genreName_, "yoko"); }
    function Startup(label) { if (SS.list != undefined) SS.list.listStartup(label); }
    function FinishTween(label) { if (SS.list != undefined) SS.list.listFinish(label); }
}

// One of the list's 13 boards: a folder's spine (genre), a song's, or a back board, with its open-folder pieces.
class GreenBoard extends MovieClip {
    function FeatureNameTateSet() { featureSlot(this.accessory_, "tate"); }
    function FeatureIconSet() { featureSlot(this.folderaccessory_.icon_, "icon"); }
    var entry; var fill; var state; var style;

    function dress(e, slot, style, folderStyle, inCentreFolder) {
        if (folderStyle == undefined) folderStyle = style;
        this.entry = e;
        this.style = style;
        if (this.fill == undefined) {
            this.fill = this.attachMovie("BoardFillRect", "song_name" + slot, this.getNextHighestDepth());
            this.fill._x = 46;
            this.fill._y = 240;
        }
        var genre = e.kind == "genre";
        var back = e.kind == "back" || e.kind == "top";
        this.state = genre ? "genre" : "music";
        this.gotoAndStop(this.state);
        this.base_.gotoAndStop(artOf(style));
        // A search result's spine has its library's colour, the strip of the folder behind it the folder's.
        tint(this.base_.folder_, back ? style : folderStyle);
        tint(this.base_.expand_, style);
        this.fill._alpha = 0;
        if (genre) {
            var own = ownColour(style);
            this.accessory_.gotoAndStop(artOf(style));
            ownPicture(this.accessory_, 0, own, "folder_spine" + slot);
            tint(this.accessory_.getInstanceAtDepth(BAKED + 1), style);
            if (own) Wd.request("row.art", e.row, "folder_spine" + slot, "spine");
            // Scope the shared feature fills to the board so adjacent event
            // and library folders can use different artwork at the same time.
            this.accessory_._visible = own || hasGenreArt(style) || style == EVENT_STYLE;
            if (style == EVENT_STYLE) {
                Wd.request("row.art", e.row, SLOTS[slot] + "/feature_board_tate_00", "spine");
                Wd.request("row.art", e.row, SLOTS[slot] + "/feature_board_icon_00", "icon");
            } else if (!own && !hasGenreArt(style)) {
                Wd.request("row.art", e.row, "song_name" + slot, "spine");
                this.fill._alpha = 100;
            }
        } else if (!back) {
            this.accessory_._visible = true;
            Wd.request("row.art", e.row, "song_name" + slot, e.rolls ? "rollingSpine" : "spine");
            this.fill._alpha = 100;
            // A recycled incoming slot may still be parked at frame_out_end.
            this.accessory_.gotoAndStop("init");
            var badges = e.badges;
            showBadge(this.accessory_.icon_, badges == undefined ? undefined : badges.spine, 0);
            drawCrowns(this.accessory_.crown_, e.crowns, -1);
        }
        var waiwaiSwitch = genre && style == "通常とワイワイ移動" && _global.SS.msg1st != undefined;
        this.folderaccessory_.icon_._visible = (genre && style == EVENT_STYLE) || waiwaiSwitch;
        if (genre && style == EVENT_STYLE) this.folderaccessory_.icon_.gotoAndStop("feature");
        else if (waiwaiSwitch) this.folderaccessory_.icon_.gotoAndStop("always");
        this.backword_._alpha = back ? 100 : 0;
        this.base_.backboard_._alpha = back ? 100 : 0;
        if (back) this.accessory_._visible = false;
        this.dressPattern(genre && Wd.get("row.pattern", e.row) == true, e.row, slot);
        this.pieces(e, inCentreFolder);
        this.expand(false);
    }

    // A folder's pattern over its front, under a mask that follows the front's halves inside their outline: opening
    // reveals it, never stretches it.
    var pattern; var patternMask;
    function dressPattern(on, row, slot) {
        this.pattern._visible = on;
        this.onEnterFrame = on ? this.revealPattern : undefined;
        if (!on) return;
        var base = this.base_;
        this.pattern = base["folder_pattern" + slot];
        if (this.pattern == undefined) {
            this.patternMask = base.attachMovie("BoardFillRect", "patternMask", base.getNextHighestDepth());
            this.pattern = base.createEmptyMovieClip("folder_pattern" + slot, base.getNextHighestDepth());
            this.pattern.setMask(this.patternMask);
            this.pattern._alpha = PATTERN_ALPHA;
            this.pattern._visible = true;
        }
        Wd.request("row.art", row, "folder_pattern" + slot, "pattern");
        this.revealPattern();
    }

    function revealPattern() {
        var front = this.base_.expand_;
        this.pattern._visible = front._visible;
        this.pattern._x = front._x + 4;
        this.pattern._y = front._y + 245;
        // The halves stand at -26 and 35 up to frame 5, and move 150 apart each by frame 19.
        var open = 150 * Math.max(0, Math.min(14, front._currentframe - 5)) / 14;
        this.patternMask._x = front._x + 4;
        this.patternMask._y = front._y + 244.5;
        this.patternMask._xscale = 100 * (68 + 2 * open) / 56; // the mask's shape is 56 x 400
        this.patternMask._yscale = 100 * 451 / 400;
    }

    // The open-folder pieces under a board of an open folder (left end, middle, right end); none when the centre is
    // in that folder (its frame shows instead) or the board is no folder's.
    function pieces(e, inCentreFolder) {
        var f = this.base_.folder_;
        f.left_._alpha = 100;
        f.right_._alpha = 100;
        f.left_._x = FOLDER_SIDE_X[0];
        f.right_._x = FOLDER_SIDE_X[1];
        f.center_._xscale = FOLDER_CENTER_SCALE;
        f.center_._x = FOLDER_CENTER_X;
        if (e.folder < 0 || inCentreFolder) {
            f._alpha = 0;
            return;
        }
        f._alpha = 100;
        if (e.size == 1) return; // the random song's: both ends
        if (e.pos == 0) {
            f.center_._xscale = FOLDER_SIDE_SCALE;
            f.center_._x = FOLDER_CENTER_X + 12;
            f.right_._alpha = 0;
        } else if (e.pos == e.size - 1) {
            f.left_._alpha = 0;
            f.center_._xscale = FOLDER_SIDE_SCALE;
            f.center_._x = FOLDER_CENTER_X - 12;
        } else {
            f.left_._alpha = 0;
            f.right_._alpha = 0;
            f.center_._xscale = FOLDER_BORDER_SCALE;
        }
    }

    // Widened as the centre (a folder's own wide face; a song's shows on the list's expand_), or a plain board.
    function expand(on) {
        if (this.state == "genre" && (this.style == EVENT_STYLE || (this.style == "通常とワイワイ移動" && _global.SS.msg1st != undefined)))
            this.folderaccessory_.icon_._visible = !on;
        var back = this.entry.kind == "back" || this.entry.kind == "top";
        if (on) {
            this.accessory_._alpha = 0;
            if (this.state == "music") {
                this.fill._alpha = 0;
                this.base_.expand_._visible = false;
            } else {
                this.base_.expand_._visible = true;
                this.base_.expand_.gotoAndStop("end");
                this.fill._alpha = 0;
            }
            if (back) {
                this.backword_._alpha = 0;
                this.base_.backboard_._alpha = 0;
            }
            return;
        }
        this.accessory_._alpha = 100;
        this.base_.expand_._visible = true;
        this.base_.expand_.gotoAndStop("wait");
        if (this.state == "music" && !back) this.fill._alpha = 100;
        if (this.state == "genre" && this.style != EVENT_STYLE && !ownColour(this.style) && !hasGenreArt(this.style)) this.fill._alpha = 100;
        if (back) {
            this.backword_._alpha = 100;
            this.base_.backboard_._alpha = 100;
        }
    }

    // A song board's accessories sliding in (as it leaves the centre) or out (as it becomes the centre).
    function icon(arriving) {
        if (this.state != "music") return;
        this.accessory_._alpha = 100;
        this.accessory_.gotoAndPlay(arriving ? "frame_in" : "frame_out");
    }

    function Startup(label) {}
    function FinishTween(label) {}
}

// One side of the open folder's frame (genreFolder_.left_ / right_): a level per how many boards it reaches past,
// opening and closing on its folder_ clip, which calls FinishTween("end_open" / "end_close") when done.
class GreenSide extends MovieClip {
    var moved; // setEdge placed the edge: its own open/close tween no longer moves it

    // A script-placed clip stays off its timeline, so the side is placed anew (its opening twin holds other clips).
    function renew(level) {
        if (this.moved) this.gotoAndStop(level == 0 ? SIDE_LABELS_OPEN[1] : SIDE_LABELS_OPEN[level]);
        this.moved = false;
    }

    function paint(style) {
        paintArt(this.folder_.edge_, style);
        paintArt(this.folder_.body_, style);
    }

    // How far its edge is from the centre (the left side clip is itself mirrored).
    function edge() { return this.folder_.edge_._x; }

    // Its edge moved there, its body stretched to meet it (the body's art is 8 wide).
    function setEdge(x) {
        var e = this.folder_.edge_;
        this.moved = true;
        e._x = x;
        this.folder_.body_._xscale = 100 * (e._x - this.folder_.body_._x) / 8;
    }

    function rest(level, style) {
        this.renew(level);
        this.gotoAndStop(SIDE_LABELS_CLOSE[level]);
        this.folder_.gotoAndStop("start_close");
        this.paint(style);
    }

    function open(level, style) {
        this.gotoAndStop(SIDE_LABELS_OPEN[level]);
        this.paint(style);
        if (level == 0) return this.FinishTween("end_open"); // nothing to open this side
        this.folder_.gotoAndPlay("start_open");
    }

    function close(level, style) {
        this.renew(level);
        this.gotoAndStop(SIDE_LABELS_CLOSE[level]);
        this.paint(style);
        if (level == 0) return this.FinishTween("end_close"); // nothing to close this side
        this.folder_.gotoAndPlay("start_close");
    }

    function Startup(label) {}
    function FinishTween(label) {
        if ((label == "end_open" || label == "end_close") && SS.list != undefined) SS.list.sideFinished(label);
    }
}

// A course row of the song detail (musicDetail_.easy / normal / hard / mania): its stars.
class GreenDetailRow extends MovieClip {
    function show(stars, song, course) {
        this._visible = true;
        if (stars >= 1 && stars <= 10) this.gotoAndStop("_" + stars);
        this.mania._visible = course != 4;
        this.extreme._visible = course == 4;
        this.dark._visible = !(stars >= 1);
        drawCrowns(this.crown, song.crowns, course);
        branchMark(this.effect, song.badges, course, stars);
    }
    function SetSeparateBackground() {
        this.effect.back_normal._visible = true;
        this.effect.back_extreme._visible = false;
    }
    function Startup(label) {}
    function FinishTween(label) {}
}

// The course select clip: tells the root when the row has slid open for oni.
class GreenCourseRow extends MovieClip {
    function FinishTween(label) {
        if (label == "option_ok_mania_open_end" && this._parent.rowBusy) this._parent.maniaOpened();
    }
}

// A course board: stars on both faces, the ura flip (top2back / back2top on its light).
class GreenCourseBoard extends MovieClip {
    var course; var face; var busy; var label;

    function dress(c) {
        this.course = c;
        this.face = "top";
        this.busy = false;
        this._alpha = 100;
        this._visible = !SONG.paged || SONG.stars[c] > 0; // a set's last page: no board where it has no chart
        this.gotoAndStop("top");
        this.light._visible = false;
        this.icon._visible = false;
        // The chart's name over the baked course name (osu! sets): a script clip the host draws chart.art into.
        if (this.label == undefined) {
            this.label = this.body_top.createEmptyMovieClip("chart_label" + c, 100);
            this.label._x = 25;
            this.label._y = 70;
        }
        this.dressFace(this.body_top, c);
        this.dressFace(this.body_back, c + 4);
        // Only an ura chart (a TJA with just Edit): the board opens on it.
        if (!SONG.paged && !(SONG.stars[c] > 0) && SONG.stars[c + 4] > 0) this.face = "back";
        this.showFace();
    }

    function showFace() {
        this.body_top._visible = this.face == "top";
        this.body_back._visible = this.face == "back";
    }

    function dressFace(face, page) {
        var stars = SONG.stars[page];
        if (stars > 0) face.gotoAndStop("_" + stars);
        var course = page == 7 ? 4 : page;
        var crowns = SONG.paged ? chartWins(SONG.page * PAGE_SIZE + page, course) : SONG.crowns;
        drawCrowns(face.crown, stars > 0 ? crowns : undefined, course);
        branchMark(face.effect, SONG.badges, course, stars);
        face.mania._visible = page != 7;
        face.extreme._visible = page == 7;
        face.dark._visible = stars == 0 && SONG.stars[page < 4 ? page : page - 4] == 0;
        if (page < 4) {
            this.label._visible = SONG.paged && stars > 0;
            if (this.label._visible) Wd.request("chart.art", SONG.page * PAGE_SIZE + page, "chart_label" + this.course);
        }
    }

    // An osu! set's next page: the top face redressed under the light sweep.
    function turn() {
        this._visible = SONG.stars[this.course] > 0;
        // A hidden board plays no sweep (nothing would end it).
        this.busy = this._visible;
        if (!this.busy) return;
        this.dressFace(this.body_top, this.course);
        this.light._visible = true;
        this.light.gotoAndPlay("top2back");
    }

    // Top to ura when the song has one, ura back to top; false when there is nothing to switch.
    function flip() {
        if (this.busy) return false;
        var toBack = this.face == "top";
        if (!(SONG.stars[this.course + (toBack ? 4 : 0)] > 0)) return false; // nothing on the other face
        this.face = toBack ? "back" : "top";
        this.busy = true;
        this.body_top._visible = !toBack;
        this.body_back._visible = toBack;
        this.light._visible = true;
        this.light.gotoAndPlay(toBack ? "top2back" : "back2top");
        return true;
    }

    // The frame's own script shows the top face first, then calls this: keep the face the board is on.
    function Startup(label) { this.showFace(); }

    function FinishTween(label) {
        if (label != "top2back" && label != "back2top") return;
        this.busy = false;
        this.light._visible = false;
    }
}

// A cursor: hidden once its decided animation has played (as the game does).
class GreenCourseCursor extends MovieClip {
    var type; var keep;

    // An online partner's cursor stays on the course they decided.
    // ponytail: held on the decided animation's first frame (its last is empty: the game hides a decided cursor).
    function FinishTween(label) {
        if (label != "solo_decided" && label != "duet_decided") return;
        if (this.keep) this.gotoAndStop(label);
        else this._visible = false;
    }
}

// A player's course glow (courseBG_1p_ / _2p_): a page per course, its bg_<page> playing カーソルオン (cursor
// arrived), 開放アニメ (oni opened) or 難易度決定 (decided). Each page's frame calls Startup(page).
class GreenCourseEffect extends MovieClip {
    var current; var opening; var decided;

    function select(index) {
        this.decided = false;
        if (index < 0) {
            this._visible = false;
            return;
        }
        this._visible = true;
        var name = PAGES[index];
        if (this.current == name) return this.Startup(name);
        if (this.current != undefined) this["bg_" + this.current].stop();
        this.current = name;
        this.gotoAndStop(name);
    }

    function openMania() {
        this.opening = true;
        this.select(3);
    }

    // Decided right as the page arrives (an online partner's), its Startup plays the decision, not the arrival.
    function decide() {
        this.decided = true;
        this["bg_" + this.current].gotoAndPlay("難易度決定");
    }

    function Startup(label) {
        if (label != this.current) return;
        if (label == "mania" && this.opening) {
            this.opening = false;
            this.bg_mania.gotoAndPlay("開放アニメ");
            return;
        }
        this["bg_" + label].gotoAndPlay(this.decided ? "難易度決定" : "カーソルオン");
    }

    function FinishTween(label) {}
}

// The play options panel (option_1p_ / _2p_): slides in, each row decided in turn (ka changes its value, don goes to
// the next row), the last don saves and slides it out.
class GreenSessionPanel extends MovieClip {
    var values; var row; var busy; var closed; var player; var saved; var speeds;

    function setup(p) {
        this.player = p;
        var d = p + 1;
        this.saved = [Wd.get("player.shinuchi", d) ? 1 : 0, Wd.get("player.speedIndex", d),
            Wd.get("player.doron", d) ? 1 : 0, Wd.get("player.abekobe", d) ? 1 : 0, Wd.get("player.random", d)];
        if (this.saved[1] == undefined) this.saved[1] = 0;
        if (this.saved[4] == undefined) this.saved[4] = 0;
        this.speeds = [];
        while (Wd.has("options.speeds", this.speeds.length)) this.speeds.push(Wd.get("options.speeds", this.speeds.length));
        if (this.speeds.length == 0) this.speeds.push(1);
        this.values = copy(this.saved);
        this.row = -1;
        this.busy = false;
        this.closed = false;
        this._visible = false;
        this.frame_.gotoAndStop(SESSION_FRAMES[SESSION_FRAMES.length - SESSION_NAMES.length]);
        this.frame_.player_.gotoAndStop(p == 0 ? "1P" : "2P");
        for (var i = 0; i < SESSION_NAMES.length; i++) {
            this.frame_["item" + i + "_"].gotoAndStop(1); // the value selectors rest on their first frame (out_ shown)
            this.frame_["selected" + i + "_"]._visible = false;
            this.frame_["cursor" + i + "_"]._visible = false;
            this.frame_["cursor" + i + "_"].stop();
        }
        this.labels();
    }

    // The movie has four speed icons. The selector text shows the exact multiplier.
    function speedIcon(index) {
        var speed = this.speeds[index];
        return speed <= 1 ? 0 : speed <= 2 ? 1 : speed <= 3 ? 2 : 3;
    }

    function label(i, value) { return SESSION_ITEMS[i][i == 1 ? this.speedIcon(value) : value]; }

    function labels() {
        for (var i = 0; i < SESSION_NAMES.length; i++) {
            this.frame_["option" + i + "_"].gotoAndStop(SESSION_NAMES[i]);
            this.frame_["item" + i + "_"].out_.gotoAndStop(this.label(i, this.values[i]));
            this.frame_["icon" + i + "_"].gotoAndStop(this.label(i, this.values[i]));
        }
    }

    function open() {
        this.values = copy(this.saved);
        this.row = -1;
        this.closed = false;
        this.cancelPending = false;
        this._visible = true;
        slidePanel(this, true);
    }

    function next() { this.focusRow(this.row + 1); }

    function focusRow(index) {
        if (this.row >= 0) {
            this.frame_["selected" + this.row + "_"]._visible = false;
            this.frame_["cursor" + this.row + "_"]._visible = false;
            this.frame_["cursor" + this.row + "_"].stop();
        }
        if (index >= SESSION_NAMES.length) {
            // Commit only a completed panel. A wrap on the speed selector crosses several engine steps.
            for (var i = 0; i < this.values.length; i++) {
                var delta = this.values[i] - this.saved[i];
                var step = delta < 0 ? -1 : 1;
                for (var n = 0; n < Math.abs(delta); n++) Wd.request("options.step", OPTION_KEYS[i], step, this.player + 1);
                this.saved[i] = this.values[i];
            }
            slidePanel(this, false);
            return;
        }
        this.row = index;
        this.frame_["selected" + this.row + "_"]._visible = true;
        this.frame_["cursor" + this.row + "_"]._visible = true;
        this.frame_["cursor" + this.row + "_"].play();
        this.labels();
    }

    function move(step) {
        var count = this.row == 1 ? this.speeds.length : SESSION_ITEMS[this.row].length;
        var item = this.frame_["item" + this.row + "_"];
        item.gotoAndPlay(step < 0 ? "左カツ" : "右カツ");
        item.out_.gotoAndStop(this.label(this.row, this.values[this.row]));
        this.values[this.row] = (this.values[this.row] + step + count) % count;
        item.in_.gotoAndStop(this.label(this.row, this.values[this.row]));
        this.frame_["icon" + this.row + "_"].gotoAndStop(this.label(this.row, this.values[this.row]));
        this.busy = true;
        var value = this.values[this.row];
        if (value == 0) return;
        var cue = OPTION_VOICES[this.row];
        if (this.row == 1) cue = "speed" + (this.speedIcon(value) + 1);
        if (this.row == 4 && value == 2) cue = "detarame";
        Wd.request("sound.play", "select." + cue, this.player + 1);
    }

    function Startup(label) {
        if (label == "slidein") this.labels();
    }

    function FinishTween(label) {
        if (label == "slidein_end") {
            this.busy = false;
            this.next();
        } else if (label == "slideout_end") {
            this.busy = false;
            this.closed = true;
            this._visible = false;
        } else if (label == "right_end" || label == "left_end") {
            this.busy = false;
        }
    }
}

// The drum sound panel (toneChange_1p_ / _2p_): ka cycles the sounds, don keeps one and slides it out.
// Number only the tones available to this drum. The provider and native name art use the actual tone id.
class GreenTonePanel extends MovieClip {
    var index; var busy; var closed; var player; var choices; var tone;

    function nameSlot(clip, part) {
        var fill = clip.attachMovie("ToneNameFillrect", "tone_name_" + part + this.player, clip.getNextHighestDepth());
        fill._x = 100;
        fill._y = 175;
    }

    function setup(p) {
        this.player = p;
        this.choices = [];
        this.index = 0;
        var selected = Wd.get("player.tone", p + 1);
        var count = Wd.get("tone.count");
        for (var i = 0; i < count; i++) {
            if (Wd.get("tone.available", i, p + 1) == false) continue;
            if (selected == i) this.index = this.choices.length;
            this.choices.push(i);
        }
        this.tone = this.choices[this.index];
        this.busy = false;
        this.closed = false;
        this._visible = false;
        this.frame_.player_.gotoAndStop(p == 0 ? "1P" : "2P");
        this.frame_.cursor_._visible = false;
        this.frame_.cursor_.stop();
        this.frame_.tone_.gotoAndStop(1); // the sound selector rests on its first frame
        this.nameSlot(this.frame_.tone_.out_, "out_");
        this.nameSlot(this.frame_.tone_.in_, "in_");
        this.number(this.frame_.number_.numerator0, this.frame_.number_.numerator1, this.index + 1);
        this.number(this.frame_.number_.denominator0, this.frame_.number_.denominator1, this.choices.length);
    }

    // A one- or two-digit count: ones on the first clip, tens on the second.
    function number(ones, tens, n) {
        ones._visible = true;
        ones.gotoAndStop("_" + (n % 10));
        tens._visible = n >= 10;
        if (n >= 10) tens.gotoAndStop("_" + Math.floor(n / 10));
    }

    function open() {
        this.closed = false;
        this.cancelPending = false;
        this._visible = true;
        slidePanel(this, true);
    }

    function move(step) {
        if (this.choices.length < 2) return;
        this.busy = true;
        this.frame_.tone_.gotoAndPlay(step < 0 ? "左カツ" : "右カツ");
        this.index = wrap(this.index + step, this.choices.length);
        this.tone = this.choices[this.index];
        this.number(this.frame_.number_.numerator0, this.frame_.number_.numerator1, this.index + 1);
        Wd.request("tone.preview", this.tone, this.player + 1);
    }

    function decide() {
        if (this.tone != undefined) Wd.request("tone.choose", this.tone, this.player + 1, false);
        this.frame_.cursor_._visible = false;
        this.frame_.cursor_.gotoAndStop(1);
        slidePanel(this, false);
    }

    function FinishTween(label) {
        if (label == "slidein_end") {
            this.busy = false;
            this.frame_.cursor_._visible = true;
            this.frame_.cursor_.play();
        } else if (label == "slideout_end") {
            this.busy = false;
            this.closed = true;
            this._visible = false;
        } else if (label == "right_end" || label == "left_end") {
            this.busy = false;
        }
    }
}

// Each timeline hands off to the next once its own animation finishes.
class GreenMusicTitle extends MovieClip {
    function FinishTween(label) { SS.musicTitleDone(label); }
}

class GreenCoursePanel extends MovieClip {
    function FinishTween(label) {
        if (label == "大クローズ" && SS.mode == "panelClosing") SS.mode = "listReady";
        if (label == "大オープン" && SS.mode == "panel") SS.mode = "panelReady";
    }
}

class GreenCourseTitle extends MovieClip {
    function FinishTween(label) {
        if (label != "fadein" || SS.mode != "courseTitle") return;
        SS.titleHold = COURSE_TITLE_HOLD;
        SS.mode = "courseHold";
    }
}

class GreenGenreDetail extends MovieClip {
    function FeatureImageSet() { featureSlot(this.type_, "image"); }
    function Startup(label) {}
    function FinishTween(label) {}
}

class GreenFolderTab extends MovieClip {
    function FeatureNameYokoSet() { featureSlot(this.name, "yoko"); }
    function Startup(label) {}
    function FinishTween(label) {}
}

class GreenQuiet extends MovieClip {
    function Startup(label) {}
    function FinishTween(label) {}
}

// AI battle support-level drawer (support_menu_1p / _2p): previews available intermediate levels
// during course browsing, then selects one after a regular course is decided.
class GreenSupportMenu extends MovieClip {
    var player; var phase; var busy; var entries; var topDraw; var selected;
    var shownCourse; var shownMania; var decideDone; var shown;

    function setup(p) {
        this.player = p;
        this.phase = "sleep";
        this.busy = false;
        this.decideDone = false;
        this.entries = [];
        this.topDraw = 0;
        this.selected = 0;
        this.shownCourse = -1;
        this.shownMania = undefined;
        this.shown = false; // out (preview or level select): the engine fades the name board meanwhile
        this._visible = SS.joined(p);
        this.gotoAndStop("sleep");
        this.support_selected.gotoAndStop("unsel");
        this.support_selected.support_course.support_mode.gotoAndStop("preview");
        this.support_selected.support_course.support_mode.player_mark.gotoAndStop(p == 0 ? "1P" : "2P");
        this.updateArrows(false);
    }

    function extract(maniaOpen) {
        var counts = [0, 0, 0, 0];
        if (SONG.support != undefined) {
            var parts = String(SONG.support).split(",");
            for (var c = 0; c < 4; c++) {
                var n = Number(parts[c]);
                if (n > 0) counts[c] = n > 3 ? 3 : n;
            }
        }
        this.entries = [];
        for (var course = 0; course < 4; course++) {
            if (course == 3 && !maniaOpen) continue;
            if (!(SONG.stars[course] > 0)) continue;
            var offered = counts[course];
            var bunki = SONG.badges != undefined && (SONG.badges.branches & (1 << course)) != 0;
            for (var i = 0; i <= offered; i++) {
                this.entries.push({
                    course: course,
                    localLv: SUPPORT_LOCAL[offered][i],
                    lv: SUPPORT_BASE[course] + SUPPORT_LV[offered][i],
                    isDefault: i == offered,
                    bunki: bunki
                });
            }
        }
        this.shownMania = maniaOpen;
    }

    function defaultIndex(course) {
        for (var i = 0; i < this.entries.length; i++) {
            if (this.entries[i].course == course && this.entries[i].isDefault) return i;
        }
        return 0;
    }

    function updateKanban() {
        var sc = this.support_selected.support_course;
        var slots = this.entries.length < 4 ? 3 : 4;
        sc.gotoAndStop(slots == 3 ? "panel3" : "panel4");
        sc.support_mode.player_mark.gotoAndStop(this.player == 0 ? "1P" : "2P");
        for (var i = 0; i < slots; i++) {
            var k = sc["kanban" + i];
            var idx = this.topDraw + i;
            if (idx >= this.entries.length) {
                k._visible = false;
                continue;
            }
            k._visible = true;
            var e = this.entries[idx];
            k.gotoAndStop(1 + e.lv);
            if (e.bunki) k.bunki.gotoAndPlay("loop");
            else k.bunki.gotoAndStop("sleep");
        }
    }

    function updateArrows(show) {
        var arrows = this.support_selected.support_arrows;
        arrows.arrowL._visible = show && this.entries.length > 4 && this.topDraw > 0;
        arrows.arrowR._visible = show && this.entries.length > 4 && this.topDraw + 4 < this.entries.length;
    }

    function syncPreview(course) {
        if (this.entries.length == 0) return;
        var def = this.defaultIndex(course);
        var top = course == 0 ? 0 : (course == 1 || course == 2 ? def - 2 : def - 3);
        if (top + 3 > this.entries.length - 1) top = this.entries.length - 4;
        if (top < 0) top = 0;
        this.topDraw = top;
        this.updateKanban();
        this.updateArrows(false);
    }

    function preview(course, maniaOpen) {
        var want = course >= 0 && course < 4 && SONG.support != undefined;
        if (!want) {
            if (this.phase == "preview" && !this.busy) {
                this.phase = "out";
                this.busy = true;
                this.shown = false;
                this.gotoAndPlay("out");
            }
            return;
        }
        if (this.phase == "sleep" && !this.busy) {
            this.extract(maniaOpen);
            if (this.entries.length == 0) return;
            this.shownCourse = course;
            this.phase = "in";
            this.busy = true;
            this.shown = true;
            this._visible = true;
            this.support_selected.gotoAndStop("unsel");
            this.support_selected.support_course.support_mode.gotoAndStop("preview");
            this.gotoAndPlay("in");
            this.syncPreview(course);
            return;
        }
        if (this.phase == "preview") {
            if (this.shownMania != maniaOpen) {
                this.extract(maniaOpen);
                this.shownCourse = -1;
            }
            if (this.shownCourse != course) {
                this.shownCourse = course;
                this.syncPreview(course);
            }
        }
    }

    function decideCourse(course, maniaOpen) {
        this.extract(maniaOpen);
        this.shownCourse = course;
        this.decideDone = false;
        this.phase = "decide";
        this.busy = true;
        this.shown = true;
        this._visible = true;
        this.gotoAndStop("main");
        this.syncPreview(course);
        this.support_selected.gotoAndPlay("decide_course");
    }

    function toLevelSelect(course) {
        this.phase = "toSelect";
        this.busy = true;
        this.selected = this.defaultIndex(course);
        this.support_selected.gotoAndPlay("to_select_lv");
        this.support_selected.support_course.support_mode.gotoAndStop("select");
        this.support_selected.support_course.support_mode.player_mark.gotoAndStop(this.player == 0 ? "1P" : "2P");
    }

    function enterSelect() {
        this.phase = "select";
        this.busy = false;
        this.updateKanban();
        this.updateArrows(true);
        var sc = this.support_selected.support_course;
        var active = this.selected - this.topDraw;
        var slots = this.entries.length < 4 ? 3 : 4;
        for (var i = 0; i < slots; i++) {
            var cur = sc["kanban" + i].cursor;
            if (i == active) cur.gotoAndPlay("on");
            else cur.gotoAndStop("off");
        }
    }

    function move(step) {
        if (this.busy || this.phase != "select") return false;
        var next = this.selected + step;
        if (next < 0 || next >= this.entries.length) return false;
        var oldSlot = this.selected - this.topDraw;
        this.selected = next;
        var scrolled = false;
        if (this.selected < this.topDraw) {
            this.topDraw = this.selected;
            scrolled = true;
        } else if (this.selected > this.topDraw + 3) {
            this.topDraw = this.selected - 3;
            scrolled = true;
        }
        if (scrolled) {
            this.updateKanban();
            this.updateArrows(true);
        }
        var sc = this.support_selected.support_course;
        var newSlot = this.selected - this.topDraw;
        if (!scrolled && oldSlot != newSlot) sc["kanban" + oldSlot].cursor.gotoAndStop("off");
        sc["kanban" + newSlot].cursor.gotoAndPlay("on");
        this.busy = true;
        return true;
    }

    function cancel() {
        this.phase = "preview";
        this.busy = false;
        this.decideDone = false;
        var sc = this.support_selected.support_course;
        var slots = this.entries.length < 4 ? 3 : 4;
        for (var i = 0; i < slots; i++) sc["kanban" + i].cursor.gotoAndStop("off");
        this.updateArrows(false);
        sc.support_mode.gotoAndStop("preview");
        this.support_selected.gotoAndPlay("to_unsel");
    }

    function hide() {
        this.phase = "sleep";
        this.busy = false;
        this.shown = false;
        this.decideDone = false;
        this.gotoAndStop("sleep");
        this.support_selected.gotoAndStop("unsel");
        this.updateArrows(false);
    }

    function selectedEntry() { return this.entries[this.selected]; }

    // What a point (movie coordinates) is on: "left" / "right" for a visible arrow, a board slot 0-3, else undefined.
    function hitAt(x, y) {
        var arrows = this.support_selected.support_arrows;
        if (arrows.arrowL._visible && arrows.arrowL.hitTest(x, y)) return "left";
        if (arrows.arrowR._visible && arrows.arrowR.hitTest(x, y)) return "right";
        var sc = this.support_selected.support_course;
        var slots = this.entries.length < 4 ? 3 : 4;
        for (var i = 0; i < slots; i++) {
            var k = sc["kanban" + i];
            if (k._visible && this.topDraw + i < this.entries.length && k.hitTest(x, y)) return i;
        }
        return undefined;
    }

    function StartUp(label) {
        if (label == "init") {
            this.phase = "sleep";
            this.busy = false;
            this.gotoAndStop("sleep");
        } else if (label == "sleep") {
            this.phase = "sleep";
            this.busy = false;
        } else if (label == "main") {
            if (this.phase == "in") {
                this.phase = "preview";
                this.busy = false;
                this.syncPreview(this.shownCourse);
            }
        } else if (label == "select_lv") {
            this.enterSelect();
        }
    }

    function Startup(label) { this.StartUp(label); }

    function FinishTween(label) {
        if (label == "decide_course") {
            this.busy = false;
            this.decideDone = true;
        } else if (label == "select_lv" || label == "cursor_on_end") {
            this.busy = false;
        }
    }
}

Object.registerClass("Main", GreenSongSelect);
Object.registerClass("MusicSelect", GreenList);
Object.registerClass("MusicBoard", GreenBoard);
Object.registerClass("SideFrame", GreenSide);
Object.registerClass("GenreFolder", GreenQuiet);
Object.registerClass("CenterFrame", GreenQuiet);
Object.registerClass("GenreFolderTab", GreenFolderTab);
Object.registerClass("GenreDetail", GreenGenreDetail);
Object.registerClass("MusicDetail", GreenQuiet);
Object.registerClass("BackGround", GreenQuiet);
Object.registerClass("ModeTitle[Music]", GreenMusicTitle);
Object.registerClass("CourseSelect", GreenCourseRow);
Object.registerClass("CourseBoard[Easy]", GreenCourseBoard);
Object.registerClass("CourseBoard[Normal]", GreenCourseBoard);
Object.registerClass("CourseBoard[Hard]", GreenCourseBoard);
Object.registerClass("CourseBoard[Mania]", GreenCourseBoard);
Object.registerClass("CourseCursor[1p]", GreenCourseCursor);
Object.registerClass("CourseCursor[2p]", GreenCourseCursor);
Object.registerClass("CourseEffect", GreenCourseEffect);
Object.registerClass("SessionOption", GreenSessionPanel);
Object.registerClass("ToneChange", GreenTonePanel);
Object.registerClass("CoursePanel", GreenCoursePanel);
Object.registerClass("ModeTitle[Cource]", GreenCourseTitle);
Object.registerClass("CourseBoardBase[Easy]", GreenDetailRow);
Object.registerClass("CourseBoardBase[Normal]", GreenDetailRow);
Object.registerClass("CourseBoardBase[Hard]", GreenDetailRow);
Object.registerClass("CourseBoardBase[Mania]", GreenDetailRow);
Object.registerClass("CourseBoardBase[Course_Easy]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Normal]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Hard]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Mania]", GreenQuiet);
Object.registerClass("Msg1st", GreenQuiet);
Object.registerClass("support_menu", GreenSupportMenu);
Object.registerClass("CourseStar", GreenQuiet);
Object.registerClass("CourseStarPanel", GreenQuiet);
Object.registerClass("CourseStarView", GreenQuiet);
Object.registerClass("SelectCourse", GreenStarBoards);
Object.registerClass("SelectStar", GreenStarBoards);
Object.registerClass("WhichDialog", GreenStarBoards);

Wd.on("select.back", function() { SS.backPressed(); });
Wd.on("select.answer", function(yes) { SS.list.answered(yes == true); });
Wd.on("rows.rebuilt", function(replace, openAfter) { SS.list.rebuilt(replace, openAfter); });

// Main's origin is the centre of the stage. Ignore the top strip reserved for overlays.
var pointer = new Object();
pointer.onMouseDown = function() {
    this.mode = undefined;
    this.tool = undefined;
    if (!Wd.get("select.pointer")) return;
    if (SS._ymouse < -280) {
        this.tool = SS.toolAt();
        if (this.tool != undefined) SS.toolbar["songTool_" + this.tool]._y = 3;
        return;
    }
    if (SS.mode == "list" && (SS._ymouse > 210 || SS.list.scanning ||
        (SS.list.ls != "idle" && SS.list.ls != "scroll" && SS.list.ls != "landing"))) return;
    this.mode = SS.mode;
    this.x = SS._xmouse;
    this.y = SS._ymouse;
    this.drag = false;
    if (SS.mode == "list" && SS.list.ls == "scroll") {
        this.drag = true;
        SS.list.dragging = true;
        SS.list.openAfter = false;
        SS.list.velocity = SS.list.travel = 0;
    }
};
pointer.onMouseMove = function() {
    if (this.mode != "list" || SS.mode != "list" || !Wd.get("select.pointer")) return;
    var dx = this.x - SS._xmouse;
    if (dx == 0 || (!this.drag && Math.abs(dx) < 10)) return;
    var list = SS.list;
    if (!list.startScroll()) return;
    this.drag = true;
    list.dragging = true;
    this.x = SS._xmouse;
    list.velocity = Math.max(-0.45, Math.min(0.45, dx / 100));
    list.scrollBy(dx / 100);
};
pointer.onMouseUp = function() {
    var tool = this.tool;
    if (tool != undefined) SS.toolbar["songTool_" + tool]._y = 0;
    this.tool = undefined;
    if (tool != undefined && Wd.get("select.pointer") && tool == SS.toolAt()) {
        // A pick waiting for the other player: the back button takes it back (as the back key; Escape is the pause menu).
        if (tool == "app.back" && SS.mode == "starting") return SS.backPressed();
        if (Wd.request(tool) && tool != "app.back") Wd.request("sound.play", "ui.don", SS.joined(0) ? 1 : 2);
        return;
    }
    var mode = this.mode;
    this.mode = undefined;
    if (mode == undefined || SS.mode != mode || !Wd.get("select.pointer")) return;
    if (mode == "list") {
        SS.list.dragging = false;
        // A controlled one-board slide should stop where the finger lifts.
        if (Math.abs(SS.list.velocity) <= 0.125) SS.list.velocity = 0;
    }
    if (this.drag || Math.abs(this.y - SS._ymouse) > 15 || Math.abs(this.x - SS._xmouse) > 15) return;
    if (mode == "list" && SS._ymouse < 210) {
        if (SS.list.ls == "landing") SS.list.settle(false);
        SS.list.tap(SS._xmouse);
    }
    if (mode == "course") SS.courseTap(SS._xmouse, SS._ymouse);
    if (mode == "stars") SS.stars.tap(SS._xmouse, SS._ymouse);
};
pointer.onMouseLeave = function() {
    if (this.tool != undefined) SS.toolbar["songTool_" + this.tool]._y = 0;
    this.tool = undefined;
    if (this.mode == "list") SS.list.dragging = false;
    this.mode = undefined;
};
pointer.onMouseWheel = function(delta) {
    if (!Wd.get("select.pointer") || delta == 0) return;
    if (SS.mode == "list" && !SS.list.dragging && SS.list.startScroll()) {
        SS.list.velocity = 0;
        SS.list.openAfter = false;
        SS.list.travel -= delta;
    }
};
Mouse.addListener(pointer);
