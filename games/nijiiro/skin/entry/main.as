// Nijiiro's entry, our own code on the installed movies (NijiiroEntryRewrite puts the game's small movies into the main
// one's clips and this script on its root). At home it opens on "who's playing?" in the game's outfit window, one for
// each drum: the row of outfit icons shows the accounts (seat.*, chosen by the engine's player setup). Then the
// Don-chans step onto their stands, the mode boards come in, and guests get the outfit window the game gives them.
// A cabinet (the part near the end) opens on the credits, takes cards and counts down, as the game does.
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
var MODES = {ai: "ai", enso: "normal", dani: "dan", online: "online"}; // the boards' names, and the engine's
// A board's look: its colour (the movie's six: enso pink, dani blue, ai teal, collabo025 red, collabo026 purple, aprilfool
// sky) and the characters at its sides: that colour's own, or a song folder's (pair; "none": nobody).
var LOOK = {
    ai: {art: "ai", one: true}, enso: {art: "enso"}, dani: {art: "dani", one: true}, online: {art: "aprilfool", pair: "event1"},
    quick: {art: "enso", pair: "namco"}, host: {art: "collabo025", pair: "shop"}, find: {art: "ai", pair: "favorite"},
    code: {art: "collabo026", pair: "custom"}, taikonline: {art: "dani", pair: "variety"},
    room: {art: "ai", pair: "sort_select"}, refresh: {art: "aprilfool", pair: "none"}, back: {art: "collabo025", pair: "none"}
};
var FOCUS = {ai: "focus_ai_loop", enso: "focus_enso_loop", dani: "focus_danidojo_loop"};

