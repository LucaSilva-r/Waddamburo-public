// Nijiiro's entry, our own code on the installed movies (NijiiroEntryRewrite puts the game's small movies into the main
// one's clips and this script on its root). At home it opens on "who's playing?" in the game's outfit window, one for
// each drum: the row of outfit icons shows the accounts (seat.*, chosen by the engine's player setup). Then the
// Don-chans step onto their stands, the mode boards come in, and guests get the outfit window the game gives them.
// Times are in ticks, 60 a second (the game's own script counts 120).
// Keys: player 1 A (left ka), S (right ka), Z (don); player 2 D, F, C.
stop();

var LEFT = [65, 68];
var RIGHT = [83, 70];
var DON = [90, 67];
var LOOKS = ["don", "cool", "cute", "joke", "choice"]; // the outfit icons, and their voices
var LOOK_VOICES = [undefined, "costume_kakkoii", "costume_kawaii", "costume_omoshiroi", "costume_random"];
var ICONS = 5;
var ORDER = [8, 6, 4, 2, 1, 3, 5, 7]; // the boards' clips from the top; the fifth is the middle one
var MIDDLE = 4;
var MODES = {ai: "ai", enso: "normal", dani: "dan"}; // the boards' names, and the engine's
var FOCUS = {ai: "focus_ai_loop", enso: "focus_enso_loop", dani: "focus_danidojo_loop"};

var SMOKE_TIME = 14; // the cloud covers Don-chan while his looks change
var DECIDE_TIME = 45; // a choice blinks before its window goes
var FADE_TIME = 12;
var BOARDS_INSIDE = 36; // the boards around the middle one come after it
var BOARDS_INPUT = 90;
var OUT_TIME = 45; // Don-chan leaves his stand for the outfit window
var OUTFIT_INPUT = 60;
var OUTFIT_VOICE = 30;
var LOOK_VOICE = 30; // at rest before an outfit's name is said
var LEAVE_TIME = 60;
var DRESSED_TIME = 90;

var root = this;
var state = "start";
var ticks = 0;
var held = [0, 0];
var wins = [];
var modes = [];
var cur = 0;
var moving = 0;
var voiceIn = 0;
var chosen;
var dressed = [false, false]; // in before the other one joined from the songs: no new outfit

function joined(p) { return Wd.get("player.joined", p + 1) == true; }
function both() { return joined(0) && joined(1); }
function play(name, p) { Wd.request("sound.play", name, p == undefined ? undefined : p + 1); }
function se(name) { play("se_common_v12a/" + name); }
function say(name) { play("voice_entry_v12a/" + name); }
// Which take of a sound a player's side has: the middle one alone, else the left or the right.
function sideOf(p, two) { return !two ? "_c" : p == 0 ? "_l" : "_r"; }
function motion(p, once, loop) { Wd.request("don.motion", once, loop, p + 1); }
function enter(next) {
    state = next;
    ticks = 0;
}
function run(clip, label) {
    clip.gotoAndPlay(label);
    clip.seen = undefined;
}
function still(clip) {
    var rests = clip.seen == clip._currentframe;
    clip.seen = clip._currentframe;
    return rests;
}
function pressed(p, codes, bit) {
    var down = Key.isDown(codes[p]);
    var was = (held[p] & bit) != 0;
    held[p] = down ? held[p] | bit : held[p] & ~bit;
    return down && !was;
}

// ---- The windows: who's playing?, then the guests' outfits. ----

function makeWindow(p) {
    var n = p + 1;
    var w = {p: p, open: false, smoke: 0};
    w.base = root.setting_base_instance["settingbase_" + n + "p_instance"];
    w.panel = root.cosutume_select_instance["costume_" + n + "p_instance"];
    w.board = w.panel.board_instance;
    w.row = w.board.select_instance;
    w.don = w.base.board_instance["don" + n + "p"];
    w.message = w.base.board_instance.message_instance;
    w.step = w.row.icon_instance_2._x - w.row.icon_instance_1._x;
    w.mid = w.row.icon_instance_3._x;
    w.arrowGap = w.mid - 2 * w.step - w.row.arrow_l_instance._x;
    w.card = w.row.createEmptyMovieClip("seat" + n + "card", 200);
    w.card._x = w.mid;
    w.card._y = w.row.icon_instance_3._y - 232;
    w.card._visible = false;
    closed(w);
    return w;
}
function closed(w) {
    w.open = false;
    w.base._visible = w.panel._visible = false;
    w.base.gotoAndStop("init");
    w.panel.gotoAndStop("init");
}

