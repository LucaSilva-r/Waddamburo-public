// Online play over the entry's screen: a room, the course list, the questions and the prompts. Its first choices and the
// public rooms are boards of the entry's own (games/nijiiro/skin/entry/main.as), and this shows nothing meanwhile.
// The engine supplies the lobby state and handles typing. Rims move the cursor, DON chooses.
var self = this;
var INK = 0x1a1a1a, WHITE = 0xffffff, RED = 0xef3d2b, YELLOW = 0xffd21a;
var BROWN = 0x6b5a3a;
var COURSE = {easy: 0xff7d2a, normal: 0x86c23d, hard: 0x3a8fd6, oni: 0xe0306f, ura: 0x7a3fd0};
var COURSE_NAME = {easy: "Easy", normal: "Normal", hard: "Hard", oni: "Oni", ura: "Ura Oni"};
var ROW = 68;
var MAX_ROWS = 7;

var items = [];      // this frame's choices: {kind, label, act, ...}
var cursor = 0;
var first = 0;       // the list's top row (a long list scrolls)
var editing = -1;    // the option being changed, -1 none
var shownKey = "";
var japanese = false;
var dragY = undefined, dragged = false;

function word(field, value) {
    if (field.text != value) field.text = value;
}
function ask(name, a, b) {
    var taken = b != undefined ? Wd.request(name, a, b) : a != undefined ? Wd.request(name, a) : Wd.request(name);
    Wd.request("sound.play", taken ? "ui.don" : "ui.ka");
}
function item(kind, label, act) { return {kind: kind, label: label, act: act}; }

