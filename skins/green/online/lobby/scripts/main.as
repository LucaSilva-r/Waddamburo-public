// The online lobby in Green's look. The engine says which page the lobby is on (lobby.page) and how the room stands
// (room.*, partner.*, match.*, pick.*); this draws the page and keeps a cursor over its choices: rims move it, DON
// picks, each choice asks the engine (Wd.request). Four layouts: home (five festival cards;
// the connection is chosen in Settings › Network), the public rooms (the festival stays, the cards fade out and the
// rooms come in as dani select's bars), a room (the same scene with both drums: the code on a plaque, the VS badge, the
// host's settings and the song button as the rooms' bars) and a
// list (their pick's charts, the public rooms, a question), which scrolls. The prompt is a modal; its typing and the
// Escape key are the engine's.
var self = this;
var INK = 0x1a1a1a, WHITE = 0xffffff, CREAM = 0xfff6e0, RED = 0xef3d2b, KA = 0x4cb6c6, YELLOW = 0xffd21a;
var GREEN = 0x86c23d, ORANGE = 0xf0a81c, PURPLE = 0x7a3fd0, BROWN = 0x6b5a3a;
var COURSE = {easy: 0xff7d2a, normal: 0x86c23d, hard: 0x3a8fd6, oni: 0xe0306f, ura: 0x7a3fd0};
var COURSE_NAME = {easy: "Easy", normal: "Normal", hard: "Hard", oni: "Oni", ura: "Ura Oni"};
var ROW = 68;
var MAX_ROWS = 7;

var items = [];      // this frame's choices: {kind, label, act, ...}
var cursor = 0;
var first = 0;       // the list's top row (a long list scrolls)
var editing = -1;    // the option being changed, -1 none
var shownKey = "";
var dragY = undefined, dragged = false;

function ask(name, a, b) {
    var taken = b != undefined ? Wd.request(name, a, b) : a != undefined ? Wd.request(name, a) : Wd.request(name);
    Wd.request("sound.play", taken ? "ui.don" : "ui.ka");
}
function item(kind, label, act) { return {kind: kind, label: label, act: act}; }

// The pointer: a hidden box over the whole clip takes it.
function pressable(clip, index) {
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
    clip.index = index;
    clip.onPress = function() { dragY = _root._ymouse; dragged = false; };
    clip.onRelease = function() {
        // The prompt is modal: only its OK and Cancel take the pointer.
        if (dragged || self.modal._visible || this.index == undefined || this.index >= items.length) return;
        // As the entry's boards: the first press moves the cursor here, a second acts.
        if (cursor != this.index) {
            cursor = this.index;
            Wd.request("sound.play", "ui.ka");
            return;
        }
        var it = items[cursor];
        if (it.step != undefined) {
            editing = -1;
            it.step(this._xmouse < this.hit._width / 2 ? -1 : 1);
            Wd.request("sound.play", "ui.ka");
            return;
        }
        pick();
    };
}

// --- the parts, made once ---
var homeButtons = [];
var ICONS = ["bolt", "home", "find", "key", "wdb"];
// The cards' names, fixed: the cards also stand behind the first-time questions, whose items are their answers.
var HOME_LABELS = ["Quick play", "Host a room", "Find a room", "Join with code", "TaikOnline"];
for (var b = 0; b < 5; b++) {
    var btn = self.buttons.attachMovie("tile", "b" + b, b);
    homeButtons.push(btn);
}
var rows = [];
for (var r = 0; r < MAX_ROWS; r++) {
    var rw = self.list.attachMovie("row", "r" + r, r);
    rw._y = r * ROW;
    rw.slot = r;
    rows.push(rw);
}
// Find a room's rows, in place of the cards.
var ROOM_ROWS = 5, ROOM_STEP = 86, ROOM_W = 860;
var roomRows = [];
for (var q = 0; q < ROOM_ROWS; q++) {
    var rr = self.roomList.attachMovie("roomRow", "q" + q, q);
    rr._y = q * ROOM_STEP;
    roomRows.push(rr);
}
// A room's choices (Choose a song, the host's settings): the same bars, lower.
var SET_ROWS = 4, SET_H = 52, SET_W = 540;
var setRows = [];
for (var q2 = 0; q2 < SET_ROWS; q2++) {
    var sr = self.setList.attachMovie("roomRow", "s" + q2, q2);
    sr._y = q2 * (SET_H + 6);
    sr.barYellow._yscale = sr.barRed._yscale = SET_H / 72 * 100;
    sr.name._y = sr.value._y = sr.pointer._y = SET_H / 2;
    sr.name._x = 24;
    sr.lock._visible = sr.host._visible = false;
    sr.hit._yscale = SET_H / 4 * 100;
    Wd.tint(sr.valueBack, INK);
    setRows.push(sr);
}
var upMark = self.moreUp.attachMovie("more", "m", 0);
var downMark = self.moreDown.attachMovie("more", "m", 0);
downMark.chev._rotation = 180;

