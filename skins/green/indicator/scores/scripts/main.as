// The leaderboard in Green's look: what the engine says shows (scope board), drawn. The cursor (board.selected) is -3
// on close, -2 on the list switch, -1 on the difficulties, else on a play; the plays scroll to keep it in view. Each
// new board.revision is drawn, then answered with board.drawn.

var self = this;
var ROW = 52, TABW = 173.6;
var CLOSE = -3, KIND = -2, TABS = -1;
var INK = 0x1a1a1a, WHITE = 0xffffff;
var COURSE = {easy: 0xff7d2a, normal: 0x86c23d, hard: 0x3a8fd6, oni: 0xe0306f, ura: 0x7a3fd0};
var CROWN = {allGreat: 0xff5fb0, fullCombo: 0xffd21a, clear: WHITE};
var MEDAL = [0xffd21a, 0xd7dde3, 0xe69a5a];
// The list switch: board.list's ids, pressed as board.press("kind", 1..3).
var LISTS = [{id: "leaderboard", label: "Leaderboard"}, {id: "shinuchi", label: "Shinuchi"}, {id: "mine", label: "My plays"}];
var drawn = -1;
var made = 0;

Wd.tint(self.veil, 0x000000);
self.veil._alpha = 55;
self.heading.text = "Rankings";
self.close.label.text = "Close";

function attach(holder, id, x, y) {
    var clip = holder.attachMovie(id, "c" + made, made);
    made++;
    clip._x = x;
    clip._y = y;
    return clip;
}

function clearAll() {
    for (var i = 0; i < made; i++) {
        if (self.tabs["c" + i] != undefined) self.tabs["c" + i].removeMovieClip();
        if (self.list["c" + i] != undefined) self.list["c" + i].removeMovieClip();
        if (self.kinds["c" + i] != undefined) self.kinds["c" + i].removeMovieClip();
    }
    made = 0;
}

function thousands(n) {
    var s = "" + Math.floor(n);
    var out = "";
    while (s.length > 3) {
        out = "," + s.substr(s.length - 3) + out;
        s = s.substr(0, s.length - 3);
    }
    return s + out;
}

// The pointer: a hidden box over a whole row or tab takes it (hitArea), not only the words.
function pressable(clip, part, index) {
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
    clip.onRelease = function() { Wd.request("board.press", part, index); };
}

// The list switch, right-aligned before the close button: a black pill, the shown list's segment yellow.
function switches(selected) {
    // A guest (no account) has only their own plays: no switch.
    var lists = Wd.get("player.guest", Wd.get("player.side") == 1 ? 2 : 1) != true;
    self.kinds._visible = self.kindBack._visible = lists;
    if (!lists) {
        self.kindTick._visible = false;
        return;
    }
    var list = Wd.get("board.list");
    var x = 4;
    for (var k = 0; k < LISTS.length; k++) {
        var seg = attach(self.kinds, "seg", x, 0);
        pressable(seg, "kind", k + 1);
        seg.label.text = LISTS[k].label;
        var w = seg.label.textWidth + 28;
        var on = LISTS[k].id == list;
        seg.on._xscale = w / 40 * 100;
        seg.on._visible = on;
        Wd.tint(seg.label, on ? INK : WHITE);
        seg.hit._xscale = w / 4 * 100;
        x += w + 4;
    }
    var left = 914 - x;
    self.kinds._x = self.kindBack._x = left;
    self.kindBack._xscale = x / 40 * 100;
    self.kindTick._x = left - 6;
    self.kindTick._xscale = (x + 12) / 48 * 100;
    self.kindTick._visible = selected == KIND;
}

function course(t, tab, selected) {
    var clip = attach(self.tabs, "course", t * (TABW + 10), t == tab ? -4 : 0);
    pressable(clip, "tab", t);
    var level = Wd.get("board.tabLevel", t);
    clip.label.text = Wd.get("board.tabName", t);
    clip.star.text = level == undefined ? "" : "★" + level;
    var w = clip.label.textWidth + (level == undefined ? 0 : 8 + clip.star.textWidth);
    clip.label._x = (TABW - w) / 2;
    clip.star._x = clip.label._x + clip.label.textWidth + 8;
    var colour = COURSE[Wd.get("board.tabCourse", t)];
    Wd.tint(clip.fill, colour == undefined ? 0x888888 : colour);
    clip.drop._visible = t == tab;
    clip.rim._alpha = t == tab ? 100 : 60;
    clip.tick._visible = t == tab && selected == TABS;
}