// kind: "seat" (the accounts) or "outfit".
function openWindow(w, kind) {
    w.open = true;
    w.kind = kind;
    w.pick = 0;
    w.first = 0;
    w.count = kind == "outfit" ? LOOKS.length : 0;
    w.done = false;
    w.isCard = false;
    w.who = w.code = undefined;
    w.rest = 0;
    w.smoke = 0;
    w.base._visible = w.panel._visible = true;
    w.base.gotoAndPlay("fade_in");
    w.panel.gotoAndPlay("fade_in");
    w.board.smoke_instance._visible = false;
    w.don._visible = true;
    motion(w.p, undefined, "normal");
    choosing(w);
}
function closeWindow(w) {
    if (!w.open) return;
    w.open = false;
    w.base.gotoAndPlay("fade_out");
    w.panel.gotoAndPlay("fade_out");
}
// The window takes a choice (again).
function choosing(w) {
    w.done = false;
    w.don.gotoAndPlay("inpt");
    w.message.gotoAndStop("init");
    w.row._alpha = 100;
    var guide = w.board.guide_instance;
    guide._visible = true;
    guide.gotoAndPlay("fadein");
    guide.main.gotoAndStop("s_menfuchi_kr");
    title(w, w.kind == "outfit" ? Wd.word("costume_select") : Wd.get("seat.heading", w.p + 1));
    drawRow(w);
}
function title(w, text) {
    if (text == undefined) text = "";
    if (w.title == text) return;
    w.title = text;
    w.board.text_title.text = text;
}
function guideWords(w) {
    var main = w.board.guide_instance.main;
    main.select_instance.text_guide_instance.text_guide.text = Wd.word("select");
    main.decide_instance.text_guide_instance.text_guide.text = Wd.word("decide");
}
// The icons: five of the choices, the chosen one among them; fewer stand together in the middle.
function drawRow(w) {
    var shown = Math.min(ICONS, w.count);
    if (w.pick < w.first) w.first = w.pick;
    if (w.pick > w.first + ICONS - 1) w.first = w.pick - ICONS + 1;
    w.first = Math.max(0, Math.min(w.first, w.count - shown));
    for (var i = 0; i < ICONS; i++) {
        var icon = w.row["icon_instance_" + (i + 1)];
        var k = w.first + i;
        icon._visible = i < shown;
        if (i >= shown) continue;
        icon._x = w.mid + (i - (shown - 1) / 2) * w.step;
        icon.gotoAndStop(w.kind == "outfit" ? LOOKS[k] : "don");
        var on = k == w.pick;
        icon.cursor_instance.gotoAndStop(on ? "cursor_on" : "cursor_off");
        icon.cursor_instance.cursor_anim_instance.gotoAndPlay("loop");
        icon.blink_instance.gotoAndPlay("loop");
        icon.blink_instance._visible = on;
        for (var t = 0; t < 24; t++) if (icon["seatpic" + t] != undefined) icon["seatpic" + t]._visible = false;
        if (w.kind == "outfit" || Wd.get("seat.picks.kind", k) == "guest") continue;
        if (icon["seatpic" + k] == undefined) icon.createEmptyMovieClip("seatpic" + k, 100 + k);
        icon["seatpic" + k]._visible = true;
    }
    var half = (shown - 1) / 2 * w.step + w.arrowGap;
    var wraps = w.kind == "seat" && w.count > 1;
    arrow(w.row.arrow_l_instance, w.mid - half, wraps || w.pick > 0);
    arrow(w.row.arrow_r_instance, w.mid + half, wraps || w.pick < w.count - 1);
}
function arrow(clip, x, on) {
    clip._x = x;
    if (on && !clip._visible) clip.gotoAndPlay("arrow_on");
    clip._visible = on;
}
// The smoke goes up and Don-chan (or the card with the code) is another one when it clears.
function puff(w, silent) {
    w.board.smoke_instance._visible = true;
    w.board.smoke_instance.gotoAndPlay("smoke_in");
    w.smoke = SMOKE_TIME;
    if (!silent) se("costume_change" + sideOf(w.p, wins[1 - w.p].open));
}
function dressCard(w) {
    w.don._visible = !w.isCard;
    w.card._visible = w.isCard;
}
// Chosen: the icon blinks, then the row goes; the other player may still be choosing.
function decided(w) {
    w.done = true;
    w.doneTicks = 0;
    w.waiting = false;
    var icon = w.row["icon_instance_" + (w.pick - w.first + 1)];
    icon.cursor_instance.cursor_anim_instance.gotoAndPlay("decide");
    icon.blink_instance.gotoAndPlay("decide");
    title(w, "");
    w.board.guide_instance.gotoAndPlay("fadeout");
    w.don.gotoAndPlay("select");
    motion(w.p, "full_gage", "result_clear_loop");
}
function waits(w) {
    play("voice_common_v12a/costume_decide_1" + sideOf(w.p, true));
    w.waiting = true; // (the cloud comes when the row has gone)
}
// Everybody has chosen.
function allDecided() {
    var two = wins[0].open && wins[1].open;
    for (var p = 0; p < 2; p++) {
        var w = wins[p];
        if (!w.open) continue;
        if (!w.done) decided(w);
        w.waiting = false;
        w.message.gotoAndStop("init");
        w.don.gotoAndPlay("select_all");
        motion(p, "full_combo", "select_loop");
    }
    play("voice_common_v12a/costume_decide" + (two || wins[0].open ? "_c" : "_r"));
}
function tickWindow(w) {
    if (!w.open) return;
    guideWords(w);
    if (w.smoke > 0 && --w.smoke == 0) {
        w.board.smoke_instance.gotoAndPlay("smoke_out");
        dressCard(w);
    }
    // (Its icons stand where this script put them: the row's own fade no longer reaches them.)
    if (!w.done) return;
    if (++w.doneTicks > DECIDE_TIME) w.row._alpha = Math.max(0, w.row._alpha - 10);
    if (w.waiting && w.row._alpha == 0) {
        w.waiting = false;
        w.message.text_message_instance.text_message.text = Wd.word("wait_a_minutes");
        w.message.gotoAndPlay("fade_in");
    }
}