self.backBtn.label.text = "Back";
self.backBtn.hit._visible = false;
self.backBtn.hitArea = self.backBtn.hit;
self.backBtn.onRelease = function() { ask("lobby.back"); };
Wd.tint(self.track, 0xe6d9bd);
Wd.tint(self.thumb, RED);
Wd.tint(self.keys.back, INK);
Wd.tint(self.keys.rimDot, 0xe9f3f2);
Wd.tint(self.keys.faceDot, 0xf4836f);
Wd.tint(self.conn.track, INK);
Wd.tint(self.conn.on, YELLOW);
self.conn.label.text = "Connection";
self.conn.direct.text = "Direct";
self.conn.relay.text = "Relay only";
Wd.tint(self.modal.veil, 0x000000);
self.modal.veil._alpha = 45;
Wd.tint(self.infoDialog.veil, 0x000000);
self.infoDialog.veil._alpha = 45;
Wd.tint(self.modal.tabFill, GREEN);

// A chip under a name: a pill as wide as its words.
function chip(card, back, field, word, fill, ink) {
    var shown = word != undefined && word != "";
    card[back]._visible = card[field]._visible = shown;
    if (!shown) return 0;
    card[field].text = word;
    var w = card[field].textWidth + 24;
    card[back]._xscale = w / 40 * 100;
    Wd.tint(card[back], fill);
    Wd.tint(card[field], ink);
    return w;
}

function setTab(word, colour) {
    self.heading.text = word;
    var w = self.heading.textWidth + 64;
    self.tabFill._xscale = self.tabRim._xscale = w / 48 * 100;
    Wd.tint(self.tabFill, colour);
}

// The entry's arrow beside a chosen bar: its travel and fade (installed track, else a plain 30-frame loop).
function pointAt(pointer, x) {
    var t = entryMotion.travel;
    var at = t.length > 0 ? (entryMotion.start + clock) % t.length : clock % 30;
    pointer._x = x + (t.length > 0 ? t[at] : -at);
    pointer._alpha = (t.length > 0 ? entryMotion.opacity[at] : 1 - at / 29) * 100;
}

// An answer: dani select's bar, red and lifted with the arrow when chosen.
function answer(btn, label, on, y) {
    btn.barRed._visible = btn.pointer._visible = on;
    btn.barYellow._visible = !on;
    btn.label.text = label;
    btn._y = y - (on ? 6 : 0);
    if (on) pointAt(btn.pointer, -38);
}

// --- the pages ---
var OPTION_NAME = {speed: "Speed", doron: "Hidden", abekobe: "Mirror", random: "Random", shinuchi: "Shinuchi"};
var RANDOM = ["Off", "A little", "A lot"];
function onOff(v) { return v == true ? "On" : "Off"; }
function option(key, value) {
    var o = item("option", value, null);
    o.tab = OPTION_NAME[key];
    o.colour = BROWN;
    o.step = function(dir) { Wd.request("options.step", key, dir, 1); };
    return o;
}
function optionItems(list) {
    var speed = Wd.get("player.speed");
    list.push(option("speed", "×" + (speed == undefined ? "1.0" : (Math.round(speed * 10) / 10 + (speed == Math.floor(speed) ? ".0" : "")))));
    list.push(option("doron", onOff(Wd.get("player.doron"))));
    list.push(option("abekobe", onOff(Wd.get("player.abekobe"))));
    var random = Wd.get("player.random");
    list.push(option("random", RANDOM[random == undefined ? 0 : random]));
    list.push(option("shinuchi", onOff(Wd.get("player.shinuchi"))));
}
function choiceName(c) { return c == "host" ? "Host" : c == "guest" ? "Guest" : "Take turns"; }
function nextChoice(c) { return c == "host" ? "guest" : c == "guest" ? "turns" : "host"; }
function joinRoom(k) { return function() { ask("room.join", k); }; }
function playChart(k) { return function() { ask("pick.play", k); }; }
function leave() { return item("action", "Leave room", function() { ask("room.leave"); }); }

