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
_global.OPTION_KEYS = ["shinuchi", "speed", "doron", "abekobe", "random"];
_global.OPTION_VOICES = ["shinuchi", "speed", "doron", "abekobe", "kimagure"];
// The course a course index plays (select.course): 0-3 top faces, 7 ura.
_global.COURSES = ["easy", "normal", "hard", "oni", "easy", "normal", "hard", "ura"];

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
        if (!label || label == "none") continue;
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
_global.BACK_INTERVAL = 15; // a back board after every this many songs in a folder (and at both ends)
_global.FADE_TIME = 8; // frames a folder's boards fade in or out
_global.DETAIL_FADE = 5; // frames the song detail fades in
_global.BG_FADE = 15; // frames the background cross-fades to a new genre
_global.SWAP_TIME = 14; // frames a board drops or rises when a library swaps the list
_global.SWAP_STAGGER = 2; // frames between neighbouring boards' drops
_global.SCAN_ROWS = 200; // rows read per window (rows.window's limit)
_global.EVENT_STYLE = "イベント"; // the art of a folder without a genre's (its name drawn by the engine)
// The folder art with its name baked in (the game's genres); any other style gets its name drawn by the engine.
_global.STOCK_STYLES = ["あそびかた説明", "J-POP", "アニメ", "ボーカロイド", "童謡", "バラエティ", "クラシック",
    "ゲームミュージック", "ナムコオリジナル", "おすすめ", "お気に入り", "最近あそんだ曲", "段位道場", "段位道場＿選択不可",
    "日替わり道場", "日替わり道場＿選択不可", "目指せ合格！！太鼓塾", "むずかしさから曲をえらぶ", "特訓モード説明", "通常とワイワイ移動"];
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
_global.isStock = function(style) {
    for (var i = 0; i < STOCK_STYLES.length; i++) if (STOCK_STYLES[i] == style) return true;
    return false;
};

// ponytail: our runtime has no Array.slice.
_global.copy = function(list) {
    var out = [];
    for (var i = 0; i < list.length; i++) out.push(list[i]);
    return out;
};

class GreenSongSelect extends MovieClip {
    var countdownReady; var backLocked; var settingsLocked; var expiring; var decisionWait;
    var held; var cursor; var state; var cursorState; var moving; var from; var bumpWait; var presses;
    var maniaOpen; var unlocked; var rowBusy; var trigger; var switching; var fade; var started;
    var mode; var list; var ranks; var chosen; var courseFade; var titleHold; var confirmTicks; var announceList;

    function onEnterFrame() {
        if (!this.started) {
            this.started = true;
            _global.SS = this;
            this.held = [0, 0];
            this.mode = "list";
            this.gotoAndStop("music");
            this.list = new GreenListLogic(this);
            this.list.begin();
            this.ranks = new GreenRankings(this);
            this.announceList = true;
        } else if (this.announceList) {
            this.announceList = false;
            this.showDons();
            this.showMusicTitle();
            Wd.request("sound.play", "select.song");
        }
        if (this.mode == "list") {
            var left = false;
            var right = false;
            var don = false;
            for (var q = 0; q < 2; q++) {
                if (this.pressed(q, LEFT, 1)) left = true;
                if (this.pressed(q, RIGHT, 2)) right = true;
                if (this.pressed(q, DON, 4)) don = true;
            }
            this.list.tick(left, right, don);
            this.ranks.browse(this.list);
            return;
        }
        // Change root pages on the tick after the widening panel finishes.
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
        if (this.mode == "panelReady") return this.beginCourse();
        if (this.mode == "courseHold") {
            this.titleHold--;
            if (this.titleHold == 0) this.mode = "course";
            return;
        }
        if (this.mode == "courseFade") {
            this.courseFade++;
            this.courseSelect_._alpha = 100 * this.courseFade / COURSE_FADE;
            if (this.courseFade == COURSE_FADE) {
                this.mode = "courseTitle";
                this.courseSelect_.modeTitle_._visible = true;
                this.courseSelect_.modeTitle_.gotoAndPlay("fadein");
            }
        } else if (this.mode == "course") this.courseFrame();
        if (this.ranks.courseMode) this.ranks.show(0, 100 * this.courseFade / COURSE_FADE);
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
        this.mode = "musicTitle";
        this.gotoAndStop("trans_course");
        this.modeTitle_.gotoAndPlay("fadeout");
    }