var SMOKE_TIME = 14; // the cloud covers Don-chan while his looks change
var DECIDE_TIME = 45; // a choice blinks before its window goes
var FADE_TIME = 12;
var BOARDS_INSIDE = 36; // the boards around the middle one come after it
var BOARDS_INPUT = 90;
var SWAP_INPUT = 50; // other boards in place of these: sooner
var SWAP_TIME = 20;
var FINISH_TIME = 19;
var BLINK_TIME = 30;
// The home boards slide as Song Select's list does (its constants): one place takes the movie's own time, a longer way
// starts faster and eases in. On a cabinet they go one by one, on the movie's timeline.
var MOVE_TIME = 9;
var MAX_STEP = 0.5; // places a tick
var EASE = 5;
var HOLD_WAIT = 18; // a rim held this long scrolls
var OPEN_WAIT = 14; // from the last hit to the middle board opening
var GAP = 191; // between two closed boards; the open one keeps its neighbours at NEAR
var NEAR = 305;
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
var level = "modes"; // whose boards: modes, online (its choices), rooms (the public ones), none (the lobby movie has the screen)
var last = {}; // the board left on each level
var rooms = {}; // by its board's name: at (its place in the engine's list), title, info
var listed; // what the rooms' boards show
var inputAt = BOARDS_INPUT;
var onStand = [false, false];
var modes = [];
var cur = 0;
var moving = 0; // 1: the boards slide, 2: the middle one opens
var pos = 0; // where the list stands, in boards (on its way to cur)
var base = 0; // the board the middle clip showed when the list was laid out: the clips go round from there
var holds = []; // by clip: the board it shows
var dragging = false;
var velocity = 0;
var holding = false; // a held rim scrolls
var heldDir = 0;
var heldTicks = 0;
var waited = 0;
var openAfter = false; // chosen on the way: taken once it is open
var counted = false; // scrolled by hand: every board that passes is heard
var crossed = 0;
var voiceIn = 0;
var guiding = false;
var fading = 0; // ticks until the leaving boards are gone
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
    w.row.arrow_l_instance._visible = w.row.arrow_r_instance._visible = false;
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
function tickSmoke(w) {
    if (w.smoke <= 0 || --w.smoke > 0) return;
    w.board.smoke_instance.gotoAndPlay("smoke_out");
    dressCard(w);
}
function tickWindow(w) {
    if (!w.open) return;
    guideWords(w);
    tickSmoke(w);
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

function wrap(n) { return ((n % ORDER.length) + ORDER.length) % ORDER.length; }
function middleClip() { return boardAt(arcade ? MIDDLE : wrap(cur - base + MIDDLE)).board_main_instance; }
function boardAt(k) { return root.mode_select_instance.mode_select_list_instance["kanban_" + ORDER[k]]; }
// Online play is this screen with other boards; its engine side says where it is (lobby.*).
function levelNow() {
    if (Wd.get("lobby.page") == undefined) return "modes";
    var under = Wd.get("lobby.under");
    return under == "home" ? "online" : under == "rooms" ? "rooms" : "none";
}
// A question or a prompt of the lobby movie is up over the boards.
function covered() {
    var page = Wd.get("lobby.page");
    return page != undefined && (page != "home" && page != "rooms" || Wd.get("lobby.problem") != undefined);
}
function readModes() {
    var before = modes.join();
    var kept = modes[cur] == undefined ? last[level] : modes[cur];
    modes = [];
    if (level == "online") modes = ["quick", "host", "find", "code", "taikonline", "back"];
    else if (level == "rooms") {
        rooms = {};
        var count = Wd.get("rooms.count");
        for (var k = 0; k < count; k++) {
            var name = Wd.get("rooms.name", k);
            var host = Wd.get("rooms.host", k);
            var id = "room " + name + " " + host;
            var info = host == undefined ? "" : fill("room_host", host);
            if (Wd.get("rooms.locked", k) == true) info += "\n" + Wd.word("room_locked");
            rooms[id] = {at: k, title: name, info: info};
            modes.push(id);
        }
        modes.push("refresh", "code", "back");
    } else {
        if (Wd.get("entry.battle") == true) modes.push("ai");
        modes.push("enso");
        if (Wd.get("entry.dan") == true) modes.push("dani");
        if (!arcade && Wd.get("lobby.available") == true) modes.push("online");
        if (kept == undefined) kept = "enso";
    }
    for (var i = 0; i < modes.length; i++) if (modes[i] == kept) cur = i;
    if (modes[cur] == undefined) cur = modes.length - 1;
    return modes.join() != before;
}
function showLook(clip, art) {
    clip.gotoAndStop("enso"); // (a release may not have them all)
    clip.gotoAndStop(art);
}
function dressBoards() {
    for (var k = 0; k < ORDER.length; k++) dressBoard(k, modes[arcade ? cur + k - MIDDLE : holds[k]]);
}
function dressBoard(k, mode) {
    var clip = boardAt(k);
    clip._visible = mode != undefined;
    if (mode == undefined) return;
    var b = clip.board_main_instance;
    var room = rooms[mode];
    var look = LOOK[room == undefined ? mode : "room"];
    showLook(b.board_bg_top_instance, look.art);
    showLook(b.board_bg_center_instance, look.art);
    showLook(b.board_bg_bottom_instance, look.art);
    showLook(b.text_title_instance, look.art);
    b.board_chara_l_instance.gotoAndStop(look.art);
    b.board_chara_r_instance.gotoAndStop(look.art);
    b.board_chara_r_instance.chara_year_instance.text_year.text = Wd.word("mode_select_dani_sub");
    // The folders' characters stand in two clips of the board's this script has no other use for.
    var own = look.pair == undefined;
    b.board_chara_l_instance._visible = b.board_chara_r_instance._visible = own;
    b.board_tiral_instance.pair = b.banner_instance.pair = look.pair;
    var title = room == undefined ? Wd.word("mode_select_" + mode) : room.title;
    b.text_title_instance.text_instance_1.text_title.text = title;
    b.text_title_instance.text_instance_2.text_title.text = title;
    var info = room == undefined ? Wd.word("mode_select_comment_" + mode) : room.info;
    if (mode == "refresh" && modes[0] == mode && Wd.get("lobby.status") != undefined) info = Wd.get("lobby.status");
    b.text_info_instance.text_info.text = info;
    var small = room == undefined ? Wd.word("mode_select_small_" + mode) : undefined;
    b.text_info_instance.text_info_small.text = small == undefined ? "" : small;
    b.board_icon_instance.gotoAndStop(look.one ? "only_1" : "none");
    b.board_icon_instance.language_only1P.gotoAndStop(Wd.get("app.language") == "ja" ? "jpn" : "en_us");
}
// The folders' characters come out and go as the board's own do. (Every tick: the timeline makes these clips anew.)
function movePairs() {
    for (var k = 0; k < ORDER.length; k++) {
        var b = boardAt(k).board_main_instance;
        follow(b.board_tiral_instance, b.board_chara_l_instance);
        follow(b.banner_instance, b.board_chara_r_instance);
    }
}
function follow(clip, other) {
    clip._visible = clip.pair != undefined;
    if (!clip._visible) return;
    clip.main.gotoAndStop(clip.pair);
    clip._x = other._x;
    clip._y = other._y;
    clip._alpha = other._alpha;
}
// The Don-chans step onto their stands, and the boards come.
function openStage() {
    Wd.request("entry.music", "bgm_entry_v12a/primal_loop");
    for (var p = 0; p < 2; p++) {
        onStand[p] = false;
        root["don_" + (p + 1) + "p"]._visible = false;
        if (joined(p)) stepUp(p);
    }
    play("voice_common_v12a/entry_join" + (both() ? "_c" : sideOf(joined(0) ? 0 : 1, true)));
    level = levelNow();
    last = level == "online" ? {online: "taikonline"} : {}; // (only TaikOnline's screen comes back to these; a song, to the room)
    openBoards(BOARDS_INPUT);
}
function stepUp(p) {
    var stand = root["don_" + (p + 1) + "p"];
    stand._visible = onStand[p] = true;
    stand.gotoAndPlay("framein");
    motion(p, "entry_in", "select_loop");
}
// Online the other drum is the room's other player: they come and go.
function watchPartner() {
    if (level == "modes") return;
    for (var p = 0; p < 2; p++) {
        if (joined(p) == onStand[p]) continue;
        if (joined(p)) {
            stepUp(p);
            play("voice_common_v12a/entry_join" + sideOf(p, true));
        } else {
            onStand[p] = false;
            root["don_" + (p + 1) + "p"].gotoAndPlay("out");
        }
    }
}
function openBoards(input) {
    chosen = undefined;
    moving = 0;
    voiceIn = 0;
    cur = 0;
    modes = [];
    listed = undefined;
    inputAt = input;
    if (level == "none") {
        root.mode_select_instance._visible = false;
        return enter("away");
    }
    enter("boards");
    readModes();
    layBoards();
    for (var k = 0; k < ORDER.length; k++) {
        boardAt(k).gotoAndStop("start");
        boardAt(k).board_main_instance.gotoAndStop("init");
    }
    fading = 0;
    if (!arcade) showBoards(100);
    root.mode_select_instance._visible = false; // (rewound, the middle board shows closed for a tick)
    run(root.mode_select_instance.mode_select_list_instance, "in");
}
// These boards go, and another level's take their place.
function swapBoards() {
    last[level] = modes[cur];
    if (level != "modes") last.modes = "online"; // (this screen may have opened on online play)
    level = levelNow();
    if (state == "boards") boardsAway();
    enter("swap");
}
function tickBoards() {
    var middle = middleClip();
    if (ticks == 1) { // (the boards' clips are new after "start")
        run(middle, "in");
        root.mode_select_instance._visible = true;
    }
    if (ticks <= BOARDS_INSIDE) dressBoards();
    if (ticks == BOARDS_INSIDE) {
        for (var k = 0; k < ORDER.length; k++) if (k != MIDDLE) run(boardAt(k).board_main_instance, "inside");
        dressBoards();
        guideOn(modes.length > 1);
    }
    if (ticks == inputAt && inputAt == BOARDS_INPUT) {
        say("mode_choose");
        voiceIn = 120;
    }
    if (level == "rooms" && moving == 0 && ticks > BOARDS_INSIDE) {
        var now = Wd.get("rooms.count") + " " + Wd.get("lobby.status");
        for (var r = 0; r < Wd.get("rooms.count"); r++) now += "\n" + Wd.get("rooms.name", r) + " " + Wd.get("rooms.host", r) + " " + Wd.get("rooms.locked", r);
        if (now != listed) {
            listed = now;
            var on = middleClip();
            readModes();
            layBoards();
            if (middleClip() != on) {
                on.gotoAndStop("off");
                middleClip().gotoAndStop("on");
            }
            dressBoards();
        }
    }
    if (voiceIn > 0 && --voiceIn == 0 && FOCUS[modes[cur]] != undefined) say(FOCUS[modes[cur]]);
    slide();
}
function free() { return state == "boards" && moving == 0 && (arcade ? phase == "main" : ticks >= inputAt && !covered() && levelNow() == level); }
// The home boards take hits while they slide.
function ready() { return !arcade && state == "boards" && ticks >= inputAt && !covered() && levelNow() == level; }
// The list at rest: every clip in its own place, the middle one on cur.
function layBoards() {
    pos = base = crossed = cur;
    moving = 0;
    dragging = holding = openAfter = false;
    for (var k = 0; k < ORDER.length; k++) {
        holds[k] = cur + k - MIDDLE;
        place(k);
    }
}
function boardX(u) { return Math.abs(u) <= 1 ? 50 * u : (u < 0 ? -10 : 10) + 40 * u; }
function boardY(u) { return Math.abs(u) <= 1 ? NEAR * u : (u < 0 ? GAP - NEAR : NEAR - GAP) + GAP * u; }
// The clips' places are the movie's own; the board in one is moved from there.
function place(k) {
    var board = boardAt(k).board_main_instance;
    board._x = boardX(holds[k] - pos) - boardX(k - MIDDLE);
    board._y = boardY(holds[k] - pos) - boardY(k - MIDDLE);
}
function aim(n) {
    n = Math.max(0, Math.min(modes.length - 1, n));
    voiceIn = 0;
    waited = 0;
    openAfter = false;
    if (moving != 1) {
        closeMiddle();
        moving = 1;
    }
    cur = n;
}
// The open board closes behind the list; one still opening, from as far as it got.
function closeMiddle() {
    var board = middleClip();
    var frame = board._currentframe - 1;
    for (var k = 0; k < ORDER.length; k++) if (boardAt(k).board_main_instance != board) boardAt(k).board_main_instance.gotoAndStop("off");
    if (moving == 0 || frame >= 42) board.gotoAndPlay("select_off");
    else if (frame < 32) board.gotoAndStop("off");
    else board.gotoAndPlay((frame <= 37 ? 93 - frame : 56 - ((frame - 38) >> 1)) + 1);
    dressBoards();
}
function slide() {
    var way = ready() ? Wd.get("entry.held") : 0;
    if (way == undefined) way = 0;
    heldTicks = way != 0 && way == heldDir ? heldTicks + 1 : 0;
    heldDir = way;
    holding = heldTicks >= HOLD_WAIT && modes.length > 1;
    if (dragging && !ready()) release();
    if (holding && (way < 0 ? pos > 0 : pos < modes.length - 1))
        drive(way * Math.min(1 / 3, 1 / MOVE_TIME + (heldTicks - HOLD_WAIT) * 0.004));
    if (moving == 1) {
        waited++;
        if (!dragging && !holding) glide();
        pass();
        layout();
        if (dragging || pos != cur || waited < OPEN_WAIT && !openAfter) return;
        run(middleClip(), "select_on");
        dressBoards();
        moving = 2;
    } else if (moving == 2 && still(middleClip())) {
        moving = 0;
        voiceIn = 30;
        if (openAfter) {
            openAfter = false;
            decide(joined(0) ? 0 : 1);
        }
    }
}
function glide() {
    var far = Math.abs(cur - pos);
    var by = far <= 1 ? 1 / MOVE_TIME : Math.min(MAX_STEP, far / EASE);
    if (far - by < 0.001) pos = cur;
    else pos += cur < pos ? -by : by;
}
// Moved by hand (a finger, a held rim), not toward a board; not past the ends.
function drive(amount) {
    counted = true;
    var to = Math.max(0, Math.min(modes.length - 1, pos + amount));
    var near = dragging ? Math.round(to) : amount < 0 ? Math.floor(to) : Math.ceil(to);
    if (moving != 1 || near != cur) aim(near);
    pos = to;
    waited = 0;
}
// Let go: on with its speed, to the board where that runs out.
function release() {
    dragging = false;
    aim(Math.round(pos + velocity * EASE));
}
function pass() {
    var near = Math.round(pos);
    if (near == crossed) return;
    crossed = near;
    if (counted) play("ui.ka");
}
function layout() {
    var first = Math.floor(pos) - 3;
    for (var i = 0; i < ORDER.length; i++) {
        var k = wrap(first + i - base + MIDDLE);
        if (holds[k] != first + i) {
            holds[k] = first + i;
            boardAt(k).board_main_instance.gotoAndStop("off");
            dressBoard(k, modes[holds[k]]);
        }
        place(k);
    }
}
var up = false;
function step(way, p) {
    if (!arcade) {
        // (A held key repeats: the scroll has it.)
        if (!ready() || holding && way == heldDir || modes[cur + way] == undefined) return;
        play("ui.ka", p);
        counted = false;
        return aim(cur + way);
    }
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
    if (ready() && moving != 0 && !dragging && !holding) openAfter = true;
    if (!free()) return;
    chosen = modes[cur];
    if (chosen == "code" || chosen == "refresh" || chosen == "back") {
        play(act() ? chosen == "back" ? "ui.cancel" : "ui.don" : "ui.error", p);
        return;
    }
    enter("chosen");
    se("don_big");
    play("voice_common_v12a/glad_c");
    run(middleClip(), "choose");
    dressBoards();
    for (var q = 0; q < 2; q++) if (joined(q)) {
        root["don_" + (q + 1) + "p"].gotoAndPlay("mode_select");
        motion(q, "full_combo", "select_loop");
    }
}
// The chosen board's request, of those that leave the players where they are.
function act() {
    if (chosen == "online") return Wd.request("session.start", "online");
    if (chosen == "quick") return Wd.request("lobby.quickPlay");
    if (chosen == "host") return Wd.request("room.host");
    if (chosen == "find" || chosen == "refresh") return Wd.request("rooms.show", true);
    if (chosen == "code") return Wd.request("room.joinCode");
    if (chosen == "taikonline") return Wd.request("lobby.donRoom");
    if (chosen == "back") return Wd.request("lobby.back");
    return Wd.request("room.join", rooms[chosen].at);
}
function stays(mode) { return level != "modes" || mode == "online"; }
function acted() {
    if (!act()) play("ui.error");
    // The boards wait for what comes of it.
    enter("boards");
    ticks = inputAt;
    middleClip().gotoAndStop("on");
    dressBoards();
}
function boardsAway() {
    for (var k = 0; k < ORDER.length; k++) boardAt(k).gotoAndPlay("finish");
    if (!arcade) fading = FINISH_TIME;
    guideOff();
}
// "finish" fades the boards, but not those the home list has moved: a clip a script moves no longer follows its timeline.
function fadeBoards() {
    if (fading > 0) showBoards(--fading * 100 / FINISH_TIME);
}
function showBoards(alpha) {
    for (var k = 0; k < ORDER.length; k++) boardAt(k).board_main_instance._alpha = alpha;
}
function guideOn(many) {
    var guide = root.controlguide_instance;
    guide._visible = true;
    guide.gotoAndPlay("start");
    guide.main.gotoAndStop("default");
    guide.main.large_base.text_title.text_title.text = Wd.word("guide_title");
    guideMode(many);
    guiding = true;
}
function guideMode(many) {
    var guide = root.controlguide_instance;
    guide.main.taiko_small.gotoAndStop(many ? "all" : "decide");
    guide.main.taiko_large.gotoAndStop(many ? "all" : "decide");
    guide.main.taiko_small.all.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_small.decide.guide_text_instance.text_guide.text = Wd.word("decide");
    guide.main.taiko_large.decide.guide_text_instance.text_guide.text = Wd.word("decide");
}
function guideOff() {
    if (guiding) root.controlguide_instance.gotoAndPlay("end");
    guiding = false;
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
    if (arcade) openCabinetBoards();
    else openStage();
}
function invite() {
    for (var p = 0; p < 2; p++) {
        var cloud = root["credit_side_instance_" + (p + 1)];
        var calls = state == "seats" ? Wd.get("seat.waiting", p + 1) == true && Wd.get("seat.next") != "songs"
            : state == "boards" && level == "modes" && !joined(p);
        if (calls && !cloud._visible) cloud.gotoAndPlay("main");
        cloud._visible = calls;
        if (!calls) continue;
        cloudWords(cloud, Wd.word("credit_freeplay"));
    }
}
function cloudWords(cloud, credits) {
    var all = cloud.attract_credit_instance.credit_all_instance;
    all.text_player_instance.text_player.text = Wd.word("credit_play_2p");
    all.text_credit_instance.text_credit.text = credits;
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
    } else if (ready()) {
        if (level == "modes" && !joined(p)) Wd.request("player.join", p + 1);
        else if (way == 0) decide(p);
        else step(way, p);
    }
}