// ---- Who's playing? ----

function openSeats() {
    enter("seats");
    Wd.request("entry.music", "bgm_entry_v12a/nameentry_loop");
    for (var p = 0; p < 2; p++) {
        dressed[p] = false;
        root["don_" + (p + 1) + "p"]._visible = false;
    }
    guideOff();
    tickSeats();
    for (var q = 0; q < 2; q++) dressed[q] = Wd.get("seat.ready", q + 1) == true;
}
function tickSeats() {
    for (var p = 0; p < 2; p++) {
        var w = wins[p];
        var seated = Wd.get("seat.waiting", p + 1) != true;
        if (!seated) continue;
        var fresh = !w.open;
        if (fresh) {
            openWindow(w, "seat");
            if (ticks > 0) play("ui.don", p);
        }
        var pick = Wd.get("seat.pick", p + 1);
        var count = Wd.get("seat.picks");
        var kind = Wd.get("seat.choice", p + 1);
        var who = kind + "/" + Wd.get("seat.label", p + 1);
        var ready = Wd.get("seat.ready", p + 1) == true;
        var code = Wd.get("seat.code", p + 1);
        var isCard = kind == "code" || kind == "signIn"; // (the card with the code, in place of a Don-chan)
        if (pick != w.pick || count != w.count) {
            if (!fresh && count == w.count) play("ui.ka", p);
            w.pick = pick;
            w.count = count;
            drawRow(w);
        }
        if (who != w.who) {
            w.who = who;
            w.isCard = isCard;
            if (fresh) dressCard(w);
            else puff(w);
        }
        if (code != w.code) {
            if (code != undefined && !fresh) play("ui.don", p);
            w.code = code;
        }
        if (ready != w.done) {
            if (ready) {
                if (!fresh) se("don_big");
                decided(w);
                waits(w);
            } else {
                play("ui.ka", p);
                choosing(w);
                motion(p, undefined, "normal");
            }
        }
        if (!w.done) title(w, Wd.get("seat.heading", p + 1));
    }
}
function closeSeats() {
    enter("closing");
    // Whoever started on their own had no turn to show their choice.
    for (var p = 0; p < 2; p++) if (wins[p].open && !joined(p)) closeWindow(wins[p]);
    for (var q = 0; q < 2; q++) if (wins[q].open && !wins[q].done) se("don_big");
    allDecided();
}