// The pointer: a hidden box over the whole clip takes it.
function pressable(clip, index) {
    clip.index = index;
    if (clip.bound) return;
    clip.bound = true;
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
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
var rows = [];
for (var r = 0; r < MAX_ROWS; r++) {
    var rw = self.list.attachMovie("row", "r" + r, r);
    rw._y = r * ROW;
    rw.slot = r;
    rows.push(rw);
}
// A room's choices (Choose a song, the host's settings): the same bars, lower.
var SET_ROWS = 4, SET_H = 52, SET_W = 540;
var setRows = [];
for (var q2 = 0; q2 < SET_ROWS; q2++) {
    var sr = self.setList.attachMovie("roomRow", "s" + q2, q2);
    sr._y = q2 * (SET_H + 16);
    sr.barYellow._yscale = sr.barRed._yscale = SET_H / 72 * 100;
    sr.name._y = sr.value._y = SET_H / 2;
    sr.name._x = 48;
    sr.hit._yscale = SET_H / 4 * 100;
    Wd.tint(sr.valueBack, INK);
    sr.edge._yscale = SET_H + 12;
    pressable(sr, q2);
    setRows.push(sr);
}
var upMark = self.moreUp.attachMovie("more", "m", 0);
var downMark = self.moreDown.attachMovie("more", "m", 0);
downMark.chev._rotation = 180;

Wd.tint(self.track, 0xe6d9bd);
Wd.tint(self.thumb, RED);
Wd.tint(self.keys.back, INK);
Wd.tint(self.keys.rimDot, 0xe9f3f2);
Wd.tint(self.keys.faceDot, 0xf4836f);
Wd.tint(self.modal.veil, 0x000000);
self.modal.veil._alpha = 45;
Wd.tint(self.infoDialog.veil, 0x000000);
self.infoDialog.veil._alpha = 45;

// A chip under a name: a pill as wide as its words.
function chip(card, back, field, word, fill, ink) {
    var shown = word != undefined && word != "";
    card[back]._visible = card[field]._visible = shown;
    if (!shown) return 0;
    if (card[field].text != word) card[field].text = word;
    var w = card[field].textWidth + 24;
    card[back]._xscale = w / 40 * 100;
    Wd.tint(card[back], fill);
    Wd.tint(card[field], ink);
    return w;
}

function answer(btn, label, on, y) {
    btn.barRed._visible = btn.edge._visible = on;
    btn.barYellow._visible = !on;
    word(btn.label, label);
    btn._y = y;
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
    var page = {layout: "list", items: [], body: "", tab: "Online"};
    var list = page.items;
    if (p == undefined || p == "home" || p == "rooms" || p == "prompt") {
        page.layout = "none";
    } else if (p == "problem") {
        page.layout = "dialog";
        page.tab = japanese ? "オンライン対戦" : "Online Play";
        page.body = Wd.get("lobby.problem");
        list.push(item("action", "OK", function() { ask("lobby.back"); }));
    } else if (p == "warning") {
        page.layout = "dialog";
        page.tab = "How online play connects";
        page.body = "Direct: your game connects straight to the other player's. Fastest, but they can see your IP address.\n\n"
            + "Relay only: everything goes through the server, so neither of you sees the other's address. Hits arrive a little later.\n\nYou can change this later in Settings › Network.";
        list.push(item("action", "Connect directly", function() { ask("lobby.connect", "direct"); }));
        list.push(item("action", "Relay only", function() { ask("lobby.connect", "relay"); }));
        // No "Not now": opening online means answering; Escape and the back button still leave.
    } else if (p == "share") {
        page.layout = "dialog";
        page.tab = "Share your song";
        page.body = "When the other player doesn't have your custom song, its chart and audio are sent to them.\n\n"
            + "It only stays in their game's memory. You're asked this once.";
        list.push(item("action", "Share it", function() { ask("lobby.answer", true); }));
        list.push(item("action", "Don't share", function() { ask("lobby.answer", false); }));
    } else if (p == "searching") {
        // A room still looking for its partner: no settings; Escape or back stops searching.
        page.layout = "room";
        page.searching = true;
        page.tab = Wd.word("mode_select_quick");
        list.push(item("action", japanese ? "検索をやめる" : "Stop searching", function() { ask("lobby.back"); }));
    } else if (p == "room" && Wd.get("pick.title") != undefined) {
        // Their song came: this player's chart for it, then the play options.
        page.tab = "Pick your course";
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
// A room: a note over the drum its partner will take, the code on a plaque, the VS badge, the status, and Choose a song and the host's settings as bars.
function showRoom(page) {
    var right = Wd.get("player.side") == 1;
    var partner = Wd.get("partner.joined") == true;
    var link = Wd.get("partner.link");
    var ping = Wd.get("partner.ping");
    self.partnerNote._x = right ? 150 : 1130;

    self.partnerNote._visible = !partner && !page.searching;
    word(self.partnerNote, japanese ? "待機中…" : "Waiting...");
    self.linkNote._visible = partner;
    word(self.linkNote, link == undefined ? "Ready!"
        : (link == "relayed" ? "Relayed" : "Direct") + (ping == undefined ? "" : " · " + ping + " ms"));
    var code = Wd.get("room.code");
    self.codePlaque._visible = code != undefined;
    word(self.codePlaque.code, code == undefined ? "" : code);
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
        word(rw.name, it.label);
        var setting = it.kind == "setting";
        var vw = 0;
        rw.valueBack._visible = rw.value._visible = setting;
        if (setting) {
            word(rw.value, it.right);
            vw = Math.max(90, rw.value.textWidth + 32);
            rw.valueBack._xscale = vw / 40 * 100;
            rw.valueBack._yscale = 34 / 40 * 100;
            rw.valueBack._x = w - 45 - vw;
            rw.valueBack._y = (SET_H - 34) / 2;
            rw.value._x = w - 45 - vw / 2;
        }
        rw.hit._xscale = w / 4 * 100;
        rw.edge._visible = on;
        rw.edge._xscale = w + 12;
        rw.less._visible = rw.more._visible = setting;
        rw.less._x = w - vw - 69;
        rw.more._x = w - 28;
    }
}

function showList(page) {
    var plate = page.song != undefined;
    self.plate._visible = plate;
    if (plate) {
        word(self.plate.title, page.song);
        word(self.plate.sub, page.songSub == undefined ? "" : page.songSub);
        var fromW = chip(self.plate, "fromBack", "from", page.picked, RED, WHITE);
        var countW = chip(self.plate, "countBack", "count", page.charts != undefined ? page.charts + (page.charts == 1 ? " CHART" : " CHARTS") : undefined, INK, WHITE);
        self.plate.fromBack._x = 840 - 16 - fromW;
        self.plate.from._x = self.plate.fromBack._x + 12;
        self.plate.countBack._x = self.plate.fromBack._x - 8 - countW;
        self.plate.count._x = self.plate.countBack._x + 12;
    }
    var top = plate ? 222 : 120;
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
        rw.edge._visible = rw.tick._visible = on;
        rw.line._visible = !on;
        Wd.tint(rw.line, at % 2 == 0 ? WHITE : 0xfdeccb);
        rw.arrow._visible = on;
        rw._x = on ? -12 : 0;
        var tabbed = it.tab != undefined;
        rw.tab._visible = rw.tabText._visible = tabbed;
        if (tabbed) {
            Wd.tint(rw.tab, it.colour);
            word(rw.tabText, it.tab);
        }
        rw.main._x = tabbed ? 134 : 28;
        // An option always shows its arrows: a tap on the left half steps it down, on the right half up.
        word(rw.main, it.step != undefined ? "◀  " + it.label : it.label);
        var starred = it.stars != undefined;
        rw.dots._visible = rw.stars._visible = starred;
        if (starred) {
            word(rw.stars, "★" + it.stars);
            for (var d = 0; d < 10; d++) Wd.tint(rw.dots["d" + d], d < it.stars ? YELLOW : 0xe6d9bd);
        }
        word(rw.right, it.step != undefined ? "▶" : it.right == undefined ? "" : it.right);
        rw.host._visible = rw.hostBack._visible = it.theirs == true;
        if (it.theirs == true) {
            word(rw.host, "HOST");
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
    word(upMark.n, first + " more");
    self.moreDown._visible = below > 0;
    self.moreDown._y = top + fit * ROW + 4;
    word(downMark.n, below + " more");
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

// A long question on the entry's information board: the heading, the text, the answers in a row.
var dialogAnswers = [self.infoDialog.a0, self.infoDialog.a1];
function showDialog(page) {
    var d = self.infoDialog;
    word(d.heading, page.tab);
    d.message._visible = items.length == 1;
    d.body._visible = !d.message._visible;
    if (d.message._visible) word(d.message, page.body);
    else word(d.body, page.body);
    var n = Math.min(dialogAnswers.length, items.length);
    var x = -(n * 304 + (n - 1) * 24) / 2;
    for (var i = 0; i < dialogAnswers.length; i++) {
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
    word(m.line, kind == "code" ? "Type your friend's room code" : kind == "name" ? "Name your room" : "Type the password");
    m.codes._visible = kind == "code";
    m.fieldBox._visible = m.field._visible = kind != "code";
    if (kind == "code") {
        for (var i = 0; i < 6; i++) {
            word(m.codes["c" + i], i < typed.length ? typed.charAt(i) : "");
            Wd.tint(m.codes["box" + i], i < typed.length ? WHITE : 0xfdeccb);
        }
        m.codes.caret._visible = typed.length < 6;
        m.codes.caret._x = -6 * 39 + typed.length * 78 + 15;
        Wd.tint(m.codes.caret, RED);
    } else {
        word(m.field, typed + "|");
    }
    Wd.tint(m.fieldBox, 0xfff6e0);
    // Enter answers OK, Escape cancels: OK carries the arrow.
    var cancelOn = Wd.get("lobby.cancelChosen") == true;
    answer(m.ok, kind == "code" ? "Join" : "OK", !cancelOn, 58);
    answer(m.cancel, "Cancel", cancelOn, 58);
}
self.modal.ok.hit._visible = self.modal.cancel.hit._visible = false;
self.modal.ok.hitArea = self.modal.ok.hit;
self.modal.cancel.hitArea = self.modal.cancel.hit;
self.modal.ok.onRelease = function() { ask("lobby.submit"); };
self.modal.cancel.onRelease = function() { ask("lobby.cancel"); };

function showKeys() {
    var k = self.keys;
    word(k.label, editing >= 0 ? "Rim: change" : "Rim: move");
    word(k.label2, editing >= 0 ? "Face: done" : "Face: select");
    k.faceDot._x = 44 + k.label.textWidth + 26;
    k.label2._x = k.faceDot._x + 22;
    var w = k.label2._x + k.label2.textWidth + 20;
    k.back._xscale = w / 40 * 100;
    k._x = 640 - w / 2;
    k._visible = items.length > 0 && !self.modal._visible;
}

self.onEnterFrame = function() {
    var p = Wd.get("lobby.problem") != undefined ? "problem" : Wd.get("lobby.page");
    // A prompt is drawn over the page it was asked from (the room for its password).
    var prompting = p == "prompt";
    if (prompting && Wd.get("lobby.under") != undefined) p = Wd.get("lobby.under");
    japanese = Wd.get("app.language") == "ja";
    var page = build(p);
    items = page.items;
    var key = p + "|" + page.layout + "|" + Wd.get("pick.title");
    if (key != shownKey) {
        shownKey = key;
        editing = -1;
        cursor = startCursor();
    }
    if (cursor >= items.length) cursor = items.length - 1;
    if (cursor < 0) cursor = 0;
    if (page.layout == "list") word(self.heading, page.tab);
    var room = page.layout == "room", list = page.layout == "list";
    var dialog = page.layout == "dialog";
    self.infoDialog._visible = dialog;
    self.setList._visible = self.codePlaque._visible = self.vsBadge._visible = self.partnerNote._visible = room;
    self.festivalTitle._visible = self.roomStatus._visible = room;
    if (room) word(self.festivalTitle, page.tab);
    else self.linkNote._visible = false;
    self.shade._visible = self.board._visible = self.heading._visible = self.status._visible = list;
    self.list._visible = list;
    if (!list) self.plate._visible = self.moreUp._visible = self.moreDown._visible = self.track._visible = self.thumb._visible = false;
    if (room) showRoom(page);
    else if (dialog) showDialog(page);
    else if (list) showList(page);
    showModal(prompting ? "prompt" : p);
    if (list) showKeys();
    else self.keys._visible = false;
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