// What the page is: its layout, tab, words and choices.
function build(p) {
    var page = {layout: "list", items: [], body: "", tab: "Online", colour: RED};
    var list = page.items;
    if (p == "home" || p == "prompt") {
        page.layout = "home";
        list.push(item("button", HOME_LABELS[0], function() { ask("lobby.quickPlay"); }));
        list.push(item("button", HOME_LABELS[1], function() { ask("room.host"); }));
        list.push(item("button", HOME_LABELS[2], function() { ask("rooms.show", true); }));
        list.push(item("button", HOME_LABELS[3], function() { ask("room.joinCode"); }));
        list.push(item("button", HOME_LABELS[4], function() { ask("lobby.donRoom"); }));
    } else if (p == "warning") {
        page.layout = "dialog";
        page.tab = "How online play connects";
        page.colour = KA;
        page.body = "Direct: your game connects straight to the other player's. Fastest, but they can see your IP address.\n\n"
            + "Relay only: everything goes through the server, so neither of you sees the other's address. Hits arrive a little later.\n\nYou can change this later in Settings › Network.";
        list.push(item("action", "Connect directly", function() { ask("lobby.connect", "direct"); }));
        list.push(item("action", "Relay only", function() { ask("lobby.connect", "relay"); }));
        // No "Not now": opening online means answering; Escape and the back button still leave.
    } else if (p == "share") {
        page.layout = "dialog";
        page.tab = "Share your song";
        page.colour = KA;
        page.body = "When the other player doesn't have your custom song, its chart and audio are sent to them.\n\n"
            + "It only stays in their game's memory. You're asked this once.";
        list.push(item("action", "Share it", function() { ask("lobby.answer", true); }));
        list.push(item("action", "Don't share", function() { ask("lobby.answer", false); }));
    } else if (p == "rooms") {
        page.layout = "rooms";
        var n = Wd.get("rooms.count");
        if (n == undefined) n = 0;
        for (var k = 0; k < n; k++) {
            var room = item("room", Wd.get("rooms.name", k), joinRoom(k));
            room.locked = Wd.get("rooms.locked", k) == true;
            room.host = Wd.get("rooms.host", k);
            list.push(room);
        }
        if (n == 0) page.body = "No rooms are open right now.";
        // Back is Escape or the round back button.
    } else if (p == "searching") {
        // A room still looking for its partner: the festival, both drums, no settings; Escape or back stops searching.
        page.layout = "room";
        page.searching = true;
        page.tab = "Quick play";
    } else if (p == "room" && Wd.get("pick.title") != undefined) {
        // Their song came: this player's chart for it, then the play options.
        page.tab = "Pick your course";
        page.colour = KA;
        page.song = Wd.get("pick.title");
        page.songSub = Wd.get("pick.subtitle");
        page.picked = "THEIR PICK";
        var charts = Wd.get("pick.count");
        page.charts = charts;
        var theirs = Wd.get("pick.course");
        var marked = false;
        for (var c = 0; c < charts; c++) {
            var course = Wd.get("pick.chartCourse", c);
            var name = Wd.get("pick.chartName", c);
            var chart = item("chart", name != undefined ? name : COURSE_NAME[course], playChart(c));
            chart.tab = COURSE_NAME[course] != undefined ? COURSE_NAME[course] : "";
            chart.colour = COURSE[course] != undefined ? COURSE[course] : BROWN;
            chart.stars = Wd.get("pick.chartStars", c);
            chart.course = course;
            if (!marked && course == theirs) {
                chart.theirs = true;
                marked = true;
            }
            list.push(chart);
        }
        optionItems(list);
        list.push(leave());
    } else if (p == "room" && Wd.get("match.waiting") == true) {
        page.tab = "Waiting for them";
        page.colour = KA;
        page.song = Wd.get("match.song");
        page.songSub = COURSE_NAME[Wd.get("match.course")];
        page.picked = "YOUR PICK";
        list.push(item("action", "Pick again", function() { ask("pick.cancel"); }));
        list.push(leave());
    } else if (p == "room") {
        page.layout = "room";
        page.tab = Wd.get("room.name") != undefined ? Wd.get("room.name") : "Room";
        if (Wd.get("match.turn") == "mine") list.push(item("choose", "Choose a song", function() { ask("lobby.chooseSong"); }));
        if (Wd.get("room.isHost") == true && Wd.get("room.isQuick") != true) {
            var picks = item("setting", "Song picks", function() { ask("room.set", "choice", nextChoice(Wd.get("room.choice"))); });
            picks.right = choiceName(Wd.get("room.choice"));
            list.push(picks);
            var open = item("setting", "Public", function() { ask("room.set", "public", Wd.get("room.public") != true); });
            open.right = Wd.get("room.public") == true ? "Yes" : "No";
            list.push(open);
            var password = item("setting", "Password", function() { ask("room.set", "password"); });
            password.right = Wd.get("room.locked") == true ? "On" : "Off";
            list.push(password);
        }
        // Leaving is Escape or the round back button.
    }
    return page;
}