// ---- A cabinet: credits, cards, the drum a card takes, and the clock. The same boards and windows, in the game's own
// order and times; who is in comes from the engine (player.joined paid, entry.account a card's player). ----

var CLOCK = 60;
var CARD_CLOCK = 20;
var LATE_CLOCK = 10; // the least the boards get, once
var CREDIT_IN = 60;
var CLOSE_TIME = 15;
var TO_DIALOG = 30;
var MESSAGE_TIME = 120;
var SEAT_WAIT = 90; // a new player's hits count after this
var HIGHLIGHT_REST = 30; // the boards new to the list open this long after it stands, or HIGHLIGHT_LATE after its start
var HIGHLIGHT_LATE = 36;
var WINDOW_DON = 30; // the outfit window's Don-chan comes, then the choice
var WINDOW_INPUT = 90;
var FIRST_LOOK_VOICE = 120;

var arcade = Wd.get("app.arcade") == true;
var kinds = ["none", "none"]; // each drum: none, coin, card, or unpaid (a card without its credits)
var seatWait = [0, 0];
var hits = [undefined, undefined]; // this tick's: -1, 1 the rims, 0 the middle
var clouds = [false, false];
var clock = {left: CLOCK, ticks: 0, runs: false};
var clockAdded = false;
var called = false; // "hit the drum" was said
var phase = "";
var card = {};
var pickAt = 1; // the dialog's: 0 the left drum, 1 none, 2 the right one
var pickMin = 0;
var pickMax = 2;
var slot = 0;
var fromBoards = false;
var fromSongs = false;
var known = ["enso"]; // the boards of the last list
var fresh = [];
var opened = 0;
var rested = 0;
var firstOpen = false;
var blinking;