// ---- The mode boards. ----

function boardAt(k) { return root.mode_select_instance.mode_select_list_instance["kanban_" + ORDER[k]]; }
function readModes() {
    var before = modes.join();
    var kept = modes[cur];
    modes = [];
    if (Wd.get("entry.battle") == true) modes.push("ai");
    modes.push("enso");
    if (Wd.get("entry.dan") == true) modes.push("dani");
    for (var i = 0; i < modes.length; i++) if (modes[i] == (kept == undefined ? "enso" : kept)) cur = i;
    if (modes[cur] == undefined) cur = modes.length - 1;
    return modes.join() != before;
}
function dressBoards() {
    for (var k = 0; k < ORDER.length; k++) {
        var clip = boardAt(k);
        var mode = modes[cur + k - MIDDLE];
        clip._visible = mode != undefined;
        if (mode == undefined) continue;
        var b = clip.board_main_instance;
        b.board_bg_top_instance.gotoAndStop(mode);
        b.board_bg_center_instance.gotoAndStop(mode);
        b.board_bg_bottom_instance.gotoAndStop(mode);
        b.board_chara_l_instance.gotoAndStop(mode);
        b.board_chara_r_instance.gotoAndStop(mode);
        b.board_chara_r_instance.chara_year_instance.text_year.text = Wd.word("mode_select_dani_sub");
        b.text_title_instance.gotoAndStop(mode);
        b.text_title_instance.text_instance_1.text_title.text = Wd.word("mode_select_" + mode);
        b.text_title_instance.text_instance_2.text_title.text = Wd.word("mode_select_" + mode);
        b.text_info_instance.text_info.text = Wd.word("mode_select_comment_" + mode);
        var small = Wd.word("mode_select_small_" + mode);
        b.text_info_instance.text_info_small.text = small == undefined ? "" : small;
        b.board_icon_instance.gotoAndStop(mode == "enso" ? "none" : "only_1");
        b.board_icon_instance.language_only1P.gotoAndStop(Wd.get("app.language") == "ja" ? "jpn" : "en_us");
        b.board_tiral_instance.gotoAndStop("none");
        b.banner_instance._visible = false;
    }
}
function openBoards() {
    enter("boards");
    Wd.request("entry.music", "bgm_entry_v12a/primal_loop");
    chosen = undefined;
    moving = 0;
    voiceIn = 0;
    cur = 0;
    modes = [];
    readModes();
    for (var k = 0; k < ORDER.length; k++) {
        boardAt(k).gotoAndStop("start");
        boardAt(k).board_main_instance.gotoAndStop("init");
    }
    root.mode_select_instance._visible = true;
    run(root.mode_select_instance.mode_select_list_instance, "in");
    for (var p = 0; p < 2; p++) {
        var stand = root["don_" + (p + 1) + "p"];
        stand._visible = joined(p);
        if (!joined(p)) continue;
        stand.gotoAndPlay("framein");
        motion(p, "entry_in", "select_loop");
    }
    say("entry_join" + (both() ? "_c" : sideOf(joined(0) ? 0 : 1, true)));
}
function tickBoards() {
    var middle = boardAt(MIDDLE).board_main_instance;
    if (ticks == 1) { // (the boards' clips are new after "start")
        run(middle, "in");
        dressBoards();
    }
    if (ticks == BOARDS_INSIDE) {
        for (var k = 0; k < ORDER.length; k++) if (k != MIDDLE) run(boardAt(k).board_main_instance, "inside");
        dressBoards();
        guideOn();
    }
    if (ticks == BOARDS_INPUT) {
        say("mode_choose");
        voiceIn = 120;
    }
    if (voiceIn > 0 && --voiceIn == 0) say(FOCUS[modes[cur]]);
    var list = root.mode_select_instance.mode_select_list_instance;
    if (moving == 1 && still(list)) {
        // In place: the list goes back under the new boards, and the middle one opens.
        if (this.up) cur--;
        list.gotoAndStop("wait");
        for (var i = 0; i < ORDER.length; i++) boardAt(i).board_main_instance.gotoAndStop("off");
        run(middle, "select_on");
        dressBoards();
        moving = 2;
    } else if (moving == 2 && still(middle)) {
        moving = 0;
        voiceIn = 30;
    }
}
function free() { return state == "boards" && ticks >= BOARDS_INPUT && moving == 0; }
var up = false;
function step(way, p) {
    if (!free() || modes[cur + way] == undefined) return;
    play("ui.ka", p);
    voiceIn = 0;
    var list = root.mode_select_instance.mode_select_list_instance;
    this.up = way < 0;
    if (way > 0) {
        cur++;
        for (var i = 0; i < ORDER.length; i++) boardAt(i).board_main_instance.gotoAndStop("off");
    }
    boardAt(way > 0 ? MIDDLE - 1 : MIDDLE).board_main_instance.gotoAndPlay("select_off");
    dressBoards();
    run(list, way > 0 ? "list_anim_down" : "list_anim_up");
    moving = 1;
}
function decide(p) {
    if (!free()) return;
    chosen = modes[cur];
    enter("chosen");
    se("don_big");
    play("voice_common_v12a/glad_c");
    run(boardAt(MIDDLE).board_main_instance, "choose");
    dressBoards();
    for (var q = 0; q < 2; q++) if (joined(q)) {
        root["don_" + (q + 1) + "p"].gotoAndPlay("mode_select");
        motion(q, "full_combo", "select_loop");
    }
}
function boardsAway() {
    for (var k = 0; k < ORDER.length; k++) boardAt(k).gotoAndPlay("finish");
    guideOff();
}
function guideOn() {
    var guide = root.controlguide_instance;
    var many = modes.length > 1;
    guide._visible = true;
    guide.gotoAndPlay("start");
    guide.main.gotoAndStop("default");
    guide.main.large_base.text_title.text_title.text = Wd.word("guide_title");
    guide.main.taiko_small.gotoAndStop(many ? "all" : "decide");
    guide.main.taiko_large.gotoAndStop(many ? "all" : "decide");
    guide.main.taiko_small.all.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_small.decide.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_large.decide.guide_text_instance.text_guide.text = Wd.word("decide");
    root.guiding = true;
}
function guideOff() {
    if (root.guiding) root.controlguide_instance.gotoAndPlay("end");
    root.guiding = false;
}

