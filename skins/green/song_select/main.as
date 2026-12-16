// Green's song select, our own code on the installed song_select.lm (MovieRescript: the movie's code is off, its
// timelines and their stop()/FinishTween()/Startup() calls stay; the small classes below take those calls).
// Prototype: the course select, both players. Behaviour follows the movie's own course select: see
// research/song-select-map.md (private) for the map.
// Keys as the movie polls them: player 1 A (left ka), S (right ka), Z (don); player 2 D, F, C.

// Constants on _global: a class's methods don't see this script's own variables.
_global.LEFT = [65, 68];
_global.RIGHT = [83, 70];
_global.DON = [90, 67];
// The course effect's pages per course index: 0-3 top faces, 4-7 their ura (back) faces.
_global.PAGES = ["easy", "normal", "hard", "mania", "easy", "normal", "hard", "extreme"];
_global.SETTINGS = 3; // boards before the courses: back, play options, drum sound
_global.SETTING_SHIFT = 12; // a cursor on a settings board sits this far left of it
_global.MOVE_TIME = 5; // frames a cursor takes to the next board
_global.BUMP_WAIT = 5; // frames a right ka at the end holds the cursor
_global.SECRET_PRESSES = 10; // right ka at the end that open oni, then switch ura
_global.BOARD_FADE = 20; // frames the oni board fades in
_global.SESSION_NAMES = ["真打", "音符のはやさ", "ドロン", "あべこべ", "ランダム"];
_global.SESSION_ITEMS = [["しない", "する_真打"], ["ふつう", "ばいそく", "さんばい", "よんばい"], ["しない", "する_ドロン"],
    ["しない", "する_あべこべ"], ["しない", "きまぐれ", "でたらめ"]];
_global.SESSION_FRAMES = ["4項", "4項", "3項", "2項", "1項"]; // the panel's frame by 5 - row count
// ponytail: a made-up song and drum sound count until the engine gives them (stars per course, ura in 4-7, 0 = none).
_global.SONG = {stars: [3, 5, 7, 9, 0, 0, 6, 10]};
_global.TONE_COUNT = 6;

// ponytail: our runtime has no Array.slice.
_global.copy = function(list) {
    var out = [];
    for (var i = 0; i < list.length; i++) out.push(list[i]);
    return out;
};

class GreenSongSelect extends MovieClip {
    var held; var cursor; var state; var cursorState; var moving; var from; var bumpWait; var presses;
    var maniaOpen; var rowBusy; var trigger; var switching; var fade; var options; var tones; var started;

    function onEnterFrame() {
        if (!this.started) this.begin();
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
        for (var p = 0; p < 2; p++) this.player(p);
    }

    function begin() {
        this.started = true;
        this.held = [0, 0];
        this.cursor = [SETTINGS + 1, SETTINGS + 1]; // on normal
        this.state = ["course", "course"]; // course, session, tone, end
        this.cursorState = ["undecided", "undecided"];
        this.moving = [0, 0];
        this.from = [0, 0];
        this.bumpWait = [0, 0];
        this.presses = [0, 0];
        this.maniaOpen = false;
        this.rowBusy = false;
        this.switching = false;
        this.fade = 0;
        if (this.options == undefined) this.options = [[0, 0, 0, 0, 0], [0, 0, 0, 0, 0]];
        if (this.tones == undefined) this.tones = [0, 0];
        this.gotoAndStop("course");
        // The list's and the by-difficulty scene's clips stay out of the course select.
        this.genreSelect_._visible = this.cursor_._visible = this.courseStar_._visible = false;
        this.coursestarView_._visible = this.scoreView_._visible = this.rankingView_._visible = false;
        this.coursePanel_.gotoAndPlay("大オープン");
        var cs = this.courseSelect_;
        cs.gotoAndStop("option_ok");
        cs._visible = true;
        cs.board_setting0.gotoAndStop("back_to_musicselect");
        cs.board_setting1.gotoAndStop("session");
        cs.board_setting2.gotoAndStop("tone");
        for (var i = 0; i < 3; i++) {
            cs["board_setting" + i]._visible = true;
            cs["board_setting" + i].shadow._visible = false;
        }
        for (var c = 0; c < 4; c++) cs["board_course" + c].dress(c);
        cs.board_course3._visible = false;
        for (var p = 0; p < 2; p++) {
            this.cursorClip(p)._visible = true;
            this.cursorClip(p).type = undefined;
            this.cursorClip(p)._x = this.cursorX(this.cursor[p]);
            this["option_" + (p + 1) + "p_"].setup(p, this.options[p]);
            this["toneChange_" + (p + 1) + "p_"].setup(p, this.tones[p]);
            this.glow(p);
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
        var shared = this.cursorState[0] != "decided" && this.cursorState[1] != "decided" && this.cursor[0] == this.cursor[1];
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
        if (left && right) left = right = false;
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
        if (this.cursor[p] > 0) this.move(p, this.cursor[p] - 1);
    }

    function moveRight(p) {
        var last = SETTINGS + (this.maniaOpen ? 3 : 2);
        if (this.cursor[p] < last) return this.move(p, this.cursor[p] + 1);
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
            c.gotoAndPlay(c.type + "_decided");
            this.shapeCursors();
            this["courseBG_" + (p + 1) + "p_"].decide();
            trace("p" + (p + 1) + " decided course " + this.page(p) + " options " + this.options[p].join(",") + " tone " + this.tones[p]);
            return;
        }
        this.cursorState[p] = "secret_decided";
        c.gotoAndPlay(c.type + "_secret_decided");
        if (index == 0) return this.back();
        this.state[p] = index == 1 ? "session" : "tone";
        this[(index == 1 ? "option_" : "toneChange_") + (p + 1) + "p_"].open();
    }