function kindOf(p) {
    var account = Wd.get("entry.account", p + 1) == true;
    return joined(p) ? (account ? "card" : "coin") : account ? "unpaid" : "none";
}
function seatedCount() { return (kinds[0] != "none" ? 1 : 0) + (kinds[1] != "none" ? 1 : 0); }
function cardCount() { return (kinds[0] == "card" || kinds[0] == "unpaid" ? 1 : 0) + (kinds[1] == "card" || kinds[1] == "unpaid" ? 1 : 0); }
function tone(p) { return sideOf(p, seatedCount() == 2); }
function voice(name) { Wd.request("entry.voice", name); }
function canPay() { return Wd.get("credits.freePlay") != false || Wd.get("credits.toJoin") == 0; }
function don(p) { return root["don_" + (p + 1) + "p"]; }
function waitingDon(p) { return root.donwait_instance["wait_instance_" + (p + 1)]; }
function fill(word, value) { return String(Wd.word(word)).split("%s").join(value); }
// What a party of this size still has to insert.
function creditText(players) {
    if (Wd.get("credits.freePlay") != false) return Wd.word("credit_freeplay");
    var missing = players == 2 ? Wd.get("credits.toPair") : joined(0) || joined(1) ? 0 : Wd.get("credits.toJoin");
    return missing > 0 ? fill("credit_rest", missing) : Wd.word("credit_start");
}

// The clock.
function shade(on) { root.timer_instance.timer_main_instance.time_count_instance.shadow._visible = on; }
function setClock(seconds) {
    clock.left = seconds;
    showClock();
}
function runClock(on) {
    clock.runs = on && Wd.get("timer.frozen") != true;
    clock.ticks = 60;
}
function showClock() {
    var left = clock.left;
    var digits = root.timer_instance.timer_main_instance.time_count_instance.counter_instance;
    digits.gotoAndStop(left > 99 ? "num3" : left > 9 ? "num2" : "num1_effect");
    for (var i = 0; i < 3; i++) digits["digit" + i].gotoAndStop("_" + (Math.floor(left / Math.pow(10, i)) % 10));
    if (left > 9) return;
    digits.digit0_effect.body.gotoAndStop("_" + left);
    digits.digit0_effect.gotoAndPlay("start");
}
function tickClock() {
    if (!clock.runs || --clock.ticks > 0) return;
    clock.ticks = 60;
    clock.left--;
    showClock();
    if (clock.left == 30 || clock.left == 10 || clock.left == 5)
        play("voice_common_v12a/timer_" + (clock.left == 5 ? "05" : clock.left) + "sec");
    if (clock.left < 10) se("timer_count");
    if (clock.left == 0) clock.runs = false;
}

function hideGuide() {
    root.controlguide_instance._visible = false;
    guiding = false;
}

// Somebody took a drum, or paid for the card on it.
function watchSeats() {
    for (var p = 0; p < 2; p++) {
        if (seatWait[p] > 0) seatWait[p]--;
        var before = kinds[p];
        var now = kindOf(p);
        if (now == before) continue;
        kinds[p] = now;
        dressPlates();
        if (now == "none") don(p)._visible = false;
        else seated(p, before);
    }
}
function seated(p, before) {
    var paidBefore = before == "coin" || before == "card";
    don(p)._visible = true;
    seatWait[p] = SEAT_WAIT;
    if (!joined(p)) {
        don(p).gotoAndPlay("don_gray");
        motion(p, "select_loop", "select_loop");
        return;
    }
    if (before == "unpaid" || before == "coin" && Wd.get("card.changes", p + 1) != true) {
        don(p).gotoAndPlay("mode_select");
        motion(p, "full_combo", "select_loop");
    } else if (before == "coin") {
        smoke(p);
        don(p).gotoAndStop("init");
        motion(p, undefined, "select_loop");
    } else {
        don(p).gotoAndPlay("framein");
        motion(p, "entry_in", "select_loop");
    }
    if (!paidBefore) play("voice_common_v12a/entry_join" + tone(p));
}
function smoke(p) {
    root.donsmoke_instance["smoke_instance_" + (p + 1)].gotoAndPlay("smoke_in");
    se("costume_change" + tone(p));
}
function showDons() {
    for (var p = 0; p < 2; p++) {
        don(p)._visible = kinds[p] != "none";
        waitingDon(p)._visible = false;
    }
}
// A lone player is 1P on either drum; a card nobody paid for has a dark plate.
function dressPlates() {
    for (var p = 0; p < 2; p++) {
        var plate = root["nameplate_instance_" + (p + 1)];
        plate.gotoAndStop(joined(p) ? "init" : "blank");
        plate.main.plate_player_no.gotoAndStop(p == 1 && seatedCount() == 2 ? "2p" : "1p");
    }
}
// A card player's songs by result.
function dressRecords() {
    for (var p = 0; p < 2; p++) {
        var board = root["playerinfo_instance_" + (p + 1)];
        board._visible = kinds[p] == "card" && state != "outfits" && state != "dressed" && state != "gone";
        if (!board._visible || ticks % 10 != 1) continue;
        var info = board.main_instance;
        info.gotoAndStop("default");
        var totals = info.player_board_instance;
        totals.bg_instance.gotoAndStop(RECORD_COURSES[Wd.get("player.recordCourse", p + 1)]);
        for (var i = 0; i < RECORDS.length; i++) count(totals["num_" + RECORDS[i]], Wd.get("player.record", i, p + 1));
        info.token_instance._visible = info.token_event_instance._visible = info.bestscore_instance._visible = false;
    }
}
var RECORD_COURSES = ["easy", "normal", "hard", "oni"];
var RECORDS = ["crown_instance_1", "crown_instance_2", "crown_instance_3", "iki_instance_1", "iki_instance_2", "iki_instance_3",
    "miyabi_instance_1", "miyabi_instance_2", "miyabi_instance_3", "kiwami_instance"];