function play(i, y, selected) {
    var clip = attach(self.list, "play", 0, y);
    pressable(clip, "play", i);
    var focused = i == selected && Wd.get("board.linkSelected") == true;
    var replayId = Wd.get("board.replayId", i);
    if (replayId != undefined) {
        var link = attach(self.list, "replayLink", 862, y);
        link.hit._visible = false;
        link.hitArea = link.hit;
        Wd.tint(link.disc, focused ? 0xffd21a : 0x3099dc);
        Wd.tint(link.icon, focused ? INK : WHITE);
        link.onRelease = function() { Wd.request("board.openReplay", replayId); };
    }
    var on = i == selected && !focused;
    clip.tick._visible = on;
    clip.line._visible = !on;
    Wd.tint(clip.line, i % 2 == 0 ? 0xfff6e0 : 0xfdeccb);
    var rank = Wd.get("board.rank", i);
    clip.rank.text = rank == undefined ? "" : "" + rank;
    clip.medal._visible = rank != undefined;
    Wd.tint(clip.medal, rank != undefined && rank <= 3 ? MEDAL[rank - 1] : WHITE);
    clip.who.text = Wd.get("board.name", i);
    var crown = Wd.get("board.crown", i);
    clip.crown._visible = CROWN[crown] != undefined;
    if (clip.crown._visible) Wd.tint(clip.crown, CROWN[crown]);
    if (crown == "local") clip.who._y = 14;
    clip.crownText.text = crown == "local" ? Wd.get("board.crownText", i) : "";
    clip.score.text = thousands(Wd.get("board.score", i));
    clip.score._alpha = crown == "local" ? 60 : 100;
    counts(clip, ("" + Wd.get("board.judges", i)).split(" / "));
    mods(clip.mods, i);
}

// Keep labels and right-aligned values in separate fixed columns.
function counts(clip, judges) {
    clip.goodLabel.text = "Good";
    clip.okLabel.text = "OK";
    clip.badLabel.text = "Bad";
    clip.good.text = judges[0];
    clip.ok.text = judges[1];
    clip.bad.text = judges[2];
    Wd.tint(clip.good, 0xe2600b);
    Wd.tint(clip.ok, 0x5b5b5b);
    Wd.tint(clip.bad, 0x2f6fb5);
}

// The play's options as black pills, right to left ending before the score.
function mods(holder, i) {
    var list = [];
    var speed = Wd.get("board.speed", i);
    if (speed != undefined && speed != 1) list.push("×" + speed);
    if (Wd.get("board.doron", i) == true) list.push("Hidden");
    if (Wd.get("board.abekobe", i) == true) list.push("Mirror");
    var random = Wd.get("board.random", i);
    if (random > 0) list.push(random == 2 ? "Chaos" : "Random");
    if (Wd.get("board.shinuchi", i) == true) list.push("Shinuchi");
    var x = 0;
    for (var m = list.length - 1; m >= 0; m--) {
        var pill = holder.attachMovie("opt", "m" + m, m);
        pill.label.text = list[m];
        var w = pill.label.textWidth + 14;
        pill.box._xscale = w / 40 * 100;
        x -= w;
        pill._x = x;
        x -= 4;
    }
}

function draw() {
    clearAll();
    var selected = Wd.get("board.selected");
    self.tabBox._xscale = self.tabBoxRim._xscale = (self.heading.textWidth + 80) / 48 * 100;
    self.closeTick._visible = selected == CLOSE;
    self.title.text = Wd.get("board.title");
    switches(selected);
    var tabs = Wd.get("board.tabCount");
    var tab = Wd.get("board.tab");
    for (var t = 0; t < tabs; t++) course(t, tab, selected);
    // The plays (or what shows instead), scrolled to keep the cursor in the middle. The board grows with the
    // interface size from the top: fewer rows fit above its bottom.
    var message = Wd.get("board.message");
    self.message.text = message == undefined ? "" : message;
    var count = message == undefined ? Wd.get("board.count") : 0;
    var grown = Wd.get("ui.scale");
    var k = grown > 1 ? grown : 1;
    var visible = Math.max(3, Math.min(8, Math.floor((626 / k - 212) / ROW)));
    var first = Math.max(0, Math.min(selected - Math.floor(visible / 2), count - visible));
    for (var i = first; i < count && i < first + visible; i++)
        play(i, (i - first) * ROW, selected);
    // The control hint: the game's black pill, centred under the board.
    self.keys.text = Wd.get("board.keys");
    var w = self.keys.textWidth + 40;
    self.keysBox._x = 640 - w / 2;
    self.keysBox._xscale = w / 40 * 100;
    self.keys._x = self.keysBox._x + 20;
}

self.tabBox.onRelease = function() { Wd.request("board.press", "kind"); };
self.close.onRelease = function() { Wd.request("board.press", "close"); };
self.veil.onRelease = function() { Wd.request("board.press", "close"); };
self.box.onRelease = function() {};
self.kindBack.onRelease = function() {};
var wheel = new Object();
wheel.onMouseWheel = function(delta) {
    if (delta != 0) Wd.request("board.press", "move", delta > 0 ? -1 : 1);
};
Mouse.addListener(wheel);

this.onEnterFrame = function() {
    var revision = Wd.get("board.revision");
    if (revision != drawn) {
        draw();
        drawn = revision;
        Wd.request("board.drawn", revision);
    }
};

stop();