    function showMusicTitle() {
        this.modeTitle_._visible = true;
        this.modeTitle_.gotoAndPlay("fadein");
    }

    // Back from the course select: the list again, its boards coming back.
    function closeCourse() {
        this.mode = "courseClosing";
        this.state = ["out", "out"];
        this.ranks.hide();
        this.courseSelect_.modeTitle_.gotoAndPlay("fadeout");
    }

    function returnToList() {
        this.mode = "list";
        this.gotoAndStop("music");
        this.showMusicTitle();
        this.list.back();
        Wd.request("sound.play", "select.song");
        this.refreshIcons();
    }

    // The back button (Backspace, a controller's B): out of the course select, else a step back in the list.
    function backPressed() {
        var seconds = Wd.get("timer.left");
        if (this.expiring || (seconds != undefined && seconds == 0)) return;
        if (this.mode == "course" && this.backLocked) return;
        if (this.mode == "list") this.list.backPressed();
        else if (this.mode == "course" && (this.state[0] == "course" || this.state[1] == "course")) this.closeCourse();
    }

    // A drum's player is in (no session, a test start: both).
    function joined(p) { return Wd.get("player.joined", p + 1) != false; }

    function showDons() {
        for (var p = 0; p < 2; p++) {
            var mascot = this["don_" + (p + 1) + "p"];
            mascot._visible = this.joined(p);
            if (mascot._visible) mascot.gotoAndPlay("フレームイン");
        }
    }