function count(clip, value) {
    if (value == undefined) value = 0;
    var n = 0;
    do {
        clip["n" + (++n) + "_ins"].gotoAndStop("ns_0" + (value % 10));
        value = Math.floor(value / 10);
    } while (value > 0);
    clip.gotoAndStop("bs_" + n);
}

// The reader waits for a card while one more player with a card fits.
function openReader() { Wd.request(cardCount() < 2 ? "card.open" : "card.close"); }

function toAttract() {
    voice();
    Wd.request("entry.leave");
    enter("gone");
}

// The yellow boards.
function openCredits() {
    enter("credits");
    phase = "in";
    shade(true);
    setClock(CLOCK);
    runClock(false);
    called = false;
    var credits = root.entrycredit_instance;
    credits._visible = true;
    credits.credit_instance.gotoAndPlay("fade_in");
    if (!canPay()) voice("voice_common_v12a/insert_credit_loop");
}
function creditClock() {
    if (cardCount() == 0) return;
    shade(false);
    runClock(true);
}
function creditWords() {
    if (!root.entrycredit_instance._visible) return;
    for (var n = 1; n <= 2; n++) {
        var row = root.entrycredit_instance.credit_instance["player" + n + "_text_instance"];
        row.text_player.text = Wd.word("credit_play_" + n + "p");
        row.text_message_instance.text_credit.text = row.text_message_instance_2.text_credit.text = creditText(n);
    }
}
function tickCredits() {
    var credits = root.entrycredit_instance;
    var rows = credits.credit_instance;
    if (phase == "in") {
        if (ticks == 2) { // (the rows are new clips once the boards come)
            rows.player1_text_instance.gotoAndPlay("start");
            rows.player2_text_instance.gotoAndPlay("start");
        }
        if (ticks < CREDIT_IN) return;
        creditClock();
        phase = "wait";
    }
    if (phase == "wait") {
        if (Wd.get("card.step") != undefined) {
            credits._visible = false;
            shade(true);
            runClock(false);
            return openCard("credits");
        }
        if (clock.left == 0) return toAttract();
        var by = hits[0] == 0 ? 0 : hits[1] == 0 ? 1 : -1;
        if (by >= 0 && canPay() && Wd.request("player.join", by + 1)) {
            se("don_big");
            voice();
            run(rows.player1_text_instance, "choose");
            phase = "chosen";
            return;
        }
        if (!canPay()) return;
        if (!called) voice("voice_common_v12a/entry_1p_primal_loop");
        called = true;
        if (!guiding) guideOn(false);
    } else if (phase == "chosen") {
        if (!still(rows.player1_text_instance)) return;
        run(rows, "fade_out");
        phase = "out";
    } else if (still(rows)) {
        credits._visible = false;
        openCabinetBoards();
    }
}

// The card window: connecting, then what came of it.
function openCard(from) {
    enter("card");
    card = {from: from};
    voice();
    cardPart("loading", "now_connectserver");
    phase = "loading";
}
function cardPart(part, title, sub) {
    var win = root.banapassload_instance;
    win._visible = true;
    win.gotoAndPlay(part);
    card.part = part;
    card.title = title;
    card.sub = sub;
    card.starts = 2;
}
function tickCard() {
    var win = root.banapassload_instance;
    var clip = win[card.part + "_instance"];
    if (card.starts > 0) { // (a part's clips are new when the window goes to it)
        if (--card.starts > 0) return;
        run(clip, "in");
        clip["chara_" + card.part + "_instance"].gotoAndPlay("anim");
        var texts = card.part == "loading" ? clip.text_title_instance : clip.text_instance;
        texts.text_title.text = Wd.word(card.title);
        if (card.sub != undefined) texts.text_sub.text = Wd.word(card.sub);
        card.ticks = 0;
        return;
    }
    card.ticks++;
    var frame = clip._currentframe;
    var leaving = frame > 31 && frame < clip._totalframes;
    if (phase == "loading") {
        var step = Wd.get("card.step");
        if (frame < 22 && !still(clip) || step == "reading" || step == undefined) return;
        card.step = step;
        clip.gotoAndPlay("out");
        phase = "loaded";
    } else if (phase == "loaded") {
        if (leaving) return;
        if (card.step == "read") cardPart("success", "connectserver_ok", "connectserver_ok_sub");
        else if (card.step == "playing") cardPart("error", "card_samedata_error", "card_samedata_error_sub");
        else cardPart("error", "card_available_error", "card_available_error_sub");
        se(card.step == "read" ? "card_success" : "card_error");
        phase = "said";
    } else if (phase == "said") {
        if (card.ticks <= MESSAGE_TIME) return;
        clip.gotoAndPlay("out");
        phase = "leaving";
    } else if (phase == "leaving") {
        if (leaving) return;
        run(win, "out");
        phase = "gone";
    } else if (still(win)) {
        win.gotoAndStop("wait");
        win._visible = false;
        cardRead(card.step == "read");
    }
}
function cardRead(taken) {
    if (taken) {
        fromBoards = card.from == "boards";
        if (!fromBoards) return openDialog();
        enter("toDialog");
        return;
    }
    if (card.from == "start") return toAttract();
    openReader();
    if (card.from == "boards") {
        root.mode_select_instance._visible = true;
        runClock(true);
        state = "boards";
        return;
    }
    root.entrycredit_instance._visible = true;
    creditClock();
    if (!canPay()) voice("voice_common_v12a/insert_credit_loop");
    called = false;
    state = "credits";
    phase = "wait";
}