    // The back board: both players go back to the list.
    // ponytail: the prototype has no list yet; it starts the course select again.
    function back() {
        trace("back to the list");
        this.started = false;
    }

    // A panel slid out: its player's cursor is back on the boards.
    function panelClosed(p) {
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
        if (don) panel.decide();
        else if (left) panel.move(-1);
        else if (right) panel.move(1);
    }

    // Timeline calls on the root clip: nothing to do.
    function Startup(label) {}
    function FinishTween(label) {}
}

// The course select clip: tells the root when the row has slid open for oni.
class GreenCourseRow extends MovieClip {
    function FinishTween(label) {
        if (label == "option_ok_mania_open_end") this._parent.maniaOpened();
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
        this.icon._visible = false; // ponytail: crowns and cup icons need player data
        this.dressFace(this.body_top, c);
        this.dressFace(this.body_back, c + 4);
        this.body_top._visible = true;
        this.body_back._visible = false;
    }

    function dressFace(face, page) {
        var stars = SONG.stars[page];
        face.crown._visible = false;
        if (stars > 0) face.gotoAndStop("_" + stars);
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
    var values; var row; var busy; var closed; var player; var saved;

    function setup(p, saved) {
        this.player = p;
        this.saved = saved;
        this.values = copy(saved);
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

    function label(i, value) { return SESSION_ITEMS[i][value]; }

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
            for (var i = 0; i < this.values.length; i++) this.saved[i] = this.values[i];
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
        var count = SESSION_ITEMS[this.row].length;
        var item = this.frame_["item" + this.row + "_"];
        item.gotoAndPlay(step < 0 ? "左カツ" : "右カツ");
        item.out_.gotoAndStop(this.label(this.row, this.values[this.row]));
        this.values[this.row] = (this.values[this.row] + step + count) % count;
        item.in_.gotoAndStop(this.label(this.row, this.values[this.row]));
        this.frame_["icon" + this.row + "_"].gotoAndStop(this.label(this.row, this.values[this.row]));
        this.busy = true;
        trace("voice option " + this.label(this.row, this.values[this.row]));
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
// ponytail: the sound names are fill slots the engine draws; blank until it does.
class GreenTonePanel extends MovieClip {
    var index; var busy; var closed; var player;

    function setup(p, index) {
        this.player = p;
        this.index = index;
        this.busy = false;
        this.closed = false;
        this._visible = false;
        this.frame_.player_.gotoAndStop(p == 0 ? "1P" : "2P");
        this.frame_.cursor_._visible = false;
        this.frame_.cursor_.stop();
        this.frame_.tone_.gotoAndStop(1); // the sound selector rests on its first frame
        this.number(this.frame_.number_.numerator0, this.frame_.number_.numerator1, index + 1);
        this.number(this.frame_.number_.denominator1, this.frame_.number_.denominator0, TONE_COUNT);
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
        this.busy = true;
        this.frame_.tone_.gotoAndPlay(step < 0 ? "左カツ" : "右カツ");
        this.index = (this.index + step + TONE_COUNT) % TONE_COUNT;
        this.number(this.frame_.number_.numerator0, this.frame_.number_.numerator1, this.index + 1);
        trace("se tone preview " + this.index);
    }

    function decide() {
        this._parent.tones[this.player] = this.index;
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

// Clips whose timelines call Startup / FinishTween with nothing for us to do there.
class GreenQuiet extends MovieClip {
    function Startup(label) {}
    function FinishTween(label) {}
}

Object.registerClass("Main", GreenSongSelect);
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
Object.registerClass("CoursePanel", GreenQuiet);
Object.registerClass("ModeTitle[Cource]", GreenQuiet);
Object.registerClass("CourseBoardBase[Easy]", GreenQuiet);
Object.registerClass("CourseBoardBase[Normal]", GreenQuiet);
Object.registerClass("CourseBoardBase[Hard]", GreenQuiet);
Object.registerClass("CourseBoardBase[Mania]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Easy]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Normal]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Hard]", GreenQuiet);
Object.registerClass("CourseBoardBase[Course_Mania]", GreenQuiet);