// Where the cursor starts on a page: their chart in the course list, else the top.
function startCursor() {
    for (var k = 0; k < items.length; k++)
        if (items[k].theirs == true) return k;
    return 0;
}

function pick() {
    if (cursor >= items.length) return;
    var it = items[cursor];
    if (it.step != undefined) {
        editing = editing == cursor ? -1 : cursor;
        Wd.request("sound.play", "ui.don");
        return;
    }
    it.act();
}

// --- drawing ---
var clock = 0;
var focus = -1;
var fade = 1;        // 1: the home cards, 0: Find a room's rows
var homeCursor = 0;  // the card the cursor was on, for coming back
var focusFrame = 0;
var spread = [1, 0, 0, 0, 0];
var startSpread = [];
// Filled from the local ModeBoard and arrow clips by the Green host.
var entryMotion = {start: 0, width: [], border: [], travel: [], opacity: [], glow: []};
var festival = self.festival;
var papers = ["blue", "orange", "green", "purple", "pink"];
self.festivalTitle.text = "Online Play";
// Position upright glyphs once. Spaces get a shorter advance between words.
function fillColumn(column, label) {
    var count = 0;
    var units = 0;
    for (var c = 0; c < label.length; c++) units += label.charAt(c) == " " ? 0.38 : 1;
    var step = Math.min(48, 364 / units);
    var y = 210 - step * (units - 1) / 2;
    for (var c = 0; c < label.length; c++) {
        var ch = label.charAt(c);
        if (ch == " ") {
            y += step * 0.38;
        } else {
            var glyph = column["g" + count];
            glyph.text = ch;
            glyph._y = y;
            glyph._xscale = glyph._yscale = step / 46 * 100;
            count++;
            y += step;
        }
    }
}

function showHome(page, live, at) {
    var right = Wd.get("player.side") == 1;
    var selected = at < 5 ? at : 0;
    var x = (1280 - (304 + 4 * 116 + 4 * 31)) / 2;
    // A second rim hit starts from the widths on screen, even during expansion.
    if (focus != at) {
        focus = at;
        focusFrame = 0;
        for (var n = 0; n < 5; n++) startSpread[n] = spread[n];
    }
    var installed = entryMotion.width.length > 0;
    var steps = installed ? entryMotion.width.length : 8;
    var hold = focusFrame - steps;
    var amountIn = hold >= 0 ? 1 : (installed ? entryMotion.width[focusFrame] : focusFrame / (steps - 1));
    var border = hold < 0 ? 0 : (installed ? entryMotion.border[Math.min(hold, entryMotion.border.length - 1)] : Math.max(0, 1 - hold / 24));
    var arrow = installed ? (entryMotion.start + focusFrame) % entryMotion.travel.length : focusFrame % 30;
    var offset = installed ? entryMotion.travel[arrow] : -arrow;
    var opacity = installed ? entryMotion.opacity[arrow] : 1 - arrow / 29;
    var showArrows = live && at < homeButtons.length && hold >= 0;
    self.leftArrow._visible = showArrows && at > 0;
    self.rightArrow._visible = showArrows && at < homeButtons.length - 1;
    self.leftArrow._alpha = self.rightArrow._alpha = opacity * 100;
    focusFrame++;
    var glow = entryMotion.glow;
    festival.lanterns._alpha = glow.length > 0 ? 100 * glow[clock % glow.length] : 50;
    clock++;
    self.mascot._x = right ? 830 : -150;
    self.mascot._y = 125;
    festival.standLeft._visible = !right;
    festival.standRight._visible = right;
    for (var i = 0; i < 5; i++) {
        var btn = homeButtons[i];
        var open = selected == i;
        var on = live && at == i;
        var target = open ? 1 : 0;
        var amount = startSpread[i] + (target - startSpread[i]) * amountIn;
        spread[i] = amount;
        var w = 116 + 188 * amount;
        btn._x = x;
        btn._y = 132;
        btn.hit._xscale = btn.windowMask._xscale = w / 4 * 100;
        btn.hit._yscale = btn.windowMask._yscale = 10500;
        btn.wide._xscale = w / 304 * 100;
        btn.flash._visible = on && hold >= 0;
        btn.flash._alpha = border * 100;
        if (on) {
            self.leftArrow._x = x - 8 + offset;
            self.rightArrow._x = x + w + 7 - offset;
        }
        if (btn.caption == undefined) {
            btn.caption = HOME_LABELS[i];
            fillColumn(btn.choice, btn.caption.toUpperCase());
            btn.expanded.text = btn.caption;
            btn.expanded._y = 363;
            for (var k = 0; k < ICONS.length; k++) {
                btn["i_" + ICONS[k]]._visible = false;
                btn[papers[k]]._visible = i == k;
            }
        }
        // Keep the paper at full size and reveal it symmetrically through the moving frame.
        btn[papers[i]]._x = (w - 373.33) / 2; // the song-select paper at its own 640:720, as tall as the card
        var art = btn["i_" + ICONS[i]];
        var reveal = Math.max(0, Math.min(1, (amount - 0.32) / 0.68));
        art._x = btn.choice._x = btn.expanded._x = w / 2;
        art._y = 182;
        art._xscale = art._yscale = 86;
        btn.expanded._xscale = btn.expanded._yscale = Math.min(1, (w - 30) / 274) * 100;
        art._visible = btn.expanded._visible = reveal > 0;
        art._alpha = btn.expanded._alpha = 100 * reveal;
        btn.choice._visible = amount < 0.5;
        btn.choice._alpha = Math.max(0, 100 - amount * 200);
        pressable(btn, page.layout == "home" ? i : undefined); // fading out behind the rooms: not pressable
        x += w + 31;
    }
}