// Which drum does the card take?
function openDialog() {
    enter("dialog");
    phase = "opening";
    for (var p = 0; p < 2; p++) {
        var coin = kinds[p] == "coin";
        if (coin) don(p)._visible = false;
        waitingDon(p)._visible = coin;
        waitingDon(p).gotoAndStop(joined(p) ? "normal" : "shadow");
    }
    var taken = [kinds[0] == "card" || kinds[0] == "unpaid", kinds[1] == "card" || kinds[1] == "unpaid"];
    pickAt = 1;
    pickMin = taken[0] ? 1 : 0;
    pickMax = taken[1] ? 1 : 2;
    slot = taken[0] ? 1 : 0;
    if (taken[1]) slot = 0;
    if (kinds[0] == "coin" && kinds[1] == "none") slot = 1;
    Wd.request("card.show", slot + 1);
    motion(slot, "result_full_loop", "result_full_loop");
    var dialog = root.taiko_select_instance;
    dialog._visible = true;
    run(dialog, "in");
    dressDialog();
    dialog.main_instance.guide_instance.gotoAndStop("default");
    play("voice_common_v12a/taiko_choose");
    hideGuide();
    setClock(CARD_CLOCK);
}
function dressDialog() {
    var main = root.taiko_select_instance.main_instance;
    main.text_message.text = Wd.word("whitch_taiko");
    main.p1_instance.text_message.text = Wd.word("left");
    main.p2_instance.text_message.text = Wd.word("right");
    main.nouse_instance.text_message.text = Wd.word("no_use_taiko");
    main.p1_instance._visible = main.blink_left_instance._visible = pickMin == 0;
    main.p2_instance._visible = main.blink_right_instance._visible = pickMax == 2;
    main.info_instance.gotoAndStop("player");
    main.info_instance.don1p._visible = slot == 0;
    main.info_instance.don2p._visible = slot == 1;
    main.guide_instance.main.gotoAndStop("s_menfuchi_kp");
    guideWords({board: main});
}
function pickDrum(to) {
    pickAt = to;
    root.taiko_select_instance.main_instance.gotoAndStop(["player_left", "not_use", "player_right"][to]);
}
function tickDialog() {
    var dialog = root.taiko_select_instance;
    var main = dialog.main_instance;
    if (ticks < 3) pickDrum(1);
    if (dialog._visible) dressDialog();
    if (phase == "opening") {
        if (dialog._currentframe < 21 && !still(dialog)) return;
        shade(false);
        runClock(true);
        phase = "choosing";
    } else if (phase == "choosing") {
        var way = hits[0] == undefined ? hits[1] : hits[0];
        if (clock.left == 0) {
            pickDrum(1);
            way = 0;
        }
        if (way == undefined) return;
        if (way != 0) {
            if (pickAt + way < pickMin || pickAt + way > pickMax) return;
            pickDrum(pickAt + way);
            se("katsu_c");
            return;
        }
        se(pickAt == 1 ? "primal_cancel_c" : "don_c");
        main[["p1", "center", "p2"][pickAt] + "_cursor_instance"].gotoAndPlay("decide");
        blinking = main["blink_" + ["left", "center", "right"][pickAt] + "_instance"];
        run(blinking, "decide");
        runClock(false);
        phase = "decided";
    } else if (phase == "decided") {
        if (!still(blinking)) return;
        dialog.gotoAndPlay("out");
        var side = pickAt == 2 ? 1 : 0;
        if (pickAt != 1 && waitingDon(side)._visible) smoke(side);
        phase = "closing";
        ticks = 3;
    } else if (phase == "closing") {
        if (ticks < CLOSE_TIME + 3) return;
        dialog._visible = false;
        setClock(CLOCK);
        if (pickAt != 1) Wd.request("card.seat", pickAt == 2 ? 2 : 1);
        Wd.request("card.show", 0);
        for (var p = 0; p < 2; p++) motion(p, undefined, "select_loop");
        phase = "seating";
        ticks = 3;
    } else if (ticks >= 6) { // (the engine has said who is in by now)
        showDons();
        openReader();
        var paid = joined(0) || joined(1);
        if (pickAt != 1) for (var c = 0; c < 2; c++) if (joined(c)) clouds[c] = false;
        if (fromBoards || pickAt != 1 && paid) openCabinetBoards();
        else if (pickAt == 1 && !(Wd.get("credits.count") > 0) && seatedCount() == 0) toAttract();
        else openCredits();
    }
}

// The boards.
function openCabinetBoards() {
    enter("boards");
    phase = "before";
    opened = 0;
    moving = 0;
}
function modeList() {
    var list = [];
    if (Wd.get("entry.battle") == true) list.push("ai");
    list.push("enso");
    if (Wd.get("entry.dan") == true) list.push("dani");
    return list;
}
// The list as it is now, from its game's board; those it did not have before open after the others.
function takeModes() {
    modes = modeList();
    fresh = [];
    for (var i = 0; i < modes.length; i++) {
        if (modes[i] == "enso") cur = i;
        else if (("," + known.join() + ",").indexOf("," + modes[i] + ",") < 0) fresh.push(i);
    }
    known = modes;
    opened = rested = moving = 0;
    phase = "opening";
}
function boardsOff() {
    for (var k = 0; k < ORDER.length; k++) boardAt(k).board_main_instance.gotoAndStop("off");
}
function focus() { voice("voice_entry_v12a/" + FOCUS[modes[cur]]); }
function tickCabinetBoards() {
    var list = root.mode_select_instance.mode_select_list_instance;
    var middle = boardAt(MIDDLE).board_main_instance;
    if (phase == "before") {
        if (++opened < CLOSE_TIME) return;
        takeModes();
        firstOpen = true;
        for (var k = 0; k < ORDER.length; k++) boardAt(k).gotoAndStop("start");
        root.mode_select_instance._visible = true;
        run(list, "in");
        dressBoards();
        return;
    }
    if (phase == "outside") {
        if (!still(list)) return;
        takeModes();
        firstOpen = false;
        run(list, "inside");
        dressBoards();
        return;
    }
    if (phase == "opening" || phase == "highlight") {
        if (++opened == 1) { // (the boards' clips are new after "start")
            boardsOff();
            run(middle, "in");
        }
        dressBoards();
        if (phase == "opening") {
            if (still(list)) rested++;
            if (rested <= HIGHLIGHT_REST && opened <= HIGHLIGHT_LATE) return;
            for (var f = 0; f < fresh.length; f++) boardAt(MIDDLE + fresh[f] - cur).board_main_instance.gotoAndPlay("inside");
            phase = "highlight";
        }
        if (opened > BOARDS_INPUT) boardsReady();
        return;
    }
    if (clock.left == 0) return timeUp();
    if (Wd.get("card.step") != undefined) {
        runClock(false);
        root.mode_select_instance._visible = false;
        return openCard("boards");
    }
    if (modeList().join() != modes.join()) {
        // Somebody joined: other boards.
        run(list, "outside");
        voice();
        if (guiding) root.controlguide_instance.gotoAndPlay("outside");
        guiding = false;
        moving = 0;
        phase = "outside";
        return;
    }
    var by = hits[0] == 0 ? 0 : hits[1] == 0 ? 1 : -1;
    if (by >= 0 && !joined(by) && canPay()) {
        var empty = [kinds[0] == "none", kinds[1] == "none"];
        if (Wd.request("player.join", by + 1)) {
            se(by == 0 && empty[0] ? "don_l" : by == 1 && empty[1] ? "don_r" : "don_c");
            clouds[by] = false;
            return;
        }
    }
    if (moving == 1 && still(list)) {
        if (up) cur--;
        list.gotoAndStop("wait");
        boardsOff();
        run(middle, "select_on");
        dressBoards();
        moving = 2;
    } else if (moving == 2 && still(middle)) {
        moving = 0;
        focus();
    }
    if (moving != 0) return;
    for (var p = 0; p < 2; p++) if (hits[p] == 0 && joined(p) && seatWait[p] <= 0) return decideBoard();
    for (var q = 0; q < 2; q++) if (hits[q] != undefined && hits[q] != 0 && joined(q) && seatWait[q] <= 0) {
        if (modes[cur + hits[q]] != undefined) voice();
        return step(hits[q]);
    }
}
function boardsReady() {
    phase = "main";
    if (!firstOpen) {
        guideOn(modes.length > 1);
        root.controlguide_instance.gotoAndPlay("inside");
        return;
    }
    for (var p = 0; p < 2; p++) clouds[p] = !joined(p);
    say("mode_choose");
    shade(false);
    if (clock.left < LATE_CLOCK && !clockAdded) {
        play("se_daniresult_v12e/advance_costume");
        setClock(LATE_CLOCK);
        clockAdded = true;
    }
    runClock(true);
    if (!guiding) guideOn(modes.length > 1);
    else if (modes.length > 1) guideMode(true);
}
function timeUp() {
    if (moving != 0) {
        if (moving == 1 && up) cur--;
        root.mode_select_instance.mode_select_list_instance.gotoAndStop("wait");
        boardsOff();
        dressBoards();
        boardAt(MIDDLE).board_main_instance.gotoAndStop("on");
        moving = 0;
    }
    decideBoard();
}
function decideBoard() {
    chosen = modes[cur];
    enter("decided");
    phase = "choose";
    se("don_big");
    play("voice_common_v12a/glad_c");
    voice();
    runClock(false);
    Wd.request("card.close", true);
    run(boardAt(MIDDLE).board_main_instance, "choose");
    for (var p = 0; p < 2; p++) if (joined(p)) {
        don(p).gotoAndPlay("mode_select");
        motion(p, "full_combo", undefined);
    }
}
function tickDecided() {
    if (phase == "choose") {
        var rests = still(boardAt(MIDDLE).board_main_instance);
        if (ticks < 30 || !rests) return;
        for (var k = 0; k < ORDER.length; k++) boardAt(k).gotoAndPlay("finish");
        hideGuide();
        clouds = [false, false];
        phase = kinds[0] == "coin" || kinds[1] == "coin" ? "out" : "go";
        ticks = 0;
        for (var p = 0; p < 2 && phase == "out"; p++) if (joined(p)) {
            don(p).gotoAndPlay("out");
            motion(p, "normal", undefined);
        }
    } else if (phase == "out" && ticks == OUT_TIME) openCabinetOutfits();
    else if (phase == "go" && ticks == LEAVE_TIME) go();
}