    // The bottom bar shows committed choices, even after returning to the list.
    function refreshIcons() {
        for (var p = 0; p < 2; p++) {
            var d = p + 1;
            var bar = this.playerBoard_["icon_" + d + "p"];
            var joined = this.joined(p);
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
            panel.busy = true;
            panel.gotoAndPlay("slideout");
            return;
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
        Wd.request("select.extend", "options");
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
        for (var c = 0; c < 4; c++) if (SONG.stars[c] > 0) return SETTINGS + c;
        return SETTINGS;
    }

    function beginCourse() {
        this.settingsLocked = false;
        this.expiring = false;
        this.decisionWait = [0, 0];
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
        this.rowBusy = false;
        this.switching = false;
        this.fade = 0;
        this.gotoAndStop("course");
        this.refreshIcons();
        // The list's and the by-difficulty scene's clips stay out of the course select.
        this.genreSelect_._visible = false;
        this.cursor_._visible = false;
        this.courseStar_._visible = false;
        this.coursestarView_._visible = false;
        this.scoreView_._visible = false;
        this.rankingView_._visible = false;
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
        for (var c = 0; c < 4; c++) cs["board_course" + c].dress(c);
        cs.board_course3._visible = this.maniaOpen;
        for (var p = 0; p < 2; p++) {
            if (!this.joined(p)) this.state[p] = "out";
            var last = Wd.get("player.lastCourse", p + 1);
            this.cursor[p] = this.firstCourse();
            if (last != undefined && last >= 0 && last <= (this.maniaOpen ? 3 : 2) && SONG.stars[last] > 0)
                this.cursor[p] = SETTINGS + last;
            this.cursorClip(p)._visible = this.state[p] != "out";
            this.cursorClip(p).type = undefined;
            this.cursorClip(p)._x = this.cursorX(this.cursor[p]);
            this["option_" + (p + 1) + "p_"].setup(p);
            this["toneChange_" + (p + 1) + "p_"].setup(p);
            if (this.state[p] == "out") this["courseBG_" + (p + 1) + "p_"]._visible = false;
            else this.glow(p);
        }
        this.shapeCursors();
    }

    function cursorClip(p) { return this.courseSelect_["cursor_" + (p + 1) + "p_"]; }

    function board(index) {
        return index < SETTINGS ? this.courseSelect_["board_setting" + index] : this.courseSelect_["board_course" + (index - SETTINGS)];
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
    function glow(p) { this["courseBG_" + (p + 1) + "p_"].select(this.page(p)); }

    // The half (duet) shape only while both players are undecided on the same board; the whole (solo) shape otherwise.
    // A decided cursor keeps its shape. The border is the settings one on a settings board.
    function shapeCursors() {
        var shared = this.cursorState[0] != "decided" && this.cursorState[1] != "decided" && this.cursor[0] == this.cursor[1]
            && this.state[0] != "out" && this.state[1] != "out";
        for (var p = 0; p < 2; p++) {
            var c = this.cursorClip(p);
            if (this.cursorState[p] != "decided") {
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
            return;
        }
        if (this.expiring) return this.timeoutPlayer(p);
        if (this.state[p] == "session") return this.sessionInput(p, left, right, don);
        if (this.state[p] == "tone") return this.toneInput(p, left, right, don);
        if (this.state[p] != "course" || this.rowBusy) return;
        if (don) this.decide(p);
        else if (left) this.moveLeft(p);
        else if (right) this.moveRight(p);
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
        var index = this.cursor[p] - 1;
        while (index >= SETTINGS && !(SONG.stars[index - SETTINGS] > 0)) index--;
        if (index >= limit) this.move(p, index);
    }

    function moveRight(p) {
        var last = SETTINGS + (this.maniaOpen ? 3 : 2);
        var index = this.cursor[p] + 1;
        while (index >= SETTINGS && index <= last && !(SONG.stars[index - SETTINGS] > 0)) index++;
        if (index <= last) return this.move(p, index);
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
        trace("se select_oni");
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
        trace("se select_ura");
    }

    function boardsSwitching() {
        for (var c = 0; c < 4; c++) if (this.courseSelect_["board_course" + c].busy) return true;
        return false;
    }

    function decide(p) {
        var c = this.cursorClip(p);
        var index = this.cursor[p];
        if (index >= SETTINGS) {
            this.cursorState[p] = "decided";
            this.state[p] = "end";
            this.decisionWait[p] = 60;
            c.gotoAndPlay(c.type + "_decided");
            this.shapeCursors();
            this["courseBG_" + (p + 1) + "p_"].decide();
            this.startWhenAllDecided();
            return;
        }
        this.cursorState[p] = "secret_decided";
        c.gotoAndPlay(c.type + "_secret_decided");
        if (index == 0) return this.back();
        this.state[p] = index == 1 ? "session" : "tone";
        Wd.request("sound.play", index == 1 ? "select.options" : "select.tone", p + 1);
        this[(index == 1 ? "option_" : "toneChange_") + (p + 1) + "p_"].open();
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
        for (var q = 0; q < 2; q++) if (this.state[q] == "end") Wd.request("select.course", COURSES[this.page(q)], q + 1);
        Wd.request("sound.play", "select.begin");
        Wd.request("song.start");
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

    function sessionInput(p, left, right, don) {
        var panel = this["option_" + (p + 1) + "p_"];
        if (panel.busy) return;
        if (panel.closed) return this.panelClosed(p);
        if (don) panel.next();
        else if (left) panel.move(-1);
        else if (right) panel.move(1);
    }

    function toneInput(p, left, right, don) {
        var panel = this["toneChange_" + (p + 1) + "p_"];
        if (panel.busy) return;
        if (panel.closed) return this.panelClosed(p);
        if (don) {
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
        if (list.ls != "idle" || list.centre().kind != "song") {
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

// The list's logic (state kept here, not on the movie's clips, which the root's frames may make again).
class GreenListLogic {
    var root; var ls; var scanning; var scanNext; var scanWait; var scanThen; var rowCount;
    var mKind; var mDepth; var mOpen; var mCount; var mStyle; var mLevels; var mCrowns;
    var mBadges; var badgeTicks; var newRanks; var rankWait;
    var entries; var cur; var dir; var lib; var lastPos; var pending; var t; var nextStep;
    var dmy0; var home; var side0; var sideDone; var bgLabel; var bgFade; var detailFade;
    var hits; var inputTick; var timedOut; var autoWait;
    var sync; var crossing; var widened; var resumeFrame;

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
        this.hits = [];
        this.scanning = true;
        this.scanThen = then;
        this.scanNext = 0;
        this.scanWait = 2; // the engine shows a change from its next publish
        this.mKind = []; this.mDepth = []; this.mOpen = []; this.mCount = []; this.mStyle = []; this.mLevels = []; this.mCrowns = [];
        this.mBadges = [];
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
            this.mDepth[r] = Wd.get("row.depth", r);
            this.mOpen[r] = Wd.get("row.opened", r) == true;
            this.mCount[r] = Wd.get("row.count", r);
            this.mStyle[r] = Wd.get("row.style", r);
            this.mLevels[r] = Wd.get("row.levels", r);
            if (this.mKind[r] == "song") {
                this.mBadges[r] = songBadges(r);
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
                && this.mKind[r + 1] == "folder") {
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
            b.dress(e, i, this.styleOf(e), e.folder >= 0 && e.folder == c.folder);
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
        var style = this.styleOf(c);
        f._visible = true;
        f.center_.gotoAndStop(style);
        f.left_.rest(Math.min(c.pos, 5), style);
        f.right_.rest(Math.min(c.size - 1 - c.pos, 5), style);
    }

    function headers() { this.headersFor(this.centre()); }

    function headersFor(c) {
        var g = this.clip();
        var style = this.styleOf(c);
        var inFolder = c.folder >= 0;
        g.genreName_._visible = !inFolder;
        g.tab_._visible = !inFolder;
        g.genreName_.gotoAndStop(style);
        g.tab_.gotoAndStop(style);
        g.genreDetail_._visible = !inFolder && c.kind == "genre";
        g.genreDetail_.type_.gotoAndStop(style);
        if (c.kind == "genre") this.songCount(g.genreDetail_.musicNumber_, this.mCount[c.row]);
        g.genreDetail_.jukuLevel_._alpha = 0;
        var tab = g.genreFolderTab;
        tab._visible = inFolder;
        tab.tab._visible = false;
        tab.name._visible = inFolder;
        tab.name.gotoAndStop(style);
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
        var style = this.styleOf(this.centre());
        if (style == this.bgLabel) return;
        var top = this.root.backGround_;
        var behind = this.root.backGround_behind_;
        if (this.bgLabel == undefined) {
            top.genre_.gotoAndStop(style);
            this.bgLabel = style;
            return;
        }
        behind.genre_.gotoAndStop(style);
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
        top.genre_.gotoAndStop(this.bgLabel);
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
        if (song && !moving) {
            Wd.request("row.art", c.row, "song_name_center", "spine");
            Wd.request("row.art", c.row, "song_name_detail", "banner");
        }
        detail._visible = true;
        if (fade) {
            detail._alpha = 0;
            this.detailFade = DETAIL_FADE;
        }
        if (!song) {
            detail.gotoAndStop("もどるの挿絵");
            return;
        }
        var oni = this.root.showOni();
        detail.gotoAndStop(oni ? "おに開放時" : "init");
        var levels = String(this.mLevels[c.row]).split(",");
        var rows = [detail.easy, detail.normal, detail.hard];
        for (var i = 0; i < 3; i++) rows[i].show(Number(levels[i]), c, i);
        detail.mania._visible = oni;
        if (oni) detail.mania.show(Number(levels[3]), c, 3);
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
        if (this.ls == "move" || this.ls == "idle") {
            var seconds = Wd.get("timer.left");
            if (seconds != undefined && seconds == 0) {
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

    // Use normal board transitions, advancing right past Back and empty folders.
    function pickOnTimeout() {
        var c = this.centre();
        var pick = c.kind == "song" || (c.kind == "genre" && this.mCount[c.row] > 0);
        Wd.request("sound.play", pick ? "ui.don" : "ui.ka", this.root.joined(0) ? 1 : 2);
        if (pick) this.decide();
        else this.startMove(1);
    }

    // Only the scrolling list buffers hits. A waiting Don belongs to the
    // incoming spine, so a later Ka must not skip past it.
    function browseInput(left, right, don) {
        this.inputTick++;
        while (this.hits.length && this.hits[0].expires <= this.inputTick) this.hits.shift();
        if (left || right || don) {
            var action = left && right ? "back" : don ? "decide" : left ? "left" : "right";
            this.hits.push({action:action, expires:this.inputTick + LIST_INPUT_TICKS});
        }
        var next = this.hits.length ? this.hits[0].action : undefined;
        if (this.ls == "move") {
            if (this.inputTick < this.nextStep || (next != "left" && next != "right")) return this.moveTick(false, false);
            this.hits.shift();
            return this.moveTick(next == "left", next == "right");
        }
        this.rotateBadges();
        if (next == undefined) return;
        this.hits.shift();
        if (next == "left" || next == "right") return this.startMove(next == "left" ? -1 : 1);
        this.hits = [];
        if (next == "back") return this.closeFolder();
        this.decide();
    }

    // A scan finished: what it was for goes on.
    function scanned() {
        var then = this.scanThen;
        var before = this.lib;
        this.build();
        if (this.entries.length == 0) return; // ponytail: no songs at all; the engine's notices say where songs go
        if (then == "start") {
            this.root.refreshIcons();
            this.cur = this.entryOf(Wd.get("selected.row"));
            this.dressAll();
            this.ls = "idle";
            this.cursorShown(true);
        } else if (then == "open") {
            if (this.lib != before) return this.swapStart(this.lib + 1);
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
        } else if (then == "rebuilt") {
            this.cur = this.entryOf(Wd.get("selected.row"));
            this.dressAll();
            this.ls = "idle";
        }
    }

    // ---- Moving: the list clip's カーソル右/左 labels slide the dummies; the boards follow them. ----

    function startMove(d) {
        // Start preview and ranking lookup on the hit, before the widening animation.
        var target = this.entry(d);
        if (target.kind == "song") Wd.request("select.row", target.row);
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
            tab.tab.gotoAndStop(this.styleOf(this.entry(this.dir)));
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
            var coming = this.entry(this.dir);
            if (coming.kind == "song") {
                Wd.request("row.art", coming.row, "song_name_center", "spine");
                Wd.request("row.art", coming.row, "song_name_detail", "banner");
            }
        } else if (label == "appear_mbs_right" || label == "appear_mbs_left") {
            var next = this.entry(this.dir);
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
        } else if (label == "genre_decide_end") {
            this.t = true;
            if (this.ls == "decided") this.openFrames();
        } else if (label == "cancel_end") {
            this.clip().genreFolder_._visible = false;
            this.slot(CENTER)._visible = true;
            this.ls = "idle";
            this.cursorShown(true);
        } else if (label == "music_decide_end") {
            this.clip()._visible = false;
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
        if (!(this.mCount[c.row] > 0)) return; // ponytail: the movie's error sound
        this.cursorShown(false);
        this.pending = c.row;
        this.t = false;
        this.ls = "genre";
        this.folderCentre(c);
        Wd.request("row.open", c.row);
        this.scan("open");
        this.clip().gotoAndPlay("ジャンル決定（通常）");
    }

    // The folded frame carries the coloured tab through both title tweens.
    function folderCentre(c) {
        var f = this.clip().genreFolder_;
        var style = this.styleOf(c);
        this.slot(CENTER)._visible = false;
        f.center_.gotoAndStop(style);
        f.left_.rest(0, style);
        f.right_.rest(0, style);
        f._visible = true;
    }

    // The folder opened (rows read, the decide animation over): its frame opens and pushes the boards aside.
    function openFrames() {
        var c = this.centre();
        var f = this.clip().genreFolder_;
        var style = this.styleOf(c);
        this.slot(CENTER)._visible = false;
        this.hideCentre();
        f._visible = true;
        f.center_.gotoAndStop(style);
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
        if (c.folder < 0) return;
        this.cursorShown(false);
        this.lastPos[this.posKey(c.folder)] = c.pos;
        this.pending = c.folder;
        this.ls = "fadeout";
        this.t = 0;
    }

    function closeFrames() {
        var c = this.centre();
        var f = this.clip().genreFolder_;
        var style = this.styleOf(c);
        this.ls = "close";
        this.sideDone = 0;
        this.side0 = [f.left_.edge(), f.right_.edge()];
        for (var i = 0; i < SLOTS.length; i++) {
            if (this.entry(i - CENTER).folder == c.folder) this.slot(i)._visible = false;
        }
        // Restore the centre border under the title while the provider refreshes the outside rows.
        var b = this.slot(CENTER);
        b.dress({kind:"genre", row:c.folder, folder:-1}, CENTER, style, false);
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
        this.cursorShown(false);
        this.ls = "wait";
        this.pending = this.lib;
        Wd.request("row.close", this.lib);
        this.scan("close");
    }

    function swapStart(row) {
        this.ls = "swap";
        this.slot(CENTER)._visible = true;
        this.t = 0;
        this.pending = row;
        this.hideCentre();
        this.clip().genreFolder_._visible = false;
    }

    // Drop: edges first; then the new boards rise, centre first.
    function swapTick() {
        this.t++;
        var half = SWAP_TIME + CENTER * SWAP_STAGGER;
        for (var i = 0; i < SLOTS.length; i++) {
            var away = i < CENTER ? CENTER - i : i - CENTER;
            var k;
            if (this.t <= half) k = (this.t - (CENTER - away) * SWAP_STAGGER) / SWAP_TIME;
            else k = 1 - (this.t - half - away * SWAP_STAGGER) / SWAP_TIME;
            k = Math.max(0, Math.min(1, k));
            this.slot(i)._y = k * k * 500;
        }
        if (this.t == half) {
            this.cur = this.entryOf(this.pending);
            this.dressAll();
            this.hideCentre();
            for (var j = 0; j < SLOTS.length; j++) this.slot(j)._y = 500;
        }
        if (this.t < half * 2) return;
        this.showCentre(true);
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
        if (this.ls != "returnTitle") return;
        this.root.ensureCourseTime();
        this.timedOut = false;
        this.ls = "cancel";
        for (var i = 0; i < SLOTS.length; i++) if (i != CENTER) this.slot(i)._visible = true;
        this.clip().gotoAndPlay("曲キャンセル");
    }

    function backPressed() {
        if (this.ls != "idle") return;
        if (this.centre().folder >= 0) return this.closeFolder();
        if (this.lib >= 0) return this.leaveLibrary();
        Wd.request("select.title");
    }

    function rebuilt() { this.scan("rebuilt"); }
}

// The list clip (genreSelect_): its timeline's calls go to the list's logic.
class GreenList extends MovieClip {
    function Startup(label) { if (SS.list != undefined) SS.list.listStartup(label); }
    function FinishTween(label) { if (SS.list != undefined) SS.list.listFinish(label); }
}

// One of the list's 13 boards: a folder's spine (genre), a song's, or a back board, with its open-folder pieces.
class GreenBoard extends MovieClip {
    var entry; var fill; var state; var style;

    function dress(e, slot, style, inCentreFolder) {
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
        this.base_.gotoAndStop(style);
        this.fill._alpha = 0;
        if (genre) {
            this.accessory_.gotoAndStop(style);
            // A folder without a genre's art (or an event's): its name drawn by the engine over the plain spine.
            var named = isStock(style);
            this.accessory_._visible = named;
            if (!named) {
                Wd.request("row.art", e.row, "song_name" + slot, "spine");
                this.fill._alpha = 100;
            }
        } else if (!back) {
            this.accessory_._visible = true;
            Wd.request("row.art", e.row, "song_name" + slot, "spine");
            this.fill._alpha = 100;
            // A recycled incoming slot may still be parked at frame_out_end.
            this.accessory_.gotoAndStop("init");
            var badges = e.badges;
            showBadge(this.accessory_.icon_, badges == undefined ? undefined : badges.spine, 0);
            drawCrowns(this.accessory_.crown_, e.crowns, -1);
        }
        this.folderaccessory_.icon_._visible = false;
        this.backword_._alpha = back ? 100 : 0;
        this.base_.backboard_._alpha = back ? 100 : 0;
        if (back) this.accessory_._visible = false;
        this.pieces(e, inCentreFolder);
        this.expand(false);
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
        if (this.state == "genre" && !isStock(this.style)) this.fill._alpha = 100;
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
    function paint(style) {
        this.folder_.edge_.gotoAndStop(style);
        this.folder_.body_.gotoAndStop(style);
    }

    // How far its edge is from the centre (the left side clip is itself mirrored).
    function edge() { return this.folder_.edge_._x; }

    // Its edge moved there, its body stretched to meet it (the body's art is 8 wide).
    function setEdge(x) {
        var e = this.folder_.edge_;
        e._x = x;
        this.folder_.body_._xscale = 100 * (e._x - this.folder_.body_._x) / 8;
    }

    function rest(level, style) {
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
        this.mania._visible = true;
        this.extreme._visible = false;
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
    var course; var face; var busy;

    function dress(c) {
        this.course = c;
        this.face = "top";
        this.busy = false;
        this._alpha = 100;
        this._visible = true;
        this.gotoAndStop("top");
        this.light._visible = false;
        this.icon._visible = false;
        this.dressFace(this.body_top, c);
        this.dressFace(this.body_back, c + 4);
        this.body_top._visible = true;
        this.body_back._visible = false;
    }

    function dressFace(face, page) {
        var stars = SONG.stars[page];
        if (stars > 0) face.gotoAndStop("_" + stars);
        var course = page == 7 ? 4 : page;
        drawCrowns(face.crown, stars > 0 ? SONG.crowns : undefined, course);
        branchMark(face.effect, SONG.badges, course, stars);
        face.mania._visible = page != 7;
        face.extreme._visible = page == 7;
        face.dark._visible = stars == 0 && SONG.stars[page < 4 ? page : page - 4] == 0;
    }

    // Top to ura when the song has one, ura back to top; false when there is nothing to switch.
    function flip() {
        if (this.busy) return false;
        var toBack = this.face == "top";
        if (toBack && !(SONG.stars[this.course + 4] > 0)) return false;
        this.face = toBack ? "back" : "top";
        this.busy = true;
        this.body_top._visible = !toBack;
        this.body_back._visible = toBack;
        this.light._visible = true;
        this.light.gotoAndPlay(toBack ? "top2back" : "back2top");
        return true;
    }

    function Startup(label) {}

    function FinishTween(label) {
        if (label != "top2back" && label != "back2top") return;
        this.busy = false;
        this.light._visible = false;
    }
}

// A cursor: hidden once its decided animation has played (as the game does).
class GreenCourseCursor extends MovieClip {
    var type;

    function FinishTween(label) {
        if (label == "solo_decided" || label == "duet_decided") this._visible = false;
    }
}

// A player's course glow (courseBG_1p_ / _2p_): a page per course, its bg_<page> playing カーソルオン (cursor
// arrived), 開放アニメ (oni opened) or 難易度決定 (decided). Each page's frame calls Startup(page).
class GreenCourseEffect extends MovieClip {
    var current; var opening;

    function select(index) {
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

    function decide() { this["bg_" + this.current].gotoAndPlay("難易度決定"); }

    function Startup(label) {
        if (label != this.current) return;
        if (label == "mania" && this.opening) {
            this.opening = false;
            this.bg_mania.gotoAndPlay("開放アニメ");
            return;
        }
        this["bg_" + label].gotoAndPlay("カーソルオン");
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
        this.busy = true;
        this.closed = false;
        this._visible = true;
        this.gotoAndPlay("slidein");
    }

    function next() {
        if (this.row >= 0) {
            this.frame_["selected" + this.row + "_"]._visible = false;
            this.frame_["cursor" + this.row + "_"]._visible = false;
            this.frame_["cursor" + this.row + "_"].stop();
        }
        if (this.row >= SESSION_NAMES.length - 1) {
            // Commit only a completed panel. A wrap on the speed selector crosses several engine steps.
            for (var i = 0; i < this.values.length; i++) {
                var delta = this.values[i] - this.saved[i];
                var step = delta < 0 ? -1 : 1;
                for (var n = 0; n < Math.abs(delta); n++) Wd.request("options.step", OPTION_KEYS[i], step, this.player + 1);
                this.saved[i] = this.values[i];
            }
            this.busy = true;
            this.gotoAndPlay("slideout");
            return;
        }
        this.row++;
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
        this.number(this.frame_.number_.denominator1, this.frame_.number_.denominator0, this.choices.length);
    }

    // A one- or two-digit count: ones on the first clip, tens on the second.
    function number(ones, tens, n) {
        ones._visible = true;
        ones.gotoAndStop("_" + (n % 10));
        tens._visible = n >= 10;
        if (n >= 10) tens.gotoAndStop("_" + Math.floor(n / 10));
    }

    function open() {
        this.busy = true;
        this.closed = false;
        this._visible = true;
        this.gotoAndPlay("slidein");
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
        this.busy = true;
        this.gotoAndPlay("slideout");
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
    function FinishTween(label) {
        if (label == "fadein" && SS.mode == "list") {
            SS.ready();
            return SS.list.returnBoards();
        }
        if (label != "fadeout" || SS.mode != "musicTitle") return;
        this._visible = false;
        SS.mode = "panel";
        SS.coursePanel_.gotoAndPlay("大オープン");
    }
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

class GreenQuiet extends MovieClip {
    function Startup(label) {}
    function FinishTween(label) {}
}

Object.registerClass("Main", GreenSongSelect);
Object.registerClass("MusicSelect", GreenList);
Object.registerClass("MusicBoard", GreenBoard);
Object.registerClass("SideFrame", GreenSide);
Object.registerClass("GenreFolder", GreenQuiet);
Object.registerClass("CenterFrame", GreenQuiet);
Object.registerClass("GenreFolderTab", GreenQuiet);
Object.registerClass("GenreDetail", GreenQuiet);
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

Wd.on("select.back", function() { SS.backPressed(); });
Wd.on("rows.rebuilt", function() { SS.list.rebuilt(); });