// Find a room: a bar per room (red and lifted under the cursor, the entry's arrow beside it), a lock at the left when it
// has a password, the name and the host; the note when none are open.
function showRooms(page, alpha) {
    self.roomList._alpha = alpha;
    var entries = [];
    var offset = page.body != "" ? 1 : 0;
    if (offset > 0) entries.push({kind: "note", label: page.body});
    for (var i = 0; i < items.length; i++) entries.push(items[i]);
    var firstRow = Math.max(0, Math.min(cursor + offset - 2, entries.length - ROOM_ROWS));
    var t = entryMotion.travel;
    var arrow = t.length > 0 ? (entryMotion.start + clock) % t.length : clock % 30;
    for (var r = 0; r < ROOM_ROWS; r++) {
        var rw = roomRows[r];
        var e = entries[firstRow + r];
        rw._visible = e != undefined;
        if (!rw._visible) continue;
        var index = firstRow + r - offset;
        var on = e.kind != "note" && index == cursor;
        var w = ROOM_W + (on ? 20 : 0);
        rw._x = on ? -10 : 0;
        rw.barYellow._visible = !on;
        rw.barRed._visible = on;
        rw.barYellow._xscale = rw.barRed._xscale = w / 304 * 100;
        var room = e.kind == "room";
        rw.lock._visible = room && e.locked;
        rw.valueBack._visible = rw.value._visible = false;
        rw.name.text = e.label; // cut with an ellipsis before the host
        rw.host._visible = room && e.host != undefined;
        rw.host.text = e.host == undefined ? "" : e.host;
        rw.host._x = w - 20;
        rw.pointer._visible = on;
        rw.pointer._x = -38 + (t.length > 0 ? t[arrow] : -arrow);
        rw.pointer._alpha = (t.length > 0 ? entryMotion.opacity[arrow] : 1 - arrow / 29) * 100;
        rw.hit._xscale = w / 4 * 100;
        rw.hit._yscale = 72 / 4 * 100;
        pressable(rw, e.kind == "note" ? undefined : index);
    }
    // ponytail: no more-above/below marks yet; the window follows the cursor. Add the entry's arrows if lists get long.
}