// The outfits: whoever paid without a card chooses one; the other of two waits beside them.
function openCabinetOutfits() {
    enter("outfits");
    phase = "in";
    Wd.request("entry.music", "bgm_entry_v12a/nameentry_loop");
    for (var p = 0; p < 2; p++) {
        if (kinds[p] != "coin" && seatedCount() < 2) continue;
        var w = wins[p];
        don(p)._visible = false;
        openWindow(w, "outfit");
        w.don._visible = false;
        w.said = w.finished = false;
        w.voiceIn = FIRST_LOOK_VOICE;
        if (kinds[p] == "coin") {
            w.board.guide_instance.gotoAndStop("default");
            w.board.guide_instance.main.gotoAndStop("s_menfuchi_kp");
            Wd.request("costume.preset", 0, p + 1);
            continue;
        }
        w.panel._visible = false;
        w.done = w.finished = true;
    }
}
function tickCabinetOutfits() {
    if (phase == "in" && ticks == WINDOW_DON) {
        say("costume_choose");
        setClock(CLOCK);
        for (var p = 0; p < 2; p++) if (wins[p].open) {
            if (wins[p].finished) waitBeside(wins[p]);
            else {
                puff(wins[p]);
                wins[p].smoke = 2; // nothing to wait for: its look is the one it had
            }
            wins[p].don._visible = true;
        }
    }
    if (phase == "in" && ticks < WINDOW_INPUT) return;
    if (phase == "in") runClock(true);
    phase = "choose";
    if (clock.left == 0) {
        clock.left = -1;
        se("don_big");
        for (var t = 0; t < 2; t++) if (wins[t].open && !wins[t].done) takeLook(wins[t]);
    }
    var left = 0;
    for (var c = 0; c < 2; c++) {
        var w = wins[c];
        if (!w.open || w.finished) continue;
        if (!w.done) tickLook(w);
        else if (still(w.icon)) {
            w.finished = true;
            w.fresh = true;
        }
        if (!w.finished) left++;
    }
    for (var f = 0; f < 2; f++) {
        var one = wins[f];
        if (!one.open) continue;
        if (one.fresh) {
            one.fresh = false;
            if (left > 0) play("voice_common_v12a/costume_decide_1" + tone(f));
            one.message.text_message_instance.text_message.text = Wd.word("wait_a_minutes");
            one.message.gotoAndPlay("fade_in");
            motion(f, "full_gage", undefined);
            run(one.don, "select");
            one.waitIn = 60;
        } else if (one.waitIn > 0) {
            if (--one.waitIn == 0) motion(f, "result_clear", "result_clear_loop");
        }
    }
    if (left > 0) return;
    enter("dressed");
    runClock(false);
    for (var a = 0; a < 2; a++) if (wins[a].open) {
        play("voice_common_v12a/costume_decide" + tone(a));
        wins[a].message.gotoAndStop("init");
        motion(a, "full_combo", undefined);
    }
}
function waitBeside(w) {
    w.message.text_message_instance.text_message.text = Wd.word("wait_a_minutes");
    w.message.gotoAndPlay("fade_in");
    motion(w.p, "result_clear", "result_clear_loop");
}
function tickLook(w) {
    var way = hits[w.p];
    if (way == 0 && w.smoke == 0) {
        se("don" + tone(w.p));
        return takeLook(w);
    }
    if ((way == -1 || way == 1) && w.pick + way >= 0 && w.pick + way < LOOKS.length) {
        se("katsu" + tone(w.p));
        w.pick += way;
        drawRow(w);
        Wd.request("costume.preset", w.pick, w.p + 1);
        puff(w);
        w.said = false;
        w.voiceIn = Math.max(w.voiceIn, LOOK_VOICE);
    }
    if (w.said || --w.voiceIn > 0) return;
    w.said = true;
    if (LOOK_VOICES[w.pick] != undefined) say(LOOK_VOICES[w.pick] + tone(w.p));
}
function takeLook(w) {
    w.done = true;
    w.doneTicks = 0;
    w.waiting = false;
    var icon = w.row["icon_instance_" + (w.pick - w.first + 1)];
    icon.cursor_instance.cursor_anim_instance.gotoAndPlay("decide");
    run(icon.blink_instance, "decide");
    w.icon = icon.blink_instance;
    title(w, "");
    w.board.guide_instance.gotoAndPlay("fadeout");
}