// ---- The guests' outfits. ----

function needsOutfit(p) { return joined(p) && !dressed[p] && Wd.get("player.guest", p + 1) == true; }
function openOutfits() {
    enter("outfits");
    Wd.request("entry.music", "bgm_entry_v12a/nameentry_loop");
    for (var p = 0; p < 2; p++) {
        root["don_" + (p + 1) + "p"]._visible = false;
        if (!joined(p)) continue;
        openWindow(wins[p], "outfit");
        if (needsOutfit(p)) continue;
        // Nothing to choose: they wait on the same stand.
        wins[p].done = true;
        wins[p].doneTicks = DECIDE_TIME;
        wins[p].row._alpha = 0;
        wins[p].board.guide_instance._visible = false;
        title(wins[p], "");
        waits(wins[p]);
    }
}
function tickOutfits() {
    if (ticks == OUTFIT_VOICE) say("costume_choose");
    var left = 0;
    for (var p = 0; p < 2; p++) {
        var w = wins[p];
        if (!w.open || w.done) continue;
        left++;
        if (++w.rest == LOOK_VOICE && LOOK_VOICES[w.pick] != undefined) say(LOOK_VOICES[w.pick] + sideOf(p, both()));
    }
    if (left > 0) return;
    allDecided();
    enter("dressed");
}
function pickOutfit(w, to) {
    if (state != "outfits" || ticks < OUTFIT_INPUT || w.done || to < 0 || to > LOOKS.length - 1 || to == w.pick) return;
    play("ui.ka", w.p);
    w.pick = to;
    w.rest = 0;
    drawRow(w);
    Wd.request("costume.preset", to, w.p + 1);
    puff(w);
}
function takeOutfit(w) {
    if (state != "outfits" || ticks < OUTFIT_INPUT || w.done) return;
    se("don_big");
    decided(w);
    if (wins[1 - w.p].open && !wins[1 - w.p].done) waits(w);
}

