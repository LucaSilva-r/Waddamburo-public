// The online lobby in Green's look. The engine says which page the lobby is on (lobby.page) and how the room stands
// (room.*, partner.*, match.*, pick.*); this draws the page and keeps a cursor over its choices: rims move it, DON
// picks, each choice asks the engine (Wd.request). Four layouts: home (five festival cards;
// the connection is chosen in Settings › Network), the public rooms (the festival stays, the cards fade out and the
// rooms come in as dani select's bars), a room (both cards facing each other, the code and the host's settings, the song button) and a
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
        if (dragged || this.index == undefined || this.index >= items.length) return;
        cursor = this.index;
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
for (var b = 0; b < 5; b++) {
    var btn = self.buttons.attachMovie("tile", "b" + b, b);
    homeButtons.push(btn);
}
var chooseBtn = self.actions.attachMovie("button", "choose", 0);
var leaveBtn = self.actions.attachMovie("button", "leave", 1);
var settingClips = [];
for (var s = 0; s < 3; s++) {
    var st = self.settings.attachMovie("setting", "s" + s, s);
    st._y = s * 58;
    settingClips.push(st);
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
var upMark = self.moreUp.attachMovie("more", "m", 0);
var downMark = self.moreDown.attachMovie("more", "m", 0);
downMark.chev._rotation = 180;

self.backBtn.label.text = "Back";
self.backBtn.hit._visible = false;
self.backBtn.hitArea = self.backBtn.hit;
self.backBtn.onRelease = function() { ask("lobby.back"); };
Wd.tint(self.track, 0xe6d9bd);
Wd.tint(self.thumb, RED);
self.vsText.text = "VS";
self.codeCard.caption.text = "ROOM CODE";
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
Wd.tint(self.modal.tabFill, GREEN);

// A button w by h: its drop, fill and rim, the focus glow around it, the box the pointer takes.
function size(btn, w, h) {
    btn.tick._x = btn.tick._y = -7;
    btn.tick._xscale = (w + 14) / 48 * 100;
    btn.tick._yscale = (h + 14) / 48 * 100;
    btn.drop._y = 6;
    btn.drop._xscale = btn.fill._xscale = btn.rim._xscale = w / 48 * 100;
    btn.drop._yscale = btn.fill._yscale = btn.rim._yscale = h / 52 * 100;
    btn.hit._xscale = w / 4 * 100;
    btn.hit._yscale = h / 4 * 100;
    btn.w = w;
    btn.h = h;
}

// A button with one centred word.
function wordButton(btn, w, h, word, colour) {
    size(btn, w, h);
    Wd.tint(btn.fill, colour);
    btn.label._visible = btn.sub._visible = btn.subBack._visible = false;
    btn.i_lock._visible = false;
    btn.mid._visible = true;
    btn.mid._x = w / 2;
    btn.mid._y = h / 2;
    btn.mid.text = word;
}

// The cursor on a button: lifted, the glow around it, the yellow arrow at its left.
function focusButton(btn, on, baseY) {
    btn.tick._visible = on;
    btn.arrow._visible = on;
    btn.arrow._x = -8;
    btn.arrow._y = btn.h / 2;
    btn._y = baseY - (on ? 6 : 0);
}

// The first letter or digit of a name ("[LAWN] Red" gives L).
function initial(text) {
    if (text == undefined) return "";
    for (var c = 0; c < text.length; c++) {
        var ch = text.charAt(c);
        if (" []()【】「」<>{}._-~*#@!?".indexOf(ch) < 0) return ch.toUpperCase();
    }
    return "";
}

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

// A player's card: band in their side's colour, picture (or initial), name, title and dan, a note, a ribbon.
function showCard(card, side, name, title, dan, note, picture, ribbon, present) {
    card.side.text = side;
    Wd.tint(card.band, side == "1P" ? RED : KA);
    Wd.tint(card.disc, side == "1P" ? RED : KA);
    card.initial.text = present ? initial(name) : "?";
    card.initial._visible = !picture;
    card.name.text = present ? name : "Waiting…";
    card._alpha = present ? 100 : 55;
    var a = chip(card, "titleBack", "title", present ? title : undefined, 0xfdeccb, INK);
    // ponytail: the dan plate's number, not its name (1 Beginner .. 25 Tatsujin) until the engine says the name.
    var d = chip(card, "danBack", "dan", present && dan != undefined ? "Dan " + dan : undefined, PURPLE, WHITE);
    var x = 150 - (a + d + (a > 0 && d > 0 ? 6 : 0)) / 2;
    card.titleBack._x = x;
    card.title._x = x + 12;
    card.danBack._x = x + a + (a > 0 ? 6 : 0);
    card.dan._x = card.danBack._x + 12;
    var n = chip(card, "noteBack", "note", note, note == "HOST" ? YELLOW : 0x2c7a3a, note == "HOST" ? INK : WHITE);
    card.noteBack._x = 150 - n / 2;
    card.note._x = card.noteBack._x + 12;
    card.ribbon._visible = card.ribbonText._visible = ribbon != undefined;
    if (ribbon != undefined) {
        card.ribbonText.text = ribbon;
        card.ribbon._xscale = (card.ribbonText.textWidth + 32) / 48 * 100;
    }
}

function setTab(word, colour) {
    self.heading.text = word;
    var w = self.heading.textWidth + 64;
    self.tabFill._xscale = self.tabRim._xscale = w / 48 * 100;
    Wd.tint(self.tabFill, colour);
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
        list.push(item("button", "Quick play", function() { ask("lobby.quickPlay"); }));
        list.push(item("button", "Host a room", function() { ask("room.host"); }));
        list.push(item("button", "Find a room", function() { ask("rooms.show", true); }));
        list.push(item("button", "Join with code", function() { ask("room.joinCode"); }));
        list.push(item("button", "TaikOnline", function() { ask("lobby.donRoom"); }));
    } else if (p == "warning") {
        page.tab = "How online play connects";
        page.colour = KA;
        page.body = "Direct: your game connects straight to the other player's. Fastest, but they can see your IP address.\n\n"
            + "Relay only: everything goes through the server, so neither of you sees the other's address. Hits arrive a little later.\n\nYou can change this later in Settings › Network.";
        list.push(item("action", "Connect directly", function() { ask("lobby.connect", "direct"); }));
        list.push(item("action", "Relay only (private)", function() { ask("lobby.connect", "relay"); }));
        list.push(item("action", "Not now", function() { ask("lobby.answer", false); }));
    } else if (p == "share") {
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
        page.tab = "Quick play";
        page.body = "Looking for a player…";
        list.push(item("action", "Stop searching", function() { ask("room.leave"); }));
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
        var out = leave();
        out.kind = "leave";
        list.push(out);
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
            btn.caption = page.items[i].label;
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

function showRoom(page) {
    var partner = Wd.get("partner.joined") == true;
    var turn = Wd.get("match.turn");
    var link = Wd.get("partner.link");
    var ping = Wd.get("partner.ping");
    var linkNote = link == undefined ? undefined : (link == "relayed" ? "Relayed" : "Direct") + (ping == undefined ? "" : " · " + ping + " ms");
    showCard(self.me, "1P", Wd.get("lobby.name"), Wd.get("lobby.title"), Wd.get("lobby.dan"),
        Wd.get("room.isHost") == true ? "HOST" : undefined, Wd.get("lobby.avatar") == true, turn == "mine" ? "Your pick!" : undefined, true);
    showCard(self.them, "2P", Wd.get("partner.name"), Wd.get("partner.title"), Wd.get("partner.dan"), linkNote,
        Wd.get("partner.avatar") == true, partner && turn == "theirs" ? "Picking…" : undefined, partner);
    self.me._x = 116;
    self.them._x = 540;
    var code = Wd.get("room.code");
    self.codeCard._visible = code != undefined;
    self.codeCard.code.text = code == undefined ? "" : code;
    self.settings._y = code != undefined ? 216 : 104;
    var s = 0;
    for (var i = 0; i < page.items.length; i++) {
        var it = page.items[i];
        if (it.kind == "setting" && s < settingClips.length) {
            var st = settingClips[s];
            st._visible = true;
            st.label.text = it.label;
            st.value.text = it.right;
            var w = st.value.textWidth + 24;
            st.valueBack._xscale = w / 40 * 100;
            st.valueBack._x = 290 - 10 - w;
            st.value._x = st.valueBack._x + 12;
            Wd.tint(st.valueBack, INK);
            Wd.tint(st.value, WHITE);
            Wd.tint(st.fill, 0xfdeccb);
            st.tick._visible = cursor == i;
            pressable(st, i);
            s++;
        }
    }
    while (s < settingClips.length) {
        settingClips[s]._visible = false;
        s++;
    }
    var x = 116;
    chooseBtn._visible = false;
    for (var j = 0; j < page.items.length; j++) {
        var a = page.items[j];
        if (a.kind == "choose") {
            chooseBtn._visible = true;
            wordButton(chooseBtn, 560, 70, a.label, RED);
            chooseBtn._x = x;
            pressable(chooseBtn, j);
            focusButton(chooseBtn, cursor == j, 516);
            x += 584;
        } else if (a.kind == "leave") {
            wordButton(leaveBtn, 240, 62, a.label, WHITE);
            leaveBtn._x = x;
            pressable(leaveBtn, j);
            focusButton(leaveBtn, cursor == j, 520);
        }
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

function showModal(p) {
    var up = p == "prompt" || Wd.get("lobby.field") != undefined;
    self.modal._visible = up;
    if (!up) return;
    var kind = Wd.get("lobby.prompt");
    var typed = Wd.get("lobby.typed");
    if (typed == undefined) typed = "";
    var m = self.modal;
    m.title.text = kind == "code" ? "Join with code" : kind == "name" ? "Room name" : "Password";
    m.tabFill._xscale = m.tabRim._xscale = (m.title.textWidth + 64) / 48 * 100;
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
    wordButton(m.ok, 200, 60, kind == "code" ? "Join" : "OK", RED);
    wordButton(m.cancel, 200, 60, "Cancel", WHITE);
    m.ok.tick._visible = m.cancel.tick._visible = m.ok.arrow._visible = m.cancel.arrow._visible = false;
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
    // The festival pages: the cards fade out into the rooms and back in (about a sixth of a second).
    var festive = home || rooms;
    fade = Math.max(0, Math.min(1, fade + (home ? 0.1 : -0.1)));
    if (!festive) fade = 1;
    self.buttons._visible = festive && fade > 0;
    self.buttons._alpha = fade * 100;
    self.roomList._visible = rooms;
    self.conn._visible = false; // ponytail: the switch stays in the movie unused; drop it when the lobby is redrawn
    self.backBtn._visible = false; // Escape and the round back button leave
    self.me._visible = room;
    self.festival._visible = self.festivalTitle._visible = self.mascot._visible = festive;
    self.festivalTitle.text = rooms ? "Find a room" : "Online Play";
    self.bg._visible = self.board._visible = self.heading._visible = !festive;
    self.tabFill._visible = self.tabRim._visible = !festive;
    self.status._visible = !festive;
    self.statusHome._visible = festive;
    self.statusHome._x = Wd.get("player.side") == 1 ? 320 : 960;
    self.keys._y = home ? 579 : 668;
    self.them._visible = self.vs._visible = self.vsText._visible = room;
    self.codeCard._visible = self.settings._visible = self.actions._visible = room;
    self.list._visible = list;
    if (!list) self.plate._visible = self.body._visible = self.moreUp._visible = self.moreDown._visible = self.track._visible = self.thumb._visible = false;
    if (!home) self.leftArrow._visible = self.rightArrow._visible = false;
    if (festive) showHome(page, home && p != "prompt", home ? cursor : homeCursor);
    if (rooms) showRooms(page, (1 - fade) * 100);
    else if (room) showRoom(page);
    else if (!home) showList(page);
    showModal(p);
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
    if (dragY == undefined) return;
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