function tickCabinet() {
    if (state == "wait") {
        if (ticks == 1) Wd.request("entry.music", "bgm_entry_v12a/primal_loop");
        if (ticks < 12 || Wd.get("entry.dan") == undefined) return;
        if (!root.begun) root.entrybg_instance.gotoAndPlay("start");
        root.begun = true;
        if (joined(0) || joined(1)) {
            // From Song Select, for the other drum's player: both are in (the engine seats the new one first).
            if (!both() && ticks < 30) return;
            for (var p = 0; p < 2; p++) {
                kinds[p] = kindOf(p);
                if (kinds[p] != "none") motion(p, "select_loop", "select_loop");
            }
            dressPlates();
            showDons();
            openReader();
            return openCabinetBoards();
        }
        if (Wd.get("card.step") != undefined) return openCard("start");
        openReader();
        return openCredits();
    }
    watchSeats();
    tickClock();
    if (state == "credits") tickCredits();
    else if (state == "card") tickCard();
    else if (state == "toDialog") {
        if (ticks == TO_DIALOG) openDialog();
    } else if (state == "dialog") tickDialog();
    else if (state == "boards") tickCabinetBoards();
    else if (state == "decided") tickDecided();
    else if (state == "outfits") tickCabinetOutfits();
    else if (state == "dressed" && ticks == DRESSED_TIME) go();
    creditWords();
    dressRecords();
    for (var i = 0; i < 2; i++) {
        root["nameplate_instance_" + (i + 1)]._visible = kinds[i] != "none";
        var cloud = root["credit_side_instance_" + (i + 1)];
        if (clouds[i] && !cloud._visible) cloud.gotoAndPlay("main");
        cloud._visible = clouds[i];
        cloudWords(cloud, creditText(2));
        if (wins[i].open) guideWords(wins[i]);
        tickSmoke(wins[i]);
        // (Its icons stand where this script put them: the row's own fade no longer reaches them.)
        if (wins[i].finished) wins[i].row._alpha = Math.max(0, wins[i].row._alpha - 10);
    }
}
function startCabinet() {
    root.timer_instance._visible = true;
    shade(true);
    setClock(CLOCK);
    root.donwait_instance._visible = true;
    showDons();
}

this.onEnterFrame = function() {
    tick();
    if (root.mode_select_instance._visible) movePairs();
};
function tick() {
    if (state == "start") {
        if (Wd.get("entry.setup") == undefined) return;
        Wd.request("drum.sounds", false);
        wins = [makeWindow(0), makeWindow(1)];
        root.donwait_instance._visible = false;
        root.mode_select_instance._visible = false;
        root.controlguide_instance._visible = false;
        for (var i = 1; i <= 2; i++) root["don_" + i + "p"]._visible = root["credit_side_instance_" + i]._visible = root["playerinfo_instance_" + i]._visible = false;
        root.entrycredit_instance._visible = root.taiko_select_instance._visible = root.banapassload_instance._visible = false;
        root.timer_instance._visible = false;
        if (arcade) startCabinet();
        enter("wait");
    }
    ticks++;
    var open = Wd.get("entry.setup") == true;
    for (var p = 0; p < 2; p++) {
        var l = pressed(p, LEFT, 1);
        var r = pressed(p, RIGHT, 2);
        var d = pressed(p, DON, 4);
        hits[p] = l != r ? (l ? -1 : 1) : d ? 0 : undefined;
        if (!arcade && hits[p] != undefined) hit(p, hits[p]);
    }
    if (arcade) return tickCabinet();
    if (state == "wait") {
        if (ticks == 12) root.entrybg_instance.gotoAndPlay("start");
        if (ticks > 12) {
            if (open) openSeats();
            // (Back from the songs the players are in at once, before the engine has said which modes there are.)
            // (Online: back from a song or TaikOnline's screen.)
            else if ((joined(0) || joined(1)) && Wd.get("entry.dan") != undefined) openStage();
        }
    } else if (state == "seats") {
        if (open) tickSeats();
        else closeSeats();
    } else if (state == "closing") {
        var songs = Wd.get("seat.next") == "songs";
        if (ticks == DECIDE_TIME) for (var c = 0; c < 2; c++) closeWindow(wins[c]);
        if (ticks == DECIDE_TIME + FADE_TIME) {
            if (songs) outfitsOrGo();
            else openStage();
        }
    } else if (state == "boards") {
        if (open) {
            boardsAway();
            for (var o = 0; o < 2; o++) if (joined(o)) root["don_" + (o + 1) + "p"].gotoAndPlay("out");
            enter("reseat");
        } else if (moving == 0 && levelNow() != level) swapBoards();
        else tickBoards();
    } else if (state == "swap") {
        level = levelNow();
        if (ticks == SWAP_TIME) openBoards(SWAP_INPUT);
    } else if (state == "away") {
        if (levelNow() != level) swapBoards();
    } else if (state == "reseat") {
        if (ticks == 20) openSeats();
    } else if (state == "chosen" && stays(chosen)) {
        if (ticks == BLINK_TIME) acted();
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
    fadeBoards();
    for (var w = 0; w < 2; w++) tickWindow(wins[w]);
    watchPartner();
    invite();
    plates();
}

Wd.on("entry.back", function() {
    if (arcade || !ready()) return;
    Wd.request("entry.consumeBack");
    if (Wd.request("seat.choose")) play("ui.cancel");
});

// The mouse or a finger: a tap on an icon or a board goes to it, on the chosen one takes it; the boards also follow a
// pull, and go on with its speed, and take the wheel.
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
    this.last = this.y;
    this.boards = ready();
    this.pulled = false;
    this.down = true;
    velocity = 0;
};
pointer.onMouseMove = function() {
    if (!this.down || !this.boards || !ready()) return;
    var y = root._ymouse;
    if (y == this.last || !this.pulled && Math.abs(y - this.y) < 15) return;
    this.pulled = dragging = true;
    var places = (this.last - y) / GAP;
    velocity = Math.max(-MAX_STEP, Math.min(MAX_STEP, places));
    this.last = y;
    drive(places);
};
pointer.onMouseUp = function() {
    if (!this.down) return;
    this.down = false;
    var x = root._xmouse;
    var y = root._ymouse;
    var first = joined(0) ? 0 : 1;
    if (this.pulled) {
        if (dragging) release();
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
    if (!ready() || Math.abs(x - 960) >= 560) return;
    var off = y - root.mode_select_instance._y;
    var far = Math.abs(off);
    if (far < 200) return decide(first);
    var to = Math.round(pos) + (off < 0 ? -1 : 1) * Math.max(1, Math.round((far - NEAR + GAP) / GAP));
    if (modes[to] == undefined) return;
    counted = true;
    aim(to);
};
pointer.onMouseLeave = function() {
    if (this.down && dragging) release();
    this.down = false;
};
pointer.onMouseWheel = function(delta) {
    if (delta == 0 || this.down || !ready()) return;
    counted = true;
    var to = cur + (delta < 0 ? 1 : -1);
    if (modes[to] != undefined) aim(to);
};
if (!arcade) Mouse.addListener(pointer);