// A room on the festival: both drums (the partner's empty until they join, a note above it), the code on a plaque, the
// VS badge, the status, and Choose a song and the host's settings as bars.
function showRoom(page) {
    var right = Wd.get("player.side") == 1;
    festival.standLeft._visible = festival.standRight._visible = true;
    var partner = Wd.get("partner.joined") == true;
    var link = Wd.get("partner.link");
    var ping = Wd.get("partner.ping");
    self.partnerNote._x = right ? 150 : 1130;
    // Above the empty drum until the partner's Don-chan stands on it; the link then in the banner's middle.
    self.partnerNote._visible = !partner;
    self.partnerNote.text = page.searching ? "Searching..." : "Waiting...";
    self.mascotPartner._visible = partner;
    self.mascotPartner._x = right ? -150 : 830;
    self.mascotPartner._y = 125;
    self.linkNote._visible = partner;
    self.linkNote.text = link == undefined ? "Ready!"
        : (link == "relayed" ? "Relayed" : "Direct") + (ping == undefined ? "" : " · " + ping + " ms");
    var code = Wd.get("room.code");
    self.codePlaque._visible = code != undefined;
    self.codePlaque.code.text = code == undefined ? "" : code;
    var t = entryMotion.travel;
    var arrow = t.length > 0 ? (entryMotion.start + clock) % t.length : clock % 30;
    for (var r = 0; r < SET_ROWS; r++) {
        var rw = setRows[r];
        var it = items[r];
        rw._visible = it != undefined;
        if (!rw._visible) continue;
        var on = r == cursor;
        var w = SET_W + (on ? 16 : 0);
        rw._x = on ? -8 : 0;
        rw.barYellow._visible = !on;
        rw.barRed._visible = on;
        rw.barYellow._xscale = rw.barRed._xscale = w / 304 * 100;
        rw.name.text = it.label;
        var setting = it.kind == "setting";
        rw.valueBack._visible = rw.value._visible = setting;
        if (setting) {
            rw.value.text = it.right;
            var vw = Math.max(90, rw.value.textWidth + 32);
            rw.valueBack._xscale = vw / 40 * 100;
            rw.valueBack._yscale = 34 / 40 * 100;
            rw.valueBack._x = w - 14 - vw;
            rw.valueBack._y = (SET_H - 34) / 2;
            rw.value._x = w - 14 - vw / 2;
        }
        rw.pointer._visible = on;
        rw.pointer._x = -38 + (t.length > 0 ? t[arrow] : -arrow);
        rw.pointer._alpha = (t.length > 0 ? entryMotion.opacity[arrow] : 1 - arrow / 29) * 100;
        rw.hit._xscale = w / 4 * 100;
        pressable(rw, r);
    }
}

function showList(page) {
    var plate = page.song != undefined;
    self.plate._visible = plate;
    if (plate) {
        self.plate.title.text = page.song;
        self.plate.sub.text = page.songSub == undefined ? "" : page.songSub;
        var fromW = chip(self.plate, "fromBack", "from", page.picked, RED, WHITE);
        var countW = chip(self.plate, "countBack", "count", page.charts != undefined ? page.charts + (page.charts == 1 ? " CHART" : " CHARTS") : undefined, INK, WHITE);
        self.plate.fromBack._x = 840 - 16 - fromW;
        self.plate.from._x = self.plate.fromBack._x + 12;
        self.plate.countBack._x = self.plate.fromBack._x - 8 - countW;
        self.plate.count._x = self.plate.countBack._x + 12;
    }
    self.body._visible = page.body != "";
    self.body.text = page.body;
    var top = plate ? 222 : page.body != "" ? 120 + Math.min(240, self.body.textHeight + 30) : 120;
    var fit = Math.max(2, Math.min(MAX_ROWS, Math.floor((600 - top) / ROW)));
    self.list._y = top;
    first = Math.max(0, Math.min(cursor - Math.floor(fit / 2), items.length - fit));
    for (var i = 0; i < MAX_ROWS; i++) {
        var rw = rows[i];
        var at = first + i;
        rw._visible = i < fit && at < items.length;
        if (!rw._visible) continue;
        var it = items[at];
        var on = at == cursor;
        rw.tick._visible = on;
        rw.line._visible = !on;
        Wd.tint(rw.line, at % 2 == 0 ? WHITE : 0xfdeccb);
        rw.arrow._visible = on;
        rw._x = on ? -12 : 0;
        var tabbed = it.tab != undefined;
        rw.tab._visible = rw.tabText._visible = tabbed;
        if (tabbed) {
            Wd.tint(rw.tab, it.colour);
            rw.tabText.text = it.tab;
        }
        rw.main._x = tabbed ? 134 : 28;
        // An option always shows its arrows: a tap on the left half steps it down, on the right half up.
        rw.main.text = it.step != undefined ? "◀  " + it.label : it.label;
        var starred = it.stars != undefined;
        rw.dots._visible = rw.stars._visible = starred;
        if (starred) {
            rw.stars.text = "★" + it.stars;
            for (var d = 0; d < 10; d++) Wd.tint(rw.dots["d" + d], d < it.stars ? YELLOW : 0xe6d9bd);
        }
        rw.right.text = it.step != undefined ? "▶" : it.right == undefined ? "" : it.right;
        rw.host._visible = rw.hostBack._visible = it.theirs == true;
        if (it.theirs == true) {
            rw.host.text = "HOST";
            Wd.tint(rw.host, INK);
            var hw = rw.host.textWidth + 24;
            rw.hostBack._xscale = hw / 40 * 100;
            rw.hostBack._x = 610 - 12 - hw;
            rw.host._x = rw.hostBack._x + 12;
        }
        pressable(rw, at);
    }
    // More above or below: a chevron and how many; a long list has a scrollbar.
    var below = items.length - first - fit;
    self.moreUp._visible = first > 0;
    self.moreUp._y = top - 14;
    upMark.n.text = first + " more";
    self.moreDown._visible = below > 0;
    self.moreDown._y = top + fit * ROW + 4;
    downMark.n.text = below + " more";
    var scrolls = items.length > fit;
    self.track._visible = self.thumb._visible = scrolls;
    if (scrolls) {
        var h = fit * ROW - 6;
        self.track._y = top;
        self.track._yscale = h / 40 * 100;
        self.thumb._y = top + 4 + (h - 8) * first / items.length;
        self.thumb._yscale = (h - 8) * fit / items.length / 40 * 100;
    }
}

