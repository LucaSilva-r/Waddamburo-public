// Green's song select, our own code on the installed song_select.lm (MovieRescript: the movie's code is off, its
// timelines and their stop()/label callbacks stay). Prototype: the course select alone, both players.
// Keys as the movie polls them: player 1 A (left ka), S (right ka), Z (don); player 2 D, F, C.
// A decided cursor plays its decided animation and hides (the game's own behaviour); the course glow shows the choice.

// Constants on _global: a class's methods don't see this script's own variables.
_global.LEFT = [65, 68];
_global.RIGHT = [83, 70];
_global.DON = [90, 67];
_global.COURSES = ["easy", "normal", "hard", "mania"];
_global.MOVE_TIME = 5; // frames a cursor takes to the next board
_global.MANIA_BUMPS = 10; // right ka at the last board before oni opens
// ponytail: a made-up song until the engine gives the selected one (stars per course, ura in 4-7, 0 = none).
_global.SONG = {stars: [3, 5, 7, 9, 0, 0, 0, 10]};

class GreenSongSelect extends MovieClip {
    var held; var cursor; var decided; var moving; var from; var to; var bumps; var maniaOpen; var started;

    function onEnterFrame() {
        if (!this.started) this.begin();
        for (var p = 0; p < 2; p++) this.player(p);
    }

    function begin() {
        this.started = true;
        this.held = [0, 0];
        this.cursor = [1, 1]; // on normal
        this.decided = [false, false];
        this.moving = [0, 0];
        this.from = [0, 0];
        this.to = [0, 0];
        this.bumps = [0, 0];
        this.maniaOpen = false;
        this.gotoAndStop("course");
        // The list's and the by-difficulty scene's clips stay out of the course select.
        this.genreSelect_._visible = this.cursor_._visible = this.courseStar_._visible = false;
        this.coursestarView_._visible = this.scoreView_._visible = this.rankingView_._visible = false;
        this.option_1p_._visible = this.option_2p_._visible = false;
        this.toneChange_1p_._visible = this.toneChange_2p_._visible = false;
        this.coursePanel_.gotoAndPlay("大オープン");
        var cs = this.courseSelect_;
        cs.gotoAndStop("option_ok");
        cs._visible = true;
        for (var i = 0; i < 4; i++) this.dressBoard(cs["board_course" + i], i);
        cs.board_course3._visible = false;
        cs.board_setting0.gotoAndStop("back_to_musicselect");
        cs.board_setting1.gotoAndStop("session");
        cs.board_setting2.gotoAndStop("tone");
        for (var p = 0; p < 2; p++) {
            var c = this.cursorClip(p);
            c._visible = true;
            c._x = this.boardX(this.cursor[p]);
            this.glow(p, "カーソルオン");
        }
        this.shapeCursors();
    }

    // The half (duet) shape only while both players are undecided on the same board; the whole (solo) shape otherwise.
    // A decided cursor keeps the shape it had.
    function shapeCursors() {
        var shared = !this.decided[0] && !this.decided[1] && this.cursor[0] == this.cursor[1];
        for (var p = 0; p < 2; p++) {
            if (this.decided[p]) continue;
            var type = shared ? "duet" : "solo";
            var c = this.cursorClip(p);
            if (c.type == type) continue;
            c.type = type;
            c.gotoAndPlay(type + "_undecided");
            c.border.gotoAndStop(type + "_course");
            c.effect.body.gotoAndStop(type + "_course");
        }
    }

    // A course board for SONG: its stars, oni or ura face, no crowns or cup icons (no player data yet).
    function dressBoard(board, course) {
        board.gotoAndStop("top");
        board.light._visible = false;
        board.icon._visible = false;
        board.body_back._visible = false;
        var top = board.body_top;
        top._visible = true;
        top.crown._visible = false;
        if (SONG.stars[course] > 0) top.gotoAndStop("_" + SONG.stars[course]);
        top.mania._visible = true;
        top.extreme._visible = false;
        top.dark._visible = SONG.stars[course] == 0;
    }

    function cursorClip(p) { return this.courseSelect_["cursor_" + (p + 1) + "p_"]; }

    function boardX(course) { return this.courseSelect_["board_course" + course]._x; }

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
        var c = this.cursorClip(p);
        // On its board, every frame: the boards slide when oni opens.
        var target = this.boardX(this.cursor[p]);
        if (this.moving[p] > 0) {
            this.moving[p]--;
            var t = 1 - this.moving[p] / MOVE_TIME;
            c._x = this.from[p] + (target - this.from[p]) * t;
            return;
        }
        c._x = target;
        if (this.decided[p]) return;
        var last = this.maniaOpen ? 3 : 2;
        if (don) {
            this.decided[p] = true;
            c.gotoAndPlay((c.type == undefined ? "solo" : c.type) + "_decided");
            this.glow(p, "難易度決定");
            this.shapeCursors();
        } else if (left && this.cursor[p] > 0) {
            this.move(p, this.cursor[p] - 1);
        } else if (right && this.cursor[p] < last) {
            this.move(p, this.cursor[p] + 1);
        } else if (right && !this.maniaOpen && ++this.bumps[p] >= MANIA_BUMPS) {
            this.openMania();
        }
    }

    function move(p, course) {
        this.bumps[p] = 0;
        this.from[p] = this.cursorClip(p)._x;
        this.cursor[p] = course;
        this.moving[p] = MOVE_TIME;
        this.shapeCursors();
        this.glow(p, "カーソルオン");
    }

    // The course glow behind a player's cursor (CourseEffect): the course's page, its bg_<course> playing one of
    // カーソルオン (cursor arrived), 開放アニメ (oni opened), 難易度決定 (decided).
    function glow(p, label) {
        var fx = this["courseBG_" + (p + 1) + "p_"];
        var course = COURSES[this.cursor[p]];
        fx._visible = true;
        fx.gotoAndStop(course);
        fx["bg_" + course].gotoAndPlay(label);
    }

    // Shared by both players: whoever opens oni opens it for the row.
    function openMania() {
        this.maniaOpen = true;
        this.bumps = [0, 0];
        this.courseSelect_.gotoAndPlay("option_ok_mania_open");
        this.courseSelect_.board_course3._visible = true;
        this.courseSelect_.board_course3.gotoAndStop("top");
        for (var p = 0; p < 2; p++) if (this.cursor[p] == 3) this.glow(p, "開放アニメ");
    }

    // The timelines' own callbacks (an animation reached its end label): nothing to wait on yet.
    function FinishTween(label) {}
}
Object.registerClass("Main", GreenSongSelect);