// ---- The way out, the free side's call, and the hits. ----

function outfitsOrGo() {
    if (needsOutfit(0) || needsOutfit(1)) openOutfits();
    else go();
}
function go() {
    var mode = chosen == undefined ? "normal" : MODES[chosen];
    if (Wd.request("session.start", mode)) return enter("gone");
    play("ui.error");
    for (var p = 0; p < 2; p++) closeWindow(wins[p]);
    openBoards();
}
function invite() {
    for (var p = 0; p < 2; p++) {
        var cloud = root["credit_side_instance_" + (p + 1)];
        var calls = state == "seats" ? Wd.get("seat.waiting", p + 1) == true && Wd.get("seat.next") != "songs"
            : state == "boards" && !joined(p);
        if (calls && !cloud._visible) cloud.gotoAndPlay("main");
        cloud._visible = calls;
        if (!calls) continue;
        var all = cloud.attract_credit_instance.credit_all_instance;
        all.text_player_instance.text_player.text = Wd.word("credit_play_2p");
        all.text_credit_instance.text_credit.text = Wd.word("credit_freeplay");
    }
}
function plates() {
    for (var p = 0; p < 2; p++) {
        var w = wins[p];
        root["nameplate_instance_" + (p + 1)]._visible = w.open ? !w.isCard || w.kind == "outfit" : joined(p) && state != "wait" && state != "seats";
    }
}
// A hit of a drum: -1 and 1 its rims, 0 its middle. (Who's playing? reads the drums itself.)
function hit(p, way) {
    if (state == "outfits") {
        if (!wins[p].open) return;
        if (way == 0) takeOutfit(wins[p]);
        else pickOutfit(wins[p], wins[p].pick + way);
    } else if (free()) {
        if (!joined(p)) Wd.request("player.join", p + 1);
        else if (way == 0) decide(p);
        else step(way, p);
    }
}

this.onEnterFrame = function() {
    if (state == "start") {
        if (Wd.get("entry.setup") == undefined) return;
        Wd.request("drum.sounds", false);
        wins = [makeWindow(0), makeWindow(1)];
        root.donwait_instance._visible = false;
        root.mode_select_instance._visible = false;
        root.controlguide_instance._visible = false;
        for (var i = 1; i <= 2; i++) root["don_" + i + "p"]._visible = root["credit_side_instance_" + i]._visible = false;
        enter("wait");
    }
    ticks++;
    var open = Wd.get("entry.setup") == true;
    for (var p = 0; p < 2; p++) {
        var l = pressed(p, LEFT, 1);
        var r = pressed(p, RIGHT, 2);
        var d = pressed(p, DON, 4);
        if (l != r) hit(p, l ? -1 : 1);
        else if (d) hit(p, 0);
    }
    if (state == "wait") {
        if (ticks == 12) root.entrybg_instance.gotoAndPlay("start");
        if (ticks > 12) {
            if (open) openSeats();
            // (Back from the songs the players are in at once, before the engine has said which modes there are.)
            else if ((joined(0) || joined(1)) && Wd.get("entry.dan") != undefined) openBoards();
        }
    } else if (state == "seats") {
        if (open) tickSeats();
        else closeSeats();
    } else if (state == "closing") {
        var songs = Wd.get("seat.next") == "songs";
        if (ticks == DECIDE_TIME) for (var c = 0; c < 2; c++) closeWindow(wins[c]);
        if (ticks == DECIDE_TIME + FADE_TIME) {
            if (songs) outfitsOrGo();
            else openBoards();
        }
    } else if (state == "boards") {
        if (open) {
            boardsAway();
            for (var o = 0; o < 2; o++) if (joined(o)) root["don_" + (o + 1) + "p"].gotoAndPlay("out");
            enter("reseat");
        } else tickBoards();
    } else if (state == "reseat") {
        if (ticks == 20) openSeats();
    } else if (state == "chosen") {
        if (ticks == 30) boardsAway();
        if (ticks == 40 && (needsOutfit(0) || needsOutfit(1)))
            for (var s = 0; s < 2; s++) if (joined(s)) {
                root["don_" + (s + 1) + "p"].gotoAndPlay("out");
                motion(s, undefined, "normal");
            }
        if (ticks == 40 + OUT_TIME) outfitsOrGo();
    } else if (state == "outfits") tickOutfits();
    else if (state == "dressed" && ticks == DRESSED_TIME) go();
    for (var w = 0; w < 2; w++) tickWindow(wins[w]);
    invite();
    plates();
};