// A long question on the entry's information board over the festival: the heading, the text, the answers in a row.
var dialogAnswers = [self.infoDialog.a0, self.infoDialog.a1, self.infoDialog.a2];
function showDialog(page) {
    var d = self.infoDialog;
    d.heading.text = page.tab;
    d.body.text = page.body;
    var n = Math.min(3, items.length);
    var x = -(n * 304 + (n - 1) * 24) / 2;
    for (var i = 0; i < 3; i++) {
        var a = dialogAnswers[i];
        a._visible = i < n;
        if (i >= n) continue;
        a._x = x + i * 328;
        answer(a, items[i].label, cursor == i, 112);
        pressable(a, i);
    }
}

function showModal(p) {
    var up = p == "prompt" || Wd.get("lobby.field") != undefined;
    self.modal._visible = up;
    if (!up) return;
    var kind = Wd.get("lobby.prompt");
    var typed = Wd.get("lobby.typed");
    if (typed == undefined) typed = "";
    var m = self.modal;
    m.title._visible = m.tabFill._visible = m.tabRim._visible = false; // the question says it
    m.line.text = kind == "code" ? "Type your friend's room code" : kind == "name" ? "Name your room" : "Type the password";
    m.codes._visible = kind == "code";
    m.fieldBox._visible = m.field._visible = kind != "code";
    if (kind == "code") {
        for (var i = 0; i < 6; i++) {
            m.codes["c" + i].text = i < typed.length ? typed.charAt(i) : "";
            Wd.tint(m.codes["box" + i], i < typed.length ? WHITE : 0xfdeccb);
        }
        m.codes.caret._visible = typed.length < 6;
        m.codes.caret._x = -6 * 39 + typed.length * 78 + 15;
        Wd.tint(m.codes.caret, RED);
    } else {
        m.field.text = typed + "|";
    }
    Wd.tint(m.fieldBox, 0xfff6e0);
    // Enter answers OK, Escape cancels: OK carries the arrow.
    var cancelOn = Wd.get("lobby.cancelChosen") == true;
    answer(m.ok, kind == "code" ? "Join" : "OK", !cancelOn, 58);
    answer(m.cancel, "Cancel", cancelOn, 58);
    m.hint._visible = false;
}
self.modal.ok.hit._visible = self.modal.cancel.hit._visible = false;
self.modal.ok.hitArea = self.modal.ok.hit;
self.modal.cancel.hitArea = self.modal.cancel.hit;
self.modal.ok.onRelease = function() { ask("lobby.submit"); };
self.modal.cancel.onRelease = function() { ask("lobby.cancel"); };

function showKeys() {
    var k = self.keys;
    k.label.text = editing >= 0 ? "Rim: change" : "Rim: move";
    k.label2.text = editing >= 0 ? "Face: done" : "Face: select";
    k.faceDot._x = 44 + k.label.textWidth + 26;
    k.label2._x = k.faceDot._x + 22;
    var w = k.label2._x + k.label2.textWidth + 20;
    k.back._xscale = w / 40 * 100;
    k._x = 640 - w / 2;
    k._visible = items.length > 0 && !self.modal._visible;
}

self.onEnterFrame = function() {
    var p = Wd.get("lobby.page");
    // A prompt is drawn over the page it was asked from (the room for its password).
    var prompting = p == "prompt";
    if (prompting && Wd.get("lobby.under") != undefined) p = Wd.get("lobby.under");
    var page = build(p);
    items = page.items;
    var key = p + "|" + page.layout + "|" + Wd.get("pick.title");
    if (key != shownKey) {
        shownKey = key;
        editing = -1;
        cursor = page.layout == "home" ? homeCursor : startCursor();
    }
    if (cursor >= items.length) cursor = items.length - 1;
    if (cursor < 0) cursor = 0;
    if (page.layout == "home") homeCursor = cursor; // back from the rooms: on Find a room again
    setTab(page.tab, page.colour);
    var home = page.layout == "home", rooms = page.layout == "rooms", room = page.layout == "room", list = page.layout == "list";
    var dialog = page.layout == "dialog";
    // The festival pages: the cards fade out into the rooms and back in (about a sixth of a second).
    var festive = home || rooms || room || dialog;
    fade = Math.max(0, Math.min(1, fade + (home ? 0.1 : -0.1)));
    if (!festive) fade = 1;
    self.buttons._visible = festive && fade > 0;
    self.buttons._alpha = fade * 100;
    self.roomList._visible = rooms;
    self.conn._visible = false; // ponytail: the switch stays in the movie unused; drop it when the lobby is redrawn
    self.backBtn._visible = false; // Escape and the round back button leave
    self.me._visible = self.them._visible = self.vs._visible = self.vsText._visible = false; // ponytail: the old room cards stay in the movie unused
    self.codeCard._visible = self.settings._visible = self.actions._visible = false;
    self.infoDialog._visible = dialog;
    self.setList._visible = self.codePlaque._visible = self.vsBadge._visible = self.partnerNote._visible = room;
    self.festival._visible = self.festivalTitle._visible = self.mascot._visible = festive;
    if (!room) self.mascotPartner._visible = self.linkNote._visible = false;
    self.festivalTitle.text = rooms ? "Find a room" : room ? page.tab : "Online Play";
    self.bg._visible = self.board._visible = self.heading._visible = !festive;
    self.tabFill._visible = self.tabRim._visible = !festive;
    self.status._visible = !festive;
    // In the banner's other half, until a partner's name board takes it: then under the VS badge.
    var joined = room && Wd.get("partner.joined") == true;
    self.statusHome._visible = festive && !joined;
    self.roomStatus._visible = joined;
    self.statusHome._x = Wd.get("player.side") == 1 ? 320 : 960;
    self.keys._y = home ? 579 : 668;
    self.list._visible = list;
    if (!list) self.plate._visible = self.body._visible = self.moreUp._visible = self.moreDown._visible = self.track._visible = self.thumb._visible = false;
    if (!home) self.leftArrow._visible = self.rightArrow._visible = false;
    if (festive) showHome(page, home && !prompting, home ? cursor : homeCursor);
    if (rooms) showRooms(page, (1 - fade) * 100);
    else if (room) showRoom(page);
    else if (dialog) showDialog(page);
    else if (!home) showList(page);
    showModal(prompting ? "prompt" : p);
    if (festive) self.keys._visible = false;
    else showKeys();
};

// --- input ---
function hit(side, part) {
    if (items.length == 0 || self.modal._visible) return;
    if (part == "don") {
        pick();
        return;
    }
    if (editing >= 0 && editing < items.length) {
        items[editing].step(side == "left" ? -1 : 1);
        Wd.request("sound.play", "ui.ka");
        return;
    }
    cursor = (cursor + (side == "left" ? -1 : 1) + items.length) % items.length;
    Wd.request("sound.play", "ui.ka");
}
// Either drum moves the cursor (one player online, on whichever side).
Wd.on("drum.hit", hit, 1);
Wd.on("drum.hit", hit, 2);

var wheel = {};
wheel.onMouseWheel = function(delta) {
    if (items.length == 0 || delta == 0 || self.modal._visible) return;
    if (editing >= 0 && editing < items.length) {
        items[editing].step(delta > 0 ? 1 : -1);
        Wd.request("sound.play", "ui.ka");
        return;
    }
    var to = Math.max(0, Math.min(items.length - 1, cursor + (delta > 0 ? -1 : 1)));
    if (to == cursor) return;
    cursor = to;
    Wd.request("sound.play", "ui.ka");
};
// A finger dragging the list: a row's height moves the cursor a row.
wheel.onMouseMove = function() {
    if (dragY == undefined || self.modal._visible) return;
    var dy = _root._ymouse - dragY;
    if (Math.abs(dy) < ROW) return;
    dragged = true;
    dragY += dy > 0 ? ROW : -ROW;
    var to = Math.max(0, Math.min(items.length - 1, cursor + (dy > 0 ? -1 : 1)));
    if (to == cursor) return;
    cursor = to;
    editing = -1;
    Wd.request("sound.play", "ui.ka");
};
wheel.onMouseUp = function() { dragY = undefined; };
Mouse.addListener(wheel);

stop();