Wd.on("entry.back", function() {
    if (!free()) return;
    Wd.request("entry.consumeBack");
    if (Wd.request("seat.choose")) play("ui.cancel");
});

// The mouse or a finger: a tap on an icon goes to it, on the chosen one takes it; the boards also take a pull and the
// wheel.
function tapWindow(w, x, y) {
    if (!w.open || w.done || !w.base.board_instance.hitTest(x, y)) return false;
    var seat = w.kind == "seat";
    for (var i = 0; i < ICONS; i++) {
        var icon = w.row["icon_instance_" + (i + 1)];
        if (!icon._visible || Math.abs(w.row._xmouse - icon._x) > w.step / 2 || Math.abs(w.row._ymouse - icon._y) > w.step / 2) continue;
        var to = w.first + i;
        if (to == w.pick) press(w, 0);
        else if (seat) for (var n = Math.abs(to - w.pick), way = to < w.pick ? -1 : 1; n > 0; n--) press(w, way);
        else pickOutfit(w, to);
        return true;
    }
    if (Math.abs(w.row._ymouse - w.row.icon_instance_3._y) < w.step / 2) press(w, w.row._xmouse < w.mid ? -1 : 1);
    else press(w, 0);
    return true;
}
function press(w, way) {
    if (w.kind != "seat") hit(w.p, way);
    else Wd.request("seat.press", w.p + 1, way < 0 ? "left" : way > 0 ? "right" : "don");
}
var pointer = new Object();
pointer.onMouseDown = function() {
    this.x = root._xmouse;
    this.y = root._ymouse;
    this.down = true;
};
pointer.onMouseUp = function() {
    if (!this.down) return;
    this.down = false;
    var x = root._xmouse;
    var y = root._ymouse;
    var pulled = y - this.y;
    var first = joined(0) ? 0 : 1;
    if (Math.abs(pulled) > 60) {
        if (free()) step(pulled < 0 ? 1 : -1, first);
        return;
    }
    if (state == "seats" || state == "outfits") {
        if (tapWindow(wins[0], x, y) || tapWindow(wins[1], x, y)) return;
    }
    for (var p = 0; p < 2; p++) {
        var cloud = root["credit_side_instance_" + (p + 1)];
        if (!cloud._visible || !cloud.hitTest(x, y)) continue;
        if (state == "seats") Wd.request("seat.press", p + 1, "don");
        else hit(p, 0);
        return;
    }
    if (!free()) return;
    if (boardAt(MIDDLE).hitTest(x, y)) decide(first);
    else if (Math.abs(x - 960) < 560) step(y < root.mode_select_instance._y ? -1 : 1, first);
};
pointer.onMouseLeave = function() { this.down = false; };
pointer.onMouseWheel = function(delta) { if (delta != 0) step(delta < 0 ? 1 : -1, joined(0) ? 0 : 1); };
Mouse.addListener(pointer);
